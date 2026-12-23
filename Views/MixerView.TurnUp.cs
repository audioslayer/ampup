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
/// The Turn Up part of the Mixer, in the same style as the Buttons page: the device with its real
/// lights and knob positions, a card under each knob with what it controls and its live level, and
/// a panel with the rest of the knob's settings, which slides in on click.
/// </summary>
public partial class MixerView
{
    private const double TuPanelWidth = 404, TuPanelScale = 0.9;
    private const double TuShrinkMinWidth = 1000; // below this the panel covers the device instead of shrinking it
    private static readonly Color TuMissingColor = Color.FromRgb(0xFF, 0x9E, 0x55);

    private sealed class TuKnobUi
    {
        public Border Card = null!, Track = null!, Fill = null!, Peak = null!;
        public TextBlock Name = null!, Percent = null!, Detail = null!;
        public StackPanel Settings = null!;
        public double Volume, Level;
        public bool Hover;
    }

    private readonly TuKnobUi[] _tuKnobs = new TuKnobUi[5];
    private readonly TurnUpDeviceDrawing _tuDevice = new();
    private readonly RadialGradientBrush _tuGlow = new() { RadiusX = 0.55, RadiusY = 0.75, Center = new Point(0.5, 0.35), GradientOrigin = new Point(0.5, 0.35) };
    private readonly Grid _tuArea = new(), _tuCards = new();
    private readonly StackPanel _tuHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private Border _tuPanel = null!;
    private ScrollViewer _tuPanelScroll = null!;
    private TextBlock _tuPanelTag = null!;
    private int _tuKnob;
    private bool _tuPanelOpen;

    // ── Build ─────────────────────────────────────────────────────────

    private void BuildChannelControls()
    {
        for (int i = 0; i < 5; i++)
        {
            int idx = i;
            var ui = _tuKnobs[i] = new TuKnobUi();
            BuildTuSettings(idx, ui);
            BuildTuCard(idx, ui);
            _tuCards.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(ui.Card, i);
            _tuCards.Children.Add(ui.Card);

            var column = _tuDevice.Columns[i];
            column.KeyIcon.Visibility = Visibility.Collapsed; // buttons have their own page
            foreach (var hit in new[] { column.KnobHit, column.KeyHit })
            {
                hit.MouseEnter += (_, _) => SetTuHover(idx, true);
                hit.MouseLeave += (_, _) => SetTuHover(idx, false);
                hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuKnob(idx); };
            }
        }
        _tuDevice.WireFromKnobs();

        _tuHost.Children.Add(new Viewbox { Child = _tuDevice, Stretch = Stretch.Uniform });
        _tuHost.Children.Add(_tuCards);
        _tuArea.Children.Add(new Rectangle { Fill = _tuGlow, IsHitTestVisible = false });
        _tuArea.Children.Add(_tuHost);
        TurnUpStage.Children.Add(ButtonsView.NewBlueprintCard(_tuArea));
        _tuPanel = BuildTuPanel();
        TurnUpStage.Children.Add(_tuPanel);
        PaintTuAccent();

