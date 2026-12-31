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
    public const int FloorY = 103;
    public const int FloorLeftX = 24;
    public const int FloorRightX = 316;
    public const int RoofTopY = 12;
    public const int RoomLeftX = 8;
    public const int RoomRightX = 332;
    public const int ActiveFps = 60;
    public const int IdleFps = 15;
    public const double ActiveWindowSeconds = 5.0;

    private const int CharacterHitWidth = 20;
    private const int CharacterHitHeight = 58;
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
        _fsm.AutonomousActivityStarted += (_, state) => AutonomousActivityStarted?.Invoke(this, state);
        ActiveViewedRoom = Enum.IsDefined(startRoom) ? startRoom : RoomId.Bedroom;
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public event EventHandler<CharacterFsmState>? AutonomousActivityStarted;

    public RoomId ActiveViewedRoom { get; private set; }
    public RoomId CharacterRoom => _fsm.CurrentRoom;
    public bool IsCharacterInViewedRoom => CharacterRoom == ActiveViewedRoom;
    public CharacterFsmState CharacterState => _fsm.CurrentState;
    public float CharacterPosX => _fsm.PosX;
    public float CharacterRenderOffsetY => _animator.VisualAnchorOffsetY;
    public bool ShowCharacterFloorShadow => ActivityAnchors.TryGetAnchor(CharacterRoom, CharacterState)?.ShowFloorShadow ?? true;
    public bool SuppressCharacterTilt => ActivityAnchors.TryGetAnchor(CharacterRoom, CharacterState)?.SuppressTilt ?? false;
    public bool LastClickWasWhileSleeping => _fsm.LastClickWasWhileSleeping;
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
        CurrentPose = _animator.Update(deltaSeconds, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void SetFocusMode(bool active)
    {
        _fsm.SetFocusMode(active);
        if (active)
        {
            ActiveViewedRoom = RoomId.Bedroom;
        }

        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void CommandActivity(RoomId room, CharacterFsmState activity)
    {
        _fsm.CommandActivity(room, activity);
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void CommandWalkTo(RoomId room, float virtualX)
    {
        _fsm.CommandWalkTo(room, virtualX);
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void LookToward(float virtualX)
    {
        _fsm.FaceToward(virtualX);
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void TriggerHeadpat()
    {
        _fsm.TriggerClickReaction();
        _animator.TriggerCelebration(_fsm.FacingRight);
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public void TriggerCelebration()
    {
        if (!_fsm.IsFocusMode)
        {
            _fsm.TriggerClickReaction();
        }

        _animator.TriggerCelebration(_fsm.FacingRight);
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    public bool IsPointInHeadZone(double screenX, double screenY, int scale)
    {
        if (!IsCharacterInViewedRoom || !double.IsFinite(screenX) || !double.IsFinite(screenY))
        {
            return false;
        }

        ScreenPoint virtualPoint = ScreenBoundsClamp.ScreenToVirtual(screenX, screenY, scale);
        double feetY = FloorY + CharacterRenderOffsetY;
        return Math.Abs(virtualPoint.X - CharacterPosX) <= 18.0 &&
               virtualPoint.Y >= feetY - 68.0 &&
               virtualPoint.Y <= feetY - 36.0;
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
        CurrentPose = _animator.Update(0f, _fsm.CurrentState, _fsm.FacingRight, GetTargetAnchorOffsetY());
    }

    private float GetTargetAnchorOffsetY() =>
        ActivityAnchors.TryGetAnchor(_fsm.CurrentRoom, _fsm.CurrentState)?.OffsetY ?? 0f;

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
        double feetY = FloorY + CharacterRenderOffsetY;
        return virtualX >= CharacterPosX - halfWidth &&
               virtualX < CharacterPosX + halfWidth &&
               virtualY >= feetY - CharacterHitHeight &&
               virtualY < feetY;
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
                        new VirtualRect(52, 52, 62, 50),
                        "Kompor siap untuk memasak."),
                    new FurnitureHotspot(
                        "dining_table",
                        "Meja Makan",
                        RoomId.Kitchen,
                        new VirtualRect(184, 65, 88, 42),
                        "Meja makan siap dipakai.")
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
                        new VirtualRect(62, 70, 106, 36),
                        "Sofa santai ruang utama."),
                    new FurnitureHotspot(
                        "note_board",
                        "Papan Notes",
                        RoomId.Living,
                        new VirtualRect(199, 30, 50, 35),
                        "Buka Papan Notes")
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
                        new VirtualRect(26, 21, 66, 85),
                        "Buka Lemari Buku"),
                    new FurnitureHotspot(
                        "wall_clock",
                        "Jam Dinding",
                        RoomId.Bedroom,
                        new VirtualRect(160, 24, 19, 19),
                        "Buka Timer Fokus"),
                    new FurnitureHotspot(
                        "study_desk",
                        "Meja Belajar",
                        RoomId.Bedroom,
                        new VirtualRect(130, 68, 78, 38),
                        "Buka Meja Notes"),
                    new FurnitureHotspot(
                        "bed",
                        "Kasur",
                        RoomId.Bedroom,
                        new VirtualRect(214, 54, 94, 52),
                        "Kasur nyaman untuk tidur.")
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
                        new VirtualRect(28, 44, 118, 60),
                        "Tanaman segar di taman.")
                ]))
        ]);
}
