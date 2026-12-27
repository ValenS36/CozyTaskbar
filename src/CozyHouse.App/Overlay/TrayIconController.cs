using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using CozyHouse.Core.Domain;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Manages the Windows System Tray icon and context menu using pure Win32
/// Shell_NotifyIconW and a lightweight WPF ContextMenu with zero managed WinForms or GDI+ dependencies.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private const int IconSize = 16;
    private const uint TrayIconId = 1;
    private const uint WmApp = 0x8000;
    private const uint TrayCallbackMessage = WmApp + 1;

    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;

    private const string VisibleTooltip = "Cozy Taskbar House";
    private const string HiddenTooltip = "Cozy Taskbar House (Tersembunyi)";
    private const string HideMenuText = "Sembunyikan";
    private const string ShowMenuText = "Tampilkan";

    private static readonly IntPtr HwndMessage = new(-3);

    private readonly ContextMenu _contextMenu;
    private readonly MenuItem _toggleVisibilityItem;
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
    private bool _disposed;

    public TrayIconController(int initialScale)
    {
        try
        {
            _toggleVisibilityItem = new MenuItem { Header = HideMenuText };
            _scale1Item = new MenuItem { Header = "Skala 1x", IsCheckable = true };
            _scale2Item = new MenuItem { Header = "Skala 2x", IsCheckable = true };
            _scale3Item = new MenuItem { Header = "Skala 3x", IsCheckable = true };
            _resetPositionItem = new MenuItem { Header = "Reset Posisi di Atas Taskbar" };
            _exitItem = new MenuItem { Header = "Keluar" };

            _toggleVisibilityItem.Click += OnToggleVisibilityClicked;
            _scale1Item.Click += OnScale1Clicked;
            _scale2Item.Click += OnScale2Clicked;
            _scale3Item.Click += OnScale3Clicked;
            _resetPositionItem.Click += OnResetPositionClicked;
            _exitItem.Click += OnExitClicked;

            _contextMenu = new ContextMenu
            {
                Placement = PlacementMode.MousePoint,
                StaysOpen = false
            };
            _contextMenu.Items.Add(_toggleVisibilityItem);
            _contextMenu.Items.Add(new Separator());
            _contextMenu.Items.Add(_scale1Item);
            _contextMenu.Items.Add(_scale2Item);
            _contextMenu.Items.Add(_scale3Item);
            _contextMenu.Items.Add(new Separator());
            _contextMenu.Items.Add(_resetPositionItem);
            _contextMenu.Items.Add(new Separator());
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

            _iconHandle = CreateCozyHouseIcon();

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

    private void CleanupResources()
    {
        if (_toggleVisibilityItem is not null)
        {
            _toggleVisibilityItem.Click -= OnToggleVisibilityClicked;
        }

        if (_scale1Item is not null)
        {
            _scale1Item.Click -= OnScale1Clicked;
        }

        if (_scale2Item is not null)
        {
            _scale2Item.Click -= OnScale2Clicked;
        }

        if (_scale3Item is not null)
        {
            _scale3Item.Click -= OnScale3Clicked;
        }

        if (_resetPositionItem is not null)
        {
            _resetPositionItem.Click -= OnResetPositionClicked;
        }

        if (_exitItem is not null)
        {
            _exitItem.Click -= OnExitClicked;
        }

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
            case WmLButtonDblClk:
                handled = true;
                ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);
                break;

            case WmRButtonUp:
                handled = true;
                _toggleVisibilityItem.Header = _isHidden ? ShowMenuText : HideMenuText;
                _contextMenu.IsOpen = true;
                // Activate the popup's own HWND rather than the HWND_MESSAGE window so Esc and outside clicks dismiss reliably.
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

    private void OnScale1Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(1);
    private void OnScale2Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(2);
    private void OnScale3Clicked(object sender, RoutedEventArgs e) => RaiseScaleRequested(3);

    private void RaiseScaleRequested(int scale)
    {
        ScaleRequested?.Invoke(this, scale);
        // Re-apply tracked scale so checkable MenuItem auto-toggling cannot leave checkmarks out of sync.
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

    private static IntPtr CreateCozyHouseIcon()
    {
        byte[] bgraPixels = BuildCozyHousePixels();
        byte[] andMask = BuildAndMask(bgraPixels);

        var bitmapInfo = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = IconSize,
                // Negative height selects a top-down DIB matching row-major pixel order.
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

        // Warm Master Palette cottage silhouette matching the overlay window theme.
        const uint outline = 0xFF_1E_13_10;
        const uint roof = 0xFF_7D_42_30;
        const uint roofHi = 0xFF_A1_5C_40;
        const uint wall = 0xFF_EC_D8_B8;
        const uint door = 0xFF_6F_46_2E;
        const uint windowGlow = 0xFF_F8_D2_7A;

        // Roof outline triangle.
        FillRect(pixels, 7, 1, 2, 1, outline);
        FillRect(pixels, 6, 2, 4, 1, outline);
        FillRect(pixels, 5, 3, 6, 1, outline);
        FillRect(pixels, 4, 4, 8, 1, outline);
        FillRect(pixels, 3, 5, 10, 1, outline);
        FillRect(pixels, 2, 6, 12, 1, outline);
        FillRect(pixels, 1, 7, 14, 2, outline);

        // Roof shingles and highlight ridge.
        FillRect(pixels, 3, 6, 10, 2, roof);
        FillRect(pixels, 4, 5, 8, 1, roof);
        FillRect(pixels, 5, 4, 6, 1, roof);
        FillRect(pixels, 6, 3, 4, 1, roofHi);

        // Cottage walls, doorway, and warm glowing windows.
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
        // 1-bpp monochrome rows are WORD-aligned (2 bytes per 16-pixel row).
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
