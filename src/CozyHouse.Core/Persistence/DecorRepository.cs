using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries shop catalog, owned inventory, and placed room decor items.
/// </summary>
public sealed class DecorRepository(HouseDatabase database)
{
    private static readonly ShopItem[] DefaultCatalog =
    [
        new("wall_painting_cafe", "Lukisan Kafe", "living,bedroom", DecorLayer.Wall, 40, "wall_painting_cafe", false),
        new("wall_garland_lights", "Lampu Hias", "all", DecorLayer.Wall, 35, "wall_garland_lights", false),
        new("wall_herb_rack", "Rak Herbal", "kitchen", DecorLayer.Wall, 30, "wall_herb_rack", false),
        new("wall_moon_banner", "Banner Bulan", "bedroom", DecorLayer.Wall, 45, "wall_moon_banner", false),
        new("floor_woven_rug", "Karpet Tenun", "living,bedroom", DecorLayer.Floor, 50, "floor_woven_rug", false),
        new("floor_monstera_pot", "Pot Monstera", "all", DecorLayer.Floor, 35, "floor_monstera_pot", false),
        new("floor_cushion", "Bantal Lantai", "living,bedroom", DecorLayer.Floor, 25, "floor_cushion", false),
        new("floor_garden_lantern", "Lentera Taman", "garden", DecorLayer.Floor, 40, "floor_garden_lantern", false),
        new("table_ceramic_mug", "Mug Keramik", "kitchen,bedroom", DecorLayer.Tabletop, 20, "table_ceramic_mug", false),
        new("table_candle_jar", "Lilin Aroma", "all", DecorLayer.Tabletop, 25, "table_candle_jar", false),
        new("table_mini_succulent", "Sukulen Mini", "all", DecorLayer.Tabletop, 30, "table_mini_succulent", false),
        new("table_tea_set", "Set Teko Teh", "kitchen,living", DecorLayer.Tabletop, 60, "table_tea_set", false),
        new("wall_botanical_frame", "Bingkai Botani", "living,bedroom", DecorLayer.Wall, 65, "wall_botanical_frame", false),
        new("wall_vintage_clock", "Jam Dinding Kayu", "kitchen,living", DecorLayer.Wall, 75, "wall_vintage_clock", false),
        new("wall_hanging_ivy", "Tanaman Gantung", "all", DecorLayer.Wall, 55, "wall_hanging_ivy", false),
        new("wall_fairy_wreath", "Karangan Bunga", "bedroom,garden", DecorLayer.Wall, 80, "wall_fairy_wreath", false),
        new("floor_books_stack", "Tumpukan Buku", "bedroom,living", DecorLayer.Floor, 55, "floor_books_stack", false),
        new("floor_cat_bed", "Bantal Kucing", "living,bedroom", DecorLayer.Floor, 90, "floor_cat_bed", false),
        new("floor_standing_lamp", "Lampu Berdiri", "living,bedroom", DecorLayer.Floor, 110, "floor_standing_lamp", false),
        new("floor_wood_planter", "Bak Tanaman Kayu", "garden,kitchen", DecorLayer.Floor, 85, "floor_wood_planter", false),
        new("table_music_box", "Kotak Musik", "bedroom,living", DecorLayer.Tabletop, 95, "table_music_box", false),
        new("table_coffee_press", "French Press Kopi", "kitchen", DecorLayer.Tabletop, 65, "table_coffee_press", false),
        new("table_snow_globe", "Bola Salju Mini", "all", DecorLayer.Tabletop, 70, "table_snow_globe", false),
        new("table_desk_lamp", "Lampu Meja Kuningan", "bedroom,living", DecorLayer.Tabletop, 85, "table_desk_lamp", false)
    ];

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public void SeedDefaultCatalog()
    {
        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO shop_catalog (item_id, name, room_scope, layer, price_coins, sprite_key, is_default)
            VALUES ($itemId, $name, $roomScope, $layer, $priceCoins, $spriteKey, $isDefault);
            """;

        var itemIdParam = cmd.Parameters.Add("$itemId", SqliteType.Text);
        var nameParam = cmd.Parameters.Add("$name", SqliteType.Text);
        var roomScopeParam = cmd.Parameters.Add("$roomScope", SqliteType.Text);
        var layerParam = cmd.Parameters.Add("$layer", SqliteType.Text);
        var priceParam = cmd.Parameters.Add("$priceCoins", SqliteType.Integer);
        var spriteParam = cmd.Parameters.Add("$spriteKey", SqliteType.Text);
        var defaultParam = cmd.Parameters.Add("$isDefault", SqliteType.Integer);

        foreach (ShopItem item in DefaultCatalog)
        {
            itemIdParam.Value = item.ItemId;
            nameParam.Value = item.Name;
            roomScopeParam.Value = item.RoomScope;
            layerParam.Value = item.Layer.ToDbKey();
            priceParam.Value = item.PriceCoins;
            spriteParam.Value = item.SpriteKey;
            defaultParam.Value = item.IsDefault ? 1 : 0;
            cmd.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<ShopItem> ListCatalog(RoomId? room = null, DecorLayer? layer = null)
    {
        var items = new List<ShopItem>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = layer.HasValue
            ? """
              SELECT item_id, name, room_scope, layer, price_coins, sprite_key, is_default
              FROM shop_catalog
              WHERE layer = $layer
              ORDER BY price_coins ASC, item_id ASC;
              """
            : """
              SELECT item_id, name, room_scope, layer, price_coins, sprite_key, is_default
              FROM shop_catalog
              ORDER BY layer ASC, price_coins ASC, item_id ASC;
              """;

        if (layer.HasValue)
        {
            cmd.Parameters.AddWithValue("$layer", layer.Value.ToDbKey());
        }

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            ShopItem item = ReadShopItem(reader);
            if (room.HasValue && !DecorRoomScope.RoomScopeMatches(item.RoomScope, room.Value))
            {
                continue;
            }

            items.Add(item);
        }

        return items;
    }

    public ShopItem? GetCatalogItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        using var connection = _database.OpenConnection();
        return GetCatalogItem(connection, null, itemId);
    }

    internal ShopItem? GetCatalogItem(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT item_id, name, room_scope, layer, price_coins, sprite_key, is_default
            FROM shop_catalog
            WHERE item_id = $itemId;
            """;
        cmd.Parameters.AddWithValue("$itemId", itemId);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadShopItem(reader) : null;
    }

