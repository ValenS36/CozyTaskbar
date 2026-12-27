using System.Collections.ObjectModel;
using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Simulation;

/// <summary>
/// Coordinates the active room view, static room furniture hotspots,
/// local autonomous character simulation, procedural animation pose, hit testing,
/// and adaptive frame-rate policy.
/// </summary>
public sealed class HouseStateEngine
{
    public const int FloorY = 90;
    public const int FloorLeftX = 24;
    public const int FloorRightX = 316;
    public const int RoofTopY = 12;
    public const int RoomLeftX = 8;
    public const int RoomRightX = 332;
    public const int ActiveFps = 60;
    public const int IdleFps = 15;
    public const double ActiveWindowSeconds = 5.0;

    private const int CharacterHitWidth = 20;
    private const int CharacterHitHeight = 28;
    private const string CharacterTargetId = "character";
    private const string CharacterLabel = "Penghuni";
    private const string CharacterPlaceholderMessage = "Halo! Aku sedang menikmati suasana rumah.";

    private static readonly HitTestResult NoneResult = new(HitTargetKind.None, null, null, null);
    private static readonly ReadOnlyCollection<RoomDefinition> DefaultRooms = CreateDefaultRooms();
    private static readonly Dictionary<RoomId, RoomDefinition> RoomsById =
        DefaultRooms.ToDictionary(room => room.Id);

    private readonly CharacterBehaviorFsm _fsm;
    private readonly ProceduralAnimator _animator = new();

