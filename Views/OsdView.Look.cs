using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>The look of every Quick Wheel: presets as small wheels, then size, color, ring and animation.</summary>
public partial class OsdView
{
    /// <summary>A complete wheel look, shown as a tile with a mini wheel drawn in that style.</summary>
    private sealed record WheelPreset(string Name, int Scale, int Bg, string Colors, string Ring, string Gap,
        int Glow, string Highlight, string Center, string Animation)
    {
        public bool Matches(OsdConfig o) =>
            o.Scale == Scale && o.BackgroundOpacity == Bg && o.WheelLook.SegmentColors == Colors
            && o.WheelLook.RingThickness == Ring && o.WheelLook.SegmentGap == Gap && o.WheelLook.Glow == Glow
            && o.WheelLook.Highlight == Highlight && o.WheelLook.CenterInfo == Center && o.WheelLook.Animation == Animation;

        /// <summary>Copy this look onto a config. The Color pick is left alone.</summary>
        public void ApplyTo(OsdConfig o)
        {
            o.Scale = Scale;
            o.BackgroundOpacity = Bg;
            o.WheelLook = new QuickWheelLook
            {
                SegmentColors = Colors, RingThickness = Ring, SegmentGap = Gap, Glow = Glow,
                Highlight = Highlight, CenterInfo = Center, Animation = Animation,
            };
        }
    }

    private static readonly WheelPreset[] WheelPresets =
    {
        new("Classic", 100, 100, "Item", "Normal", "Small", 100, "Fill", "Full", "Fade"),
        new("Neon", 100, 90, "Rainbow", "Thick", "Small", 180, "Fill", "Full", "Pop"),
        new("Minimal", 90, 70, "Accent", "Thin", "Wide", 0, "Outline", "Simple", "Fade"),
        new("Glass", 100, 40, "Item", "Normal", "Small", 60, "Outline", "Full", "Fade"),
        new("Compact", 75, 100, "Item", "Normal", "Small", 100, "Fill", "Simple", "Fade"),
        new("Bold", 125, 100, "Item", "Thick", "None", 140, "Fill", "Icon", "Spin"),
    };

    private static readonly (string Name, string Hex)[] LookColors =
    {
        ("Green", "#00E676"), ("Cyan", "#00E5FF"), ("Blue", "#448AFF"), ("Purple", "#B388FF"), ("Pink", "#FF4081"),
        ("Red", "#FF5252"), ("Orange", "#FF9100"), ("Yellow", "#FFD740"), ("White", "#F5F5F5"),
    };

    private readonly System.Windows.Controls.Primitives.UniformGrid _presetTiles = TileGrid(104, 6);
    private StyledSlider _sldLookScale = null!, _sldLookBg = null!, _sldLookGlow = null!;
    private TextBlock _lblLookScale = null!, _lblLookBg = null!, _lblLookGlow = null!;
    private readonly WrapPanel _lookSwatches = new() { Margin = new Thickness(4, 0, 0, 6) };
    private SegmentedControl _segColors = null!, _segRing = null!, _segGap = null!, _segHighlight = null!,
        _segCenter = null!, _segAnim = null!;

