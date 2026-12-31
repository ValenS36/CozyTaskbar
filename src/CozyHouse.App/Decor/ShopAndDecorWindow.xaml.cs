using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using SkiaSharp;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Decor;

/// <summary>
/// Dual-tab warm-cozy popup window for purchasing catalog decorations and placing them
/// into room slots with immediate live overlay updates.
/// </summary>
public partial class ShopAndDecorWindow : Window
{
    private const string EmptyOptionValue = "";
    private const int PreviewWidth = 48;
    private const int PreviewHeight = 32;

    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush SuccessSurfaceBrush = CreateFrozenBrush(0x2D, 0x36, 0x28);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0x9E, 0x3E, 0x31);
    private static readonly SolidColorBrush DangerSurfaceBrush = CreateFrozenBrush(0x4B, 0x22, 0x1D);
    private static readonly SolidColorBrush BackgroundBrush = CreateFrozenBrush(0x2B, 0x1B, 0x17);
    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush TextCreamBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush WallBadgeBrush = CreateFrozenBrush(0x8C, 0xB0, 0xC4);
    private static readonly SolidColorBrush FloorBadgeBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush TabletopBadgeBrush = CreateFrozenBrush(0xE8, 0xA4, 0x44);
    private static readonly SolidColorBrush UnaffordableBrush = CreateFrozenBrush(0xD2, 0x7F, 0x63);

    private static readonly RoomFilterOption[] RoomFilterOptions =
    [
        new("Semua", null),
        new("Dapur", RoomId.Kitchen),
        new("Ruang Utama", RoomId.Living),
        new("Kamar", RoomId.Bedroom),
        new("Taman", RoomId.Garden)
    ];

    private static readonly LayerFilterOption[] LayerFilterOptions =
    [
        new("Semua", null),
        new("Dinding", DecorLayer.Wall),
        new("Lantai", DecorLayer.Floor),
        new("Atas Meja", DecorLayer.Tabletop)
    ];

    private readonly ShopAndDecorService _shopService;
    private readonly DecorRepository _decorRepo;
    private readonly Action<RoomId> _onRoomDecorChanged;
    private readonly Dictionary<string, BitmapSource> _previewCache = new(StringComparer.Ordinal);

    private RoomId _selectedDecorRoom;
    private bool _isInitializing;
    private bool _isClosed;

    public event EventHandler<ShopItem>? ItemPurchased;

    public ShopAndDecorWindow(
        ShopAndDecorService shopService,
        DecorRepository decorRepo,
        RoomId initialRoom,
        Action<RoomId> onRoomDecorChanged)
    {
        ArgumentNullException.ThrowIfNull(shopService);
        ArgumentNullException.ThrowIfNull(decorRepo);
        ArgumentNullException.ThrowIfNull(onRoomDecorChanged);

        _shopService = shopService;
        _decorRepo = decorRepo;
        _onRoomDecorChanged = onRoomDecorChanged;
        _selectedDecorRoom = Enum.IsDefined(initialRoom) ? initialRoom : RoomId.Bedroom;

        _isInitializing = true;
        InitializeComponent();

        RoomFilterComboBox.ItemsSource = RoomFilterOptions;
        RoomFilterComboBox.SelectedIndex = 0;

        LayerFilterComboBox.ItemsSource = LayerFilterOptions;
        LayerFilterComboBox.SelectedIndex = 0;

        UpdateRoomSelectorVisuals();
        _isInitializing = false;

        RefreshState();
    }

    public void SelectTab(string tabName)
    {
        if (_isClosed || string.IsNullOrWhiteSpace(tabName))
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SelectTab(tabName));
            return;
        }

        string normalized = tabName.Trim();
        TabItem? target = null;
        if (string.Equals(normalized, "shop", StringComparison.OrdinalIgnoreCase))
        {
            target = ShopTabItem;
        }
        else if (string.Equals(normalized, "decor", StringComparison.OrdinalIgnoreCase))
        {
            target = DecorTabItem;
        }

        if (target is null)
        {
            return;
        }

        if (!ReferenceEquals(MainTabControl.SelectedItem, target))
        {
            MainTabControl.SelectedItem = target;
        }
        else
        {
            RefreshState();
        }
    }

    public void RefreshState()
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshState);
            return;
        }

        int balance = _shopService.GetCoinBalance();
        CoinBalanceText.Text = $"{balance} koin";

        IReadOnlyList<ShopItem> allCatalog = _decorRepo.ListCatalog();
        Dictionary<string, ShopItem> catalogById = BuildCatalogLookup(allCatalog);
        Dictionary<string, int> ownedByItemId = BuildOwnedLookup(_decorRepo.ListInventory());
        IReadOnlyList<PlacedItem> allPlaced = _decorRepo.ListPlacedItems();

        RefreshShopView(balance, ownedByItemId);
        RefreshDecorView(allCatalog, catalogById, ownedByItemId, allPlaced);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            ShopCatalogItemsControl.ItemsSource = null;
            DecorSlotsItemsControl.ItemsSource = null;
            RoomFilterComboBox.ItemsSource = null;
            LayerFilterComboBox.ItemsSource = null;
            _previewCache.Clear();
        }

        base.OnClosed(e);
    }

    private void RefreshShopView(int coinBalance, Dictionary<string, int> ownedByItemId)
    {
        RoomId? roomFilter = (RoomFilterComboBox.SelectedItem as RoomFilterOption)?.Value;
        DecorLayer? layerFilter = (LayerFilterComboBox.SelectedItem as LayerFilterOption)?.Value;

        IReadOnlyList<ShopItem> filtered = _decorRepo.ListCatalog(roomFilter, layerFilter);
        var rows = new List<ShopCardViewModel>(filtered.Count);

        for (int i = 0; i < filtered.Count; i++)
        {
            ShopItem item = filtered[i];
            int owned = ownedByItemId.GetValueOrDefault(item.ItemId, 0);
            bool canBuy = item.PriceCoins > 0 && coinBalance >= item.PriceCoins;

            rows.Add(new ShopCardViewModel(
                ItemId: item.ItemId,
                Name: item.Name,
                LayerLabel: GetLayerDisplayName(item.Layer),
                LayerBrush: GetLayerBrush(item.Layer),
                RoomScopeLabel: FormatRoomScope(item.RoomScope),
                PriceLabel: $"{item.PriceCoins} koin",
                PriceBrush: canBuy ? AccentGoldBrush : UnaffordableBrush,
                OwnedLabel: $"Dimiliki: {owned}",
                OwnedBadgeBackground: owned > 0 ? SuccessSurfaceBrush : BackgroundBrush,
                OwnedBadgeBorder: owned > 0 ? SuccessSageBrush : SubtleBorderBrush,
                OwnedBadgeForeground: owned > 0 ? SuccessSageBrush : MutedTextBrush,
                CanBuy: canBuy,
                PreviewImage: GetOrCreatePreviewImage(item)));
        }

        ShopCatalogItemsControl.ItemsSource = rows;
        ShopCountText.Text = $"{rows.Count} item";
        EmptyShopText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDecorView(
        IReadOnlyList<ShopItem> allCatalog,
        Dictionary<string, ShopItem> catalogById,
        Dictionary<string, int> ownedByItemId,
        IReadOnlyList<PlacedItem> allPlaced)
    {
        UpdateRoomSelectorVisuals();

        IReadOnlyList<DecorSlot> slots = DecorSlots.GetSlotsForRoom(_selectedDecorRoom);
        var placedInRoomBySlot = new Dictionary<string, PlacedItem>(StringComparer.Ordinal);
        var placedCountByItem = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < allPlaced.Count; i++)
        {
            PlacedItem placed = allPlaced[i];
            placedCountByItem[placed.ItemId] = placedCountByItem.GetValueOrDefault(placed.ItemId, 0) + 1;
            if (placed.RoomId == _selectedDecorRoom)
            {
                placedInRoomBySlot[placed.SlotId] = placed;
            }
        }

        var rows = new List<DecorSlotRowViewModel>(slots.Count);
        DecorLayer? previousLayer = null;

        for (int i = 0; i < slots.Count; i++)
        {
            DecorSlot slot = slots[i];
            bool isNewGroup = previousLayer != slot.Layer;
            previousLayer = slot.Layer;

            placedInRoomBySlot.TryGetValue(slot.SlotId, out PlacedItem? placedItem);
            ShopItem? placedCatalogItem = placedItem is not null
                ? catalogById.GetValueOrDefault(placedItem.ItemId)
                : null;
            bool isOccupied = placedItem is not null;

            var options = new List<DecorInventoryOption>
            {
                new(EmptyOptionValue, "(Kosong)")
            };

            for (int c = 0; c < allCatalog.Count; c++)
            {
                ShopItem candidate = allCatalog[c];
                if (candidate.Layer != slot.Layer)
                {
                    continue;
                }

                if (!DecorRoomScope.RoomScopeMatches(candidate.RoomScope, _selectedDecorRoom))
                {
                    continue;
                }

                int owned = ownedByItemId.GetValueOrDefault(candidate.ItemId, 0);
                if (owned <= 0)
                {
                    continue;
                }

                int totalPlaced = placedCountByItem.GetValueOrDefault(candidate.ItemId, 0);
                int placedHere = placedItem is not null &&
                                 string.Equals(placedItem.ItemId, candidate.ItemId, StringComparison.Ordinal)
                    ? 1
                    : 0;
                int placedElsewhere = Math.Max(0, totalPlaced - placedHere);
                int available = Math.Max(0, owned - placedElsewhere);

                string label = available > 0
                    ? $"{candidate.Name} (tersedia {available}/{owned})"
                    : $"{candidate.Name} (terpakai semua, {owned}/{owned})";

                options.Add(new DecorInventoryOption(candidate.ItemId, label));
            }

            string selectedValue = EmptyOptionValue;
            if (placedItem is not null)
            {
                bool foundInOptions = false;
                for (int o = 1; o < options.Count; o++)
                {
                    if (string.Equals(options[o].ItemId, placedItem.ItemId, StringComparison.Ordinal))
                    {
                        foundInOptions = true;
                        break;
                    }
                }

                if (!foundInOptions)
                {
                    string fallbackName = placedCatalogItem?.Name ?? placedItem.ItemId;
                    options.Add(new DecorInventoryOption(placedItem.ItemId, fallbackName));
                }

                selectedValue = placedItem.ItemId;
            }

            string currentDisplay = isOccupied
                ? placedCatalogItem?.Name ?? placedItem!.ItemId
                : "Kosong";

            BitmapSource? preview = placedCatalogItem is not null
                ? GetOrCreatePreviewImage(placedCatalogItem)
                : null;

            rows.Add(new DecorSlotRowViewModel(
                SlotId: slot.SlotId,
                SlotLabel: slot.Label,
                LayerLabel: GetLayerDisplayName(slot.Layer),
                LayerBrush: GetLayerBrush(slot.Layer),
                GroupHeaderLabel: GetLayerDisplayName(slot.Layer),
                GroupHeaderVisibility: isNewGroup ? Visibility.Visible : Visibility.Collapsed,
                GroupHeaderMargin: isNewGroup
                    ? (i == 0 ? new Thickness(2, 0, 2, 0) : new Thickness(2, 8, 2, 0))
                    : new Thickness(0),
                CurrentItemLabel: isOccupied ? $"Terpasang: {currentDisplay}" : "Terpasang: Kosong",
                CurrentItemBrush: isOccupied ? AccentGoldBrush : MutedTextBrush,
                CurrentPreviewImage: preview,
                PreviewImageVisibility: preview is not null ? Visibility.Visible : Visibility.Collapsed,
                EmptySwatchVisibility: preview is null ? Visibility.Visible : Visibility.Collapsed,
                SwatchBorderBrush: isOccupied ? AccentGoldBrush : SubtleBorderBrush,
                IsOccupied: isOccupied,
                HasCompatibleOrOccupied: options.Count > 1 || isOccupied,
                Options: options)
            {
                SelectedItemId = selectedValue
            });
        }

        DecorSlotsItemsControl.ItemsSource = rows;
        DecorRoomSummaryText.Text = $"{placedInRoomBySlot.Count}/{slots.Count} slot terisi";
    }

    private void UpdateRoomSelectorVisuals()
    {
        RoomKitchenButton.Tag = _selectedDecorRoom == RoomId.Kitchen ? "Selected" : "Unselected";
        RoomLivingButton.Tag = _selectedDecorRoom == RoomId.Living ? "Selected" : "Unselected";
        RoomBedroomButton.Tag = _selectedDecorRoom == RoomId.Bedroom ? "Selected" : "Unselected";
        RoomGardenButton.Tag = _selectedDecorRoom == RoomId.Garden ? "Selected" : "Unselected";
    }

    private BitmapSource GetOrCreatePreviewImage(ShopItem item)
    {
        if (_previewCache.TryGetValue(item.ItemId, out BitmapSource? cached))
        {
            return cached;
        }

        BitmapSource created = RenderPreviewBitmap(item);
        _previewCache[item.ItemId] = created;
        return created;
    }

    private static BitmapSource RenderPreviewBitmap(ShopItem item)
    {
        VirtualRect previewBounds = item.Layer switch
        {
            DecorLayer.Wall => new VirtualRect(2, 3, 44, 26),
            DecorLayer.Floor => new VirtualRect(4, 2, 40, 28),
            _ => new VirtualRect(10, 7, 28, 18)
        };

        var dummySlot = new DecorSlot(
            SlotId: "preview",
            Label: "Preview",
            RoomId: RoomId.Living,
            Layer: item.Layer,
            Bounds: previewBounds,
            ZIndex: 0);

        var dummyPlaced = new PlacedItem(
            Id: 0,
            RoomId: RoomId.Living,
            ItemId: item.ItemId,
            SlotId: "preview",
            Layer: item.Layer,
            PosX: previewBounds.X + (previewBounds.Width / 2f),
            PosY: previewBounds.Y + previewBounds.Height,
            ZIndex: 0);

        using var bitmap = new SKBitmap(PreviewWidth, PreviewHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint
        {
            IsAntialias = false,
            Style = SKPaintStyle.Fill
        };

        canvas.Clear(new SKColor(0x3B, 0x28, 0x20));
        DecorSpriteRenderer.DrawPlacedDecor(canvas, paint, dummyPlaced, dummySlot);

        byte[] pixels = bitmap.GetPixelSpan().ToArray();
        BitmapSource source = BitmapSource.Create(
            PreviewWidth,
            PreviewHeight,
            96,
            96,
            PixelFormats.Pbgra32,
            null,
            pixels,
            bitmap.RowBytes);
        source.Freeze();
        return source;
    }

    private void ShowBanner(string message, StatusTone tone)
    {
        StatusBannerText.Text = message;
        switch (tone)
        {
            case StatusTone.Success:
                StatusBannerBorder.Background = SuccessSurfaceBrush;
                StatusBannerBorder.BorderBrush = SuccessSageBrush;
                StatusBannerText.Foreground = TextCreamBrush;
                break;

            case StatusTone.Error:
                StatusBannerBorder.Background = DangerSurfaceBrush;
                StatusBannerBorder.BorderBrush = DangerBrush;
                StatusBannerText.Foreground = TextCreamBrush;
                break;

            default:
                StatusBannerBorder.Background = BackgroundBrush;
                StatusBannerBorder.BorderBrush = SubtleBorderBrush;
                StatusBannerText.Foreground = MutedTextBrush;
                break;
        }

        StatusBannerBorder.Visibility = Visibility.Visible;
    }

    private void HideBanner()
    {
        StatusBannerBorder.Visibility = Visibility.Collapsed;
        StatusBannerText.Text = string.Empty;
    }

    private static Dictionary<string, ShopItem> BuildCatalogLookup(IReadOnlyList<ShopItem> catalog)
    {
        var map = new Dictionary<string, ShopItem>(catalog.Count, StringComparer.Ordinal);
        for (int i = 0; i < catalog.Count; i++)
        {
            map[catalog[i].ItemId] = catalog[i];
        }

        return map;
    }

    private static Dictionary<string, int> BuildOwnedLookup(IReadOnlyList<InventoryItem> inventory)
    {
        var map = new Dictionary<string, int>(inventory.Count, StringComparer.Ordinal);
        for (int i = 0; i < inventory.Count; i++)
        {
            InventoryItem item = inventory[i];
            if (item.Quantity > 0)
            {
                map[item.ItemId] = item.Quantity;
            }
        }

        return map;
    }

    private static string GetLayerDisplayName(DecorLayer layer) => layer switch
    {
        DecorLayer.Wall => "Dinding",
        DecorLayer.Floor => "Lantai",
        DecorLayer.Tabletop => "Atas Meja",
        _ => "Lantai"
    };

    private static SolidColorBrush GetLayerBrush(DecorLayer layer) => layer switch
    {
        DecorLayer.Wall => WallBadgeBrush,
        DecorLayer.Floor => FloorBadgeBrush,
        DecorLayer.Tabletop => TabletopBadgeBrush,
        _ => MutedTextBrush
    };

    private static string FormatRoomScope(string? roomScope)
    {
        if (string.IsNullOrWhiteSpace(roomScope))
        {
            return "Semua ruangan";
        }

        string trimmed = roomScope.Trim();
        if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
        {
            return "Semua ruangan";
        }

        string[] tokens = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var names = new List<string>(tokens.Length);

        foreach (string token in tokens)
        {
            string normalized = token.ToLowerInvariant();
            if (normalized == "all")
            {
                return "Semua ruangan";
            }

            string display = normalized switch
            {
                "kitchen" => RoomId.Kitchen.ToDisplayName(),
                "living" => RoomId.Living.ToDisplayName(),
                "bedroom" => RoomId.Bedroom.ToDisplayName(),
                "garden" => RoomId.Garden.ToDisplayName(),
                _ => token
            };

            if (!names.Contains(display, StringComparer.Ordinal))
            {
                names.Add(display);
            }
        }

        return names.Count == 0 ? "Semua ruangan" : string.Join(", ", names);
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        RefreshState();
        ShowBanner("Saldo koin, katalog, dan slot ruangan diperbarui.", StatusTone.Info);
    }

    private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isClosed || !ReferenceEquals(e.Source, MainTabControl))
        {
            return;
        }

        RefreshState();
    }

    private void ShopFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isClosed)
        {
            return;
        }

        int balance = _shopService.GetCoinBalance();
        CoinBalanceText.Text = $"{balance} koin";
        RefreshShopView(balance, BuildOwnedLookup(_decorRepo.ListInventory()));
    }

    private void BuyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || sender is not Button button || button.Tag is not string itemId)
        {
            return;
        }

        ShopItem? item = _decorRepo.GetCatalogItem(itemId);
        DecorOperationResult result = _shopService.BuyItem(itemId);
        RefreshState();

        if (result.IsSuccess)
        {
            if (item is not null)
            {
                ItemPurchased?.Invoke(this, item);
            }

            int newBalance = _shopService.GetCoinBalance();
            string message = item is not null
                ? $"{item.Name} berhasil dibeli (-{item.PriceCoins} koin). Saldo: {newBalance} koin."
                : $"Item berhasil dibeli. Saldo: {newBalance} koin.";
            ShowBanner(message, StatusTone.Success);
        }
        else
        {
            ShowBanner(result.ErrorMessage ?? "Gagal membeli item.", StatusTone.Error);
        }
    }

    private void SelectDecorRoom(RoomId room)
    {
        if (_isClosed || _selectedDecorRoom == room)
        {
            return;
        }

        _selectedDecorRoom = room;
        RefreshState();
    }

    private void RoomKitchenButton_Click(object sender, RoutedEventArgs e) => SelectDecorRoom(RoomId.Kitchen);
    private void RoomLivingButton_Click(object sender, RoutedEventArgs e) => SelectDecorRoom(RoomId.Living);
    private void RoomBedroomButton_Click(object sender, RoutedEventArgs e) => SelectDecorRoom(RoomId.Bedroom);
    private void RoomGardenButton_Click(object sender, RoutedEventArgs e) => SelectDecorRoom(RoomId.Garden);

    private void PlaceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || sender is not Button button || button.DataContext is not DecorSlotRowViewModel row)
        {
            return;
        }

        string selectedItemId = row.SelectedItemId ?? EmptyOptionValue;
        string roomName = _selectedDecorRoom.ToDisplayName();

        if (selectedItemId.Length == 0)
        {
            if (row.IsOccupied)
            {
                bool cleared = _shopService.ClearSlot(_selectedDecorRoom, row.SlotId);
                if (cleared)
                {
                    _onRoomDecorChanged(_selectedDecorRoom);
                    RefreshState();
                    ShowBanner($"Item di {row.SlotLabel} ({roomName}) dilepas dan kembali ke inventaris.", StatusTone.Success);
                }
                else
                {
                    RefreshState();
                    ShowBanner($"Slot {row.SlotLabel} sudah kosong.", StatusTone.Info);
                }
            }
            else
            {
                ShowBanner("Pilih item dari dropdown terlebih dahulu untuk dipasang.", StatusTone.Info);
            }

            return;
        }

        DecorOperationResult result = _shopService.PlaceItem(_selectedDecorRoom, row.SlotId, selectedItemId);
        if (result.IsSuccess)
        {
            ShopItem? placedItem = _decorRepo.GetCatalogItem(selectedItemId);
            string itemName = placedItem?.Name ?? selectedItemId;
            _onRoomDecorChanged(_selectedDecorRoom);
            RefreshState();
            ShowBanner($"{itemName} dipasang di {row.SlotLabel} ({roomName}).", StatusTone.Success);
        }
        else
        {
            RefreshState();
            ShowBanner(result.ErrorMessage ?? "Gagal memasang item.", StatusTone.Error);
        }
    }

    private void ClearSlotButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || sender is not Button button || button.DataContext is not DecorSlotRowViewModel row)
        {
            return;
        }

        string roomName = _selectedDecorRoom.ToDisplayName();
        bool removed = _shopService.ClearSlot(_selectedDecorRoom, row.SlotId);
        if (removed)
        {
            _onRoomDecorChanged(_selectedDecorRoom);
            RefreshState();
            ShowBanner($"Item di {row.SlotLabel} ({roomName}) dilepas dan kembali ke inventaris.", StatusTone.Success);
        }
        else
        {
            RefreshState();
            ShowBanner($"Slot {row.SlotLabel} sudah kosong.", StatusTone.Info);
        }
    }

    private void DismissBannerButton_Click(object sender, RoutedEventArgs e) => HideBanner();

    private enum StatusTone
    {
        Info,
        Success,
        Error
    }

    private sealed record RoomFilterOption(string Label, RoomId? Value);

    private sealed record LayerFilterOption(string Label, DecorLayer? Value);

    private sealed record DecorInventoryOption(string ItemId, string DisplayLabel);

    private sealed record ShopCardViewModel(
        string ItemId,
        string Name,
        string LayerLabel,
        SolidColorBrush LayerBrush,
        string RoomScopeLabel,
        string PriceLabel,
        SolidColorBrush PriceBrush,
        string OwnedLabel,
        SolidColorBrush OwnedBadgeBackground,
        SolidColorBrush OwnedBadgeBorder,
        SolidColorBrush OwnedBadgeForeground,
        bool CanBuy,
        BitmapSource PreviewImage);

    private sealed record DecorSlotRowViewModel(
        string SlotId,
        string SlotLabel,
        string LayerLabel,
        SolidColorBrush LayerBrush,
        string GroupHeaderLabel,
        Visibility GroupHeaderVisibility,
        Thickness GroupHeaderMargin,
        string CurrentItemLabel,
        SolidColorBrush CurrentItemBrush,
        BitmapSource? CurrentPreviewImage,
        Visibility PreviewImageVisibility,
        Visibility EmptySwatchVisibility,
        SolidColorBrush SwatchBorderBrush,
        bool IsOccupied,
        bool HasCompatibleOrOccupied,
        IReadOnlyList<DecorInventoryOption> Options)
    {
        public string SelectedItemId { get; set; } = EmptyOptionValue;
    }
}