    public HouseStateEngine(
        IClock clock,
        IRandomSource random,
        RoomId startRoom,
        CharacterState? initialCharacter = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(random);

        _fsm = new CharacterBehaviorFsm(clock, random, initialCharacter);
        ActiveViewedRoom = Enum.IsDefined(startRoom) ? startRoom : RoomId.Bedroom;
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight);
    }

    public RoomId ActiveViewedRoom { get; private set; }
    public RoomId CharacterRoom => _fsm.CurrentRoom;
    public bool IsCharacterInViewedRoom => CharacterRoom == ActiveViewedRoom;
    public CharacterFsmState CharacterState => _fsm.CurrentState;
    public float CharacterPosX => _fsm.PosX;
    public ProceduralPose CurrentPose { get; private set; }
    public IReadOnlyList<RoomDefinition> Rooms => DefaultRooms;

    public RoomDefinition GetRoom(RoomId id)
    {
        if (!RoomsById.TryGetValue(id, out RoomDefinition? room))
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown room identifier.");
        }

        return room;
    }

    public void SwitchViewedRoom(RoomId room)
    {
        if (!Enum.IsDefined(room))
        {
            throw new ArgumentOutOfRangeException(nameof(room), room, "Unknown room identifier.");
        }

        ActiveViewedRoom = room;
    }

    public void Tick(float deltaSeconds)
    {
        _fsm.Update(deltaSeconds);
        CurrentPose = _animator.Update(deltaSeconds, _fsm.CurrentState, _fsm.FacingRight);
    }

    public void SetFocusMode(bool active)
    {
        _fsm.SetFocusMode(active);
        if (active)
        {
            ActiveViewedRoom = RoomId.Bedroom;
        }

        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight);
    }

    public HitTestResult HitTest(double screenX, double screenY, int scale)
    {
        if (!double.IsFinite(screenX) || !double.IsFinite(screenY))
        {
            return NoneResult;
        }

        ScreenPoint virtualPoint = ScreenBoundsClamp.ScreenToVirtual(screenX, screenY, scale);
        if (virtualPoint.X < RoomLeftX ||
            virtualPoint.X >= RoomRightX ||
            virtualPoint.Y < RoofTopY ||
            virtualPoint.Y >= ScreenBoundsClamp.VirtualHeight)
        {
            return NoneResult;
        }

        if (IsCharacterInViewedRoom && IsPointInCharacterBounds(virtualPoint.X, virtualPoint.Y))
        {
            return new HitTestResult(
                HitTargetKind.Character,
                CharacterTargetId,
                CharacterLabel,
                CharacterPlaceholderMessage);
        }

        RoomDefinition room = GetRoom(ActiveViewedRoom);
        foreach (FurnitureHotspot hotspot in room.Hotspots)
        {
            if (hotspot.Bounds.Contains(virtualPoint.X, virtualPoint.Y))
            {
                return new HitTestResult(
                    HitTargetKind.Furniture,
                    hotspot.Id,
                    hotspot.Label,
                    hotspot.PlaceholderMessage);
            }
        }

        return NoneResult;
    }

    public void HandleCharacterClicked()
    {
        _fsm.TriggerClickReaction();
        _animator.TriggerSquashImpulse();
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight);
    }

    public static int GetTargetFps(bool isHidden, double secondsSinceInteraction)
    {
        if (isHidden)
        {
            return 0;
        }

        return secondsSinceInteraction < ActiveWindowSeconds ? ActiveFps : IdleFps;
    }

    public CharacterState CaptureCharacterState(string activeCharacterId) =>
        _fsm.ToSnapshot(activeCharacterId);

    private bool IsPointInCharacterBounds(double virtualX, double virtualY)
    {
        double halfWidth = CharacterHitWidth / 2.0;
        return virtualX >= CharacterPosX - halfWidth &&
               virtualX < CharacterPosX + halfWidth &&
               virtualY >= FloorY - CharacterHitHeight &&
               virtualY < FloorY;
    }

    private static ReadOnlyCollection<RoomDefinition> CreateDefaultRooms() =>
        Array.AsReadOnly(
        [
            new RoomDefinition(
                RoomId.Kitchen,
                RoomId.Kitchen.ToDisplayName(),
                FloorLeftX,
                FloorRightX,
                FloorY,
                Array.AsReadOnly(
                [
                    new FurnitureHotspot(
                        "stove",
                        "Kompor",
                        RoomId.Kitchen,
                        new VirtualRect(48, 56, 52, 34),
                        "Kompor menyala hangat saat jam memasak."),
                    new FurnitureHotspot(
                        "dining_table",
                        "Meja Makan",
                        RoomId.Kitchen,
                        new VirtualRect(190, 60, 86, 30),
                        "Meja makan siap untuk makan santai dan catatan harian.")
                ])),
            new RoomDefinition(
                RoomId.Living,
                RoomId.Living.ToDisplayName(),
                FloorLeftX,
                FloorRightX,
                FloorY,
                Array.AsReadOnly(
                [
                    new FurnitureHotspot(
                        "sofa",
                        "Sofa",
                        RoomId.Living,
                        new VirtualRect(56, 60, 88, 30),
                        "Sofa empuk untuk bersantai di Ruang Utama."),
                    new FurnitureHotspot(
                        "note_board",
                        "Papan Notes",
                        RoomId.Living,
                        new VirtualRect(204, 34, 64, 36),
                        "Papan notes siap untuk catatan cepat di milestone berikutnya.")
                ])),
            new RoomDefinition(
                RoomId.Bedroom,
                RoomId.Bedroom.ToDisplayName(),
                FloorLeftX,
                FloorRightX,
                FloorY,
                Array.AsReadOnly(
                [
                    new FurnitureHotspot(
                        "bookshelf",
                        "Lemari Buku",
                        RoomId.Bedroom,
                        new VirtualRect(28, 34, 42, 56),
                        "Lemari buku siap untuk rak proyek di milestone berikutnya."),
                    new FurnitureHotspot(
                        "wall_clock",
                        "Jam Dinding",
                        RoomId.Bedroom,
                        new VirtualRect(148, 26, 20, 20),
                        "Jam dinding mengikuti waktu lokal komputer secara offline."),
                    new FurnitureHotspot(
                        "study_desk",
                        "Meja Belajar",
                        RoomId.Bedroom,
                        new VirtualRect(126, 56, 62, 34),
                        "Meja belajar siap untuk mode fokus dan Pomodoro."),
                    new FurnitureHotspot(
                        "bed",
                        "Kasur",
                        RoomId.Bedroom,
                        new VirtualRect(232, 62, 78, 28),
                        "Kasur hangat tempat penghuni beristirahat saat malam.")
                ])),
            new RoomDefinition(
                RoomId.Garden,
                RoomId.Garden.ToDisplayName(),
                FloorLeftX,
                FloorRightX,
                FloorY,
                Array.AsReadOnly(
                [
                    new FurnitureHotspot(
                        "garden_plants",
                        "Tanaman",
                        RoomId.Garden,
                        new VirtualRect(54, 56, 92, 34),
                        "Tanaman taman dirawat setiap hari oleh penghuni.")
                ]))
        ]);
}
