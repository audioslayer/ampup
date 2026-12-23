using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// N3 "blueprint" device drawing for the Buttons tab. Follows the real TreasLin / MiraBox N3
/// layout — 3x2 LCD block top-left, one large knob top-right, three round buttons and two
/// small knobs along the bottom — drawn as accent line art on a drafting grid.
/// A labelled callout is wired to every control. Knobs also have a tooltip card with their
/// Twist / Press / Double / Hold actions, for when the side panel covers their callouts. Knobs show their
/// live level as an arc + pointer; side buttons show where they go (Spotify, Home, …).
/// Clicking a control selects it in the editor.
/// </summary>
public partial class ButtonsView
{
    // Which encoder index is the large knob. N3Controller numbers encoders left to right:
    // 0 = bottom-left (0x90/0x91), 1 = large top knob (0x50/0x51), 2 = bottom-right (0x60/0x61).
    // Same on every N3 variant (see opendeck-akp03 inputs.rs).
    private const int V2BigKnobEncoder = 1;

    // Canvas geometry. The body keeps the real 129 x 78 mm proportions (≈1.65 : 1).
    private const double BpCanvasW = 1376, BpCanvasH = 734;
    private const double BpCanvasCompactW = 1086; // without the knob callouts
    private const double BpCalloutW = 212, BpCalloutH = 78;
    private const double BpBodyX = 310, BpBodyY = 128, BpBodyW = 760, BpBodyH = 460;
    private const double BpKeySize = 120, BpKeyGap = 12, BpKeyInset = 44;
    private const double BpBigKnobD = 220, BpSmallKnobD = 112, BpButtonD = 72;
    private static readonly FontFamily BpMono = new("Cascadia Mono, Consolas, Courier New");
    private static readonly Color BpSpotifyGreen = Color.FromRgb(0x1D, 0xB9, 0x54);

    private sealed class V2HwControl
    {
        public int ButtonIdx;
        public int EncoderIdx = -1;     // -1 for the side buttons
        public int Number;              // badge number (1 = big knob, 2-4 buttons, 5-6 small knobs)
        public string Name = "";
        public double Diameter;
        public Color Color;
        public Ellipse Outline = null!;
        public DropShadowEffect Glow = null!;
        public MaterialIcon Icon = null!;
        public Path? ValueArc;
        public RotateTransform? Pointer;
        public Border Badge = null!;
        public TextBlock BadgeText = null!;
        // Legend row
        public Border Row = null!;
        public Border RowBadge = null!;
        public TextBlock RowBadgeText = null!;
        public TextBlock RowName = null!;
        public WrapPanel? RowChips;
        public FrameworkElement? Hit;   // the clickable control on the drawing (carries the tooltip)
        public bool Hover;
        public bool ShowsLevel;
        public double LastLevel = -1;
    }

    /// <summary>Label card wired to one control: LCD slot 0-5, or a side button / knob.</summary>
    private sealed class V2Callout
    {
        public int Slot = -1;
        public V2HwControl? Ctl;
        public Border Card = null!;
        public Path Line = null!;
        public double X, Y;             // unsnapped canvas position
        public Point[] Wire = Array.Empty<Point>();
        public TextBlock Tag = null!, Title = null!, Detail = null!;
        public ContentControl Art = null!;
        public string Extra = "";       // knobs: what pressing does, shown after the live level
        public bool Hover;
    }

    private readonly List<V2Callout> _v2Callouts = new();

    // Outlines of the device body, kept on whole screen pixels by SnapV2Sheet.
    private readonly List<(Rectangle Shape, Rect Bounds, double Stroke)> _v2SnapShapes = new();
    private double _v2SnapScale = 1, _v2SnapX, _v2SnapY;

    private readonly List<V2HwControl> _v2HwControls = new();
    private DispatcherTimer? _bpLevelTimer;

    private static Color BpLine(byte alpha) => ThemeManager.WithAlpha(ThemeManager.Accent, alpha);

