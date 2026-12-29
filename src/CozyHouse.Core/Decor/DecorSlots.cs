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
                new DecorSlot("kitchen_wall_left", "Dinding Kiri", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(34, 24, 34, 24), WallZIndex),
                new DecorSlot("kitchen_wall_center", "Dinding Tengah", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(122, 22, 48, 22), WallZIndex),
                new DecorSlot("kitchen_wall_right", "Dinding Kanan", RoomId.Kitchen, DecorLayer.Wall, new VirtualRect(216, 20, 44, 20), WallZIndex),
                new DecorSlot("kitchen_floor_mid", "Lantai Tengah", RoomId.Kitchen, DecorLayer.Floor, new VirtualRect(126, 60, 32, 30), FloorZIndex),
                new DecorSlot("kitchen_floor_right", "Sudut Kanan", RoomId.Kitchen, DecorLayer.Floor, new VirtualRect(288, 60, 32, 30), FloorZIndex),
                new DecorSlot("kitchen_table_left", "Meja Makan Kiri", RoomId.Kitchen, DecorLayer.Tabletop, new VirtualRect(198, 42, 22, 18), TabletopZIndex),
                new DecorSlot("kitchen_table_right", "Meja Makan Kanan", RoomId.Kitchen, DecorLayer.Tabletop, new VirtualRect(242, 42, 22, 18), TabletopZIndex)
            ]),
            [RoomId.Living] = Array.AsReadOnly(
            [
                new DecorSlot("living_wall_sofa", "Dinding Atas Sofa", RoomId.Living, DecorLayer.Wall, new VirtualRect(76, 20, 48, 28), WallZIndex),
                new DecorSlot("living_wall_center", "Dinding Tengah", RoomId.Living, DecorLayer.Wall, new VirtualRect(148, 20, 46, 22), WallZIndex),
                new DecorSlot("living_wall_right", "Dinding Kanan", RoomId.Living, DecorLayer.Wall, new VirtualRect(278, 22, 40, 26), WallZIndex),
                new DecorSlot("living_floor_left", "Sudut Kiri", RoomId.Living, DecorLayer.Floor, new VirtualRect(18, 62, 32, 28), FloorZIndex),
                new DecorSlot("living_floor_mid", "Lantai Depan", RoomId.Living, DecorLayer.Floor, new VirtualRect(150, 66, 48, 24), FloorZIndex),
                new DecorSlot("living_floor_right", "Sudut Kanan", RoomId.Living, DecorLayer.Floor, new VirtualRect(278, 62, 36, 28), FloorZIndex),
                new DecorSlot("living_table_side", "Meja Samping", RoomId.Living, DecorLayer.Tabletop, new VirtualRect(160, 46, 26, 18), TabletopZIndex),
                new DecorSlot("living_table_ledge", "Tepi Bawah Papan", RoomId.Living, DecorLayer.Tabletop, new VirtualRect(220, 72, 28, 16), TabletopZIndex)
            ]),
            [RoomId.Bedroom] = Array.AsReadOnly(
            [
                new DecorSlot("bedroom_wall_left", "Dinding Kiri", RoomId.Bedroom, DecorLayer.Wall, new VirtualRect(80, 22, 42, 26), WallZIndex),
                new DecorSlot("bedroom_wall_bed", "Dinding Atas Kasur", RoomId.Bedroom, DecorLayer.Wall, new VirtualRect(242, 22, 54, 28), WallZIndex),
                new DecorSlot("bedroom_floor_left", "Lantai Tengah", RoomId.Bedroom, DecorLayer.Floor, new VirtualRect(82, 62, 34, 28), FloorZIndex),
                new DecorSlot("bedroom_floor_right", "Samping Kasur", RoomId.Bedroom, DecorLayer.Floor, new VirtualRect(194, 62, 34, 28), FloorZIndex),
                new DecorSlot("bedroom_desk_left", "Meja Belajar Kiri", RoomId.Bedroom, DecorLayer.Tabletop, new VirtualRect(126, 40, 20, 16), TabletopZIndex),
                new DecorSlot("bedroom_desk_right", "Meja Belajar Kanan", RoomId.Bedroom, DecorLayer.Tabletop, new VirtualRect(169, 40, 19, 16), TabletopZIndex)
            ]),
            [RoomId.Garden] = Array.AsReadOnly(
            [
                new DecorSlot("garden_wall_left", "Pagar Kiri", RoomId.Garden, DecorLayer.Wall, new VirtualRect(24, 24, 56, 24), WallZIndex),
                new DecorSlot("garden_wall_right", "Pagar Kanan", RoomId.Garden, DecorLayer.Wall, new VirtualRect(216, 24, 68, 24), WallZIndex),
                new DecorSlot("garden_floor_left", "Sudut Taman Kiri", RoomId.Garden, DecorLayer.Floor, new VirtualRect(18, 60, 30, 30), FloorZIndex),
                new DecorSlot("garden_floor_mid", "Tengah Taman", RoomId.Garden, DecorLayer.Floor, new VirtualRect(164, 60, 36, 30), FloorZIndex),
                new DecorSlot("garden_floor_right", "Sudut Taman Kanan", RoomId.Garden, DecorLayer.Floor, new VirtualRect(248, 60, 36, 30), FloorZIndex),
                new DecorSlot("garden_table_ledge", "Tepi Bangku Taman", RoomId.Garden, DecorLayer.Tabletop, new VirtualRect(292, 54, 26, 18), TabletopZIndex)
            ])
        };
}
