using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// The frame every dialog shares: icon tile, title, one-line subtitle and close button at the top (drag to
/// move), the content, and buttons at the bottom right. Esc is <see cref="Cancel"/>, Enter is <see cref="Accept"/>.
/// </summary>
public abstract class DialogFrame : Window
{
    /// <summary>Fits a 768 px high screen with a taskbar.</summary>
    private const double MaxDialogHeight = 700;
    protected const double Side = 20;
    protected const double IconSize = 38;

    private readonly ContentControl _icon = new() { Focusable = false, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly StackPanel _headerEnd = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
    private readonly DockPanel _layout = new();
    private readonly Grid _footer = new() { Margin = new Thickness(Side, 14, Side, 18), Visibility = Visibility.Collapsed };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _footerLeft = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };

    /// <summary>What gets the keyboard when the dialog opens.</summary>
    protected DialogField? FirstField { get; set; }
    /// <summary>A search field that Esc empties before it closes the dialog.</summary>
    protected DialogField? SearchField { get; set; }
    protected bool IsClosed { get; private set; }

    /// <param name="height">Leave out to fit the content.</param>
    protected DialogFrame(string title, string? subtitle, MaterialIconKind icon, double width, double height = double.NaN, Color? color = null)
    {
        Title = title;
        Width = width;
        MaxHeight = Math.Min(MaxDialogHeight, SystemParameters.WorkArea.Height - 20);
        if (double.IsNaN(height)) SizeToContent = SizeToContent.Height;
        else Height = Math.Min(height, MaxHeight);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None; // no AllowsTransparency: layered windows break hit-testing on Win11
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "BgDarkBrush");

        var head = new Grid { Margin = new Thickness(Side, 16, 16, 14), Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetIcon(icon, color ?? ThemeManager.Accent);
        head.Children.Add(_icon);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _title = Text(title, 15, "TextPrimaryBrush", semibold: true);
        _subtitle = Text("", 12, "TextDimBrush");
        _subtitle.Margin = new Thickness(0, 2, 0, 0);
        SetSubtitle(subtitle);
        titles.Children.Add(_title);
        titles.Children.Add(_subtitle);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);

