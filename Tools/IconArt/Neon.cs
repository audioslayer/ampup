using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Material.Icons;

/// <summary>A 512 × 512 key picture drawn like neon signs: a hot thin core in a glowing tube on near-black glass.</summary>
sealed class Neon
{
    public const double Size = 512;
    private readonly DrawingVisual _root = new();
    private readonly List<(Geometry Shape, Brush Color, double Width, bool Fill, double Strength)> _tubes = new();

    /// <param name="mood">Color of the faint light behind everything.</param>
    public Neon(uint mood)
    {
        var c = C(mood);
        using var dc = _root.RenderOpen();
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(5, 6, 14)), null, new Rect(0, 0, Size, Size));
        var glow = new RadialGradientBrush { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.62, RadiusY = 0.62 };
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, c.R, c.G, c.B), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
        dc.DrawRectangle(glow, null, new Rect(0, 0, Size, Size));
    }

    public static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>One color, or a blend across the whole picture (down, or to the right).</summary>
    public static Brush B(params uint[] colors) => Blend(false, colors);
    public static Brush Across(params uint[] colors) => Blend(true, colors);

    private static Brush Blend(bool across, uint[] colors)
    {
        if (colors.Length == 1) return new SolidColorBrush(C(colors[0]));
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(across ? 70 : 0, across ? 0 : 60), EndPoint = new Point(across ? 442 : 0, across ? 0 : 360) };
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(C(colors[i]), i / (colors.Length - 1.0)));
        return brush;
    }

    public Neon Line(string path, Brush color, double width = 13, double strength = 1) => Line(Geometry.Parse(path), color, width, strength);
    public Neon Line(Geometry shape, Brush color, double width = 13, double strength = 1) { _tubes.Add((shape, color, width, false, strength)); return this; }

    /// <summary>A solid glowing shape.</summary>
    public Neon Fill(string path, Brush color, double strength = 1) => Fill(Geometry.Parse(path), color, strength);
    public Neon Fill(Geometry shape, Brush color, double strength = 1) { _tubes.Add((shape, color, 0, true, strength)); return this; }

    public Neon Dot(double x, double y, double r, Brush color, double strength = 1) => Fill(new EllipseGeometry(new Point(x, y), r, r), color, strength);
    public Neon Ring(double x, double y, double rx, double ry, Brush color, double width = 13, double turn = 0, double strength = 1) =>
        Line(new EllipseGeometry(new Point(x, y), rx, ry, new RotateTransform(turn, x, y)), color, width, strength);

    /// <summary>A Material icon as a neon tube sign.</summary>
    public Neon Glyph(MaterialIconKind kind, Brush color, double size = 290, double cx = 256, double cy = 215)
    {
        var shape = Geometry.Parse(MaterialIconDataProvider.GetData(kind)).Clone();
        shape.Transform = new MatrixTransform(size / 24, 0, 0, size / 24, cx - size / 2, cy - size / 2);
        _tubes.Add((shape, color, 7, false, 1));
        _tubes.Add((shape, color, 0, true, 0.34));
        return this;
    }

    public void Save(string file)
    {
        foreach (var layer in new[] { 0, 1, 2, 3 })
        {
            var visual = new DrawingVisual();
            if (layer < 2) visual.Effect = new BlurEffect { Radius = layer == 0 ? 58 : 20, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
            using (var dc = visual.RenderOpen())
            {
                // The blur layers need the whole picture as their bounds
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Size, Size));
                foreach (var (shape, color, width, fill, strength) in _tubes)
                {
                    dc.PushOpacity(strength * (layer == 0 ? 0.80 : layer == 1 ? 0.85 : 1));
                    if (fill)
                    {
                        if (layer < 3) dc.DrawGeometry(color, null, shape);
                    }
                    else
                    {
                        double w = layer switch { 0 => width * 2.4, 1 => width * 1.6, 2 => width, _ => width * 0.36 };
                        var brush = layer == 3 ? new SolidColorBrush(Color.FromArgb(0xD8, 255, 255, 255)) : color;
                        dc.DrawGeometry(null, new Pen(brush, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
                    }
                    dc.Pop();
                }
            }
            _root.Children.Add(visual);
        }
        var bitmap = new RenderTargetBitmap((int)Size, (int)Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(_root);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
