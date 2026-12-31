using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using CozyHouse.Core.Domain;
using Color = System.Windows.Media.Color;
using Path = System.Windows.Shapes.Path;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Manages the Windows System Tray icon and dark-walnut context menu using pure Win32
/// Shell_NotifyIconW and a styled WPF ContextMenu with zero managed WinForms or GDI+ dependencies.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private const string EmbeddedIconResourceName = "CozyHouse.App.Assets.AppIcon.cozy_house.ico";
    private const int IconSize = 16;
    private const uint TrayIconId = 1;
    private const uint WmApp = 0x8000;
    private const uint TrayCallbackMessage = WmApp + 1;

    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const uint DefaultIconVersion = 0x00030000;

    private const string VisibleTooltip = "Cozy Taskbar House";
    private const string HiddenTooltip = "Cozy Taskbar House (Tersembunyi)";
    private const string HideMenuText = "Sembunyikan";
    private const string ShowMenuText = "Tampilkan";
    private const string SoundActiveText = "Suara: Aktif";
    private const string SoundMutedText = "Suara: Dibisukan";

    private static readonly IntPtr HwndMessage = new(-3);

    private static readonly SolidColorBrush BgBrush = CreateFrozenBrush(0x2B, 0x1B, 0x17);
    private static readonly SolidColorBrush HoverBrush = CreateFrozenBrush(0x4E, 0x30, 0x22);
    private static readonly SolidColorBrush BorderBrushDark = CreateFrozenBrush(0x1E, 0x13, 0x10);
    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush TextCreamBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);

    private readonly ContextMenu _contextMenu;
    private readonly Style _menuItemStyle;
    private readonly Style _separatorStyle;

    private readonly MenuItem _toggleVisibilityItem;
    private readonly MenuItem _focusItem;
    private readonly MenuItem _chatItem;
    private readonly MenuItem _shopDecorItem;
    private readonly MenuItem _notesItem;
    private readonly MenuItem _bookshelfItem;
    private readonly MenuItem _friendsItem;
    private readonly MenuItem _soundToggleItem;
    private readonly MenuItem _settingsItem;
    private readonly MenuItem _scale1Item;
    private readonly MenuItem _scale2Item;
    private readonly MenuItem _scale3Item;
    private readonly MenuItem _resetPositionItem;
    private readonly MenuItem _exitItem;

    private HwndSource? _hwndSource;
    private IntPtr _iconHandle;
    private bool _trayIconAdded;
    private int _currentScale;
    private bool _isHidden;
    private bool _isSoundEnabled = true;
    private bool _disposed;

    public TrayIconController(int initialScale, bool initialSoundEnabled = true)
    {
        try
        {
            _isSoundEnabled = initialSoundEnabled;
            _menuItemStyle = BuildDarkMenuItemStyle();
            _separatorStyle = BuildDarkSeparatorStyle();

            _toggleVisibilityItem = CreateItem(HideMenuText);
            _focusItem = CreateItem("Fokus & Tugas");
            _chatItem = CreateItem("Chat AI");
            _shopDecorItem = CreateItem("Shop & Dekor");
            _notesItem = CreateItem("Catatan");
            _bookshelfItem = CreateItem("Rak Buku");
            _friendsItem = CreateItem("Teman Online");
            _soundToggleItem = CreateItem(_isSoundEnabled ? SoundActiveText : SoundMutedText);
            _settingsItem = CreateItem("Pengaturan");
            _scale1Item = CreateItem("Skala 1x", isCheckable: true);
            _scale2Item = CreateItem("Skala 2x", isCheckable: true);
            _scale3Item = CreateItem("Skala 3x", isCheckable: true);
            _resetPositionItem = CreateItem("Reset Posisi di Atas Taskbar");
            _exitItem = CreateItem("Keluar");

            _toggleVisibilityItem.Click += OnToggleVisibilityClicked;
            _focusItem.Click += OnFocusClicked;
            _chatItem.Click += OnChatClicked;
            _shopDecorItem.Click += OnShopDecorClicked;
            _notesItem.Click += OnNotesClicked;
            _bookshelfItem.Click += OnBookshelfClicked;
            _friendsItem.Click += OnFriendsClicked;
            _soundToggleItem.Click += OnSoundToggleClicked;
            _settingsItem.Click += OnSettingsClicked;
            _scale1Item.Click += OnScale1Clicked;
            _scale2Item.Click += OnScale2Clicked;
            _scale3Item.Click += OnScale3Clicked;
            _resetPositionItem.Click += OnResetPositionClicked;
            _exitItem.Click += OnExitClicked;

            _contextMenu = BuildDarkContextMenu();
            _contextMenu.Items.Add(_toggleVisibilityItem);
            _contextMenu.Items.Add(CreateSeparator());
            _contextMenu.Items.Add(_focusItem);
            _contextMenu.Items.Add(_chatItem);
            _contextMenu.Items.Add(_shopDecorItem);
            _contextMenu.Items.Add(_notesItem);
            _contextMenu.Items.Add(_bookshelfItem);
            _contextMenu.Items.Add(_friendsItem);
            _contextMenu.Items.Add(CreateSeparator());
            _contextMenu.Items.Add(_soundToggleItem);
            _contextMenu.Items.Add(_settingsItem);
            _contextMenu.Items.Add(CreateSeparator());
            _contextMenu.Items.Add(_scale1Item);
            _contextMenu.Items.Add(_scale2Item);
            _contextMenu.Items.Add(_scale3Item);
            _contextMenu.Items.Add(CreateSeparator());
            _contextMenu.Items.Add(_resetPositionItem);
            _contextMenu.Items.Add(CreateSeparator());
            _contextMenu.Items.Add(_exitItem);

            UpdateScale(initialScale);

            var parameters = new HwndSourceParameters("CozyHouseTrayMessageWindow")
            {
                ParentWindow = HwndMessage,
                WindowStyle = 0,
                ExtendedWindowStyle = 0,
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0
            };
            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);

            _iconHandle = TryLoadEmbeddedIcon() ?? CreateProceduralCozyHouseIcon();

            var data = CreateNotifyIconData(_hwndSource.Handle, NifMessage | NifIcon | NifTip, VisibleTooltip);
            data.uCallbackMessage = TrayCallbackMessage;
            data.hIcon = _iconHandle;

            if (!Shell_NotifyIconW(NimAdd, ref data))
            {
                throw new InvalidOperationException("Failed to register system tray icon via Shell_NotifyIconW.");
            }

            _trayIconAdded = true;
        }
        catch
        {
            _disposed = true;
            CleanupResources();
            throw;
        }
    }

    public event EventHandler? ToggleVisibilityRequested;
    public event EventHandler<int>? ScaleRequested;
    public event EventHandler? ResetPositionRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler<string>? ToolRequested;
    public event EventHandler? SoundToggleRequested;

    public void UpdateScale(int scale)
    {
        if (_disposed)
        {
            return;
        }

        _currentScale = ScreenBoundsClamp.NormalizeScale(scale);
        _scale1Item.IsChecked = _currentScale == 1;
        _scale2Item.IsChecked = _currentScale == 2;
        _scale3Item.IsChecked = _currentScale == 3;
    }

    public void UpdateSoundEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        _isSoundEnabled = enabled;
        _soundToggleItem.Header = enabled ? SoundActiveText : SoundMutedText;
    }

    public void UpdateHiddenState(bool isHidden)
    {
        if (_disposed)
        {
            return;
        }

        _isHidden = isHidden;
        _toggleVisibilityItem.Header = isHidden ? ShowMenuText : HideMenuText;

        if (!_trayIconAdded || _hwndSource is null || _hwndSource.Handle == IntPtr.Zero)
        {
            return;
        }

        string tooltip = isHidden ? HiddenTooltip : VisibleTooltip;
        var data = CreateNotifyIconData(_hwndSource.Handle, NifTip, tooltip);
        Shell_NotifyIconW(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CleanupResources();
    }

    private MenuItem CreateItem(string header, bool isCheckable = false) => new()
    {
        Header = header,
        IsCheckable = isCheckable,
        Style = _menuItemStyle
    };

    private Separator CreateSeparator() => new() { Style = _separatorStyle };

    private static ContextMenu BuildDarkContextMenu()
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
            Background = BgBrush,
            Foreground = TextCreamBrush,
            BorderBrush = BorderBrushDark,
            BorderThickness = new Thickness(1),
            HasDropShadow = false
        };

        var outerBorder = new FrameworkElementFactory(typeof(Border));
        outerBorder.SetValue(Border.BackgroundProperty, BgBrush);
        outerBorder.SetValue(Border.BorderBrushProperty, BorderBrushDark);
        outerBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        outerBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        outerBorder.SetValue(Border.PaddingProperty, new Thickness(1));

        var innerBorder = new FrameworkElementFactory(typeof(Border));
        innerBorder.SetValue(Border.BorderBrushProperty, SubtleBorderBrush);
        innerBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        innerBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        innerBorder.SetValue(Border.PaddingProperty, new Thickness(3));

        var itemsHost = new FrameworkElementFactory(typeof(StackPanel));
        itemsHost.SetValue(Panel.IsItemsHostProperty, true);
        itemsHost.SetValue(System.Windows.Input.KeyboardNavigation.DirectionalNavigationProperty, System.Windows.Input.KeyboardNavigationMode.Cycle);

        innerBorder.AppendChild(itemsHost);
        outerBorder.AppendChild(innerBorder);

        menu.Template = new ControlTemplate(typeof(ContextMenu))
        {
            VisualTree = outerBorder
        };

        return menu;
    }

    private static Style BuildDarkMenuItemStyle()
    {
        var style = new Style(typeof(MenuItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, TextCreamBrush));
        style.Setters.Add(new Setter(Control.BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, new System.Windows.Media.FontFamily("Segoe UI")));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 14, 5)));

        var rootBorder = new FrameworkElementFactory(typeof(Border), "ItemBorder");
        rootBorder.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        rootBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        rootBorder.SetValue(Border.PaddingProperty, new Thickness(8, 5, 14, 5));

        var grid = new FrameworkElementFactory(typeof(Grid));
        var colCheck = new FrameworkElementFactory(typeof(ColumnDefinition));
        colCheck.SetValue(ColumnDefinition.WidthProperty, new GridLength(16));
        var colHeader = new FrameworkElementFactory(typeof(ColumnDefinition));
        colHeader.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        grid.AppendChild(colCheck);
        grid.AppendChild(colHeader);

        var checkMark = new FrameworkElementFactory(typeof(Path), "CheckMark");
        checkMark.SetValue(Grid.ColumnProperty, 0);
        checkMark.SetValue(FrameworkElement.WidthProperty, 9.0);
        checkMark.SetValue(FrameworkElement.HeightProperty, 7.0);
        checkMark.SetValue(Shape.StretchProperty, Stretch.Uniform);
        checkMark.SetValue(Shape.StrokeProperty, AccentGoldBrush);
        checkMark.SetValue(Shape.StrokeThicknessProperty, 1.8);
        checkMark.SetValue(Path.DataProperty, Geometry.Parse("M 1,4 L 3.5,6.5 L 8.5,1"));
        checkMark.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        checkMark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        checkMark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        grid.AppendChild(checkMark);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(Grid.ColumnProperty, 1);
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, false);
        grid.AppendChild(presenter);

        rootBorder.AppendChild(grid);

        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = rootBorder };

        var hoverTrigger = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, HoverBrush, "ItemBorder"));
        hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, AccentGoldBrush));
        template.Triggers.Add(hoverTrigger);

        var checkedTrigger = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
        checkedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, AccentGoldBrush));
        template.Triggers.Add(checkedTrigger);

        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static Style BuildDarkSeparatorStyle()
    {
        var style = new Style(typeof(Separator));
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(FrameworkElement.HeightProperty, 1.0);
        line.SetValue(Border.BackgroundProperty, HoverBrush);
        line.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Separator)) { VisualTree = line }));
        return style;
    }

    private void CleanupResources()
    {
        if (_toggleVisibilityItem is not null) _toggleVisibilityItem.Click -= OnToggleVisibilityClicked;
        if (_focusItem is not null) _focusItem.Click -= OnFocusClicked;
        if (_chatItem is not null) _chatItem.Click -= OnChatClicked;
        if (_shopDecorItem is not null) _shopDecorItem.Click -= OnShopDecorClicked;
        if (_notesItem is not null) _notesItem.Click -= OnNotesClicked;
        if (_bookshelfItem is not null) _bookshelfItem.Click -= OnBookshelfClicked;
        if (_friendsItem is not null) _friendsItem.Click -= OnFriendsClicked;
        if (_soundToggleItem is not null) _soundToggleItem.Click -= OnSoundToggleClicked;
        if (_settingsItem is not null) _settingsItem.Click -= OnSettingsClicked;
        if (_scale1Item is not null) _scale1Item.Click -= OnScale1Clicked;
        if (_scale2Item is not null) _scale2Item.Click -= OnScale2Clicked;
        if (_scale3Item is not null) _scale3Item.Click -= OnScale3Clicked;
        if (_resetPositionItem is not null) _resetPositionItem.Click -= OnResetPositionClicked;
        if (_exitItem is not null) _exitItem.Click -= OnExitClicked;

        if (_contextMenu is not null)
        {
            _contextMenu.IsOpen = false;
        }

        if (_hwndSource is not null)
        {
            IntPtr hwnd = _hwndSource.Handle;
            if (_trayIconAdded && hwnd != IntPtr.Zero)
            {
                var data = CreateNotifyIconData(hwnd, 0, string.Empty);
                Shell_NotifyIconW(NimDelete, ref data);
                _trayIconAdded = false;
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }

        if (_iconHandle != IntPtr.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed || (uint)msg != TrayCallbackMessage)
        {
            return IntPtr.Zero;
        }

        int mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
        switch (mouseMessage)
        {
            case WmLButtonUp:
                handled = true;
                ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);
                break;

            case WmRButtonUp:
                handled = true;
                _toggleVisibilityItem.Header = _isHidden ? ShowMenuText : HideMenuText;
                _soundToggleItem.Header = _isSoundEnabled ? SoundActiveText : SoundMutedText;
                _contextMenu.IsOpen = true;
                if (PresentationSource.FromVisual(_contextMenu) is HwndSource menuSource && menuSource.Handle != IntPtr.Zero)
                {
                    SetForegroundWindow(menuSource.Handle);
                }

                _contextMenu.Focus();
                break;
        }

        return IntPtr.Zero;
    }

    private void OnToggleVisibilityClicked(object sender, RoutedEventArgs e) =>
        ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);

    private void OnFocusClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "focus");
    private void OnChatClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "chat");
    private void OnShopDecorClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "shop");
    private void OnNotesClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "note_board");
    private void OnBookshelfClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "bookshelf");
    private void OnFriendsClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "friends");
    private void OnSoundToggleClicked(object sender, RoutedEventArgs e) => SoundToggleRequested?.Invoke(this, EventArgs.Empty);
    private void OnSettingsClicked(object sender, RoutedEventArgs e) => ToolRequested?.Invoke(this, "settings");

    private void OnScale1Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(1);
    private void OnScale2Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(2);
    private void OnScale3Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(3);

    private void RaiseScaleRequested(int scale)
    {
        ScaleRequested?.Invoke(this, scale);
        UpdateScale(_currentScale);
    }

    private void OnResetPositionClicked(object sender, RoutedEventArgs e) =>
        ResetPositionRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitClicked(object sender, RoutedEventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);

    private static NOTIFYICONDATAW CreateNotifyIconData(IntPtr hwnd, uint flags, string tooltip) =>
        new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = hwnd,
            uID = TrayIconId,
            uFlags = flags,
            szTip = tooltip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };

    private static IntPtr? TryLoadEmbeddedIcon()
    {
        try
        {
            Assembly assembly = typeof(TrayIconController).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(EmbeddedIconResourceName);
            if (stream is null)
            {
                return null;
            }

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] icoBytes = ms.ToArray();
            if (icoBytes.Length < 22)
            {
                return null;
            }

            ushort reserved = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.AsSpan(0, 2));
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.AsSpan(2, 2));
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.AsSpan(4, 2));
            if (reserved != 0 || type != 1 || count == 0 || icoBytes.Length < 6 + (count * 16))
            {
                return null;
            }

            // Pick the 16x16 entry (or closest <= 32px) so Windows displays a crisp tray icon.
            int bestIndex = 0;
            int bestScore = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + (i * 16);
                int width = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
                int score = Math.Abs(width - IconSize);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            int bestOffset = 6 + (bestIndex * 16);
            int size = BinaryPrimitives.ReadInt32LittleEndian(icoBytes.AsSpan(bestOffset + 8, 4));
            int dataOffset = BinaryPrimitives.ReadInt32LittleEndian(icoBytes.AsSpan(bestOffset + 12, 4));
            if (size <= 0 || dataOffset < 0 || dataOffset + size > icoBytes.Length)
            {
                return null;
            }

            var slice = new byte[size];
            Buffer.BlockCopy(icoBytes, dataOffset, slice, 0, size);
            IntPtr hIcon = CreateIconFromResourceEx(slice, (uint)slice.Length, fIcon: true, DefaultIconVersion, IconSize, IconSize, 0);
            return hIcon != IntPtr.Zero ? hIcon : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IntPtr CreateProceduralCozyHouseIcon()
    {
        byte[] bgraPixels = BuildCozyHousePixels();
        byte[] andMask = BuildAndMask(bgraPixels);

        var bitmapInfo = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = IconSize,
                biHeight = -IconSize,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb,
                biSizeImage = (uint)bgraPixels.Length
            }
        };

        IntPtr hColor = IntPtr.Zero;
        IntPtr hMask = IntPtr.Zero;
        try
        {
            hColor = CreateDIBSection(IntPtr.Zero, ref bitmapInfo, DibRgbColors, out IntPtr dibBits, IntPtr.Zero, 0);
            if (hColor == IntPtr.Zero || dibBits == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create DIB section for tray icon.");
            }

            Marshal.Copy(bgraPixels, 0, dibBits, bgraPixels.Length);

            hMask = CreateBitmap(IconSize, IconSize, 1, 1, andMask);
            if (hMask == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create mask bitmap for tray icon.");
            }

            var iconInfo = new ICONINFO
            {
                fIcon = true,
                hbmMask = hMask,
                hbmColor = hColor
            };

            IntPtr hIcon = CreateIconIndirect(ref iconInfo);
            if (hIcon == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create tray icon handle.");
            }

            return hIcon;
        }
        finally
        {
            if (hMask != IntPtr.Zero)
            {
                DeleteObject(hMask);
            }

            if (hColor != IntPtr.Zero)
            {
                DeleteObject(hColor);
            }
        }
    }

    private static byte[] BuildCozyHousePixels()
    {
        var pixels = new byte[IconSize * IconSize * 4];
        const uint outline = 0xFF_1E_13_10;
        const uint roof = 0xFF_7D_42_30;
        const uint roofHi = 0xFF_A1_5C_40;
        const uint wall = 0xFF_EC_D8_B8;
        const uint door = 0xFF_6F_46_2E;
        const uint windowGlow = 0xFF_F8_D2_7A;

        FillRect(pixels, 7, 1, 2, 1, outline);
        FillRect(pixels, 6, 2, 4, 1, outline);
        FillRect(pixels, 5, 3, 6, 1, outline);
        FillRect(pixels, 4, 4, 8, 1, outline);
        FillRect(pixels, 3, 5, 10, 1, outline);
        FillRect(pixels, 2, 6, 12, 1, outline);
        FillRect(pixels, 1, 7, 14, 2, outline);
        FillRect(pixels, 3, 6, 10, 2, roof);
        FillRect(pixels, 4, 5, 8, 1, roof);
        FillRect(pixels, 5, 4, 6, 1, roof);
        FillRect(pixels, 6, 3, 4, 1, roofHi);
        FillRect(pixels, 3, 8, 10, 7, outline);
        FillRect(pixels, 4, 8, 8, 6, wall);
        FillRect(pixels, 7, 10, 2, 4, door);
        FillRect(pixels, 5, 9, 1, 2, windowGlow);
        FillRect(pixels, 10, 9, 1, 2, windowGlow);
        return pixels;
    }

    private static void FillRect(byte[] pixels, int x, int y, int width, int height, uint argb)
    {
        byte a = (byte)(argb >> 24);
        byte r = (byte)(argb >> 16);
        byte g = (byte)(argb >> 8);
        byte b = (byte)argb;

        for (int row = y; row < y + height; row++)
        {
            for (int col = x; col < x + width; col++)
            {
                int offset = (row * IconSize + col) * 4;
                pixels[offset] = b;
                pixels[offset + 1] = g;
                pixels[offset + 2] = r;
                pixels[offset + 3] = a;
            }
        }
    }

    private static byte[] BuildAndMask(byte[] bgraPixels)
    {
        const int maskStride = 2;
        var mask = new byte[IconSize * maskStride];
        for (int y = 0; y < IconSize; y++)
        {
            for (int x = 0; x < IconSize; x++)
            {
                byte alpha = bgraPixels[(y * IconSize + x) * 4 + 3];
                if (alpha == 0)
                {
                    mask[y * maskStride + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
                }
            }
        }

        return mask;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;

        public uint xHotspot;
        public uint yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconFromResourceEx(
        byte[] presbits,
        uint dwResSize,
        [MarshalAs(UnmanagedType.Bool)] bool fIcon,
        uint dwVer,
        int cxDesired,
        int cyDesired,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BITMAPINFO pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, byte[] lpBits);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