        _headerEnd.Children.Add(UiKit.IconButton(MaterialIconKind.Close, "Close (Esc)", _ => Cancel()));
        Grid.SetColumn(_headerEnd, 2);
        head.Children.Add(_headerEnd);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not (Grid or TextBlock or StackPanel)) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        };

        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _footer.Children.Add(_footerLeft);
        Grid.SetColumn(_buttons, 1);
        _footer.Children.Add(_buttons);

        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        _layout.Children.Add(head);
        _layout.Children.Add(_footer);
        var root = new Border { BorderThickness = new Thickness(1), Child = _layout };
        root.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        root.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        Content = root;

        Loaded += (_, _) => FirstField?.FocusAll();
        Closed += (_, _) => IsClosed = true;
    }

    // ── Parts ─────────────────────────────────────────────────────

    /// <summary>The content between header and buttons. Scrolls when the screen is too low for it.</summary>
    protected void SetBody(FrameworkElement body, bool scroll = true)
    {
        if (scroll)
        {
            body.Margin = new Thickness(Side, 2, Side, 2);
            body = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        }
        else body.Margin = new Thickness(Side, 0, Side, 0);
        if (_layout.Children.Count > 2) _layout.Children.RemoveAt(2);
        _layout.Children.Add(body);
    }

    protected DialogButton AddButton(string text, Action onClick, MaterialIconKind? icon = null, DialogButton.Look look = DialogButton.Look.Plain)
    {
        var button = new DialogButton(text, onClick, icon, look) { Margin = new Thickness(_buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0) };
        _buttons.Children.Add(button);
        _footer.Visibility = Visibility.Visible;
        return button;
    }

    /// <summary>Bottom left, next to the buttons: a count, a status, an extra button.</summary>
    protected void SetFooterLeft(FrameworkElement element)
    {
        _footerLeft.Content = element;
        _footer.Visibility = Visibility.Visible;
    }

    /// <summary>Put something small, like a "?", in front of the close button.</summary>
    protected void AddHeaderItem(FrameworkElement element)
    {
        element.Margin = new Thickness(0, 0, 4, 0);
        _headerEnd.Children.Insert(_headerEnd.Children.Count - 1, element);
    }

    protected void SetSubtitle(string? text)
    {
        _subtitle.Text = text ?? "";
        _subtitle.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    protected void SetIcon(MaterialIconKind kind, Color color) => ShowIcon(UiKit.IconTile(color, kind, IconSize), color);

    /// <summary>A real app icon instead of a drawn one.</summary>
    protected void SetIcon(ImageSource image) => ShowIcon((Border)GridPicker.BuildTile(null, null, image, ThemeManager.Accent, IconSize), ThemeManager.Accent);

    private void ShowIcon(Border tile, Color color)
    {
        tile.Effect = new DropShadowEffect { Color = color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.35 };
        _icon.Content = tile;
    }

    // ── Behaviour ─────────────────────────────────────────────────

    /// <summary>Enter, and usually what the main button does.</summary>
    protected virtual void Accept() { }

    /// <summary>Esc and the close button.</summary>
    protected virtual void Cancel() => Close();

    /// <summary>Belongs to <paramref name="owner"/>; without one the dialog opens in the middle of the screen.</summary>
    protected void SetOwner(Window? owner)
    {
        if (owner != null) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    /// <summary>Close, and let ShowDialog return <paramref name="result"/>.</summary>
    protected void CloseWith(bool result)
    {
        if (IsClosed) return; // closed by hand while something was still loading
        try { DialogResult = result; }
        catch (InvalidOperationException) { Close(); } // opened with Show
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (SearchField?.Value.Length > 0) SearchField.Value = "";
            else Cancel();
        }
        // A button reached with Tab gets its own Enter
        else if (e.Key == Key.Enter && e.OriginalSource is not ButtonBase)
        {
            e.Handled = true;
            if (!e.IsRepeat) Accept(); // not while the key that opened the dialog is still down
        }
    }

    protected static TextBlock Text(string text, double size, string brush, bool semibold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    protected static FrameworkElement Section(string text, double top = 12)
    {
        var label = UiKit.SectionHeader(text);
        label.Margin = new Thickness(2, top, 0, 6);
        return label;
    }
}

/// <summary>A dialog's button: name, and an icon for what it does.</summary>
public sealed class DialogButton : Button
{
    public enum Look { Plain, Main, Danger }

    private static readonly ControlTemplate RoundTemplate = BuildTemplate();

    private readonly Look _look;
    private readonly TextBlock _text = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly MaterialIcon _icon = new() { Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };

    public DialogButton(string text, Action onClick, MaterialIconKind? icon = null, Look look = Look.Plain)
    {
        _look = look;
        Template = RoundTemplate;
        Height = 36;
        MinWidth = 84;
        Padding = new Thickness(14, 0, 15, 0);
        BorderThickness = new Thickness(1);
        Cursor = Cursors.Hand;
        FocusVisualStyle = null; // the outline shows it
        VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(_text);
        Content = row;
        Label = text;
        Icon = icon;
        Click += (_, _) => onClick();
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        IsKeyboardFocusedChanged += (_, _) => Paint();
        IsEnabledChanged += (_, _) => Paint();
        Paint();
    }

    public string Label
    {
        get => _text.Text;
        set
        {
            _text.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    public MaterialIconKind? Icon
    {
        set
        {
            _icon.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
            if (value is { } kind) _icon.Kind = kind;
        }
    }

    private void Paint()
    {
        Opacity = IsEnabled ? 1 : 0.4;
        bool hover = IsMouseOver && IsEnabled;
        if (_look == Look.Plain)
        {
            SetResourceReference(BackgroundProperty, "InputBgBrush");
            if (hover || IsKeyboardFocused) BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xCC));
            else SetResourceReference(BorderBrushProperty, "InputBorderBrush");
            _text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            _icon.SetResourceReference(MaterialIcon.ForegroundProperty, "TextSecBrush");
            return;
        }
        // A bit darker than the red used for text, so white on it is readable
        var fill = _look == Look.Danger ? ThemeManager.Mix(((SolidColorBrush)FindResource("DangerRedBrush")).Color, Colors.Black, 0.2) : ThemeManager.Accent;
        if (hover) fill = ThemeManager.Mix(fill, Colors.White, 0.15);
        Background = new SolidColorBrush(fill);
        if (IsKeyboardFocused) SetResourceReference(BorderBrushProperty, "TextPrimaryBrush");
        else BorderBrush = Background;
        var ink = new SolidColorBrush(InkOn(fill));
        _text.Foreground = ink;
        _icon.Foreground = ink;
    }

    /// <summary>Black or white, whichever reads better on <paramref name="fill"/>.</summary>
    internal static Color InkOn(Color fill)
        => 0.299 * fill.R + 0.587 * fill.G + 0.114 * fill.B > 125 ? Color.FromRgb(0x10, 0x10, 0x10) : Colors.White;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // A click doesn't take the keyboard, so Enter keeps doing the dialog's main thing
        Focusable = false;
        base.OnMouseLeftButtonDown(e);
        Focusable = true;
    }

    private static ControlTemplate BuildTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }
}

/// <summary>A dialog's text field: icon, hint while empty, and a colored outline with the keyboard in it or for a mistake.</summary>
public sealed class DialogField : Border
{
    private static readonly ControlTemplate BareTemplate = BuildBareTemplate();

    private readonly Control _input;
    private bool _error;

    /// <summary>The text box, or null for a password field.</summary>
    public TextBox Box => (TextBox)_input;
    public event Action? Changed;

