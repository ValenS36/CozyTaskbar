using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Dark-walnut modal dialog replacing native Windows message boxes
/// with CozyToolTheme-matched visuals and zero GPU blur effects.
/// </summary>
public sealed class CozyDialogWindow : Window
{
    private const string ThemeDictionaryUri = "/CozyHouse.App;component/Productivity/CozyToolTheme.xaml";

    private static readonly SolidColorBrush BackgroundBrush = CreateFrozenBrush(0x2B, 0x1B, 0x17);
    private static readonly SolidColorBrush SurfaceBrush = CreateFrozenBrush(0x3B, 0x24, 0x1B);
    private static readonly SolidColorBrush BorderBrushDark = CreateFrozenBrush(0x1E, 0x13, 0x10);
    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush TextCreamBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0xD8, 0x7A, 0x6B);

    private readonly MessageBoxResult _cancelResult;
    private MessageBoxResult _result;

    private CozyDialogWindow(
        Window? owner,
        string message,
        string title,
        MessageBoxButton button,
        MessageBoxImage icon,
        MessageBoxResult defaultResult)
    {
        try
        {
            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(ThemeDictionaryUri, UriKind.Relative)
            });
        }
        catch (Exception)
        {
            // Fallback brushes below keep the dialog usable even in minimal test hosts.
        }

        Title = string.IsNullOrWhiteSpace(title) ? "Cozy Taskbar House" : title;
        Width = 390;
        MinWidth = 320;
        MaxWidth = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        ShowInTaskbar = false;
        Background = BackgroundBrush;
        Foreground = TextCreamBrush;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _cancelResult = button switch
        {
            MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.OK
        };
        _result = _cancelResult;

        var outerBorder = new Border
        {
            Background = BackgroundBrush,
            BorderBrush = BorderBrushDark,
            BorderThickness = new Thickness(1)
        };

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Title bar (draggable)
        var titleBar = new Border
        {
            Background = SurfaceBrush,
            BorderBrush = SubtleBorderBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 8, 8)
        };
        titleBar.MouseLeftButtonDown += (_, args) =>
        {
            if (args.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }
            }
        };

        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = Title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentGoldBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleGrid.Children.Add(titleText);

        var closeBtn = new System.Windows.Controls.Button
        {
            Content = "✕",
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = MutedTextBrush,
            BorderThickness = new Thickness(0),
            FontSize = 11,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Tutup"
        };
        closeBtn.Click += (_, _) => Complete(_cancelResult);
        Grid.SetColumn(closeBtn, 1);
        titleGrid.Children.Add(closeBtn);
        titleBar.Child = titleGrid;
        Grid.SetRow(titleBar, 0);
        rootGrid.Children.Add(titleBar);

        // Body with optional vector icon + message
        var bodyGrid = new Grid { Margin = new Thickness(14, 14, 14, 12) };
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        UIElement? iconElement = BuildIconElement(icon);
        if (iconElement is not null)
        {
            bodyGrid.Children.Add(iconElement);
        }

        var messageBlock = new TextBlock
        {
            Text = message ?? string.Empty,
            FontSize = 12,
            LineHeight = 17.5,
            Foreground = TextCreamBrush,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(messageBlock, 1);
        bodyGrid.Children.Add(messageBlock);
        Grid.SetRow(bodyGrid, 1);
        rootGrid.Children.Add(bodyGrid);

        // Action buttons
        var buttonBar = new Border
        {
            Background = SurfaceBrush,
            BorderBrush = SubtleBorderBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 9, 12, 9)
        };
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        BuildButtons(buttonPanel, button, icon, defaultResult);
        buttonBar.Child = buttonPanel;
        Grid.SetRow(buttonBar, 2);
        rootGrid.Children.Add(buttonBar);

        outerBorder.Child = rootGrid;
        Content = outerBorder;

        PreviewKeyDown += OnPreviewKeyDown;
    }

    public static MessageBoxResult Show(
        Window? owner,
        string message,
        string title,
        MessageBoxButton button = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var dialog = new CozyDialogWindow(owner, message, title, button, icon, defaultResult);
        dialog.ShowDialog();
        return dialog._result;
    }

    private void BuildButtons(
        StackPanel panel,
        MessageBoxButton button,
        MessageBoxImage icon,
        MessageBoxResult defaultResult)
    {
        bool isDestructiveWarning = icon == MessageBoxImage.Warning && button == MessageBoxButton.YesNo;

        switch (button)
        {
            case MessageBoxButton.YesNo:
                panel.Children.Add(CreateDialogButton(
                    "Ya",
                    MessageBoxResult.Yes,
                    styleKey: isDestructiveWarning ? "DangerButtonStyle" : "PrimaryButtonStyle",
                    isDefault: defaultResult is MessageBoxResult.Yes or MessageBoxResult.None,
                    marginRight: 6));
                panel.Children.Add(CreateDialogButton(
                    "Tidak",
                    MessageBoxResult.No,
                    styleKey: "SecondaryButtonStyle",
                    isDefault: defaultResult == MessageBoxResult.No,
                    isCancel: true,
                    marginRight: 0));
                break;

            case MessageBoxButton.YesNoCancel:
                panel.Children.Add(CreateDialogButton(
                    "Ya",
                    MessageBoxResult.Yes,
                    styleKey: "PrimaryButtonStyle",
                    isDefault: defaultResult is MessageBoxResult.Yes or MessageBoxResult.None,
                    marginRight: 6));
                panel.Children.Add(CreateDialogButton(
                    "Tidak",
                    MessageBoxResult.No,
                    styleKey: "SecondaryButtonStyle",
                    isDefault: defaultResult == MessageBoxResult.No,
                    marginRight: 6));
                panel.Children.Add(CreateDialogButton(
                    "Batal",
                    MessageBoxResult.Cancel,
                    styleKey: "SecondaryButtonStyle",
                    isDefault: defaultResult == MessageBoxResult.Cancel,
                    isCancel: true,
                    marginRight: 0));
                break;

            case MessageBoxButton.OKCancel:
                panel.Children.Add(CreateDialogButton(
                    "OK",
                    MessageBoxResult.OK,
                    styleKey: "PrimaryButtonStyle",
                    isDefault: defaultResult is MessageBoxResult.OK or MessageBoxResult.None,
                    marginRight: 6));
                panel.Children.Add(CreateDialogButton(
                    "Batal",
                    MessageBoxResult.Cancel,
                    styleKey: "SecondaryButtonStyle",
                    isDefault: defaultResult == MessageBoxResult.Cancel,
                    isCancel: true,
                    marginRight: 0));
                break;

            default:
                panel.Children.Add(CreateDialogButton(
                    "OK",
                    MessageBoxResult.OK,
                    styleKey: "PrimaryButtonStyle",
                    isDefault: true,
                    isCancel: true,
                    marginRight: 0));
                break;
        }
    }

    private System.Windows.Controls.Button CreateDialogButton(
        string label,
        MessageBoxResult result,
        string styleKey,
        bool isDefault = false,
        bool isCancel = false,
        double marginRight = 0)
    {
        var btn = new System.Windows.Controls.Button
        {
            Content = label,
            MinWidth = 72,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, marginRight, 0),
            IsDefault = isDefault,
            IsCancel = isCancel
        };

        if (TryFindResource(styleKey) is Style style)
        {
            btn.Style = style;
        }

        btn.Click += (_, _) => Complete(result);
        return btn;
    }

    private void Complete(MessageBoxResult result)
    {
        _result = result;
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Complete(_cancelResult);
        }
    }

    private static UIElement? BuildIconElement(MessageBoxImage icon)
    {
        if (icon == MessageBoxImage.None)
        {
            return null;
        }

        (SolidColorBrush strokeBrush, string data) = icon switch
        {
            MessageBoxImage.Warning => (AccentGoldBrush, "M 12,3 L 22,20 L 2,20 Z M 12,9 L 12,13.5 M 12,16.5 L 12,17"),
            MessageBoxImage.Error => (DangerBrush, "M 12,2 A 10,10 0 1 1 11.99,2 M 8.5,8.5 L 15.5,15.5 M 15.5,8.5 L 8.5,15.5"),
            MessageBoxImage.Question => (SuccessSageBrush, "M 12,2 A 10,10 0 1 1 11.99,2 M 9.5,9 A 2.5,2.5 0 1 1 12.5,11.5 C 12,12 12,12.8 12,13.8 M 12,16.8 L 12,17.2"),
            _ => (AccentGoldBrush, "M 12,2 A 10,10 0 1 1 11.99,2 M 12,10.5 L 12,16.5 M 12,7.2 L 12,7.6")
        };

        var container = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = SurfaceBrush,
            BorderBrush = SubtleBorderBrush,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var path = new Path
        {
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            Stroke = strokeBrush,
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse(data),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        container.Child = path;
        return container;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
