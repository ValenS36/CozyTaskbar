using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Decor;

public sealed class ShopAndDecorServiceTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_decor_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;
    private readonly DecorRepository _decorRepo;
    private readonly CoinLedgerRepository _coinLedger;
    private readonly FakeClock _clock;
    private readonly ShopAndDecorService _service;

    public ShopAndDecorServiceTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _decorRepo = new DecorRepository(_db);
        _coinLedger = new CoinLedgerRepository(_db);
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 29, 8, 30, 0, TimeSpan.FromHours(7)));
        _service = new ShopAndDecorService(_db, _decorRepo, _coinLedger, _clock);
    }

    [Fact]
    public void SeedDefaultCatalog_IsIdempotentAndSeedsTwelveCanonicalItems()
    {
        _decorRepo.SeedDefaultCatalog();
        _decorRepo.SeedDefaultCatalog();

        IReadOnlyList<ShopItem> catalog = _decorRepo.ListCatalog();
        Assert.Equal(12, catalog.Count);
        Assert.All(catalog, item => Assert.InRange(item.PriceCoins, 20, 60));
        Assert.All(catalog, item => Assert.False(string.IsNullOrWhiteSpace(item.Name)));
        Assert.All(catalog, item => Assert.False(string.IsNullOrWhiteSpace(item.SpriteKey)));

        var byId = catalog.ToDictionary(i => i.ItemId, StringComparer.Ordinal);
        Assert.Equal(("living,bedroom", DecorLayer.Wall, 40), (byId["wall_painting_cafe"].RoomScope, byId["wall_painting_cafe"].Layer, byId["wall_painting_cafe"].PriceCoins));
        Assert.Equal(("all", DecorLayer.Wall, 35), (byId["wall_garland_lights"].RoomScope, byId["wall_garland_lights"].Layer, byId["wall_garland_lights"].PriceCoins));
        Assert.Equal(("kitchen", DecorLayer.Wall, 30), (byId["wall_herb_rack"].RoomScope, byId["wall_herb_rack"].Layer, byId["wall_herb_rack"].PriceCoins));
        Assert.Equal(("bedroom", DecorLayer.Wall, 45), (byId["wall_moon_banner"].RoomScope, byId["wall_moon_banner"].Layer, byId["wall_moon_banner"].PriceCoins));
        Assert.Equal(("living,bedroom", DecorLayer.Floor, 50), (byId["floor_woven_rug"].RoomScope, byId["floor_woven_rug"].Layer, byId["floor_woven_rug"].PriceCoins));
        Assert.Equal(("all", DecorLayer.Floor, 35), (byId["floor_monstera_pot"].RoomScope, byId["floor_monstera_pot"].Layer, byId["floor_monstera_pot"].PriceCoins));
        Assert.Equal(("living,bedroom", DecorLayer.Floor, 25), (byId["floor_cushion"].RoomScope, byId["floor_cushion"].Layer, byId["floor_cushion"].PriceCoins));
        Assert.Equal(("garden", DecorLayer.Floor, 40), (byId["floor_garden_lantern"].RoomScope, byId["floor_garden_lantern"].Layer, byId["floor_garden_lantern"].PriceCoins));
        Assert.Equal(("kitchen,bedroom", DecorLayer.Tabletop, 20), (byId["table_ceramic_mug"].RoomScope, byId["table_ceramic_mug"].Layer, byId["table_ceramic_mug"].PriceCoins));
        Assert.Equal(("all", DecorLayer.Tabletop, 25), (byId["table_candle_jar"].RoomScope, byId["table_candle_jar"].Layer, byId["table_candle_jar"].PriceCoins));
        Assert.Equal(("all", DecorLayer.Tabletop, 30), (byId["table_mini_succulent"].RoomScope, byId["table_mini_succulent"].Layer, byId["table_mini_succulent"].PriceCoins));
        Assert.Equal(("kitchen,living", DecorLayer.Tabletop, 60), (byId["table_tea_set"].RoomScope, byId["table_tea_set"].Layer, byId["table_tea_set"].PriceCoins));
    }

    [Theory]
    [InlineData("all", RoomId.Kitchen, true)]
    [InlineData("all", RoomId.Garden, true)]
    [InlineData("ALL", RoomId.Living, true)]
    [InlineData("kitchen", RoomId.Kitchen, true)]
    [InlineData("kitchen", RoomId.Bedroom, false)]
    [InlineData("living,bedroom", RoomId.Living, true)]
    [InlineData("living, bedroom", RoomId.Bedroom, true)]
    [InlineData("living,bedroom", RoomId.Kitchen, false)]
    [InlineData("living,bedroom", RoomId.Garden, false)]
    [InlineData("", RoomId.Living, false)]
    public void RoomScopeMatches_HandlesAllSingleAndCommaSeparatedScopes(
        string scope,
        RoomId room,
        bool expected)
    {
        Assert.Equal(expected, DecorRoomScope.RoomScopeMatches(scope, room));
    }

    [Fact]
    public void ListCatalog_FiltersByRoomAndLayerUsingCommaSeparatedScopes()
    {
        _decorRepo.SeedDefaultCatalog();

        var kitchenWall = _decorRepo.ListCatalog(RoomId.Kitchen, DecorLayer.Wall);
        Assert.Equal(["wall_herb_rack", "wall_garland_lights"], kitchenWall.Select(i => i.ItemId).ToArray());

        var livingFloor = _decorRepo.ListCatalog(RoomId.Living, DecorLayer.Floor);
        Assert.Equal(["floor_cushion", "floor_monstera_pot", "floor_woven_rug"], livingFloor.Select(i => i.ItemId).ToArray());

        var gardenFloor = _decorRepo.ListCatalog(RoomId.Garden, DecorLayer.Floor);
        Assert.Equal(["floor_monstera_pot", "floor_garden_lantern"], gardenFloor.Select(i => i.ItemId).ToArray());
    }

    [Fact]
    public void BuyItem_DeductsCoinsAndIncrementsInventoryAtomically()
    {
        _decorRepo.SeedDefaultCatalog();
        _coinLedger.AddEntry(100, CoinLedgerRepository.ReasonAiTask, "seed-1", _clock.Now);

        DecorOperationResult first = _service.BuyItem("wall_herb_rack"); // 30 coins
        DecorOperationResult second = _service.BuyItem("wall_herb_rack"); // 30 coins

        Assert.True(first.IsSuccess);
        Assert.Null(first.ErrorMessage);
        Assert.True(second.IsSuccess);
        Assert.Equal(40, _service.GetCoinBalance());

        var inventory = _decorRepo.ListInventory();
        Assert.Single(inventory);
        Assert.Equal("wall_herb_rack", inventory[0].ItemId);
        Assert.Equal(2, inventory[0].Quantity);
        Assert.Equal(_clock.Now, inventory[0].AcquiredAt);

        var recent = _coinLedger.ListRecent(10);
        Assert.Equal(2, recent.Count(e => e.Reason == CoinLedgerRepository.ReasonShopPurchase && e.Delta == -30 && e.RefId == "wall_herb_rack"));
    }

    [Fact]
    public void BuyItem_FailsWhenInsufficientBalanceOrUnknownItemWithoutMutatingDb()
    {
        _decorRepo.SeedDefaultCatalog();
        _coinLedger.AddEntry(25, CoinLedgerRepository.ReasonAiTask, "seed-2", _clock.Now);

        DecorOperationResult tooExpensive = _service.BuyItem("table_tea_set"); // 60 coins
        DecorOperationResult missingItem = _service.BuyItem("non_existent_item");
        DecorOperationResult blankItem = _service.BuyItem("   ");

        Assert.False(tooExpensive.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(tooExpensive.ErrorMessage));
        Assert.False(missingItem.IsSuccess);
        Assert.False(blankItem.IsSuccess);

        Assert.Equal(25, _service.GetCoinBalance());
        Assert.Empty(_decorRepo.ListInventory());
        Assert.Single(_coinLedger.ListRecent(10));
    }

    [Fact]
    public async Task BuyItem_ConcurrentPurchasesWithBalanceForOne_SucceedsExactlyOnce()
    {
        _decorRepo.SeedDefaultCatalog();
        _coinLedger.AddEntry(40, CoinLedgerRepository.ReasonAiTask, "seed-race", _clock.Now);

        using var startGate = new Barrier(2);
        Task<DecorOperationResult> t1 = Task.Run(() =>
        {
            startGate.SignalAndWait();
            return _service.BuyItem("wall_painting_cafe");
        });
        Task<DecorOperationResult> t2 = Task.Run(() =>
        {
            startGate.SignalAndWait();
            return _service.BuyItem("wall_painting_cafe");
        });

        DecorOperationResult[] results = await Task.WhenAll(t1, t2);

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess));
        Assert.Equal(0, _service.GetCoinBalance());

        var inventory = _decorRepo.ListInventory();
        Assert.Single(inventory);
        Assert.Equal(1, inventory[0].Quantity);
        Assert.Equal(1, _coinLedger.ListRecent(10).Count(e => e.Reason == CoinLedgerRepository.ReasonShopPurchase));
    }

    [Fact]
    public void PlaceItem_ValidatesOwnershipLayerRoomScopeAndAvailableCopies()
    {
        _decorRepo.SeedDefaultCatalog();
        _coinLedger.AddEntry(300, CoinLedgerRepository.ReasonAiTask, "seed-place", _clock.Now);

        string kitchenWallSlot = DecorSlots.GetSlotsForRoom(RoomId.Kitchen).First(s => s.Layer == DecorLayer.Wall).SlotId;
        string kitchenFloorSlot = DecorSlots.GetSlotsForRoom(RoomId.Kitchen).First(s => s.Layer == DecorLayer.Floor).SlotId;
        string bedroomWallSlot = DecorSlots.GetSlotsForRoom(RoomId.Bedroom).First(s => s.Layer == DecorLayer.Wall).SlotId;
        string bedroomWallSlot2 = DecorSlots.GetSlotsForRoom(RoomId.Bedroom).Where(s => s.Layer == DecorLayer.Wall).ElementAt(1).SlotId;
        string livingWallSlot = DecorSlots.GetSlotsForRoom(RoomId.Living).First(s => s.Layer == DecorLayer.Wall).SlotId;

        // Not owned yet
        Assert.False(_service.PlaceItem(RoomId.Kitchen, kitchenWallSlot, "wall_herb_rack").IsSuccess);

        // Buy 1 kitchen-only wall item and 1 living/bedroom wall item
        Assert.True(_service.BuyItem("wall_herb_rack").IsSuccess);
        Assert.True(_service.BuyItem("wall_painting_cafe").IsSuccess);

        // Unknown slot
        Assert.False(_service.PlaceItem(RoomId.Kitchen, "missing_slot", "wall_herb_rack").IsSuccess);

        // Wrong layer (Wall -> Floor)
        Assert.False(_service.PlaceItem(RoomId.Kitchen, kitchenFloorSlot, "wall_herb_rack").IsSuccess);

        // Wrong room scope (kitchen item -> bedroom)
        Assert.False(_service.PlaceItem(RoomId.Bedroom, bedroomWallSlot, "wall_herb_rack").IsSuccess);

        // Valid placement for comma-separated scope (living,bedroom)
        Assert.True(_service.PlaceItem(RoomId.Bedroom, bedroomWallSlot, "wall_painting_cafe").IsSuccess);

        // Only 1 copy owned: cannot place in a second slot
        Assert.False(_service.PlaceItem(RoomId.Bedroom, bedroomWallSlot2, "wall_painting_cafe").IsSuccess);
        Assert.False(_service.PlaceItem(RoomId.Living, livingWallSlot, "wall_painting_cafe").IsSuccess);

        // Re-placing the same item into the exact same slot is allowed
        Assert.True(_service.PlaceItem(RoomId.Bedroom, bedroomWallSlot, "wall_painting_cafe").IsSuccess);

        // Buy another wall item ("all") and replace the item in the same slot cleanly
        Assert.True(_service.BuyItem("wall_garland_lights").IsSuccess);
        Assert.True(_service.PlaceItem(RoomId.Bedroom, bedroomWallSlot, "wall_garland_lights").IsSuccess);

        IReadOnlyList<PlacedItem> bedroomPlaced = _service.GetPlacedItems(RoomId.Bedroom);
        Assert.Single(bedroomPlaced);
        Assert.Equal("wall_garland_lights", bedroomPlaced[0].ItemId);
        Assert.Equal(bedroomWallSlot, bedroomPlaced[0].SlotId);
        Assert.Equal(DecorLayer.Wall, bedroomPlaced[0].Layer);

        // Replaced item is now free to place in another matching room slot
        Assert.True(_service.PlaceItem(RoomId.Living, livingWallSlot, "wall_painting_cafe").IsSuccess);

        // ClearSlot removes the item and returns true once
        Assert.True(_service.ClearSlot(RoomId.Bedroom, bedroomWallSlot));
        Assert.False(_service.ClearSlot(RoomId.Bedroom, bedroomWallSlot));
        Assert.Empty(_service.GetPlacedItems(RoomId.Bedroom));

        // Anchor coordinates and ZIndex stay aligned with slot definition
        DecorSlot livingSlotDef = DecorSlots.FindSlot(RoomId.Living, livingWallSlot)!;
        PlacedItem livingPlaced = Assert.Single(_service.GetPlacedItems(RoomId.Living));
        Assert.Equal(livingSlotDef.Bounds.X + (livingSlotDef.Bounds.Width / 2f), livingPlaced.PosX);
        Assert.Equal(livingSlotDef.Bounds.Y + livingSlotDef.Bounds.Height, livingPlaced.PosY);
        Assert.Equal(livingSlotDef.ZIndex, livingPlaced.ZIndex);

        // Two owned copies allow placing in two slots, but not a third
        string kitchenTableSlot1 = DecorSlots.GetSlotsForRoom(RoomId.Kitchen).First(s => s.Layer == DecorLayer.Tabletop).SlotId;
        string kitchenTableSlot2 = DecorSlots.GetSlotsForRoom(RoomId.Kitchen).Where(s => s.Layer == DecorLayer.Tabletop).ElementAt(1).SlotId;
        string bedroomTableSlot = DecorSlots.GetSlotsForRoom(RoomId.Bedroom).First(s => s.Layer == DecorLayer.Tabletop).SlotId;
        Assert.True(_service.BuyItem("table_candle_jar").IsSuccess);
        Assert.True(_service.BuyItem("table_candle_jar").IsSuccess);
        Assert.True(_service.PlaceItem(RoomId.Kitchen, kitchenTableSlot1, "table_candle_jar").IsSuccess);
        Assert.True(_service.PlaceItem(RoomId.Kitchen, kitchenTableSlot2, "table_candle_jar").IsSuccess);
        Assert.False(_service.PlaceItem(RoomId.Bedroom, bedroomTableSlot, "table_candle_jar").IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public void BuyItem_RejectsNonPositiveCorruptedPriceWithoutMutatingDb(int invalidPrice)
    {
        _decorRepo.SeedDefaultCatalog();
        _coinLedger.AddEntry(50, CoinLedgerRepository.ReasonAiTask, "seed-price-guard", _clock.Now);

        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE shop_catalog SET price_coins = $price WHERE item_id = 'table_ceramic_mug';";
            cmd.Parameters.AddWithValue("$price", invalidPrice);
            cmd.ExecuteNonQuery();
        }

        DecorOperationResult result = _service.BuyItem("table_ceramic_mug");

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal(50, _service.GetCoinBalance());
        Assert.Empty(_decorRepo.ListInventory());
        Assert.Single(_coinLedger.ListRecent(10));
    }

    [Fact]
    public void DecorSlots_AllRoomsHaveRequiredLayersAndStayInsideInteriorBounds()
    {
        foreach (RoomId room in Enum.GetValues<RoomId>())
        {
            IReadOnlyList<DecorSlot> slots = DecorSlots.GetSlotsForRoom(room);
            Assert.NotEmpty(slots);

            Assert.True(slots.Count(s => s.Layer == DecorLayer.Wall) >= 2, $"Room {room} needs >= 2 wall slots.");
            Assert.True(slots.Count(s => s.Layer == DecorLayer.Floor) >= 2, $"Room {room} needs >= 2 floor slots.");
            Assert.True(slots.Count(s => s.Layer == DecorLayer.Tabletop) >= 1, $"Room {room} needs >= 1 tabletop slot.");

            Assert.Equal(slots.Count, slots.Select(s => s.SlotId).Distinct(StringComparer.Ordinal).Count());

            for (int i = 0; i < slots.Count; i++)
            {
                DecorSlot slot = slots[i];
                Assert.Equal(room, slot.RoomId);
                Assert.False(string.IsNullOrWhiteSpace(slot.Label));
                Assert.True(slot.Bounds.Width > 0 && slot.Bounds.Height > 0);

                // Strictly inside interior [8..332] x [12..FloorY] and slot design box [10..330] x [14..FloorY]
                Assert.True(slot.Bounds.X >= 10, $"{slot.SlotId} X={slot.Bounds.X} < 10");
                Assert.True(slot.Bounds.X + slot.Bounds.Width <= 330, $"{slot.SlotId} Right={slot.Bounds.X + slot.Bounds.Width} > 330");
                Assert.True(slot.Bounds.Y >= 14, $"{slot.SlotId} Y={slot.Bounds.Y} < 14");
                Assert.True(slot.Bounds.Y + slot.Bounds.Height <= HouseStateEngine.FloorY, $"{slot.SlotId} Bottom={slot.Bounds.Y + slot.Bounds.Height} > {HouseStateEngine.FloorY}");

                // Indoor wall slots sit below the ceiling cornice beam (y <= 20).
                if (room != RoomId.Garden && slot.Layer == DecorLayer.Wall)
                {
                    Assert.True(slot.Bounds.Y >= 21, $"{slot.SlotId} Y={slot.Bounds.Y} < 21");
                }

                Assert.Same(slot, DecorSlots.FindSlot(room, slot.SlotId));

                for (int j = i + 1; j < slots.Count; j++)
                {
                    DecorSlot other = slots[j];
                    bool overlaps =
                        slot.Bounds.X < other.Bounds.X + other.Bounds.Width &&
                        slot.Bounds.X + slot.Bounds.Width > other.Bounds.X &&
                        slot.Bounds.Y < other.Bounds.Y + other.Bounds.Height &&
                        slot.Bounds.Y + slot.Bounds.Height > other.Bounds.Y;
                    Assert.False(overlaps, $"Slots {slot.SlotId} and {other.SlotId} overlap in {room}.");
                }
            }

            Assert.Null(DecorSlots.FindSlot(room, "unknown_slot"));
        }

        Assert.Equal(new VirtualRect(199, 57, 22, 16), DecorSlots.FindSlot(RoomId.Kitchen, "kitchen_table_left")!.Bounds);
        Assert.Equal(new VirtualRect(232, 57, 22, 16), DecorSlots.FindSlot(RoomId.Kitchen, "kitchen_table_right")!.Bounds);
        Assert.Equal(new VirtualRect(142, 57, 20, 16), DecorSlots.FindSlot(RoomId.Bedroom, "bedroom_desk_left")!.Bounds);
        Assert.Equal(new VirtualRect(168, 57, 19, 16), DecorSlots.FindSlot(RoomId.Bedroom, "bedroom_desk_right")!.Bounds);
        Assert.Equal(new VirtualRect(262, 24, 34, 24), DecorSlots.FindSlot(RoomId.Living, "living_wall_right")!.Bounds);
        Assert.Equal(new VirtualRect(265, 65, 24, 16), DecorSlots.FindSlot(RoomId.Living, "living_table_side")!.Bounds);
        Assert.Equal(new VirtualRect(96, 46, 28, 16), DecorSlots.FindSlot(RoomId.Living, "living_window_sill")!.Bounds);
        Assert.Equal(new VirtualRect(250, 70, 28, 16), DecorSlots.FindSlot(RoomId.Garden, "garden_table_ledge")!.Bounds);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }
}