    public DialogField(string hint, MaterialIconKind? icon = null, string text = "", int maxLength = 0, bool password = false, FrameworkElement? end = null)
    {
        if (password)
        {
            var box = new PasswordBox { Password = text, Template = BareTemplate };
            box.PasswordChanged += (_, _) => Changed?.Invoke();
            box.SetResourceReference(PasswordBox.CaretBrushProperty, "AccentBrush");
            _input = box;
        }
        else
        {
            var box = new TextBox { Text = text, MaxLength = maxLength };
            box.TextChanged += (_, _) => Changed?.Invoke();
            _input = box;
        }
        _input.FontSize = 13;
        _input.BorderThickness = new Thickness(0);
        _input.Background = Brushes.Transparent;
        _input.Padding = new Thickness(0);
        _input.VerticalContentAlignment = VerticalAlignment.Center;
        _input.FocusVisualStyle = null;
        _input.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        AutomationProperties.SetName(_input, hint);

        var placeholder = new TextBlock { Text = hint, FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        void ShowHint() => placeholder.Visibility = Value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed += ShowHint;
        ShowHint();

        var typing = new Grid();
        typing.Children.Add(placeholder);
        typing.Children.Add(_input);
        var row = new DockPanel();
        if (icon is { } kind)
        {
            var mark = UiKit.Icon(kind, 17);
            mark.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
        }
        if (end != null)
        {
            DockPanel.SetDock(end, Dock.Right);
            row.Children.Add(end);
        }
        row.Children.Add(typing);

        Child = row;
        Height = 38;
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(12, 0, end != null ? 6 : 12, 0);
        Cursor = Cursors.IBeam;
        SetResourceReference(BackgroundProperty, "InputBgBrush");
        MouseLeftButtonUp += (_, _) => _input.Focus();
        _input.IsKeyboardFocusWithinChanged += (_, _) => Paint();
        Paint();
    }

    /// <summary>What's typed in it, as it is.</summary>
    public string Value
    {
        get => _input is PasswordBox secret ? secret.Password : Box.Text;
        set
        {
            if (_input is PasswordBox secret) secret.Password = value;
            else Box.Text = value;
        }
    }

    public bool Error
    {
        get => _error;
        set
        {
            _error = value;
            Paint();
        }
    }

    /// <summary>Put the keyboard in the field with everything selected.</summary>
    public void FocusAll()
    {
        _input.Focus();
        if (_input is PasswordBox secret) secret.SelectAll();
        else Box.SelectAll();
    }

    private void Paint()
    {
        if (_error) SetResourceReference(BorderBrushProperty, "DangerRedBrush");
        else if (_input.IsKeyboardFocusWithin) BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x88));
        else SetResourceReference(BorderBrushProperty, "InputBorderBrush");
    }

    // WPF-UI's password box draws its own frame; this is only the text
    private static ControlTemplate BuildBareTemplate()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(FocusableProperty, false);
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        return new ControlTemplate(typeof(PasswordBox)) { VisualTree = host };
    }
}

/// <summary>The steps of a guide or wizard down the left side: done, current, still to come.</summary>
public sealed class StepRail : StackPanel
{
    private readonly IReadOnlyList<string> _names;
    private readonly Func<int, bool> _canOpen;
    private readonly Action<int> _open;

    public StepRail(IReadOnlyList<string> names, Func<int, bool> canOpen, Action<int> open)
    {
        _names = names;
        _canOpen = canOpen;
        _open = open;
        Width = 186;
    }

    public void Show(int current)
    {
        Children.Clear();
        for (int i = 0; i < _names.Count; i++) Children.Add(BuildRow(i, current));
    }

    private Border BuildRow(int step, int current)
    {
        var accent = ThemeManager.Accent;
        bool on = step == current, done = step < current, clickable = !on && _canOpen(step);
        var badge = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center };
        if (on) badge.Background = new SolidColorBrush(accent);
        else if (done) badge.Background = new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x2E));
        else badge.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        if (done) badge.Child = new MaterialIcon { Kind = MaterialIconKind.Check, Width = 14, Height = 14, Foreground = new SolidColorBrush(accent) };
        else
        {
            var number = new TextBlock { Text = (step + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (on) number.Foreground = new SolidColorBrush(DialogButton.InkOn(accent));
            else number.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            badge.Child = number;
        }
        DockPanel.SetDock(badge, Dock.Left);

        var name = new TextBlock { Text = _names[step], FontSize = 12.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, on ? "TextPrimaryBrush" : "TextSecBrush");
        var row = new DockPanel();
        row.Children.Add(badge);
        row.Children.Add(name);

        Brush idle = on ? new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x1E)) : Brushes.Transparent;
        var host = new Border { Child = row, Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(10), Background = idle };
        if (!clickable) return host;
        host.Cursor = Cursors.Hand;
        host.MouseEnter += (_, _) => host.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        host.MouseLeave += (_, _) => host.Background = idle;
        host.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _open(step);
        };
        return host;
    }
}
