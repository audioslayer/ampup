using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AmpUp.Core.Engine;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Matches each light to the screen by eye: the dialog shows a color, the light shows the same one, and
/// sliders bring the light closer. Changes are live; Cancel puts everything back.
/// </summary>
public sealed class MatchColorsDialog : DialogFrame
{
    /// <param name="Target">What <see cref="DreamSyncController.TestColor"/> calls the light.</param>
    public sealed record MatchLight(string Name, string Target, ILightColorMatch Match, RoomDeviceShape Shape);

    private sealed class Saved : ILightColorMatch
    {
        public int WhiteBalanceR { get; set; }
        public int WhiteBalanceG { get; set; }
        public int WhiteBalanceB { get; set; }
        public float ColorDepth { get; set; }
        public float DimCurve { get; set; }
    }

    private static readonly (string Name, string Hint)[] Steps =
    {
        ("White", "Move the sliders until the light is the same white as the box."),
        ("Color", "Move the slider until the light is the same orange as the box."),
        ("Dark", "Move the slider until the light looks as dim as the box."),
        ("Check", "Click a color. All lights show it, so you can compare them."),
    };
    private static readonly (string Name, Color Color)[] Swatches =
    {
        ("Red", Color.FromRgb(220, 40, 40)), ("Orange", Color.FromRgb(255, 128, 0)), ("Yellow", Color.FromRgb(240, 210, 40)), ("Green", Color.FromRgb(40, 170, 60)),
        ("Cyan", Color.FromRgb(40, 190, 210)), ("Blue", Color.FromRgb(40, 80, 220)), ("Purple", Color.FromRgb(140, 60, 210)), ("Skin", Color.FromRgb(224, 172, 140)),
    };

    private readonly IReadOnlyList<MatchLight> _lights;
    private readonly List<Saved> _before = new();
    private readonly double _saturationBefore;
    private readonly Action<DreamSyncController.TestColor> _show;
    private readonly Func<double> _saturation;
    private readonly Action<double> _setSaturation;
    private readonly System.Drawing.Rectangle _monitor;

