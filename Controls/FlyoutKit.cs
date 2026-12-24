using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// What every pop-up list and menu shares: frame, search box, rows, section titles, keyboard, placement.
/// Matches the list <see cref="GridPicker"/> opens.
/// </summary>
internal static class FlyoutKit
{
    public const string KeyHint = "\u2191 \u2193 to move  \u00B7  Enter to choose  \u00B7  Esc to close";

    // ── Frame and window ──────────────────────────────────────────────

    public static Border Frame(UIElement child, double padding = 10)
    {
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(padding), Child = child };
        frame.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        return frame;
    }

    /// <summary>The same frame for a WPF Popup, which has to bring its own shadow.</summary>
    public static Border MenuFrame(UIElement child)
    {
        var frame = Frame(child, 6);
        frame.Margin = new Thickness(10); // room for the shadow
        frame.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 4, Opacity = 0.55 };
        return frame;
    }

    /// <summary>A borderless window around a frame. Not a Popup: those let clicks through on Windows 11.</summary>
    public static Window CreateWindow(Border frame, double left = 0, double top = 0)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            // WPF-UI gives every plain Window a minimum of 460 x 320, which left short lists in a big empty box
            MinWidth = 0,
            MinHeight = 0,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            Topmost = true,
            AllowsTransparency = false,
            Content = frame,
            Left = left,
            Top = top,
        };
        window.SetResourceReference(Control.BackgroundProperty, "BgDarkBrush");
        RoundCorners(window);
        return window;
    }

    /// <summary>Let Windows 11 round the window itself, so no square corner shows behind the frame.</summary>
    public static void RoundCorners(Window window) => window.SourceInitialized += (_, _) =>
    {
        const int cornerPreference = 33;
        int round = 2, noBorder = NativeMethods.DWMWA_COLOR_NONE;
        var hwnd = new WindowInteropHelper(window).Handle;
        // Older versions of Windows don't know these and keep square corners
        NativeMethods.DwmSetWindowAttribute(hwnd, cornerPreference, ref round, sizeof(int));
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));
    };

    public readonly record struct Spot(double Left, double Top, double Height, bool Up);

    /// <summary>
    /// Room for a list under <paramref name="anchor"/>, or above it when there's too little below.
    /// Screen pixels are turned into WPF units, so it also works on scaled screens.
    /// </summary>
    /// <param name="flipBelow">Go up when there's less room below than this, and more above.</param>
    public static Spot Place(FrameworkElement anchor, double width, double wanted, double min, double flipBelow, double gap = 4)
    {
        var belowPx = anchor.PointToScreen(new Point(0, anchor.ActualHeight + gap));
        var abovePx = anchor.PointToScreen(new Point(0, -gap));
        var toDevice = PresentationSource.FromVisual(anchor)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        double dpiX = toDevice.M11, dpiY = toDevice.M22;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)belowPx.X, (int)belowPx.Y)).WorkingArea;
        double below = area.Bottom / dpiY - belowPx.Y / dpiY - 8, above = abovePx.Y / dpiY - area.Top / dpiY - 8;
        bool up = below < flipBelow && above > below;
        double height = Math.Max(min, Math.Min(up ? above : below, wanted));
        double left = belowPx.X / dpiX, right = area.Right / dpiX;
        if (left + width > right) left = Math.Max(area.Left / dpiX, right - width);
        return new Spot(left, up ? abovePx.Y / dpiY - height : belowPx.Y / dpiY, height, up);
    }

    /// <summary>Slide and fade in, away from the control it belongs to.</summary>
    public static void AnimateIn(Border frame, bool up)
    {
        double from = up ? 8 : -8;
        var shift = new TranslateTransform(0, from);
        frame.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(130))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
    }

    // ── Search box ────────────────────────────────────────────────────

    public static Border SearchBox(string hint, out TextBox box)
    {
        var typed = new TextBox
        {
            FontSize = 12.5, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Padding = new Thickness(0, 2, 0, 2), VerticalContentAlignment = VerticalAlignment.Center,
        };
        typed.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        typed.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimaryBrush");
        var placeholder = new TextBlock { Text = hint, FontSize = 12.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        typed.TextChanged += (_, _) => placeholder.Visibility = typed.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var icon = UiKit.Icon(MaterialIconKind.Magnify, 16);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var text = new Grid();
        text.Children.Add(typed);
        text.Children.Add(placeholder);
        var row = new DockPanel();
        row.Children.Add(icon);
        row.Children.Add(text);
        var border = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 8), Child = row, Cursor = Cursors.IBeam };
        border.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        border.MouseLeftButtonUp += (_, _) => typed.Focus();
        box = typed;
        return border;
    }

    /// <summary>Search box on top, list in the middle, keys at the bottom.</summary>
    public static DockPanel SearchLayout(UIElement search, UIElement list)
    {
        var hint = UiKit.MutedText(KeyHint, 10);
        hint.Margin = new Thickness(4, 8, 0, 0);
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        var layout = new DockPanel();
        layout.Children.Add(search);
        layout.Children.Add(hint);
        layout.Children.Add(list);
        return layout;
    }

    // ── Rows ──────────────────────────────────────────────────────────

    /// <summary>Title above a group of rows.</summary>
    public static FrameworkElement Section(string text, bool first)
    {
        var title = UiKit.SectionHeader(text);
        title.Margin = new Thickness(4, first ? 2 : 12, 0, 6);
        return title;
    }

    public static Border RowShell(bool selected, Color accent, bool partly = false)
    {
        var idle = selected ? new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x22))
            : partly ? new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x10)) : (Brush)Brushes.Transparent;
        var row = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 10, 6), Margin = new Thickness(0, 1, 0, 1),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = idle,
            Cursor = Cursors.Hand, SnapsToDevicePixels = true,
        };
        row.MouseEnter += (_, _) => { if (!selected) row.SetResourceReference(Border.BackgroundProperty, "InputBgBrush"); };
        row.MouseLeave += (_, _) => { if (!selected) row.Background = idle; };
        return row;
    }

    /// <summary>[icon tile] [name / one-line description] [tick, switch…]</summary>
    public static Border Row(FrameworkElement? icon, string title, string? description, bool selected, Action? onClick, UIElement? end = null, Color? color = null)
    {
        var accent = color ?? ThemeManager.Accent;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon != null)
        {
            icon.Margin = new Thickness(0, 0, 10, 0);
            grid.Children.Add(icon);
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 12.5, FontWeight = description != null || selected ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        if (selected) name.Foreground = new SolidColorBrush(accent);
        else name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        text.Children.Add(name);
        if (!string.IsNullOrWhiteSpace(description))
        {
            var sub = new TextBlock { Text = description, FontSize = 10.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = description };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            text.Children.Add(sub);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        end ??= selected ? new MaterialIcon { Kind = MaterialIconKind.Check, Width = 16, Height = 16, Foreground = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) } : null;
        if (end != null)
        {
            Grid.SetColumn(end, 2);
            grid.Children.Add(end);
        }

        var row = RowShell(selected, accent);
        row.Child = grid;
        if (onClick != null) row.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        else row.Cursor = Cursors.Arrow;
        return row;
    }

    /// <summary>A line in a menu: icon, name, and a tick or arrow at the end.</summary>
    public static Border MenuRow(MaterialIconKind? icon, string text, Action? onClick, bool danger = false, bool isChecked = false, bool enabled = true, MaterialIconKind? end = null)
    {
        var red = ((SolidColorBrush)Application.Current.FindResource("DangerRedBrush")).Color;
        var color = danger ? red : ThemeManager.Accent;
        var grid = new Grid { Opacity = enabled ? 1 : 0.4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // A row with an icon of its own shows the tick at the end
        var kind = icon ?? (isChecked ? MaterialIconKind.Check : null);
        if (kind is { } k)
            grid.Children.Add(new MaterialIcon { Kind = k, Width = 16, Height = 16, Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
        if (icon != null && isChecked) end ??= MaterialIconKind.Check;

        var label = new TextBlock { Text = text, FontSize = 12.5, FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) };
        if (danger || isChecked) label.Foreground = new SolidColorBrush(color);
        else label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (end is { } mark)
        {
            var at = UiKit.Icon(mark, 16, isChecked ? "AccentBrush" : "TextDimBrush");
            Grid.SetColumn(at, 2);
            grid.Children.Add(at);
        }

        var row = RowShell(selected: false, color);
        row.Child = grid;
        row.IsHitTestVisible = enabled;
        if (danger) row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(ThemeManager.WithAlpha(red, 0x2A));
        if (onClick != null) row.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return row;
    }

    public static Border Separator()
    {
        var line = new Border { Height = 1, Margin = new Thickness(8, 5, 8, 5) };
        line.SetResourceReference(Border.BackgroundProperty, "InputBorderBrush");
        return line;
    }

    /// <summary>Icon for a speaker or microphone. Windows puts the direction in the id.</summary>
    public static MaterialIconKind? DeviceKind(string? id, string name)
    {
        if (id == null) return null;
        if (id.StartsWith("{0.0.1.", StringComparison.Ordinal)) return MaterialIconKind.Microphone;
        if (!id.StartsWith("{0.0.0.", StringComparison.Ordinal)) return null;
        bool Has(string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Has("headphone") || Has("headset") || Has("earbud") || Has("airpod") ? MaterialIconKind.Headphones
            : Has("tv") || Has("hdmi") || Has("display") || Has("monitor") ? MaterialIconKind.Television : MaterialIconKind.Speaker;
    }

    public static readonly Color OutputColor = Color.FromRgb(0xB3, 0x88, 0xFF), InputColor = Color.FromRgb(0xEF, 0x53, 0x50);

    /// <summary>"APP CONTROL" as "App control". Callers still pass categories in capitals.</summary>
    public static string SentenceCase(string text) => text.Length == 0 || text != text.ToUpperInvariant() ? text : text[0] + text[1..].ToLowerInvariant();
}

/// <summary>Arrow keys, Enter and Esc in a pop-up list.</summary>
internal sealed class FlyoutKeys
{
    private readonly List<(Border Row, Action Pick)> _rows = new();

    public int Index { get; private set; } = -1;
    public int Count => _rows.Count;

    public void Clear()
    {
        _rows.Clear();
        Index = -1;
    }

    public void Add(Border row, Action pick) => _rows.Add((row, pick));

    public void Set(int index)
    {
        if (Index >= 0 && Index < _rows.Count) _rows[Index].Row.BorderBrush = Brushes.Transparent;
        Index = index;
        if (index < 0 || index >= _rows.Count) return;
        _rows[index].Row.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x88));
        _rows[index].Row.BringIntoView();
    }

    /// <summary>The row the arrow keys start from: the current choice.</summary>
    public void StartAt(int index) => Index = index;

    private void Move(int by)
    {
        if (_rows.Count > 0) Set(Index < 0 ? by > 0 ? 0 : _rows.Count - 1 : Math.Clamp(Index + by, 0, _rows.Count - 1));
    }

    /// <param name="search">Esc empties it first, then closes.</param>
    public void Handle(KeyEventArgs e, TextBox? search, Action close)
    {
        switch (e.Key)
        {
            case Key.Escape when search?.Text.Length > 0: search.Text = ""; break;
            case Key.Escape: close(); break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(6); break;
            case Key.PageUp: Move(-6); break;
            case Key.Enter when _rows.Count > 0: _rows[Math.Max(Index, 0)].Pick(); break;
            default: return;
        }
        e.Handled = true;
    }
}
