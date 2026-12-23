using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AmpUp.Controls;
using AmpUp.Core.Models;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// What the Turn Up and N3 parts of the Mixer share: a lit stage with the device on it, a card per
/// knob (name, what it controls, live level) and a panel with the knob's other settings, which
/// slides in when a knob is clicked.
/// </summary>
public partial class MixerView
{
    private const double KnobPanelWidth = 404, KnobPanelScale = 0.9;
    private const double KnobStageShrinkMinWidth = 1000; // below this the panel covers the device instead of moving it over
    private static readonly Color KnobMissingColor = Color.FromRgb(0xFF, 0x9E, 0x55);

    private sealed class KnobUi
    {
        public Border Card = null!, Track = null!, Fill = null!, Peak = null!;
        public TextBlock Name = null!, Percent = null!, Detail = null!;
        public Grid LevelRow = null!;
        public StackPanel Settings = null!;
        public double Volume, Level;
        public bool Hover;
    }

    private sealed class KnobStage
    {
        public Grid Root = null!;
        public readonly Grid Area = new();
        public readonly RadialGradientBrush Glow = new() { RadiusX = 0.55, RadiusY = 0.75, Center = new Point(0.5, 0.35), GradientOrigin = new Point(0.5, 0.35) };
        public KnobUi[] Knobs = null!;
        /// <summary>The part whose width follows the room that's left.</summary>
        public FrameworkElement Sized = null!;
        public Border Panel = null!;
        public ScrollViewer PanelScroll = null!;
        public TextBlock PanelTag = null!;
        public int Selected;
        public bool Open;
        public Action Refresh = null!;
        public Action<bool> Layout = null!;
        /// <summary>Highlight a knob on the drawing: index, selected, hovered.</summary>
        public Action<int, bool, bool> PaintDevice = null!;
    }

    private readonly List<KnobStage> _knobStages = new();

    // ── Build ─────────────────────────────────────────────────────────

