using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;

namespace CozyHouse.Core.Decor;

/// <summary>
/// Coordinates atomic shop purchases and validated room decor placement against SQLite.
/// </summary>
public sealed class ShopAndDecorService(
    HouseDatabase database,
    DecorRepository decorRepo,
    CoinLedgerRepository coinLedger,
    IClock clock)
{
    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly DecorRepository _decorRepo = decorRepo ?? throw new ArgumentNullException(nameof(decorRepo));
    private readonly CoinLedgerRepository _coinLedger = coinLedger ?? throw new ArgumentNullException(nameof(coinLedger));
    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public DecorOperationResult BuyItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        ShopItem? item = _decorRepo.GetCatalogItem(connection, transaction, itemId);
        if (item is null)
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        if (item.PriceCoins <= 0)
        {
            return new DecorOperationResult(false, "Harga item tidak valid.");
        }

        int balance = _coinLedger.GetBalance(connection, transaction);
        if (balance < item.PriceCoins)
        {
            return new DecorOperationResult(false, $"Koin tidak cukup (butuh {item.PriceCoins}, saldo {balance}).");
        }

        DateTimeOffset now = _clock.Now;
        _coinLedger.AddEntry(
            connection,
            transaction,
            -item.PriceCoins,
            CoinLedgerRepository.ReasonShopPurchase,
            item.ItemId,
            now);
        _decorRepo.AddInventoryItem(connection, transaction, item.ItemId, 1, now);

        transaction.Commit();
        return new DecorOperationResult(true, null);
    }

    public DecorOperationResult SellItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        ShopItem? item = _decorRepo.GetCatalogItem(connection, transaction, itemId);
        if (item is null)
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        int owned = _decorRepo.GetInventoryQuantity(connection, transaction, item.ItemId);
        if (owned <= 0)
        {
            return new DecorOperationResult(false, "Item belum dimiliki.");
        }

        int placed = _decorRepo.CountPlacedCopies(connection, transaction, item.ItemId);
        if (owned <= placed)
        {
            return new DecorOperationResult(false, "Semua salinan item sedang terpasang. Lepas dari slot terlebih dahulu.");
        }

        int refund = Math.Max(1, item.PriceCoins / 2);
        DateTimeOffset now = _clock.Now;

        _decorRepo.DecrementInventoryItem(connection, transaction, item.ItemId, 1);
        _coinLedger.AddEntry(
            connection,
            transaction,
            refund,
            CoinLedgerRepository.ReasonShopRefund,
            item.ItemId,
            now);

        transaction.Commit();
        return new DecorOperationResult(true, null);
    }

    public DecorOperationResult PlaceItem(RoomId roomId, string slotId, string itemId)
    {
        if (!Enum.IsDefined(roomId))
        {
            return new DecorOperationResult(false, "Ruangan tidak dikenal.");
        }

        if (string.IsNullOrWhiteSpace(slotId))
        {
            return new DecorOperationResult(false, "Slot dekorasi tidak ditemukan.");
        }

        if (string.IsNullOrWhiteSpace(itemId))
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        DecorSlot? slot = DecorSlots.FindSlot(roomId, slotId);
        if (slot is null)
        {
            return new DecorOperationResult(false, "Slot dekorasi tidak ditemukan.");
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        ShopItem? item = _decorRepo.GetCatalogItem(connection, transaction, itemId);
        if (item is null)
        {
            return new DecorOperationResult(false, "Item katalog tidak ditemukan.");
        }

        if (item.Layer != slot.Layer)
        {
            return new DecorOperationResult(false, "Lapisan item tidak cocok dengan slot ini.");
        }

        if (!DecorRoomScope.RoomScopeMatches(item.RoomScope, roomId))
        {
            return new DecorOperationResult(false, "Item ini tidak cocok untuk ruangan tersebut.");
        }

        int owned = _decorRepo.GetInventoryQuantity(connection, transaction, item.ItemId);
        if (owned <= 0)
        {
            return new DecorOperationResult(false, "Item belum dimiliki.");
        }

        int placedElsewhere = _decorRepo.CountPlacedCopiesExcludingSlot(
            connection,
            transaction,
            item.ItemId,
            roomId,
            slot.SlotId);
        if (placedElsewhere >= owned)
        {
            return new DecorOperationResult(false, "Semua salinan item sudah terpasang di slot lain.");
        }

        float posX = slot.Bounds.X + (slot.Bounds.Width / 2f);
        float posY = slot.Bounds.Y + slot.Bounds.Height;

        _decorRepo.UpsertPlacedItemInSlot(
            connection,
            transaction,
            roomId,
            item.ItemId,
            slot.SlotId,
            slot.Layer,
            posX,
            posY,
            slot.ZIndex);

        transaction.Commit();
        return new DecorOperationResult(true, null);
    }

    public bool ClearSlot(RoomId roomId, string slotId)
    {
        if (!Enum.IsDefined(roomId) || string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        bool removed = _decorRepo.RemovePlacedItemInSlot(connection, transaction, roomId, slotId);
        if (removed)
        {
            transaction.Commit();
        }

        return removed;
    }

    public IReadOnlyList<PlacedItem> GetPlacedItems(RoomId roomId) =>
        _decorRepo.ListPlacedItems(roomId);

    public int GetCoinBalance() =>
        _coinLedger.GetBalance();
}