    public IReadOnlyList<InventoryItem> ListInventory()
    {
        var items = new List<InventoryItem>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT item_id, quantity, acquired_at
            FROM inventory_items
            ORDER BY item_id ASC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string itemId = reader.GetString(0);
            int quantity = reader.GetInt32(1);
            string? rawAcquiredAt = reader.IsDBNull(2) ? null : reader.GetString(2);
            DateTimeOffset acquiredAt = DateTimeOffset.TryParse(
                rawAcquiredAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed)
                    ? parsed
                    : DateTimeOffset.UtcNow;

            items.Add(new InventoryItem(itemId, quantity, acquiredAt));
        }

        return items;
    }

    public IReadOnlyList<PlacedItem> ListPlacedItems(RoomId? room = null)
    {
        using var connection = _database.OpenConnection();
        return ListPlacedItems(connection, null, room);
    }

    internal IReadOnlyList<PlacedItem> ListPlacedItems(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        RoomId? room = null)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var items = new List<PlacedItem>();

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = room.HasValue
            ? """
              SELECT id, room_id, item_id, slot_id, layer, pos_x, pos_y, z_index
              FROM placed_items
              WHERE room_id = $roomId
              ORDER BY z_index ASC, id ASC;
              """
            : """
              SELECT id, room_id, item_id, slot_id, layer, pos_x, pos_y, z_index
              FROM placed_items
              ORDER BY room_id ASC, z_index ASC, id ASC;
              """;

        if (room.HasValue)
        {
            cmd.Parameters.AddWithValue("$roomId", room.Value.ToDbKey());
        }

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long id = reader.GetInt64(0);
            RoomId roomId = RoomIdExtensions.FromDbKey(reader.GetString(1));
            string itemId = reader.GetString(2);
            string slotId = reader.GetString(3);
            DecorLayerExtensions.TryFromDbKey(reader.GetString(4), out DecorLayer layer);
            float posX = Convert.ToSingle(reader.GetDouble(5), CultureInfo.InvariantCulture);
            float posY = Convert.ToSingle(reader.GetDouble(6), CultureInfo.InvariantCulture);
            int zIndex = reader.GetInt32(7);

            items.Add(new PlacedItem(id, roomId, itemId, slotId, layer, posX, posY, zIndex));
        }

        return items;
    }

    internal void AddInventoryItem(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId,
        int quantityDelta,
        DateTimeOffset acquiredAt)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        if (quantityDelta <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityDelta), quantityDelta, "Quantity delta must be positive.");
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO inventory_items (item_id, quantity, acquired_at)
            VALUES ($itemId, $quantity, $acquiredAt)
            ON CONFLICT(item_id) DO UPDATE SET
                quantity = quantity + excluded.quantity;
            """;
        cmd.Parameters.AddWithValue("$itemId", itemId);
        cmd.Parameters.AddWithValue("$quantity", quantityDelta);
        cmd.Parameters.AddWithValue("$acquiredAt", acquiredAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    internal int GetInventoryQuantity(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return 0;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT quantity
            FROM inventory_items
            WHERE item_id = $itemId;
            """;
        cmd.Parameters.AddWithValue("$itemId", itemId);
        object? result = cmd.ExecuteScalar();
        return result is null or DBNull
            ? 0
            : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    internal int CountPlacedCopies(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM placed_items
            WHERE item_id = $itemId;
            """;
        cmd.Parameters.AddWithValue("$itemId", itemId);

        object? result = cmd.ExecuteScalar();
        return result is null or DBNull
            ? 0
            : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    internal void DecrementInventoryItem(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId,
        int quantityDelta)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        if (quantityDelta <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityDelta), quantityDelta, "Quantity delta must be positive.");
        }

        int current = GetInventoryQuantity(connection, transaction, itemId);
        int updated = current - quantityDelta;

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        if (updated <= 0)
        {
            cmd.CommandText = "DELETE FROM inventory_items WHERE item_id = $itemId;";
            cmd.Parameters.AddWithValue("$itemId", itemId);
        }
        else
        {
            cmd.CommandText = """
                UPDATE inventory_items
                SET quantity = $quantity
                WHERE item_id = $itemId;
                """;
            cmd.Parameters.AddWithValue("$itemId", itemId);
            cmd.Parameters.AddWithValue("$quantity", updated);
        }

        cmd.ExecuteNonQuery();
    }

    internal int CountPlacedCopiesExcludingSlot(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string itemId,
        RoomId roomId,
        string slotId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM placed_items
            WHERE item_id = $itemId
              AND NOT (room_id = $roomId AND slot_id = $slotId);
            """;
        cmd.Parameters.AddWithValue("$itemId", itemId);
        cmd.Parameters.AddWithValue("$roomId", roomId.ToDbKey());
        cmd.Parameters.AddWithValue("$slotId", slotId);

        object? result = cmd.ExecuteScalar();
        return result is null or DBNull
            ? 0
            : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    internal void UpsertPlacedItemInSlot(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        RoomId roomId,
        string itemId,
        string slotId,
        DecorLayer layer,
        float posX,
        float posY,
        int zIndex)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);

        // placed_items intentionally has no UNIQUE constraint on (room_id, slot_id) in HouseDatabase,
        // so clear any existing entry for this slot before inserting inside the caller's transaction.
        using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = transaction;
            deleteCmd.CommandText = """
                DELETE FROM placed_items
                WHERE room_id = $roomId AND slot_id = $slotId;
                """;
            deleteCmd.Parameters.AddWithValue("$roomId", roomId.ToDbKey());
            deleteCmd.Parameters.AddWithValue("$slotId", slotId);
            deleteCmd.ExecuteNonQuery();
        }

        using var insertCmd = connection.CreateCommand();
        insertCmd.Transaction = transaction;
        insertCmd.CommandText = """
            INSERT INTO placed_items (room_id, item_id, slot_id, layer, pos_x, pos_y, z_index)
            VALUES ($roomId, $itemId, $slotId, $layer, $posX, $posY, $zIndex);
            """;
        insertCmd.Parameters.AddWithValue("$roomId", roomId.ToDbKey());
        insertCmd.Parameters.AddWithValue("$itemId", itemId);
        insertCmd.Parameters.AddWithValue("$slotId", slotId);
        insertCmd.Parameters.AddWithValue("$layer", layer.ToDbKey());
        insertCmd.Parameters.AddWithValue("$posX", posX);
        insertCmd.Parameters.AddWithValue("$posY", posY);
        insertCmd.Parameters.AddWithValue("$zIndex", zIndex);
        insertCmd.ExecuteNonQuery();
    }

    internal bool RemovePlacedItemInSlot(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        RoomId roomId,
        string slotId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DELETE FROM placed_items
            WHERE room_id = $roomId AND slot_id = $slotId;
            """;
        cmd.Parameters.AddWithValue("$roomId", roomId.ToDbKey());
        cmd.Parameters.AddWithValue("$slotId", slotId);
        return cmd.ExecuteNonQuery() > 0;
    }

    private static ShopItem ReadShopItem(SqliteDataReader reader)
    {
        string itemId = reader.GetString(0);
        string name = reader.GetString(1);
        string roomScope = reader.GetString(2);
        DecorLayerExtensions.TryFromDbKey(reader.GetString(3), out DecorLayer layer);
        int priceCoins = reader.GetInt32(4);
        string spriteKey = reader.GetString(5);
        bool isDefault = reader.GetInt64(6) != 0;

        return new ShopItem(itemId, name, roomScope, layer, priceCoins, spriteKey, isDefault);
    }
}
