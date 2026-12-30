using System.Collections.ObjectModel;
using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Decor;

/// <summary>
/// Canonical placement slots for decor items in each room.
/// All bounds stay inside [10..330] x [14..90] to preserve the transparent click-through margin.
/// </summary>
public static class DecorSlots
{
    public const int WallZIndex = 10;
    public const int FloorZIndex = 20;
    public const int TabletopZIndex = 30;

    private static readonly Dictionary<RoomId, ReadOnlyCollection<DecorSlot>> SlotsByRoom = CreateSlotsByRoom();

    public static IReadOnlyList<DecorSlot> GetSlotsForRoom(RoomId room)
    {
        if (!SlotsByRoom.TryGetValue(room, out ReadOnlyCollection<DecorSlot>? slots))
        {
            throw new ArgumentOutOfRangeException(nameof(room), room, "Unknown room identifier.");
        }

        return slots;
    }

    public static DecorSlot? FindSlot(RoomId room, string slotId)
    {
        if (!Enum.IsDefined(room) || string.IsNullOrWhiteSpace(slotId))
        {
            return null;
        }

        ReadOnlyCollection<DecorSlot> slots = SlotsByRoom[room];
        foreach (DecorSlot slot in slots)
        {
            if (string.Equals(slot.SlotId, slotId, StringComparison.Ordinal))
            {
                return slot;
            }
        }

        return null;
    }

    private static Dictionary<RoomId, ReadOnlyCollection<DecorSlot>> CreateSlotsByRoom() =>
        new()
        {
            [RoomId.Kitchen] = Array.AsReadOnly(
            [
                new DecorSlot("kitchen_wall_left", "Dinding Kiri", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(30, 22, 34, 24), WallZIndex),
                new DecorSlot("kitchen_wall_center", "Dinding Tengah", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(100, 21, 38, 22), WallZIndex),
                new DecorSlot("kitchen_wall_right", "Dinding Kanan", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(186, 21, 34, 22), WallZIndex),
                new DecorSlot("kitchen_floor_mid", "Lantai Tengah", RoomId.Kitchen, DecorLayer.Floor, new VirtualRect(134, 73, 32, 30), FloorZIndex),
                new DecorSlot("kitchen_floor_right", "Sudut Kanan", RoomId.Kitchen, DecorLayer.Floor, new VirtualRect(298, 73, 28, 30), FloorZIndex),
                new DecorSlot("kitchen_table_left", "Meja Makan Kiri", RoomId.Kitchen, DecorLayer.Tabletop, new VirtualRect(199, 57, 22, 16), TabletopZIndex),
                new DecorSlot("kitchen_table_right", "Meja Makan Kanan", RoomId.Kitchen, DecorLayer.Tabletop, new VirtualRect(232, 57, 22, 16), TabletopZIndex)
            ]),
            [RoomId.Living] = Array.AsReadOnly(
            [
                new DecorSlot("living_wall_sofa", "Dinding Kiri", RoomId.Living, DecorLayer.Wall, new VirtualRect(32, 22, 46, 24), WallZIndex),
                new DecorSlot("living_wall_center", "Dinding Tengah", RoomId.Living, DecorLayer.Wall, new VirtualRect(146, 22, 46, 24), WallZIndex),
                new DecorSlot("living_wall_right", "Dinding Kanan", RoomId.Living, DecorLayer.Wall, new VirtualRect(290, 24, 34, 24), WallZIndex),
                new DecorSlot("living_floor_left", "Sudut Kiri", RoomId.Living, DecorLayer.Floor, new VirtualRect(18, 75, 34, 28), FloorZIndex),
                new DecorSlot("living_floor_mid", "Lantai Depan", RoomId.Living, DecorLayer.Floor, new VirtualRect(166, 79, 48, 24), FloorZIndex),
                new DecorSlot("living_floor_right", "Sudut Kanan", RoomId.Living, DecorLayer.Floor, new VirtualRect(216, 83, 40, 20), FloorZIndex),
                new DecorSlot("living_table_side", "Meja Samping", RoomId.Living, DecorLayer.Tabletop, new VirtualRect(265, 65, 24, 16), TabletopZIndex),
                new DecorSlot("living_window_sill", "Ambang Jendela", RoomId.Living, DecorLayer.Tabletop, new VirtualRect(96, 46, 28, 16), TabletopZIndex)
            ]),
            [RoomId.Bedroom] = Array.AsReadOnly(
            [
                new DecorSlot("bedroom_wall_left", "Dinding Kiri", RoomId.Bedroom, DecorLayer.Wall, new VirtualRect(100, 22, 46, 24), WallZIndex),
                new DecorSlot("bedroom_wall_bed", "Dinding Tengah", RoomId.Bedroom, DecorLayer.Wall, new VirtualRect(186, 22, 42, 24), WallZIndex),
                new DecorSlot("bedroom_floor_left", "Lantai Tengah", RoomId.Bedroom, DecorLayer.Floor, new VirtualRect(94, 75, 34, 28), FloorZIndex),
                new DecorSlot("bedroom_floor_right", "Samping Kasur", RoomId.Bedroom, DecorLayer.Floor, new VirtualRect(196, 75, 30, 28), FloorZIndex),
                new DecorSlot("bedroom_desk_left", "Meja Belajar Kiri", RoomId.Bedroom, DecorLayer.Tabletop, new VirtualRect(142, 57, 20, 16), TabletopZIndex),
                new DecorSlot("bedroom_desk_right", "Meja Belajar Kanan", RoomId.Bedroom, DecorLayer.Tabletop, new VirtualRect(168, 57, 19, 16), TabletopZIndex)
            ]),
            [RoomId.Garden] = Array.AsReadOnly(
            [
                new DecorSlot("garden_wall_left", "Pagar Kiri", RoomId.Garden, DecorLayer.Wall, new VirtualRect(24, 22, 56, 22), WallZIndex),
                new DecorSlot("garden_wall_right", "Pagar Kanan", RoomId.Garden, DecorLayer.Wall, new VirtualRect(160, 22, 52, 22), WallZIndex),
                new DecorSlot("garden_floor_left", "Sudut Taman Kiri", RoomId.Garden, DecorLayer.Floor, new VirtualRect(12, 73, 28, 30), FloorZIndex),
                new DecorSlot("garden_floor_mid", "Tengah Taman", RoomId.Garden, DecorLayer.Floor, new VirtualRect(150, 73, 30, 30), FloorZIndex),
                new DecorSlot("garden_floor_right", "Sudut Taman Kanan", RoomId.Garden, DecorLayer.Floor, new VirtualRect(184, 73, 30, 30), FloorZIndex),
                new DecorSlot("garden_table_ledge", "Tepi Bangku Taman", RoomId.Garden, DecorLayer.Tabletop, new VirtualRect(250, 70, 28, 16), TabletopZIndex)
            ])
        };
}
