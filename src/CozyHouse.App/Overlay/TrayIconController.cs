using System.Runtime.InteropServices;
using CozyHouse.Core.Domain;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Manages the Windows System Tray icon and context menu for Cozy Taskbar House.
/// Keeps all WinForms and System.Drawing usage isolated from WPF files.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly Drawing.Icon _icon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly WinForms.ToolStripMenuItem _toggleVisibilityItem;
    private readonly WinForms.ToolStripMenuItem _scale1Item;
    private readonly WinForms.ToolStripMenuItem _scale2Item;
    private readonly WinForms.ToolStripMenuItem _scale3Item;
    private readonly WinForms.ToolStripMenuItem _resetPositionItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private readonly WinForms.NotifyIcon _notifyIcon;

    private bool _disposed;

    public TrayIconController(int initialScale)
    {
        _icon = CreateCozyHouseIcon();
        _contextMenu = new WinForms.ContextMenuStrip();

        _toggleVisibilityItem = new WinForms.ToolStripMenuItem("Tampilkan / Sembunyikan");
        _scale1Item = new WinForms.ToolStripMenuItem("Skala 1x");
        _scale2Item = new WinForms.ToolStripMenuItem("Skala 2x");
        _scale3Item = new WinForms.ToolStripMenuItem("Skala 3x");
        _resetPositionItem = new WinForms.ToolStripMenuItem("Reset Posisi di Atas Taskbar");
        _exitItem = new WinForms.ToolStripMenuItem("Keluar");

        _toggleVisibilityItem.Click += OnToggleVisibilityClicked;
        _scale1Item.Click += OnScale1Clicked;
        _scale2Item.Click += OnScale2Clicked;
        _scale3Item.Click += OnScale3Clicked;
        _resetPositionItem.Click += OnResetPositionClicked;
        _exitItem.Click += OnExitClicked;

        _contextMenu.Items.Add(_toggleVisibilityItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_scale1Item);
        _contextMenu.Items.Add(_scale2Item);
        _contextMenu.Items.Add(_scale3Item);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_resetPositionItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = "Cozy Taskbar House",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += OnNotifyIconMouseClick;

        UpdateScale(initialScale);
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

        int normalized = ScreenBoundsClamp.NormalizeScale(scale);
        _scale1Item.Checked = normalized == 1;
        _scale2Item.Checked = normalized == 2;
        _scale3Item.Checked = normalized == 3;
    }

    public void UpdateHiddenState(bool isHidden)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Text = isHidden
            ? "Cozy Taskbar House (Tersembunyi)"
            : "Cozy Taskbar House";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _notifyIcon.MouseClick -= OnNotifyIconMouseClick;
        _toggleVisibilityItem.Click -= OnToggleVisibilityClicked;
        _scale1Item.Click -= OnScale1Clicked;
        _scale2Item.Click -= OnScale2Clicked;
        _scale3Item.Click -= OnScale3Clicked;
        _resetPositionItem.Click -= OnResetPositionClicked;
        _exitItem.Click -= OnExitClicked;

        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip = null;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _icon.Dispose();
    }

    private void OnNotifyIconMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (e.Button == WinForms.MouseButtons.Left)
        {
            ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnToggleVisibilityClicked(object? sender, EventArgs e) =>
        ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);

    private void OnScale1Clicked(object? sender, EventArgs e) =>
        ScaleRequested?.Invoke(this, 1);

    private void OnScale2Clicked(object? sender, EventArgs e) =>
        ScaleRequested?.Invoke(this, 2);

    private void OnScale3Clicked(object? sender, EventArgs e) =>
        ScaleRequested?.Invoke(this, 3);

    private void OnResetPositionClicked(object? sender, EventArgs e) =>
        ResetPositionRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitClicked(object? sender, EventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);

    private static Drawing.Icon CreateCozyHouseIcon()
    {
        using var bitmap = new Drawing.Bitmap(16, 16, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.Clear(Drawing.Color.Transparent);
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.None;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;

            using var outline = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x1E, 0x13, 0x10));
            using var roof = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x7D, 0x42, 0x30));
            using var roofHi = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xA1, 0x5C, 0x40));
            using var wall = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xEC, 0xD8, 0xB8));
            using var door = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x6F, 0x46, 0x2E));
            using var windowGlow = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xF8, 0xD2, 0x7A));

            // Cozy miniature cottage silhouette using the warm Master Palette.
            Drawing.Point[] roofOutline =
            [
                new(8, 1),
                new(15, 7),
                new(15, 8),
                new(1, 8),
                new(1, 7)
            ];
            g.FillPolygon(outline, roofOutline);
            g.FillRectangle(roof, 3, 6, 10, 2);
            g.FillRectangle(roof, 5, 4, 6, 2);
            g.FillRectangle(roofHi, 6, 3, 4, 1);

            g.FillRectangle(outline, 3, 8, 10, 7);
            g.FillRectangle(wall, 4, 8, 8, 6);

            g.FillRectangle(door, 7, 10, 2, 4);
            g.FillRectangle(windowGlow, 5, 9, 1, 2);
            g.FillRectangle(windowGlow, 10, 9, 1, 2);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var tempIcon = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