    private readonly WrapPanel _tiles = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly SegmentedControl _steps = new() { SizeToText = true, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _box = new() { Height = 190, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _hint = Text("", 12.5, "TextPrimaryBrush");
    private readonly StackPanel _controls = new() { MinHeight = 84 };
    private readonly StackPanel _lightButtons = new() { Orientation = Orientation.Horizontal };
    private readonly DialogButton _back, _next;
    private int _light, _step;
    private int _swatch;
    private bool _saved;

    /// <param name="monitor">The screen that Screen Sync reads: the dialog opens there, so the box and the lights use the same screen.</param>
    public MatchColorsDialog(Window? owner, IReadOnlyList<MatchLight> lights, System.Drawing.Rectangle monitor,
        Action<DreamSyncController.TestColor> show, Func<double> saturation, Action<double> setSaturation)
        : base("Match colors", "Make each light look like your screen", MaterialIconKind.EyedropperVariant, 640)
    {
        SetOwner(owner);
        _lights = lights;
        _monitor = monitor;
        _show = show;
        _saturation = saturation;
        _setSaturation = setSaturation;
        _saturationBefore = saturation();
        foreach (var light in lights)
        {
            var copy = new Saved();
            LightColorMatch.Copy(light.Match, copy);
            _before.Add(copy);
        }

        AddHeaderItem(UiKit.HelpTip("Best in the light you normally play in, with nothing else shining on the wall.\n\n"
            + "Look at the glow on the wall, not into the light itself.", "Match colors"));
        _steps.AccentColor = ThemeManager.Accent;
        foreach (var step in Steps) _steps.AddSegment(step.Name);
        _steps.SelectedIndex = 0;
        _steps.SelectionChanged += (_, _) => GoTo(_steps.SelectedIndex);

        var body = new StackPanel();
        body.Children.Add(_tiles);
        body.Children.Add(_steps);
        body.Children.Add(_box);
        body.Children.Add(_hint);
        body.Children.Add(_controls);
        SetBody(body);

        var left = _lightButtons;
        left.Children.Add(UiKit.LinkRow(MaterialIconKind.Restore, "Reset light", false, ResetLight, "Back to how this light was before any matching"));
        if (lights.Count > 1)
            left.Children.Add(UiKit.LinkRow(MaterialIconKind.ContentCopy, "Copy to all", false, CopyToAll, "Use this light's settings for every light. Good for lights of the same kind."));
        SetFooterLeft(left);
        AddButton("Cancel", Cancel);
        _back = AddButton("Back", () => GoTo(_step - 1));
        _next = AddButton("Next", Accept, null, DialogButton.Look.Main);
        SourceInitialized += (_, _) => MoveToMonitor();
        GoTo(0);
    }

    /// <summary>In the middle of the screen that is synced, when the app is on another one.</summary>
    private void MoveToMonitor()
    {
        if (_monitor.Width < 1 || Owner == null || System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(Owner).Handle).Bounds == _monitor) return;
        var toDip = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var center = toDip.Transform(new Point(_monitor.X + _monitor.Width / 2.0, _monitor.Y + _monitor.Height / 2.0));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = center.X - Width / 2;
        Top = center.Y - 300;
    }

    // ── Steps ─────────────────────────────────────────────────────

    private bool Checking => _step == Steps.Length - 1;

    private void GoTo(int step)
    {
        _step = Math.Clamp(step, 0, Steps.Length - 1);
        _steps.SelectedIndex = _step;
        _hint.Text = Steps[_step].Hint;
        _back.IsEnabled = _step > 0;
        _lightButtons.Visibility = Checking ? Visibility.Collapsed : Visibility.Visible; // they're about one light
        FillTiles();
        FillControls();
        _next.Label = Checking ? "Done" : _step == Steps.Length - 2 && _light < _lights.Count - 1 ? "Next light" : "Next";
        ShowColor();
    }

    /// <summary>White, color and dark for one light, then the next light, then the check.</summary>
    protected override void Accept()
    {
        if (Checking)
        {
            _saved = true;
            CloseWith(true);
        }
        else if (_step == Steps.Length - 2 && _light < _lights.Count - 1)
        {
            _light++;
            GoTo(0);
        }
        else GoTo(_step + 1);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_saved)
        {
            for (int i = 0; i < _lights.Count; i++) LightColorMatch.Copy(_before[i], _lights[i].Match);
            _setSaturation(_saturationBefore);
        }
        base.OnClosed(e);
    }

    private void ShowColor()
    {
        var color = _step switch
        {
            0 => Colors.White,
            1 => Color.FromRgb(255, 128, 0),
            2 => Color.FromRgb(72, 72, 72),
            _ => Swatches[_swatch].Color,
        };
        _box.Background = new SolidColorBrush(color);
        _show(new DreamSyncController.TestColor((color.R, color.G, color.B), Checking ? null : _lights[_light].Target,
            Checking ? (float)_saturation() : 1f));
    }

    // ── Lights ────────────────────────────────────────────────────

    private void FillTiles()
    {
        _tiles.Children.Clear();
        for (int i = 0; i < _lights.Count; i++)
        {
            int index = i;
            bool on = !Checking && i == _light;
            var light = _lights[i];
            var picture = new RoomDevicePicture(light.Shape) { Width = 44, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
            var name = Text(light.Name, 12, on ? "TextPrimaryBrush" : "TextSecBrush", semibold: true);
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 130;
            name.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(picture);
            row.Children.Add(name);
            if (LightColorMatch.IsMatched(light.Match))
            {
                var tick = UiKit.Icon(MaterialIconKind.CheckCircle, 13, "AccentBrush");
                tick.Margin = new Thickness(6, 0, 0, 0);
                tick.ToolTip = "Matched";
                row.Children.Add(tick);
            }
            var tile = new Border
            {
                Child = row, Padding = new Thickness(8, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = light.Name,
            };
            tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, on ? "AccentBrush" : "CardBorderBrush");
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _light = index;
                GoTo(Checking ? 0 : _step);
            };
            _tiles.Children.Add(tile);
        }
    }