    /// <summary>Put the device and its cards on the stage. Knobs and Sized must be set.</summary>
    private void BuildKnobStage(KnobStage stage, UIElement content)
    {
        stage.Area.Children.Add(new Rectangle { Fill = stage.Glow, IsHitTestVisible = false });
        stage.Area.Children.Add(content);
        stage.Root.Children.Add(ButtonsView.NewBlueprintCard(stage.Area));
        stage.Panel = BuildKnobPanel(stage);
        stage.Root.Children.Add(stage.Panel);
        stage.Root.SizeChanged += (_, e) => { if (e.WidthChanged) stage.Layout(false); };
        PaintKnobAccent(stage);

        if (_knobStages.Count == 0)
        {
            // Click an empty spot or press Esc to put the panel away.
            var page = (ScrollViewer)Content;
            page.Background ??= Brushes.Transparent;
            page.MouseLeftButtonUp += (_, _) => CloseKnobPanels();
            page.SizeChanged += (_, _) => { foreach (var s in _knobStages) s.Layout(false); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && CloseKnobPanels()) e.Handled = true; };
        }
        _knobStages.Add(stage);
    }

    /// <summary>Hovering or clicking a knob on the drawing acts on its card, and the other way around.</summary>
    private void HookKnob(KnobStage stage, int idx, UIElement hit)
    {
        hit.MouseEnter += (_, _) => { stage.Knobs[idx].Hover = true; PaintKnob(stage, idx); };
        hit.MouseLeave += (_, _) => { stage.Knobs[idx].Hover = false; PaintKnob(stage, idx); };
        hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectKnob(stage, idx); };
    }

    private void BuildKnobCard(KnobStage stage, int idx, GridPicker picker)
    {
        var ui = stage.Knobs[idx];
        ui.Name = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(6, 1, 6, 8) };
        ui.Name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        // Volume, with the sound playing right now as a lighter bar inside it.
        ui.Fill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        ui.Peak = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)) };
        var bars = new Grid();
        bars.Children.Add(ui.Fill);
        bars.Children.Add(ui.Peak);
        ui.Track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Child = bars, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Volume, and the sound playing right now" };
        ui.Track.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        ui.Percent = new TextBlock { Text = "0%", FontSize = 14, FontWeight = FontWeights.Bold, MinWidth = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var level = ui.LevelRow = new Grid { Margin = new Thickness(8, 3, 8, 4) };
        level.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        level.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        level.Children.Add(ui.Track);
        Grid.SetColumn(ui.Percent, 1);
        level.Children.Add(ui.Percent);

        ui.Detail = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 2) };

        var stack = new StackPanel();
        stack.Children.Add(ui.Name);
        stack.Children.Add(picker);
        stack.Children.Add(level);
        stack.Children.Add(ui.Detail);
        ui.Card = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(6, 9, 6, 7),
            Margin = new Thickness(5, 0, 5, 0), Child = stack, Cursor = Cursors.Hand,
        };
        ui.Card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        HookKnob(stage, idx, ui.Card);
    }

    /// <summary>The knob's name at the top of the panel, click to edit.</summary>
    private static Grid MakeKnobNameRow(out TextBox name)
    {
        var box = new TextBox
        {
            FontSize = 16, FontWeight = FontWeights.Bold, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(4, 3, 28, 3), MaxLength = 20,
            Cursor = Cursors.IBeam, ToolTip = "Click to rename",
        };
        box.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        box.SetResourceReference(TextBox.CaretBrushProperty, "AccentBrush");
        box.GotFocus += (_, _) => box.SelectAll();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
        var pencil = UiKit.Icon(MaterialIconKind.PencilOutline, 14);
        pencil.HorizontalAlignment = HorizontalAlignment.Right;
        pencil.VerticalAlignment = VerticalAlignment.Center;
        pencil.Margin = new Thickness(0, 0, 8, 0);
        pencil.IsHitTestVisible = false;
        var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(box);
        row.Children.Add(pencil);
        name = box;
        return row;
    }

    private StackPanel MakeKnobApps(bool streamController, int idx, out WrapPanel list)
    {
        var apps = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        apps.Children.Add(MakeAppGroupHeader(streamController, idx));
        list = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        apps.Children.Add(list);
        return apps;
    }

    private Border MakeKnobRange(Action save, out RangeSlider slider)
    {
        var range = new RangeSlider { Minimum = 0, Maximum = 100, LowerValue = 0, UpperValue = 100, Height = 28, ToolTip = "The lowest and highest volume this knob can reach" };
        var min = new TextBlock { Text = "0%", FontSize = 12 };
        min.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var max = new TextBlock { Text = "100%", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        max.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        range.LowerValueChanged += (_, _) => { min.Text = $"{(int)range.LowerValue}%"; if (!_loading) save(); };
        range.UpperValueChanged += (_, _) => { max.Text = $"{(int)range.UpperValue}%"; if (!_loading) save(); };
        var limits = new Grid();
        limits.Children.Add(min);
        limits.Children.Add(max);
        slider = range;
        return MakeSectionCard("VOLUME RANGE", range, limits);
    }

    /// <summary>A name that only repeated the old target follows the new one.</summary>
    private static string NameAfterTargetChange(string label, string oldTarget, string newTarget)
    {
        label = label.Trim();
        return label.Length == 0 || label.Equals(FormatTargetName(oldTarget), StringComparison.OrdinalIgnoreCase)
                || label.Equals(LegacyTargetName(oldTarget), StringComparison.OrdinalIgnoreCase)
            ? FormatTargetName(newTarget) : label;
    }

    private Border BuildKnobPanel(KnobStage stage)
    {
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8) };
        stage.PanelTag = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        stage.PanelTag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        head.Children.Add(stage.PanelTag);
        var done = ButtonsView.BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, () => CloseKnobPanel(stage), out _);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.ToolTip = "Close this panel. Changes are already saved.";
        head.Children.Add(done);

        var body = new StackPanel { Margin = new Thickness(16, 4, 12, 4) };
        foreach (var knob in stage.Knobs) body.Children.Add(knob.Settings);
        stage.PanelScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body, Margin = new Thickness(0, 0, 4, 8) };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(stage.PanelScroll, 1);
        layout.Children.Add(stage.PanelScroll);
        var panel = new Border
        {
            Width = KnobPanelWidth, LayoutTransform = new ScaleTransform(KnobPanelScale, KnobPanelScale), HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Child = layout, Visibility = Visibility.Collapsed,
            RenderTransform = new TranslateTransform(),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return panel;
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>Room the open panel takes from the device.</summary>
    private static double KnobPanelRoom(KnobStage stage) =>
        stage.Open && stage.Root.ActualWidth >= KnobStageShrinkMinWidth ? KnobPanelWidth * KnobPanelScale + 8 : 0;

    private static void MoveKnobStage(KnobStage stage, double width, bool animate)
    {
        double from = stage.Sized.ActualWidth;
        var margin = new Thickness(0, 0, KnobPanelRoom(stage), 0);
        var fromMargin = stage.Area.Margin;
        stage.Sized.BeginAnimation(WidthProperty, null);
        stage.Area.BeginAnimation(MarginProperty, null);
        stage.Sized.Width = width;
        stage.Area.Margin = margin;
        if (!animate || from < 1) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(200);
        stage.Sized.BeginAnimation(WidthProperty, new DoubleAnimation(from, width, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        stage.Area.BeginAnimation(MarginProperty, new ThicknessAnimation(fromMargin, margin, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // ── Selection and panel ───────────────────────────────────────────

    private void SelectKnob(KnobStage stage, int idx)
    {
        Keyboard.ClearFocus(); // saves a name still being typed
        foreach (var other in _knobStages) if (other != stage) CloseKnobPanel(other);
        bool changed = idx != stage.Selected, opening = !stage.Open;
        stage.Selected = idx;
        stage.Open = true;
        stage.Refresh();
        if (opening)
        {
            stage.Panel.Visibility = Visibility.Visible;
            stage.Panel.IsHitTestVisible = true;
            stage.PanelScroll.ScrollToTop();
            SlideKnobPanel(stage, 70, 0, 0, 1, 180, EasingMode.EaseOut);
            stage.Layout(true);
        }
        else if (changed)
        {
            stage.PanelScroll.ScrollToTop();
            stage.PanelScroll.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(160)));
        }
    }

    private bool CloseKnobPanels()
    {
        bool any = false;
        foreach (var stage in _knobStages)
        {
            any |= stage.Open;
            CloseKnobPanel(stage);
        }
        return any;
    }

    private void CloseKnobPanel(KnobStage stage)
    {
        if (!stage.Open) return;
        Keyboard.ClearFocus();
        stage.Open = false;
        stage.Panel.IsHitTestVisible = false;
        SlideKnobPanel(stage, 0, 50, 1, 0, 130, EasingMode.EaseIn).Completed += (_, _) => { if (!stage.Open) stage.Panel.Visibility = Visibility.Collapsed; };
        stage.Layout(true);
        stage.Refresh();
    }

    private static AnimationClock SlideKnobPanel(KnobStage stage, double fromX, double toX, double from, double to, int ms, EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        var time = TimeSpan.FromMilliseconds(ms);
        ((TranslateTransform)stage.Panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, toX, time) { EasingFunction = ease });
        var fade = new DoubleAnimation(from, to, time) { EasingFunction = ease }.CreateClock();
        stage.Panel.ApplyAnimationClock(OpacityProperty, fade);
        return fade;
    }

    // ── Paint ─────────────────────────────────────────────────────────

    /// <summary>Bring cards and panels in line with the settings. Called on load and after every save.</summary>
    private void RefreshKnobStages()
    {
        foreach (var stage in _knobStages) stage.Refresh();
    }

    /// <summary>The apps a knob controls, or null when it isn't set to an app group.</summary>
    private List<string>? KnobApps(string target, KnobConfig? knob) =>
        target != "apps" ? null
        : AppGroupSync.Find(_config!, knob?.AppGroup ?? "")?.Apps ?? knob?.Apps ?? new List<string>();

    /// <summary>Small line under the level: the apps, then the other settings.</summary>
    private static void SetKnobDetail(KnobUi ui, List<string>? apps, IEnumerable<string> settings)
    {
        bool missing = apps is { Count: 0 };
        var parts = missing ? new List<string> { "No apps chosen yet" }
            : (apps == null ? Enumerable.Empty<string>() : new[] { string.Join(", ", apps.Select(AppPathPicker.NameFor)) }).Concat(settings).ToList();
        ui.Detail.Text = string.Join(" \u00B7 ", parts);
        ui.Detail.ToolTip = ui.Detail.Text;
        if (missing) ui.Detail.Foreground = new SolidColorBrush(KnobMissingColor);
        else ui.Detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
    }

    private static string? KnobRangeText(RangeSlider range)
    {
        int low = (int)range.LowerValue, high = (int)range.UpperValue;
        return low > 0 || high < 100 ? $"{low}\u2013{high}%" : null;
    }

    private static void PaintKnob(KnobStage stage, int idx)
    {
        var ui = stage.Knobs[idx];
        var a = ThemeManager.Accent;
        bool selected = stage.Open && idx == stage.Selected;
        if (selected || ui.Hover) ui.Card.BorderBrush = new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x88));
        else ui.Card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        stage.PaintDevice(idx, selected, ui.Hover);
    }

    private static void PaintKnobAccent(KnobStage stage)
    {
        var a = ThemeManager.Accent;
        stage.Glow.GradientStops = new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x4C), 0), new(ThemeManager.WithAlpha(a, 0x28), 0.45),
            new(ThemeManager.WithAlpha(a, 0x0A), 0.8), new(ThemeManager.WithAlpha(a, 0), 1),
        };
        for (int i = 0; i < stage.Knobs.Length; i++) PaintKnob(stage, i);
    }

    private static void SetKnobColor(KnobUi ui, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        ui.Fill.Background = brush;
        ui.Percent.Foreground = brush;
    }

    private static void SetKnobLevel(KnobUi ui, double volume, double peak, string percent)
    {
        ui.Volume += (Math.Clamp(volume, 0, 1) - ui.Volume) * 0.5; // glide, like the knob itself
        ui.Level = Math.Max(peak, ui.Level - 0.07);
        double width = ui.Track.ActualWidth;
        ui.Fill.Width = width * ui.Volume;
        ui.Peak.Width = width * ui.Volume * Math.Clamp(ui.Level, 0, 1);
        ui.Percent.Text = percent;
    }
}