    private void BuildLookPart()
    {
        SegmentedControl NewSeg(Action<QuickWheelLook, string> set, params (string Value, string Text)[] options)
        {
            // Fixed width per segment so they come out even (star columns shrink-wrap when left-aligned)
            var seg = new SegmentedControl { HorizontalAlignment = HorizontalAlignment.Left, AccentColor = ThemeManager.Accent, Width = options.Length * (options.Any(o => o.Text.Length > 9) ? 100 : 84) };
            foreach (var (value, text) in options) seg.AddSegment(text, value);
            seg.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null || seg.SelectedTag is not string v) return;
                set(_config.Osd.WheelLook, v);
                LookChanged();
                if (seg == _segAnim) _halo.PlayIntro();
            };
            return seg;
        }

        _lookPart.Children.Add(Section("Look of every wheel",
            "Changes how every Quick Wheel looks. The volume, profile and device overlays are not affected.\n\n" +
            "Start from a preset, then fine-tune. The wheel on the left changes along.", top: 4));
        _lookPart.Children.Add(_presetTiles);

        var colA = new StackPanel();
        var colB = new StackPanel();
        colA.Children.Add(Section("Size and light"));
        (_sldLookScale, _lblLookScale) = AddLookSlider(colA, "Size", 60, 160, "How big the Quick Wheels are", (o, v) => o.Scale = v);
        (_sldLookBg, _lblLookBg) = AddLookSlider(colA, "Background", 10, 100, "How solid the dark background is. Lower lets more of the screen show through.", (o, v) => o.BackgroundOpacity = v);
        (_sldLookGlow, _lblLookGlow) = AddLookSlider(colA, "Glow", 0, 200, "How strongly the wheel and the highlighted item glow", (o, v) => o.WheelLook.Glow = v);

        colA.Children.Add(Section("Color"));
        colA.Children.Add(_lookSwatches);
        _segColors = NewSeg((l, v) => l.SegmentColors = v, ("Item", "Per item"), ("Accent", "One color"), ("Rainbow", "Rainbow"));
        colA.Children.Add(MakeLookRow("Slices", _segColors,
            "Per item: each item keeps its own color. One color: every slice uses the color above. Rainbow: a rainbow around the ring."));

        colB.Children.Add(Section("Ring"));
        _segRing = NewSeg((l, v) => l.RingThickness = v, ("Thin", "Thin"), ("Normal", "Normal"), ("Thick", "Thick"));
        _segGap = NewSeg((l, v) => l.SegmentGap = v, ("None", "None"), ("Small", "Small"), ("Wide", "Wide"));
        _segHighlight = NewSeg((l, v) => l.Highlight = v, ("Fill", "Solid"), ("Outline", "Outline"));
        _segCenter = NewSeg((l, v) => l.CenterInfo = v, ("Full", "Full"), ("Simple", "Icon + name"), ("Icon", "Icon only"));
        colB.Children.Add(MakeLookRow("Thickness", _segRing));
        colB.Children.Add(MakeLookRow("Spacing", _segGap, "Space between slices. None makes one continuous ring."));
        colB.Children.Add(MakeLookRow("Highlight", _segHighlight, "How the item you're pointing at stands out"));
        colB.Children.Add(MakeLookRow("Center", _segCenter, "What the middle shows: Full = icon, name, item type and the ACTIVE badge"));

        colB.Children.Add(Section("Animation"));
        _segAnim = NewSeg((l, v) => l.Animation = v, ("Fade", "Fade"), ("Pop", "Pop"), ("Spin", "Spin"), ("None", "None"));
        colB.Children.Add(MakeLookRow("Open with", _segAnim, "How the wheel appears when you hold the button"));
        _lookPart.Children.Add(UiKit.ResponsivePair(colA, colB, 880));
    }

    private (StyledSlider, TextBlock) AddLookSlider(StackPanel host, string caption, double min, double max, string tip, Action<OsdConfig, int> set)
    {
        var slider = new StyledSlider { Minimum = min, Maximum = max, Value = 100, Step = 5, ShowLabel = false, Height = 24, ToolTip = tip, AccentColor = ThemeManager.Accent };
        var value = Text("100%", 12, "AccentBrush", bold: true);
        slider.ValueChanged += (_, _) =>
        {
            value.Text = $"{slider.Value:F0}%";
            if (_loading || _config == null) return;
            set(_config.Osd, (int)Math.Round(slider.Value));
            LookChanged();
        };
        var row = MakeLookRow(caption, slider, tip);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        value.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(value, 2);
        row.Children.Add(value);
        host.Children.Add(row);
        return (slider, value);
    }

    /// <summary>Muted label column + control, the layout of every option row.</summary>
    private static Grid MakeLookRow(string label, FrameworkElement control, string? help = null)
    {
        var g = new Grid { Margin = new Thickness(4, 0, 4, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cap = Text(label, 12, "TextSecBrush");
        cap.ToolTip = help;
        g.Children.Add(cap);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (help != null) control.ToolTip ??= help;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    /// <summary>Each preset as a small wheel in that style and the current color.</summary>
    private void RefreshPresetTiles()
    {
        if (_config == null) return;
        var osd = _config.Osd;
        var sample = QuickWheelContent.Build(_config, new QuickWheelConfig { Mode = QuickWheelMode.MediaControls });
        if (_presetTiles.Children.Count == 0)
            foreach (var p in WheelPresets) _presetTiles.Children.Add(BuildPresetTile(p));
        foreach (Border tile in _presetTiles.Children)
        {
            var (preset, halo, paint) = ((WheelPreset, HaloWheel, Action<bool>))tile.Tag;
            var look = new OsdConfig { AccentColor = osd.AccentColor };
            preset.ApplyTo(look);
            halo.ApplyStyle(look);
            halo.SetContent(sample);
            paint(tile.IsMouseOver);
        }
    }

    private Border BuildPresetTile(WheelPreset p)
    {
        var halo = new HaloWheel { IsHitTestVisible = false };
        var name = Text(p.Name, 12, bold: true);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 5, 0, 0);
        var stack = new StackPanel();
        stack.Children.Add(new Viewbox { Width = 66, Height = 66, Child = halo });
        stack.Children.Add(name);
        var tile = Card(stack, new Thickness(6, 8, 6, 7), 10, "InputBgBrush");
        tile.Margin = new Thickness(2);
        tile.Cursor = Cursors.Hand;
        tile.ToolTip = $"Use the {p.Name} look";
        void Paint(bool hover)
        {
            bool on = _config != null && p.Matches(_config.Osd);
            var a = ThemeManager.Accent;
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (on || hover) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            name.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextPrimaryBrush");
        }
        tile.Tag = (p, halo, (Action<bool>)Paint);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_config == null) return;
            p.ApplyTo(_config.Osd);
            LookChanged();
            _halo.PlayIntro();
        };
        return tile;
    }

    /// <summary>Show the config's current look in every control on the card (no change events fire).</summary>
    private void SyncLookControls()
    {
        if (_config == null) return;
        var osd = _config.Osd;
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            _sldLookScale.Value = Math.Clamp(osd.Scale, 60, 160);
            _lblLookScale.Text = $"{_sldLookScale.Value:F0}%";
            _sldLookBg.Value = Math.Clamp(osd.BackgroundOpacity, 10, 100);
            _lblLookBg.Text = $"{_sldLookBg.Value:F0}%";
            _sldLookGlow.Value = Math.Clamp(osd.WheelLook.Glow, 0, 200);
            _lblLookGlow.Text = $"{_sldLookGlow.Value:F0}%";

            static void Select(SegmentedControl seg, string value)
            {
                for (int i = 0; i < seg.SegmentCount; i++)
                    if (seg.GetTagAt(i) as string == value) { seg.SelectedIndex = i; return; }
            }
            Select(_segColors, osd.WheelLook.SegmentColors);
            Select(_segRing, osd.WheelLook.RingThickness);
            Select(_segGap, osd.WheelLook.SegmentGap);
            Select(_segHighlight, osd.WheelLook.Highlight);
            Select(_segCenter, osd.WheelLook.CenterInfo);
            Select(_segAnim, osd.WheelLook.Animation);
        }
        finally { _loading = wasLoading; }

        BuildLookSwatches(osd);

        RefreshPresetTiles();
    }

    private void BuildLookSwatches(OsdConfig osd)
    {
        var accent = ThemeManager.Accent;
        _lookSwatches.Children.Clear();

        Border Swatch(Brush fill, bool selected, string tip, UIElement? child = null)
        {
            var sw = new Border
            {
                Width = 26, Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = fill,
                BorderThickness = new Thickness(2),
                BorderBrush = selected ? Brushes.White : Brushes.Transparent,
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Child = child,
            };
            _lookSwatches.Children.Add(sw);
            return sw;
        }
        void Pick(string hex)
        {
            if (_config == null) return;
            _config.Osd.AccentColor = hex;
            LookChanged();
        }

        // "Theme" follows the app accent (Settings -> Appearance)
        var themeSw = Swatch(new SolidColorBrush(accent), string.IsNullOrEmpty(osd.AccentColor),
            "Match the app's theme color",
            new MaterialIcon { Kind = MaterialIconKind.Autorenew, Width = 14, Height = 14, Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)) });
        themeSw.MouseLeftButtonUp += (_, e) => { e.Handled = true; Pick(""); };

        foreach (var (name, hex) in LookColors)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var sw = Swatch(new SolidColorBrush(c), hex.Equals(osd.AccentColor, StringComparison.OrdinalIgnoreCase), name);
            string h = hex;
            sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; Pick(h); };
        }

        bool isCustom = !string.IsNullOrEmpty(osd.AccentColor)
            && !LookColors.Any(p => p.Hex.Equals(osd.AccentColor, StringComparison.OrdinalIgnoreCase));
        var rainbow = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Red, 0.0), new(Colors.Yellow, 0.17), new(Colors.Lime, 0.33),
            new(Colors.Cyan, 0.5), new(Colors.Blue, 0.67), new(Colors.Magenta, 0.83), new(Colors.Red, 1.0),
        }, new Point(0, 0), new Point(1, 1));
        var customSw = Swatch(rainbow, isCustom, "Custom color",
            new TextBlock { Text = "+", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        customSw.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_config == null) return;
            string before = _config.Osd.AccentColor;
            var initial = HaloWheel.ParseColor(before) ?? accent;
            var dialog = new ColorPickerDialog(initial) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => Pick($"#{c.R:X2}{c.G:X2}{c.B:X2}"); // live preview while dragging
            if (dialog.ShowDialog() == true)
            {
                var c = dialog.SelectedColor;
                Pick($"#{c.R:X2}{c.G:X2}{c.B:X2}");
            }
            else
            {
                Pick(before); // cancelled: undo the live preview
            }
        };
    }

    /// <summary>A look setting changed: save, then bring the controls and the wheel in line.</summary>
    private void LookChanged()
    {
        SyncLookControls();
        StyleWheel();
        QueueSave();
    }

    private void PaintLookAccent()
    {
        foreach (var s in new[] { _sldLookScale, _sldLookBg, _sldLookGlow }) s.AccentColor = ThemeManager.Accent;
        foreach (var g in new[] { _segColors, _segRing, _segGap, _segHighlight, _segCenter, _segAnim }) g.AccentColor = ThemeManager.Accent;
    }
}