    private void ResetLight()
    {
        LightColorMatch.Reset(_lights[_light].Match);
        GoTo(_step);
    }

    private void CopyToAll()
    {
        foreach (var light in _lights)
            if (light != _lights[_light]) LightColorMatch.Copy(_lights[_light].Match, light.Match);
        GoTo(Steps.Length - 1);
    }

    // ── Controls ──────────────────────────────────────────────────

    private void FillControls()
    {
        _controls.Children.Clear();
        var match = _lights[_light].Match;
        switch (_step)
        {
            case 0:
                var (warmth, tint) = LightColorMatch.FindWhite(match.WhiteBalanceR, match.WhiteBalanceG, match.WhiteBalanceB);
                void SetWhite() => (match.WhiteBalanceR, match.WhiteBalanceG, match.WhiteBalanceB) = LightColorMatch.WhiteFor(warmth, tint);
                AddSlider("Cooler", "Warmer", -100, 100, warmth * 100, v => { warmth = v / 100; SetWhite(); });
                AddSlider("Greener", "Pinker", -100, 100, tint * 100, v => { tint = v / 100; SetWhite(); });
                break;
            case 1: // more depth = less green in the orange
                AddSlider("Redder", "Yellower", -LightColorMatch.MaxDepth * 100, -LightColorMatch.MinDepth * 100, -match.ColorDepth * 100, v => match.ColorDepth = (float)(-v / 100));
                break;
            case 2:
                AddSlider("Darker", "Brighter", -LightColorMatch.MaxDim * 100, -LightColorMatch.MinDim * 100, -match.DimCurve * 100, v => match.DimCurve = (float)(-v / 100));
                break;
            default:
                var swatches = new WrapPanel { Margin = new Thickness(0, 10, 0, 2) };
                for (int i = 0; i < Swatches.Length; i++)
                {
                    int index = i;
                    var swatch = new Border
                    {
                        Width = 40, Height = 28, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = Swatches[i].Name,
                        Background = new SolidColorBrush(Swatches[i].Color), BorderThickness = new Thickness(2),
                    };
                    swatch.SetResourceReference(Border.BorderBrushProperty, i == _swatch ? "TextPrimaryBrush" : "CardBorderBrush");
                    swatch.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        _swatch = index;
                        FillControls();
                        ShowColor();
                    };
                    swatches.Children.Add(swatch);
                }
                _controls.Children.Add(swatches);
                var label = Text("Saturation", 12, "TextSecBrush");
                var value = Text($"{_saturation():F1}×", 12, "AccentBrush", semibold: true);
                AddSlider(label, value, 50, 300, _saturation() * 100, v =>
                {
                    _setSaturation(v / 100);
                    value.Text = $"{v / 100:F1}×";
                }, "1.0× matches the screen. Higher makes the lights more colorful than it.");
                break;
        }
    }

    private void AddSlider(string low, string high, double min, double max, double current, Action<double> set)
        => AddSlider(Text(low, 12, "TextSecBrush"), Text(high, 12, "TextSecBrush"), min, max, current, set, null);

    private void AddSlider(TextBlock left, TextBlock right, double min, double max, double current, Action<double> set, string? tooltip)
    {
        var slider = new StyledSlider { Minimum = min, Maximum = max, Value = Math.Clamp(current, min, max), Height = 28, AccentColor = ThemeManager.Accent, ShowLabel = false };
        slider.ValueChanged += (_, _) =>
        {
            set(slider.Value);
            ShowColor();
        };
        left.Width = right.Width = 68;
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        right.TextAlignment = TextAlignment.Right;
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), ToolTip = tooltip };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(left);
        row.Children.Add(right);
        row.Children.Add(slider);
        _controls.Children.Add(row);
    }
}
