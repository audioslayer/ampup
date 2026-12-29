using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Models;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// What the Turn Up and N3 parts of the Mixer share: knob cards with a live level, and the fields in the panel.
/// </summary>
public partial class MixerView
{
    private sealed class KnobUi
    {
        public Border Card = null!, Track = null!, Fill = null!, Peak = null!;
        public TextBlock Name = null!, Percent = null!, Detail = null!;
        public Grid LevelRow = null!;
        public StackPanel Settings = null!;
        public double Volume, Level;
    }

    private readonly List<KnobStage> _knobStages = new();

    // ── Build ─────────────────────────────────────────────────────────

    /// <summary>Put the device on the stage, once its knobs exist.</summary>
    private void ShowKnobStage(KnobStage stage, KnobUi[] knobs, UIElement content)
    {
        foreach (var knob in knobs) stage.PanelBody.Children.Add(knob.Settings);
        stage.Selecting = () => { foreach (var other in _knobStages) if (other != stage) other.Close(); };
        stage.Clicked = idx => SelectKnob(stage, idx);
        stage.Show(content);
        if (_knobStages.Count == 0) KnobStage.HookPage(this, (ScrollViewer)Content, _knobStages);
        _knobStages.Add(stage);
    }

    private KnobStage? _targetStage; // the device clicked last

    /// <summary>Open a knob's settings and make sure the choices below it are in sight.</summary>
    private void SelectKnob(KnobStage stage, int idx)
    {
        _targetStage = stage;
        stage.Select(idx);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var page = (ScrollViewer)Content;
            double hidden = Targets.TranslatePoint(new Point(), page).Y - (page.ViewportHeight - 180);
            if (hidden > 0) page.ScrollToVerticalOffset(page.VerticalOffset + hidden);
        });
    }

    /// <summary>While a knob is open, list what it can control. Hidden otherwise, so the page starts with just the device.</summary>
    private void RefreshTargets()
    {
        if (_config == null || _tuStage?.Panel == null || _scStage?.Panel == null) return;
        bool n3 = StreamControllerMixerPanel.Visibility == Visibility.Visible && (TurnUpMixerContent.Visibility != Visibility.Visible || _targetStage == _scStage);
        var stage = n3 ? _scStage : _tuStage;
        bool opening = stage.Open && Targets.Visibility != Visibility.Visible;
        Targets.Visibility = stage.Open ? Visibility.Visible : Visibility.Collapsed;
        if (!stage.Open) return;
        if (opening) Targets.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        int idx = stage.Selected;
        Targets.Show((n3 ? _scTargetPickers : _targetPickers)[idx], (n3 ? _scKnobs : _tuKnobs)[idx].Name.Text, half: !n3, choice => TargetLevel(choice, n3, idx));
    }

    /// <summary>How loud or bright something a knob could control is now, or null if that can't be read.</summary>
    private double? TargetLevel(GridPicker.Choice choice, bool n3, int idx)
    {
        if (choice.Tag is not { Length: > 0 } target || target == "none") return null;
        if (choice.Selected) return n3 && !ScHasLevel(target) ? null : (n3 ? _scKnobs : _tuKnobs)[idx].Volume;
        if (target == "led_brightness") return _config?.LedBrightness / 100.0;
        // Lists, lights and other services would have to be asked first. "Focused app" is Amp Up itself right now,
        // and system sounds would open the audio device again every second.
        if (choice.Opens != null || _mixer == null || target.Contains(':') || target.Contains('_') || target is "any" or "system" or "monitor" or "govee" or "obs") return null;
        return _mixer.GetVolume(new KnobConfig { Idx = -1, Target = target }) is var volume and >= 0 ? volume : null;
    }

    private void BuildKnobCard(KnobStage stage, KnobUi ui, int idx, GridPicker picker)
    {
        picker.ShowSelectionOnly();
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
        ui.Card = stage.AddCard(idx, stack);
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

    private StackPanel MakeKnobApps(out WrapPanel list)
    {
        list = new WrapPanel();
        var apps = new StackPanel { Visibility = Visibility.Collapsed };
        apps.Children.Add(MakeSectionCard("Apps", list));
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
        return MakeSectionCard("Volume range", range, limits);
    }

    /// <summary>A name that only repeated the old target follows the new one.</summary>
    private static string NameAfterTargetChange(string label, string oldTarget, string newTarget)
    {
        label = label.Trim();
        return label.Length == 0 || label.Equals(FormatTargetName(oldTarget), StringComparison.OrdinalIgnoreCase)
                || label.Equals(LegacyTargetName(oldTarget), StringComparison.OrdinalIgnoreCase)
            ? FormatTargetName(newTarget) : label;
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

    /// <summary>Small line under the level. The apps of a group are named in the box above it.</summary>
    private static void SetKnobDetail(KnobUi ui, GridPicker picker, List<string>? apps, IEnumerable<string> settings)
    {
        bool missing = apps is { Count: 0 };
        var parts = missing ? new List<string> { "No apps chosen yet" }
            : settings.ToList();
        picker.TriggerNote = apps is { Count: > 0 } ? string.Join(", ", apps.Select(AppPathPicker.NameFor)) : null;
        ui.Detail.Text = string.Join(" \u00B7 ", parts);
        ui.Detail.ToolTip = ui.Detail.Text;
        if (missing) ui.Detail.Foreground = new SolidColorBrush(KnobStage.MissingColor);
        else ui.Detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
    }

    private static string? KnobRangeText(RangeSlider range)
    {
        int low = (int)range.LowerValue, high = (int)range.UpperValue;
        return low > 0 || high < 100 ? $"{low}\u2013{high}%" : null;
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