    private static Border NewBlueprintCard(UIElement content)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x0C, 0x16, 0x22), Color.FromRgb(0x07, 0x0D, 0x15), 90),
            // Drafting grid behind everything
            Child = new Border { CornerRadius = new CornerRadius(15), Background = BuildBlueprintGridBrush(), Child = content },
        };
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }

    private Border BuildV2HardwareDeviceBody()
    {
        var canvas = new Canvas { Width = BpCanvasW, Height = BpCanvasH, ClipToBounds = true };
        _v2SheetCanvas = canvas;
        _v2SheetHost = new Grid();
        _v2SheetBox = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        _v2SheetHost.Children.Add(_v2SheetBox);
        var card = NewBlueprintCard(_v2SheetHost);
        card.MouseLeftButtonUp += (_, _) => OnV2SheetBackgroundClick();

        _v2SnapShapes.Clear();
        DrawBlueprintBody(canvas);
        foreach (var r in canvas.Children.OfType<Rectangle>())
            _v2SnapShapes.Add((r, new Rect(Canvas.GetLeft(r), Canvas.GetTop(r), r.Width, r.Height), r.StrokeThickness));
        PlaceBlueprintKeys(canvas);

        _v2HwControls.Clear();
        _v2ButtonTiles.Clear();
        _v2EncoderTiles.Clear();

        // Large knob, top right — centred on the key block's vertical middle
        double keyBlockH = 2 * BpKeySize + BpKeyGap;
        double bigCx = BpBodyX + BpBodyW - 44 - BpBigKnobD / 2;
        double topCy = BpBodyY + BpKeyInset + keyBlockH / 2;
        AddBlueprintKnob(canvas, V2BigKnobEncoder, bigCx, topCy, BpBigKnobD, number: 1);

        // Bottom row: one button under each LCD column, then the two small knobs to the right,
        // under the big knob. Centred in the band between the key block and the body edge.
        double keysX = BpBodyX + BpKeyInset;
        double bandTop = BpBodyY + BpKeyInset + keyBlockH + 10;
        double rowCy = (bandTop + BpBodyY + BpBodyH - 12) / 2 + 9; // room for the key wires above
        for (int i = 0; i < 3; i++)
        {
            double cx = keysX + BpKeySize / 2 + i * (BpKeySize + BpKeyGap);
            AddBlueprintButton(canvas, i, cx, rowCy, number: 2 + i);
        }
        var small = Enumerable.Range(0, 3).Where(e => e != V2BigKnobEncoder).ToList();
        double smallRight = BpBodyX + BpBodyW - 40 - BpSmallKnobD / 2;
        double[] smallCx = { smallRight - 150, smallRight };
        for (int s = 0; s < small.Count; s++)
            AddBlueprintKnob(canvas, small[s], smallCx[s], rowCy, BpSmallKnobD, number: 5 + s);

        foreach (var ctl in _v2HwControls)
            if (ctl.Hit != null && ctl.EncoderIdx >= 0) ctl.Hit.ToolTip = BuildBlueprintToolTip(ctl);

        AddBlueprintCallouts(canvas);

        // Knob arcs follow the live encoder positions while the drawing is on screen.
        canvas.Loaded += (_, _) =>
        {
            _bpLevelTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            _bpLevelTimer.Tick -= BpLevelTick;
            _bpLevelTimer.Tick += BpLevelTick;
            _bpLevelTimer.Start();
        };
        canvas.Unloaded += (_, _) => _bpLevelTimer?.Stop();
        canvas.LayoutUpdated += (_, _) => SnapV2Sheet(canvas);

        RefreshV2HardwareTiles();
        return card;
    }

    // ── Static drawing ────────────────────────────────────────────────

    private static Brush BuildBlueprintGridBrush()
    {
        var minor = new Pen(new SolidColorBrush(BpLine(0x10)), 1);
        var major = new Pen(new SolidColorBrush(BpLine(0x22)), 1);
        var g = new DrawingGroup();
        for (int i = 0; i < 5; i++)
        {
            double p = i * 12;
            var pen = i == 0 ? major : minor;
            g.Children.Add(new GeometryDrawing(null, pen, new LineGeometry(new Point(p, 0), new Point(p, 60))));
            g.Children.Add(new GeometryDrawing(null, pen, new LineGeometry(new Point(0, p), new Point(60, p))));
        }
        var brush = new DrawingBrush(g)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 60, 60),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 60, 60),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private static void At(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
    }

    private static void DrawBlueprintBody(Canvas c)
    {
        var body = new Rectangle
        {
            Width = BpBodyW, Height = BpBodyH, RadiusX = 30, RadiusY = 30,
            Stroke = new SolidColorBrush(BpLine(0xCC)), StrokeThickness = 2,
            Fill = new RadialGradientBrush(Color.FromArgb(0xE6, 0x10, 0x1C, 0x2A), Color.FromArgb(0xE6, 0x08, 0x0F, 0x18))
                { GradientOrigin = new Point(0.3, 0.2), Center = new Point(0.4, 0.3), RadiusX = 0.9, RadiusY = 1.1 },
            Effect = new DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 28, ShadowDepth = 0, Opacity = 0.25 },
        };
        At(body, BpBodyX, BpBodyY);
        c.Children.Add(body);

        // Panel seam — the faceplate edge, dashed like a hidden line
        var seam = new Rectangle
        {
            Width = BpBodyW - 24, Height = BpBodyH - 24, RadiusX = 20, RadiusY = 20,
            Stroke = new SolidColorBrush(BpLine(0x40)), StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 5, 4 },
        };
        At(seam, BpBodyX + 12, BpBodyY + 12);
        c.Children.Add(seam);

        // Screen bezel around the LCD block
        double kx = BpBodyX + BpKeyInset, ky = BpBodyY + BpKeyInset;
        var bezel = new Rectangle
        {
            Width = 3 * BpKeySize + 2 * BpKeyGap + 20, Height = 2 * BpKeySize + BpKeyGap + 20,
            RadiusX = 16, RadiusY = 16,
            Fill = new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0x00, 0x00)),
            Stroke = new SolidColorBrush(BpLine(0x55)), StrokeThickness = 1,
        };
        At(bezel, kx - 10, ky - 10);
        c.Children.Add(bezel);

        var tag = BpText("AMPUP · N3 STREAM CONTROLLER", 10, BpLine(0x77));
        At(tag, 24, BpCanvasH - 26);
        c.Children.Add(tag);
    }

    private static Point V2KeyPosition(int i) =>
        new(BpBodyX + BpKeyInset + (i % 3) * (BpKeySize + BpKeyGap), BpBodyY + BpKeyInset + (i / 3) * (BpKeySize + BpKeyGap));

    private void PlaceBlueprintKeys(Canvas c)
    {
        _v2KeyGrid?.Children.Clear();
        for (int i = 0; i < _v2KeyTiles.Count; i++)
        {
            var tile = _v2KeyTiles[i];
            if (tile.Parent is Panel p) p.Children.Remove(tile);
            tile.Margin = new Thickness(0);
            var pos = V2KeyPosition(i);
            At(tile, pos.X, pos.Y);
            c.Children.Add(tile);
        }
    }

    // ── Controls ──────────────────────────────────────────────────────

    private V2HwControl AddBlueprintKnob(Canvas c, int encoderIdx, double cx, double cy, double d, int number)
    {
        var ctl = new V2HwControl
        {
            ButtonIdx = StreamControllerEncoderPressBase + encoderIdx,
            EncoderIdx = encoderIdx,
            Number = number,
            Name = V2KnobName(encoderIdx),
            Diameter = d,
            Color = ThemeManager.Accent,
        };
        var g = new Grid { Width = d, Height = d, Cursor = Cursors.Hand, Background = Brushes.Transparent };

        // Level track + live value arc (270° sweep, gap at the bottom like a real pot)
        double arcT = Math.Max(3, d * 0.035);
        g.Children.Add(new Path { Data = BpArcGeometry(d, arcT, 270), Stroke = new SolidColorBrush(BpLine(0x30)), StrokeThickness = arcT, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false });
        ctl.ValueArc = new Path
        {
            Stroke = new SolidColorBrush(ThemeManager.Accent), StrokeThickness = arcT,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.7 },
        };
        g.Children.Add(ctl.ValueArc);

        ctl.Glow = new DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0 };
        ctl.Outline = new Ellipse
        {
            Margin = new Thickness(d * 0.11),
            Fill = new RadialGradientBrush(Color.FromRgb(0x1C, 0x2B, 0x3C), Color.FromRgb(0x08, 0x0E, 0x16))
                { GradientOrigin = new Point(0.35, 0.28), RadiusX = 0.7, RadiusY = 0.7 },
            Effect = ctl.Glow,
        };
        g.Children.Add(ctl.Outline);
        // Machined top face
        g.Children.Add(new Ellipse
        {
            Margin = new Thickness(d * 0.2),
            Stroke = new SolidColorBrush(BpLine(0x3A)), StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 3 },
            IsHitTestVisible = false,
        });
        // Pointer — rotates with the knob's level
        ctl.Pointer = new RotateTransform(0);
        var pointerHost = new Grid { RenderTransform = ctl.Pointer, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
        pointerHost.Children.Add(new Border
        {
            Width = Math.Max(3, d * 0.022), Height = d * 0.1, CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, d * 0.135, 0, 0),
            Background = new SolidColorBrush(ThemeManager.Accent),
            Effect = new DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 },
        });
        g.Children.Add(pointerHost);

        ctl.Icon = new MaterialIcon { Width = d * 0.28, Height = d * 0.28, IsHitTestVisible = false };
        g.Children.Add(ctl.Icon);

        // Centre marks
        c.Children.Add(BpDashedLine(cx - d / 2 - 14, cy, cx + d / 2 + 14, cy));
        c.Children.Add(BpDashedLine(cx, cy - d / 2 - 14, cx, cy + d / 2 + 14));

        HookBlueprintControl(g, ctl);
        At(g, cx - d / 2, cy - d / 2);
        c.Children.Add(g);
        // (numbered badges removed: details live in the hover tooltip)
        _v2HwControls.Add(ctl);
        return ctl;
    }

    private V2HwControl AddBlueprintButton(Canvas c, int i, double cx, double cy, int number)
    {
        double d = BpButtonD;
        var ctl = new V2HwControl
        {
            ButtonIdx = StreamControllerSideButtonBase + i, Number = number, Name = $"Button {i + 1}",
            Diameter = d, Color = ThemeManager.Accent,
        };
        var g = new Grid { Width = d, Height = d, Cursor = Cursors.Hand, Background = Brushes.Transparent };

        // Bezel ring
        g.Children.Add(new Ellipse
        {
            Stroke = new SolidColorBrush(BpLine(0x4A)), StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 2 },
        });
        ctl.Glow = new DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 18, ShadowDepth = 0, Opacity = 0 };
        ctl.Outline = new Ellipse
        {
            Margin = new Thickness(8),
            Fill = new RadialGradientBrush(Color.FromRgb(0x16, 0x22, 0x30), Color.FromRgb(0x08, 0x0E, 0x16))
                { GradientOrigin = new Point(0.35, 0.3), RadiusX = 0.7, RadiusY = 0.7 },
            Effect = ctl.Glow,
        };
        g.Children.Add(ctl.Outline);
        ctl.Icon = new MaterialIcon { Width = d * 0.38, Height = d * 0.38, IsHitTestVisible = false };
        g.Children.Add(ctl.Icon);

        HookBlueprintControl(g, ctl);
        At(g, cx - d / 2, cy - d / 2);
        c.Children.Add(g);
        // (numbered badges removed: details live in the hover tooltip)
        _v2HwControls.Add(ctl);
        return ctl;
    }

    /// <summary>
    /// Blueprint-style hover card for a control: accent hairline on top, mono tag
    /// ("KNOB 1"), what it controls, and Twist / Press / Tap / Double / Hold chips.
    /// RowName / RowChips are filled by <see cref="RefreshV2HardwareTiles"/>.
    /// </summary>
    private ToolTip BuildBlueprintToolTip(V2HwControl ctl)
    {
        var a = ThemeManager.Accent;
        var stack = new StackPanel { Margin = new Thickness(14, 10, 14, 10), MinWidth = 180, MaxWidth = 300 };
        stack.Children.Add(new TextBlock
        {
            Text = ctl.Name.ToUpperInvariant(), FontFamily = BpMono, FontSize = 11, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(BpLine(0xDD)),
        });
        ctl.RowName = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        ctl.RowName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        stack.Children.Add(ctl.RowName);
        ctl.RowChips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        stack.Children.Add(ctl.RowChips);

        var inner = new StackPanel();
        inner.Children.Add(new Border
        {
            Height = 2, CornerRadius = new CornerRadius(10, 10, 0, 0),
            Background = new LinearGradientBrush(a, Color.FromArgb(0, a.R, a.G, a.B), 0),
        });
        inner.Children.Add(stack);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x66)),
            Background = new LinearGradientBrush(Color.FromRgb(0x10, 0x1C, 0x2A), Color.FromRgb(0x0A, 0x12, 0x1C), 90),
            Margin = new Thickness(10), // room for the glow
            Effect = new DropShadowEffect { Color = a, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.35 },
            Child = inner,
        };

        var tip = new ToolTip
        {
            Content = card, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), HasDropShadow = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
        };
        if (ctl.Hit != null)
        {
            ToolTipService.SetInitialShowDelay(ctl.Hit, 150);
            ToolTipService.SetShowDuration(ctl.Hit, 60000);
        }
        return tip;
    }

    private static Border BpChip(string gesture, string action)
    {
        var tb = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 210 };
        var g = new System.Windows.Documents.Run(gesture + " · ");
        g.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextDimBrush");
        var a = new System.Windows.Documents.Run(action);
        a.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextSecBrush");
        tb.Inlines.Add(g);
        tb.Inlines.Add(a);
        var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 5, 4), Child = tb, ToolTip = $"{gesture}: {action}" };
        chip.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
        return chip;
    }

    private void HookBlueprintControl(FrameworkElement hit, V2HwControl ctl)
    {
        ctl.Hit ??= hit;
        hit.MouseEnter += (_, _) => SetV2CalloutHover(_v2Callouts.FirstOrDefault(c => c.Ctl == ctl), true);
        hit.MouseLeave += (_, _) => SetV2CalloutHover(_v2Callouts.FirstOrDefault(c => c.Ctl == ctl), false);
        hit.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectV2Control(ctl);
        };
    }

    /// <summary>Click on a side button or knob: select it for the command bar.</summary>
    private void SelectV2Control(V2HwControl ctl)
    {
        // A side button that opens a Space takes the editor (and the N3) into that Space,
        // like pressing it on the device. The button stays selected so it's still editable.
        if (ctl.EncoderIdx < 0)
        {
            var press = _config?.N3.Buttons.FirstOrDefault(b => b.Idx == ctl.ButtonIdx);
            if (press?.Action == "open_folder")
                NavigateToFolderInEditor(press.FolderName ?? "");
        }
        SelectStreamControllerItem(new StreamControllerSelection(ctl.ButtonIdx, ctl.Name, null));
        if (ctl.EncoderIdx >= 0) UseV2EffectiveEncoderScope();
    }

    private bool IsV2ControlSelected(V2HwControl ctl) =>
        _scSelectedButtonIdx == ctl.ButtonIdx
        && _v2SelectionKind == (ctl.EncoderIdx >= 0 ? V2SelectionKind.EncoderPress : V2SelectionKind.SideButton);

    // ── Callouts ──────────────────────────────────────────────────────

    private void AddBlueprintCallouts(Canvas c)
    {
        _v2Callouts.Clear();
        // Keys 1-3 from above, keys 4-6 from the left through the gutter under the LCDs,
        // side buttons from below, knobs from the right.
        (double X, double Y, string Wire)[] keys =
        {
            (228, 14, "M334,92 V110 H414 V172"), (450, 14, "M556,92 V110 H546 V172"), (672, 14, "M778,92 V110 H678 V172"),
            (24, 256, "M236,295 H296 V445 H414 V424"), (24, 356, "M236,395 H282 V455 H546 V424"), (24, 456, "M236,495 H268 V465 H678 V424"),
        };
        for (int i = 0; i < keys.Length; i++)
            AddBlueprintCallout(c, keys[i].X, keys[i].Y, keys[i].Wire, new V2Callout { Slot = i });

        foreach (var ctl in _v2HwControls)
        {
            var (x, y, wire) = ctl.EncoderIdx switch
            {
                V2BigKnobEncoder => (1140.0, 259.0, "M1140,298 H1026"),
                0 => (1140.0, 612.0, "M1140,651 H1104 V604 H824 V570"),
                2 => (1140.0, 475.0, "M1140,514 H1030"),
                _ => (228.0 + 222 * (ctl.ButtonIdx - StreamControllerSideButtonBase), 640.0, (ctl.ButtonIdx - StreamControllerSideButtonBase) switch
                {
                    0 => "M334,640 V614 H414 V550",
                    1 => "M556,640 V614 H546 V550",
                    _ => "M778,640 V614 H678 V550",
                }),
            };
            AddBlueprintCallout(c, x, y, wire, new V2Callout { Ctl = ctl });
        }
    }

    private void AddBlueprintCallout(Canvas canvas, double x, double y, string wire, V2Callout callout)
    {
        (callout.X, callout.Y, callout.Wire) = (x, y, ParseBlueprintWire(wire));
        callout.Line = new Path { Data = Geometry.Parse(wire), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
        canvas.Children.Add(callout.Line);

        callout.Tag = BpText("", 11, BpLine(0xCC));
        callout.Tag.FontWeight = FontWeights.Bold;
        callout.Title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        callout.Title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        callout.Detail = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        callout.Detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(callout.Tag);
        text.Children.Add(callout.Title);
        text.Children.Add(callout.Detail);
        callout.Art = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(text);
        Grid.SetColumn(callout.Art, 1);
        row.Children.Add(callout.Art);
        callout.Card = new Border
        {
            Width = BpCalloutW, Height = BpCalloutH, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.4),
            UseLayoutRounding = false, SnapsToDevicePixels = false, // SnapV2Sheet does it in screen pixels
            Padding = new Thickness(13, 0, 11, 0), Cursor = Cursors.Hand, Child = row,
            Background = V2CalloutFill,
        };
        callout.Card.MouseEnter += (_, _) => SetV2CalloutHover(callout, true);
        callout.Card.MouseLeave += (_, _) => SetV2CalloutHover(callout, false);
        callout.Card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseV2Catalog();
            if (callout.Ctl != null) SelectV2Control(callout.Ctl);
            else OnV2KeyTileClick(callout.Slot);
        };
        if (callout.Slot >= 0)
            callout.Card.MouseRightButtonUp += (_, e) => OnV2KeyTileRightClick(_v2KeyTiles[callout.Slot], callout.Slot, e);
        At(callout.Card, x, y);
        canvas.Children.Add(callout.Card);
        _v2Callouts.Add(callout);
    }

    private static readonly Brush V2CalloutFill = FrozenGradient(Color.FromRgb(0x11, 0x1C, 0x29), Color.FromRgb(0x0B, 0x13, 0x1D));
    private static Brush V2CalloutHoverFill()
    {
        var a = ThemeManager.Accent;
        Color Mix(byte r, byte g, byte b, double t) => Color.FromRgb((byte)(r + (a.R - r) * t), (byte)(g + (a.G - g) * t), (byte)(b + (a.B - b) * t));
        return FrozenGradient(Mix(0x11, 0x1C, 0x29, 0.20), Mix(0x0B, 0x13, 0x1D, 0.12));
    }

    private static Brush FrozenGradient(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    /// <summary>Light up a label, its wire and the key, button or knob it belongs to, whichever one the pointer is on.</summary>
    private void SetV2CalloutHover(V2Callout? callout, bool on)
    {
        if (callout == null || callout.Hover == on) return;
        callout.Hover = on;
        if (callout.Ctl is { } ctl)
        {
            ctl.Hover = on;
            ApplyBlueprintState(ctl);
        }
        else _v2KeyTiles[callout.Slot].LinkedHover = on;
        PaintBlueprintCallout(callout);
    }

    // ── Pixel snapping ────────────────────────────────────────────────
    // The sheet is scaled to fit the window, so whole canvas units rarely land on whole screen
    // pixels and thin outlines come out uneven. Work out positions in screen pixels instead.

    /// <summary>Re-align the outlines after the sheet was resized or moved.</summary>
    private void SnapV2Sheet(Canvas canvas)
    {
        if (!canvas.IsVisible || PresentationSource.FromVisual(canvas) is not { RootVisual: { } root, CompositionTarget: { } target }) return;
        var m = canvas.TransformToAncestor(root) is Transform t ? t.Value : Matrix.Identity;
        m.Append(target.TransformToDevice);
        if (m.M11 < 0.05) return;
        if (Math.Abs(m.M11 - _v2SnapScale) < 1e-5 && Math.Abs(m.OffsetX - _v2SnapX) < 0.01 && Math.Abs(m.OffsetY - _v2SnapY) < 0.01) return;
        (_v2SnapScale, _v2SnapX, _v2SnapY) = (m.M11, m.OffsetX, m.OffsetY);

        foreach (var (shape, r, stroke) in _v2SnapShapes)
        {
            SnapV2Bounds(shape, r);
            shape.StrokeThickness = SnapV2Stroke(stroke);
        }
        for (int i = 0; i < _v2KeyTiles.Count; i++)
        {
            var p = V2KeyPosition(i);
            At(_v2KeyTiles[i], SnapV2(p.X, _v2SnapX), SnapV2(p.Y, _v2SnapY));
        }
        foreach (var callout in _v2Callouts)
        {
            SnapV2Bounds(callout.Card, new Rect(callout.X, callout.Y, BpCalloutW, BpCalloutH));
            callout.Card.BorderThickness = new Thickness(SnapV2Stroke(1.4));
            PaintBlueprintCallout(callout);
        }
    }

    /// <summary>Canvas position of the nearest screen pixel edge (+ half a pixel to centre an odd stroke).</summary>
    private double SnapV2(double v, double offset, double half = 0) =>
        (Math.Round(offset + v * _v2SnapScale - half) + half - offset) / _v2SnapScale;

    private double SnapV2Stroke(double v) => Math.Max(1, Math.Round(v * _v2SnapScale)) / _v2SnapScale;

    private void SnapV2Bounds(FrameworkElement e, Rect r)
    {
        double x = SnapV2(r.X, _v2SnapX), y = SnapV2(r.Y, _v2SnapY);
        At(e, x, y);
        e.Width = SnapV2(r.Right, _v2SnapX) - x;
        e.Height = SnapV2(r.Bottom, _v2SnapY) - y;
    }

    /// <summary>"M x,y H x V y …" to corner points.</summary>
    private static Point[] ParseBlueprintWire(string wire)
    {
        var points = new List<Point>();
        foreach (var part in wire.Split(' '))
        {
            var n = part[1..].Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            points.Add(part[0] switch
            {
                'H' => new Point(n[0], points[^1].Y),
                'V' => new Point(points[^1].X, n[0]),
                _ => new Point(n[0], n[1]),
            });
        }
        return points.ToArray();
    }

    private Geometry SnapV2Wire(Point[] wire, double stroke)
    {
        double half = (int)Math.Round(stroke * _v2SnapScale) % 2 / 2.0;
        var points = wire.Select(p => new Point(SnapV2(p.X, _v2SnapX, half), SnapV2(p.Y, _v2SnapY, half))).ToArray();
        var fig = new PathFigure { StartPoint = points[0], IsClosed = false, IsFilled = false };
        fig.Segments.Add(new PolyLineSegment(points.Skip(1), true));
        var geo = new PathGeometry { Figures = { fig } };
        geo.Freeze();
        return geo;
    }

    private void PaintBlueprintCallout(V2Callout callout)
    {
        bool selected = callout.Ctl != null ? IsV2ControlSelected(callout.Ctl) : _v2KeyTiles[callout.Slot].IsSelected;
        var color = selected ? V2SelectColor : BpLine(callout.Hover ? (byte)0xFF : (byte)0x55);
        callout.Card.BorderBrush = callout.Line.Stroke = new SolidColorBrush(color);
        callout.Card.Background = callout.Hover ? V2CalloutHoverFill() : V2CalloutFill;
        double stroke = SnapV2Stroke(selected || callout.Hover ? 2.4 : 1.4);
        callout.Line.StrokeThickness = stroke;
        callout.Line.Data = SnapV2Wire(callout.Wire, stroke);
        callout.Tag.Foreground = new SolidColorBrush(selected ? V2SelectColor : BpLine(0xCC));
        Panel.SetZIndex(callout.Line, selected || callout.Hover ? 1 : 0);
    }

    private void RefreshV2Callouts()
    {
        if (_config == null) return;
        foreach (var callout in _v2Callouts)
        {
            if (callout.Ctl is { } ctl)
            {
                var button = _config.N3.Buttons.FirstOrDefault(b => b.Idx == ctl.ButtonIdx);
                callout.Tag.Text = ctl.Name.ToUpperInvariant();
                var extras = new List<string>();
                if (button != null && !string.IsNullOrWhiteSpace(button.DoublePressAction) && button.DoublePressAction != "none")
                    extras.Add("Double: " + V2LabelText(button, V2Gesture.Double));
                if (button != null && !string.IsNullOrWhiteSpace(button.HoldAction) && button.HoldAction != "none")
                    extras.Add("Hold: " + V2LabelText(button, V2Gesture.Hold));
                MaterialIconKind? kind;
                Color color;
                if (ctl.EncoderIdx >= 0)
                {
                    string? target = GetEffectiveEditorEncoderBinding(ctl.EncoderIdx)?.Target;
                    (kind, color) = V2TargetLook(target);
                    callout.Title.Text = kind == null ? "Not set" : V2TargetTitle(target);
                    if (button != null && !string.IsNullOrWhiteSpace(button.Action) && button.Action != "none")
                        extras.Insert(0, "Press: " + V2LabelText(button, V2Gesture.Tap));
                    // Stepping through Spaces or pages has no level to show.
                    ctl.ShowsLevel = kind != null && target is not ("sc_space_cycle" or "sc_page_cycle");
                    callout.Extra = string.Join(" \u00B7 ", extras);
                    UpdateBlueprintCalloutLevel(callout);
                }
                else
                {
                    (kind, color) = V2ActionLook(button?.Action, button?.FolderName ?? "");
                    string does = V2ActionText(button, V2Gesture.Tap);
                    bool named = !string.IsNullOrWhiteSpace(button?.Label);
                    callout.Title.Text = named ? button!.Label : kind == null ? "Not set" : does;
                    string label = V2LabelText(button, V2Gesture.Tap);
                    if (named || label != does) extras.Insert(0, label);
                    callout.Detail.Text = extras.Count > 0 ? string.Join(" \u00B7 ", extras) : kind == null ? "Click to choose" : "When tapped";
                }
                callout.Art.Content = GridPicker.BuildTile(kind ?? MaterialIconKind.Plus, null, null, kind == null ? BpLine(0xFF) : color, 38);
                callout.Art.Opacity = kind == null ? 0.5 : 1;
                PaintBlueprintDetail(callout, Enum.GetValues<V2Gesture>().Any(g => V2MissingSetup(button, g) != null));
            }
            else
            {
                int slot = callout.Slot;
                callout.Tag.Text = $"KEY {slot + 1}";
                if (IsBackKeyShown && slot == 0)
                {
                    callout.Title.Text = "Back";
                    callout.Detail.Text = "Goes Home";
                    callout.Art.Content = GridPicker.BuildTile(MaterialIconKind.ArrowLeft, null, null, ThemeManager.Accent, 38);
                    callout.Art.Opacity = 1;
                    PaintBlueprintDetail(callout, false);
                    PaintBlueprintCallout(callout);
                    continue;
                }
                int idx = _scCurrentPage * StreamControllerKeysPerPage + slot + (IsBackKeyShown ? -1 : 0);
                var key = GetActiveN3DisplayKeys().FirstOrDefault(k => k.Idx == idx);
                var button = GetActiveN3ButtonList().FirstOrDefault(b => b.Idx == StreamControllerDisplayKeyBase + idx);
                var (kind, color) = V2ActionLook(button?.Action, button?.FolderName ?? "");
                string shows = key?.DisplayType switch
                {
                    DisplayKeyType.Clock => "Clock",
                    DisplayKeyType.SpotifyNowPlaying => "Now playing",
                    DisplayKeyType.HardwareMonitor => string.IsNullOrWhiteSpace(key.HardwareMetricLabel) ? "Hardware" : key.HardwareMetricLabel,
                    _ => "",
                };
                string title = key?.Title?.Replace("\r", "").Replace('\n', ' ').Trim() ?? "";
                if (title.Length == 0) title = shows;
                string does = V2ActionText(button, V2Gesture.Tap);
                string label = V2LabelText(button, V2Gesture.Tap);
                callout.Title.Text = title.Length > 0 ? title : kind != null ? does : "Empty";
                PaintBlueprintDetail(callout, V2MissingSetup(button, V2Gesture.Tap) != null);
                callout.Detail.Text = kind != null ? (label != does ? label : callout.Title.Text == does ? "When pressed" : does) : title.Length > 0 ? "Nothing when pressed" : "Click to choose";
                callout.Art.Content = GridPicker.BuildTile(kind ?? MaterialIconKind.Plus, null, null, kind == null ? BpLine(0xFF) : color, 38);
                callout.Art.Opacity = kind == null ? 0.5 : 1;
            }
            callout.Card.ToolTip = $"{callout.Title.Text}\n{callout.Detail.Text}";
            PaintBlueprintCallout(callout);
        }
    }

    /// <summary>Orange while the action still needs something, like keys that were never recorded.</summary>
    private static void PaintBlueprintDetail(V2Callout callout, bool unfinished)
    {
        if (unfinished) callout.Detail.Foreground = new SolidColorBrush(V2MissingColor);
        else callout.Detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
    }

    private static void UpdateBlueprintCalloutLevel(V2Callout callout)
    {
        if (callout.Ctl is not { EncoderIdx: >= 0 } ctl) return;
        var positions = App.StreamControllerKnobPositions;
        string level = ctl.ShowsLevel && ctl.EncoderIdx < positions.Length ? $"Now at {Math.Round(Math.Clamp(positions[ctl.EncoderIdx], 0f, 1f) * 100)}%" : "";
        string text = level.Length > 0 && callout.Extra.Length > 0 ? $"{level}\n{callout.Extra}" : level + callout.Extra;
        if (text.Length == 0) text = ctl.ShowsLevel ? "" : "Turn or press";
        if (callout.Detail.Text != text) callout.Detail.Text = text;
    }

    // ── Refresh ───────────────────────────────────────────────────────

    private void RefreshV2HardwareTiles()
    {
        if (_config == null) return;
        foreach (var ctl in _v2HwControls)
        {
            var press = _config.N3.Buttons.FirstOrDefault(b => b.Idx == ctl.ButtonIdx);
            var chips = ctl.RowChips; // built with the legend rows, before the first refresh
            chips?.Children.Clear();
            if (ctl.EncoderIdx >= 0)
            {
                var rotation = GetEffectiveEditorEncoderBinding(ctl.EncoderIdx);
                string rotateLabel = FormatN3EncoderTarget(rotation?.Target);
                var kind = BlueprintTargetIcon(rotation?.Target);
                ctl.Color = IsSpotifyish(rotation?.Target) ? BpSpotifyGreen : ThemeManager.Accent;
                SetBlueprintIcon(ctl.Icon, kind, ctl.Color);
                if (ctl.RowName != null && chips != null)
                {
                    ctl.RowName.Text = rotation == null || kind == null ? "Not set" : rotateLabel;
                    chips.Children.Add(BpChip("Twist", kind == null ? "Nothing" : rotateLabel));
                    AddGestureChips(chips, press, "Press");
                }
                ctl.LastLevel = -1; // repaint arc in the new colour
                UpdateBlueprintLevel(ctl);
            }
            else
            {
                var (kind, color) = V2ActionLook(press?.Action, press?.FolderName ?? "");
                ctl.Color = color;
                SetBlueprintIcon(ctl.Icon, kind, color);
            }
            ApplyBlueprintState(ctl);
        }
    }

    /// <summary>Tap/Press, Double and Hold chips for whichever gestures are set.</summary>
    private void AddGestureChips(WrapPanel chips, ButtonConfig? btn, string firstGesture)
    {
        string tap = GetStreamActionDisplay(btn);
        chips.Children.Add(BpChip(firstGesture, tap == "None" ? "Nothing" : tap));
        if (btn == null) return;
        if (!string.IsNullOrWhiteSpace(btn.DoublePressAction) && btn.DoublePressAction != "none")
            chips.Children.Add(BpChip("Double", GetStreamActionDisplay(btn.DoublePressAction)));
        if (!string.IsNullOrWhiteSpace(btn.HoldAction) && btn.HoldAction != "none")
            chips.Children.Add(BpChip("Hold", GetStreamActionDisplay(btn.HoldAction)));
    }

    private static bool IsSpotifyish(string? s) => !string.IsNullOrEmpty(s) && s.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    private void BpLevelTick(object? sender, EventArgs e)
    {
        foreach (var ctl in _v2HwControls)
            if (ctl.EncoderIdx >= 0) UpdateBlueprintLevel(ctl);
        foreach (var callout in _v2Callouts) UpdateBlueprintCalloutLevel(callout);
    }

    /// <summary>Arc + pointer follow the encoder's live position (0-1).</summary>
    private static void UpdateBlueprintLevel(V2HwControl ctl)
    {
        if (ctl.ValueArc == null || ctl.EncoderIdx < 0) return;
        var positions = App.StreamControllerKnobPositions;
        double v = ctl.EncoderIdx < positions.Length ? Math.Clamp(positions[ctl.EncoderIdx], 0f, 1f) : 0;
        if (Math.Abs(v - ctl.LastLevel) < 0.002) return;
        ctl.LastLevel = v;
        double t = ctl.ValueArc.StrokeThickness;
        ctl.ValueArc.Data = v < 0.004 ? null : BpArcGeometry(ctl.Diameter, t, 270 * v);
        ctl.ValueArc.Stroke = new SolidColorBrush(ctl.Color);
        if (ctl.ValueArc.Effect is DropShadowEffect fx) fx.Color = ctl.Color;
        if (ctl.Pointer != null) ctl.Pointer.Angle = -135 + 270 * v;
    }

    /// <summary>Arc on a circle of diameter d (inset by half the stroke), starting at -135° (bottom-left).</summary>
    private static Geometry BpArcGeometry(double d, double thickness, double sweepDeg)
    {
        double r = d / 2 - thickness / 2 - 1, c = d / 2;
        Point P(double deg) { double a = deg * Math.PI / 180; return new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)); }
        sweepDeg = Math.Clamp(sweepDeg, 0.5, 270);
        var fig = new PathFigure { StartPoint = P(-135), IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment(P(-135 + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }

    private void ApplyBlueprintState(V2HwControl ctl)
    {
        bool selected = IsV2ControlSelected(ctl);
        var a = ThemeManager.Accent;
        ctl.Outline.Stroke = new SolidColorBrush(selected ? V2SelectColor : BpLine(ctl.Hover ? (byte)0xFF : (byte)0x99));
        ctl.Outline.StrokeThickness = selected || ctl.Hover ? 2.6 : 1.6;
        ctl.Glow.Color = selected ? V2SelectColor : a;
        ctl.Glow.Opacity = selected ? 0.95 : ctl.Hover ? 0.75 : 0;

        foreach (var (badge, txt) in new[] { (ctl.Badge, ctl.BadgeText), (ctl.RowBadge, ctl.RowBadgeText) })
        {
            if (badge == null) continue;
            badge.BorderBrush = new SolidColorBrush(a);
            badge.Background = new SolidColorBrush(selected ? a : Color.FromRgb(0x0A, 0x13, 0x1E));
            txt.Foreground = new SolidColorBrush(selected ? Colors.White : ThemeManager.WithAlpha(a, 0xDD));
        }
        if (ctl.Row != null)
        {
            if (selected) ctl.Row.Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x26));
            else if (ctl.Hover) ctl.Row.Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x12));
            else ctl.Row.Background = Brushes.Transparent;
        }
    }

    private static void SetBlueprintIcon(MaterialIcon icon, MaterialIconKind? kind, Color color)
    {
        icon.Kind = kind ?? MaterialIconKind.Plus;
        icon.Foreground = new SolidColorBrush(kind != null ? color : BpLine(0x55));
        icon.Effect = kind != null
            ? new DropShadowEffect { Color = color, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.6 }
            : null;
    }

    private static MaterialIconKind? BlueprintActionIcon(string? action)
    {
        if (string.IsNullOrWhiteSpace(action) || action == "none") return null;
        return ActionPicker.ActionMeta.TryGetValue(action, out var meta) ? meta.Kind : MaterialIconKind.GestureTapButton;
    }

    private static MaterialIconKind? BlueprintTargetIcon(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target == "none") return null;
        return target switch
        {
            "sc_space_cycle" => MaterialIconKind.ViewDashboardOutline,
            "sc_page_cycle" => MaterialIconKind.BookOpenPageVariantOutline,
            _ => OsdOverlay.GetTargetIcon(target) ?? MaterialIconKind.Tune,
        };
    }

    // ── Drawing helpers ───────────────────────────────────────────────

    private static TextBlock BpText(string text, double size, Color color) => new()
    {
        Text = text, FontFamily = BpMono, FontSize = size, Foreground = new SolidColorBrush(color),
    };

    private static Line BpLineShape(double x1, double y1, double x2, double y2, Color color, bool dashed = false)
    {
        var l = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = new SolidColorBrush(color), StrokeThickness = 1, IsHitTestVisible = false };
        if (dashed) l.StrokeDashArray = new DoubleCollection { 4, 3 };
        return l;
    }

    private static Line BpDashedLine(double x1, double y1, double x2, double y2)
    {
        var l = BpLineShape(x1, y1, x2, y2, BpLine(0x30));
        l.StrokeDashArray = new DoubleCollection { 10, 4, 2, 4 }; // centre-line pattern
        return l;
    }
}
