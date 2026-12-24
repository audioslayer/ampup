using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// The N3 as it looks on the desk, with live knobs: six screens, three buttons, a big knob and two
/// small ones. Same look and proportions as the Buttons page. Put it in a Viewbox to size it.
/// </summary>
public sealed class N3DeviceDrawing : Canvas
{
    public const double DrawingWidth = 760, DrawingHeight = 460;
    private const double KeySize = 120, KeyGap = 12, Inset = 44, ButtonSize = 72, RowY = 386;

    private sealed class Knob
    {
        public Ellipse Cap = null!;
        public Path Arc = null!;
        public RotateTransform Pointer = null!;
        public double Shown = -1;
    }

    private readonly Knob[] _knobs = new Knob[3];
    private readonly Image[] _keys = new Image[6];

    /// <summary>Clickable area of each knob, by encoder index.</summary>
    public Ellipse[] KnobHits { get; } = new Ellipse[3];

    /// <summary>Clickable area of each screen (0-5) and round button (6-8). They light up on hover.</summary>
    public Shape[] ButtonHits { get; } = new Shape[9];
    private readonly MaterialIcon[] _icons = new MaterialIcon[3];

    private static readonly Brush CapFill = Gradient(Color.FromRgb(0x3A, 0x3E, 0x46), Color.FromRgb(0x17, 0x19, 0x1D));
    private static readonly Brush CapEdge = Gradient(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));

    /// <summary>Encoder 1 is the big knob; 0 and 2 are the small ones, left and right.</summary>
    public static Point KnobCenter(int encoder) => encoder switch
    {
        1 => new Point(DrawingWidth - Inset - 110, Inset + KeySize + KeyGap / 2),
        0 => new Point(514, RowY),
        _ => new Point(664, RowY),
    };

    public static double KnobSize(int encoder) => encoder == 1 ? 220 : 112;

    public N3DeviceDrawing()
    {
        Width = DrawingWidth;
        Height = DrawingHeight;
        Add(new Rectangle
        {
            Width = DrawingWidth, Height = DrawingHeight, RadiusX = 42, RadiusY = 42, StrokeThickness = 1.6,
            Stroke = Gradient(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Fill = Gradient(Color.FromRgb(0x2B, 0x2E, 0x34), Color.FromRgb(0x10, 0x12, 0x15)),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 44, ShadowDepth = 14, Direction = 270, Opacity = 0.6 },
        }, 0, 0);
        // Glass around the screens
        Add(new Rectangle
        {
            Width = 3 * KeySize + 2 * KeyGap + 20, Height = 2 * KeySize + KeyGap + 20, RadiusX = 20, RadiusY = 20,
            Fill = new SolidColorBrush(Color.FromRgb(0x03, 0x04, 0x06)), Stroke = new SolidColorBrush(Line(0x18)), StrokeThickness = 1,
        }, Inset - 10, Inset - 10);
        for (int i = 0; i < 6; i++)
        {
            double x = Inset + i % 3 * (KeySize + KeyGap), y = Inset + i / 3 * (KeySize + KeyGap);
            Add(new Rectangle { Width = KeySize, Height = KeySize, RadiusX = 14, RadiusY = 14, Fill = new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x14)) }, x, y);
            _keys[i] = new Image { Width = KeySize, Height = KeySize, Stretch = Stretch.UniformToFill, Clip = new RectangleGeometry(new Rect(0, 0, KeySize, KeySize), 14, 14) };
            RenderOptions.SetBitmapScalingMode(_keys[i], BitmapScalingMode.HighQuality);
            Add(_keys[i], x, y);
            AddButtonHit(i, new Rectangle { Width = KeySize, Height = KeySize, RadiusX = 14, RadiusY = 14 }, x, y);
        }
        for (int i = 0; i < 3; i++)
        {
            double cx = Inset + KeySize / 2 + i * (KeySize + KeyGap);
            Add(Cap(ButtonSize - 12), cx - ButtonSize / 2 + 6, RowY - ButtonSize / 2 + 6);
            _icons[i] = new MaterialIcon { Width = 26, Height = 26, IsHitTestVisible = false };
            Add(_icons[i], cx - 13, RowY - 13);
            AddButtonHit(6 + i, new Ellipse { Width = ButtonSize - 12, Height = ButtonSize - 12 }, cx - ButtonSize / 2 + 6, RowY - ButtonSize / 2 + 6);
        }
        for (int e = 0; e < 3; e++) AddKnob(e);
    }

    private static Color Line(byte alpha) => Color.FromArgb(alpha, 0xDF, 0xE4, 0xEC);

    private static Brush Gradient(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    private static Ellipse Cap(double d) => new()
    {
        Width = d, Height = d, Fill = CapFill, Stroke = CapEdge, StrokeThickness = 1.6, IsHitTestVisible = false,
        Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 7, Direction = 270, Opacity = 0.8 },
    };

    private void Add(UIElement e, double x, double y)
    {
        SetLeft(e, x);
        SetTop(e, y);
        Children.Add(e);
    }

    private void AddButtonHit(int i, Shape hit, double x, double y)
    {
        hit.Fill = Brushes.Transparent;
        hit.StrokeThickness = 3;
        hit.Cursor = Cursors.Hand;
        hit.MouseEnter += (_, _) => PaintButton(i, true);
        hit.MouseLeave += (_, _) => PaintButton(i, false);
        ButtonHits[i] = hit;
        Add(hit, x, y);
    }

    /// <summary>Show what a round button does; null = nothing set.</summary>
    public void SetButtonIcon(int i, MaterialIconKind? kind)
    {
        _icons[i].Kind = kind ?? MaterialIconKind.Plus;
        _icons[i].Foreground = new SolidColorBrush(Line(kind != null ? (byte)0xFF : (byte)0x55));
    }

    private void AddKnob(int e)
    {
        var knob = _knobs[e] = new Knob();
        double d = KnobSize(e), x = KnobCenter(e).X - d / 2, y = KnobCenter(e).Y - d / 2, thick = Math.Max(4, d * 0.035);
        Path Arc(Brush? stroke) => new()
        {
            Stroke = stroke, StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false,
        };
        var track = Arc(new SolidColorBrush(Color.FromRgb(0x2E, 0x32, 0x39)));
        track.Data = ArcShape(d, thick, 270);
        Add(track, x, y);
        knob.Arc = Arc(null);
        Add(knob.Arc, x, y);
        knob.Cap = Cap(d * 0.78);
        Add(knob.Cap, x + d * 0.11, y + d * 0.11);
        knob.Pointer = new RotateTransform(-135);
        var pointer = new Grid { Width = d, Height = d, RenderTransform = knob.Pointer, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
        pointer.Children.Add(new Border
        {
            Width = Math.Max(3.4, d * 0.022), Height = d * 0.12, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, d * 0.15, 0, 0), Background = new SolidColorBrush(Line(0xEE)),
        });
        Add(pointer, x, y);
        KnobHits[e] = new Ellipse { Width = d, Height = d, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
        Add(KnobHits[e], x, y);
    }

    /// <summary>Arc from bottom left, clockwise, inside a d x d box.</summary>
    private static Geometry ArcShape(double d, double thick, double sweep)
    {
        double r = d / 2 - thick / 2 - 1;
        Point At(double deg) => new(d / 2 + r * Math.Sin(deg * Math.PI / 180), d / 2 - r * Math.Cos(deg * Math.PI / 180));
        var figure = new PathFigure { StartPoint = At(-135), IsFilled = false };
        figure.Segments.Add(new ArcSegment(At(-135 + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true));
        var shape = new PathGeometry { Figures = { figure } };
        shape.Freeze();
        return shape;
    }

    /// <summary>What the six screens show; null = dark.</summary>
    public void SetKey(int slot, ImageSource? image) => _keys[slot].Source = image;

    private readonly string?[] _drawn = new string?[6]; // settings each picture was made from

    /// <summary>Show what's on the Home keys and what the buttons do. Only draws keys that changed.</summary>
    public void ShowButtons(AppConfig? config)
    {
        for (int i = 0; i < ButtonHits.Length; i++)
        {
            var button = config?.N3.Buttons.FirstOrDefault(b => b.Idx == ButtonIdx(i));
            if (i >= 6) SetButtonIcon(i - 6, AmpUp.Views.ButtonsView.N3ActionIcon(button));
            ButtonHits[i].ToolTip = AmpUp.Views.BindingsView.ButtonTip(button);
        }
        for (int slot = 0; slot < 6; slot++)
        {
            var key = config?.N3.DisplayKeys.FirstOrDefault(k => k.Idx == slot);
            string settings = key == null ? "" : Newtonsoft.Json.JsonConvert.SerializeObject(key);
            if (_drawn[slot] == settings) continue;
            _drawn[slot] = settings;
            try { SetKey(slot, key == null ? null : StreamControllerDisplayRenderer.CreateEditorPreview(key, 160)); }
            catch (Exception ex) { Logger.Log($"N3 key {slot}: {ex.Message}"); }
        }
    }

    /// <summary>Button index in the settings of a key (0-5) or round button (6-8), see <see cref="ButtonHits"/>.</summary>
    public static int ButtonIdx(int i) => i < 6 ? 100 + i : AmpUp.Views.ButtonsView.StreamControllerSideButtonBase + i - 6;

    public ImageSource? KeyImage(int slot) => _keys[slot].Source;

    /// <summary>Light up a key or round button as if the mouse was on it.</summary>
    public void PaintButton(int i, bool hover) => ButtonHits[i].Stroke = hover ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xCC)) : null;

    /// <summary>Turn a knob to a level, 0 to 1.</summary>
    public void SetLevel(int encoder, double level)
    {
        var knob = _knobs[encoder];
        level = Math.Clamp(level, 0, 1);
        if (Math.Abs(level - knob.Shown) < 0.002) return;
        knob.Shown = level;
        knob.Pointer.Angle = -135 + 270 * level;
        knob.Arc.Data = level < 0.004 ? null : ArcShape(KnobSize(encoder), knob.Arc.StrokeThickness, 270 * level);
    }

    /// <summary>Mark a knob as selected, hovered or neither, in the current accent color.</summary>
    public void PaintKnob(int encoder, bool selected, bool hover)
    {
        var knob = _knobs[encoder];
        var a = ThemeManager.Accent;
        knob.Arc.Stroke = new SolidColorBrush(a);
        knob.Arc.Effect = new DropShadowEffect { Color = a, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.7 };
        knob.Cap.Stroke = selected || hover ? new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x99)) : CapEdge;
        knob.Cap.StrokeThickness = selected || hover ? 3 : 1.6;
    }
}