        // Click an empty spot or press Esc to put the panel away.
        var page = (ScrollViewer)Content;
        page.Background ??= Brushes.Transparent;
        page.MouseLeftButtonUp += (_, _) => CloseTuPanel();
        page.SizeChanged += (_, _) => LayoutTuStage(animate: false);
        TurnUpStage.SizeChanged += (_, e) => { if (e.WidthChanged) LayoutTuStage(animate: false); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !_tuPanelOpen) return;
            CloseTuPanel();
            e.Handled = true;
        };
    }

    private void BuildTuCard(int idx, TuKnobUi ui)
    {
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
        var level = new Grid { Margin = new Thickness(8, 3, 8, 4) };
        level.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        level.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        level.Children.Add(ui.Track);
        Grid.SetColumn(ui.Percent, 1);
        level.Children.Add(ui.Percent);

        ui.Detail = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 2) };

        var stack = new StackPanel();
        stack.Children.Add(ui.Name);
        stack.Children.Add(_targetPickers[idx]);
        stack.Children.Add(level);
        stack.Children.Add(ui.Detail);
        ui.Card = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(6, 9, 6, 7),
            Margin = new Thickness(5, 0, 5, 0), Child = stack, Cursor = Cursors.Hand,
        };
        ui.Card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        ui.Card.MouseEnter += (_, _) => SetTuHover(idx, true);
        ui.Card.MouseLeave += (_, _) => SetTuHover(idx, false);
        ui.Card.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuKnob(idx); };
    }

    /// <summary>The knob's fields: the target picker for its card, the rest for the panel.</summary>
    private void BuildTuSettings(int idx, TuKnobUi ui)
    {
        ui.Settings = new StackPanel { Visibility = Visibility.Collapsed };

        var name = new TextBox
        {
            Text = $"Knob {idx + 1}", FontSize = 16, FontWeight = FontWeights.Bold, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(4, 3, 28, 3), MaxLength = 20,
            Cursor = Cursors.IBeam, ToolTip = "Click to rename",
        };
        name.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        name.SetResourceReference(TextBox.CaretBrushProperty, "AccentBrush");
        name.GotFocus += (_, _) => name.SelectAll();
        name.LostFocus += (_, _) => { if (!_loading) QueueSave(); };
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
        _channelLabels[idx] = name;
        var pencil = UiKit.Icon(MaterialIconKind.PencilOutline, 14);
        pencil.HorizontalAlignment = HorizontalAlignment.Right;
        pencil.VerticalAlignment = VerticalAlignment.Center;
        pencil.Margin = new Thickness(0, 0, 8, 0);
        pencil.IsHitTestVisible = false;
        var names = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        names.Children.Add(name);
        names.Children.Add(pencil);
        ui.Settings.Children.Add(names);

        var picker = new GridPicker
        {
            Margin = new Thickness(0, 0, 0, 6), ToolTip = "What this knob controls", BorderThickness = new Thickness(0),
            Tag = new TextBlock(), // SelectTarget writes the target's name here
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            string target = GetSelectedTarget(picker);
            // A name that only repeated the old target follows the new one.
            string old = _config?.Knobs.FirstOrDefault(k => k.Idx == idx)?.Target ?? "";
            string label = name.Text.Trim();
            if (label.Length == 0 || label.Equals(FormatTargetName(old), StringComparison.OrdinalIgnoreCase)
                || label.Equals(LegacyTargetName(old), StringComparison.OrdinalIgnoreCase))
                name.Text = FormatTargetName(target);
            UpdatePickerVisibility(idx, target);
            QueueSave();
            if (target == "apps" || _tuPanelOpen) SelectTuKnob(idx); // the apps are chosen in the panel
        };
        _targetPickers[idx] = picker;

        var apps = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        apps.Children.Add(MakeAppGroupHeader(false, idx));
        _appsListPanels[idx] = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        apps.Children.Add(_appsListPanels[idx]);
        _appsPanels[idx] = apps;
        ui.Settings.Children.Add(apps);

        var curve = new CurvePickerControl
        {
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Linear: even response. Log: more sensitive at low volumes. Exp: more sensitive at high volumes",
        };
        curve.SelectionChanged += (_, _) => { if (!_loading) QueueSave(); };
        _curvePickers[idx] = curve;
        ui.Settings.Children.Add(MakeSectionCard("CURVE", curve));

        var range = new RangeSlider { Minimum = 0, Maximum = 100, LowerValue = 0, UpperValue = 100, Height = 28, ToolTip = "The lowest and highest volume this knob can reach" };
        var min = new TextBlock { Text = "0%", FontSize = 12 };
        min.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var max = new TextBlock { Text = "100%", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        max.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        range.LowerValueChanged += (_, _) => { min.Text = $"{(int)range.LowerValue}%"; if (!_loading) QueueSave(); };
        range.UpperValueChanged += (_, _) => { max.Text = $"{(int)range.UpperValue}%"; if (!_loading) QueueSave(); };
        _rangeSliders[idx] = range;
        var limits = new Grid();
        limits.Children.Add(min);
        limits.Children.Add(max);
        ui.Settings.Children.Add(MakeSectionCard("VOLUME RANGE", range, limits));
    }

    private Border BuildTuPanel()
    {
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8) };
        _tuPanelTag = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _tuPanelTag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        head.Children.Add(_tuPanelTag);
        var done = ButtonsView.BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, CloseTuPanel, out _);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.ToolTip = "Close this panel. Changes are already saved.";
        head.Children.Add(done);

        var body = new StackPanel { Margin = new Thickness(16, 4, 12, 4) };
        foreach (var knob in _tuKnobs) body.Children.Add(knob.Settings);
        _tuPanelScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body, Margin = new Thickness(0, 0, 4, 8) };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(_tuPanelScroll, 1);
        layout.Children.Add(_tuPanelScroll);
        var panel = new Border
        {
            Width = TuPanelWidth, LayoutTransform = new ScaleTransform(TuPanelScale, TuPanelScale), HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Child = layout, Visibility = Visibility.Collapsed,
            RenderTransform = new TranslateTransform(),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return panel;
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>
    /// The device gets the page's width, up to a share of its height so Smart Mix stays in reach.
    /// The stage keeps its height when the panel opens; only the device moves over.
    /// </summary>
    private void LayoutTuStage(bool animate)
    {
        double full = TurnUpStage.ActualWidth, page = ((ScrollViewer)Content).ActualHeight;
        if (full < 1 || page < 1) return;
        double Width(double room) => Math.Max(200, Math.Min(room, Math.Clamp(page * 0.35, 180, 340) * TurnUpDeviceDrawing.DrawingWidth / TurnUpDeviceDrawing.DrawingHeight));

        double closed = Width(full - 36);
        _tuCards.Measure(new Size(closed, double.PositiveInfinity));
        TurnUpStage.Height = Math.Max(400, closed * TurnUpDeviceDrawing.DrawingHeight / TurnUpDeviceDrawing.DrawingWidth + _tuCards.DesiredSize.Height + 40);

        double right = _tuPanelOpen && full >= TuShrinkMinWidth ? TuPanelWidth * TuPanelScale + 8 : 0;
        double width = Width(full - right - 36), from = _tuHost.ActualWidth;
        var margin = new Thickness(0, 0, right, 0);
        var fromMargin = _tuArea.Margin;
        _tuHost.BeginAnimation(WidthProperty, null);
        _tuArea.BeginAnimation(MarginProperty, null);
        _tuHost.Width = width;
        _tuArea.Margin = margin;
        if (!animate || from < 1) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(200);
        _tuHost.BeginAnimation(WidthProperty, new DoubleAnimation(from, width, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        _tuArea.BeginAnimation(MarginProperty, new ThicknessAnimation(fromMargin, margin, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // ── Selection and panel ───────────────────────────────────────────

    private void SelectTuKnob(int idx)
    {
        Keyboard.ClearFocus(); // saves a name still being typed
        bool changed = idx != _tuKnob;
        _tuKnob = idx;
        bool opening = !_tuPanelOpen;
        _tuPanelOpen = true;
        RefreshTurnUpKnobs();
        if (opening)
        {
            _tuPanel.Visibility = Visibility.Visible;
            _tuPanel.IsHitTestVisible = true;
            _tuPanelScroll.ScrollToTop();
            SlideTuPanel(70, 0, 0, 1, 180, EasingMode.EaseOut);
            LayoutTuStage(animate: true);
        }
        else if (changed)
        {
            _tuPanelScroll.ScrollToTop();
            _tuPanelScroll.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(160)));
        }
    }

    private void CloseTuPanel()
    {
        if (!_tuPanelOpen) return;
        Keyboard.ClearFocus();
        _tuPanelOpen = false;
        _tuPanel.IsHitTestVisible = false;
        SlideTuPanel(0, 50, 1, 0, 130, EasingMode.EaseIn).Completed += (_, _) => { if (!_tuPanelOpen) _tuPanel.Visibility = Visibility.Collapsed; };
        LayoutTuStage(animate: true);
        RefreshTurnUpKnobs();
    }

    private AnimationClock SlideTuPanel(double fromX, double toX, double from, double to, int ms, EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        var time = TimeSpan.FromMilliseconds(ms);
        ((TranslateTransform)_tuPanel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, toX, time) { EasingFunction = ease });
        var fade = new DoubleAnimation(from, to, time) { EasingFunction = ease }.CreateClock();
        _tuPanel.ApplyAnimationClock(OpacityProperty, fade);
        return fade;
    }

    private void SetTuHover(int idx, bool on)
    {
        _tuKnobs[idx].Hover = on;
        PaintTuKnob(idx);
    }

    // ── Refresh ───────────────────────────────────────────────────────

    /// <summary>Bring the cards and panel in line with the fields. Called on load, selection and after every save.</summary>
    private void RefreshTurnUpKnobs()
    {
        _tuDevice.Config = _config;
        _tuPanelTag.Text = $"Knob {_tuKnob + 1}";
        for (int i = 0; i < 5; i++)
        {
            var ui = _tuKnobs[i];
            ui.Name.Text = string.IsNullOrWhiteSpace(_channelLabels[i].Text) ? $"Knob {i + 1}" : _channelLabels[i].Text;
            ui.Settings.Visibility = i == _tuKnob ? Visibility.Visible : Visibility.Collapsed;

            var parts = new List<string>();
            var knob = _config?.Knobs.FirstOrDefault(k => k.Idx == i);
            bool noApps = false;
            if (GetSelectedTarget(_targetPickers[i]) == "apps")
            {
                var apps = AppGroupSync.Find(_config!, knob?.AppGroup ?? "")?.Apps ?? knob?.Apps ?? new List<string>();
                noApps = apps.Count == 0;
                parts.Add(noApps ? "No apps chosen yet" : string.Join(", ", apps.Select(AppPathPicker.NameFor)));
            }
            if (!noApps)
            {
                int low = (int)_rangeSliders[i].LowerValue, high = (int)_rangeSliders[i].UpperValue;
                if (low > 0 || high < 100) parts.Add($"{low}\u2013{high}%");
                parts.Add(_curvePickers[i].SelectedTag switch
                {
                    ResponseCurve.Logarithmic => "Log curve",
                    ResponseCurve.Exponential => "Exp curve",
                    ResponseCurve.Exponential2 => "Exp\u00B2 curve",
                    _ => "Linear curve",
                });
            }
            ui.Detail.Text = string.Join(" \u00B7 ", parts);
            ui.Detail.ToolTip = ui.Detail.Text;
            if (noApps) ui.Detail.Foreground = new SolidColorBrush(TuMissingColor);
            else ui.Detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            PaintTuKnob(i);
        }
    }

    private void PaintTuKnob(int idx)
    {
        var ui = _tuKnobs[idx];
        var a = ThemeManager.Accent;
        bool selected = _tuPanelOpen && idx == _tuKnob, lit = selected || ui.Hover;
        if (lit) ui.Card.BorderBrush = new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x88));
        else ui.Card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        _tuDevice.PaintKnob(idx, selected, ui.Hover);
    }

    private void PaintTuAccent()
    {
        var a = ThemeManager.Accent;
        _tuGlow.GradientStops = new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x4C), 0), new(ThemeManager.WithAlpha(a, 0x28), 0.45),
            new(ThemeManager.WithAlpha(a, 0x0A), 0.8), new(ThemeManager.WithAlpha(a, 0), 1),
        };
        for (int i = 0; i < 5; i++) PaintTuKnob(i);
    }

    /// <summary>Tint a knob's level in its light color.</summary>
    private void SetTuColor(int idx, Color color)
    {
        _displayedColors[idx] = color;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _tuKnobs[idx].Fill.Background = brush;
        _tuKnobs[idx].Percent.Foreground = brush;
    }

    private void SetTuLevel(int idx, double volume, double peak, int percent)
    {
        var ui = _tuKnobs[idx];
        ui.Volume += (Math.Clamp(volume, 0, 1) - ui.Volume) * 0.5; // glide, like the knob itself
        ui.Level = Math.Max(peak, ui.Level - 0.07);
        double width = ui.Track.ActualWidth;
        ui.Fill.Width = width * ui.Volume;
        ui.Peak.Width = width * ui.Volume * Math.Clamp(ui.Level, 0, 1);
        ui.Percent.Text = $"{percent}%";
    }
}
