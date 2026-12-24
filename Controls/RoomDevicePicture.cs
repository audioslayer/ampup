using System.Windows;
using System.Windows.Media;

namespace AmpUp.Controls;

public enum RoomDeviceShape { Strip, Bars, WallBars, Panels, Backlight, Bulb, Lamp, Keyboard, Mouse, Headset, Memory, Fan, TurnUp }

/// <summary>
/// A room light as it looks on the wall or desk, glowing in the colors it's showing. Drawn in a
/// 120 x 90 box and scaled to fit. Grey while it's off.
/// </summary>
public sealed class RoomDevicePicture : FrameworkElement
{
    private const double BoxW = 120, BoxH = 90;

    private static readonly Color BodyColor = Color.FromRgb(0x2B, 0x2E, 0x34);
    private static readonly Brush Body = Frozen(new SolidColorBrush(BodyColor));
    private static readonly Pen Edge = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Color Unlit = Color.FromRgb(0x4A, 0x50, 0x5A);

    private readonly RoomDeviceShape _shape;
    private Color[] _colors = Array.Empty<Color>(); // empty = off

    public RoomDevicePicture(RoomDeviceShape shape)
    {
        _shape = shape;
        IsHitTestVisible = false;
    }

    /// <summary>Colors along the light, first to last. Null or empty = off.</summary>
    public void Show(Color[]? colors)
    {
        colors ??= Array.Empty<Color>();
        if (colors.AsSpan().SequenceEqual(_colors)) return;
        _colors = colors;
        InvalidateVisual();
    }

    /// <summary>The drawing that fits a Govee model, by model number and then by name.</summary>
    public static RoomDeviceShape ShapeFor(GoveeDeviceConfig dev)
    {
        string text = $"{AmbienceSync.GetProductName(dev.Sku)} {dev.Name}".ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);
        if (Has("backlight", "dreamview")) return RoomDeviceShape.Backlight;
        if (Has("wall light")) return RoomDeviceShape.WallBars;
        if (Has("light bar")) return RoomDeviceShape.Bars;
        if (Has("panel", "glide")) return RoomDeviceShape.Panels;
        if (Has("bulb", "flood")) return RoomDeviceShape.Bulb;
        if (Has("lamp", "aura")) return RoomDeviceShape.Lamp;
        if (Has("strip", "rope", "string", "curtain", "neon", "outdoor")) return RoomDeviceShape.Strip;
        return AmbienceSync.GetSegmentCount(dev) > 1 ? RoomDeviceShape.Strip : RoomDeviceShape.Bulb;
    }

    public static RoomDeviceShape ShapeFor(CorsairDevice dev) => dev.Type switch
    {
        "keyboard" => RoomDeviceShape.Keyboard,
        "mouse" or "mousemat" => RoomDeviceShape.Mouse,
        "headset" => RoomDeviceShape.Headset,
        "memory" => RoomDeviceShape.Memory,
        _ => RoomDeviceShape.Fan,
    };

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }

    private bool Lit => _colors.Length > 0;

    /// <summary>Color at a point along the light, 0-1.</summary>
    private Color At(double t)
    {
        if (!Lit) return Unlit;
        double at = Math.Clamp(t, 0, 1) * (_colors.Length - 1);
        int i = (int)at;
        return i + 1 >= _colors.Length ? _colors[^1] : ThemeManager.Mix(_colors[i], _colors[i + 1], at - i);
    }

    /// <summary>How much light a color gives, 0-1. Black must not darken what's behind it.</summary>
    public static double Light(Color c) => Math.Sqrt(Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0);

    private Brush Fill(double t) => Frozen(new SolidColorBrush(At(t)));

    private Pen Stroke(double t, double width, byte alpha = 255) => Frozen(new Pen(Frozen(new SolidColorBrush(ThemeManager.WithAlpha(At(t), alpha))), width)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / BoxW, ActualHeight / BoxH);
        if (scale <= 0) return;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - BoxW * scale) / 2, (ActualHeight - BoxH * scale) / 2));
        if (Lit)
            for (int i = 0; i < 3; i++) // light thrown on the wall
            {
                var c = At(i / 2.0);
                dc.DrawEllipse(Frozen(new RadialGradientBrush(ThemeManager.WithAlpha(c, (byte)(0x78 * Light(c))), ThemeManager.WithAlpha(c, 0))), null, new Point(24 + 36 * i, 45), 44, 45);
            }
        Draw(dc);
        dc.Pop();
    }

    private void Draw(DrawingContext dc)
    {
        switch (_shape)
        {
            case RoomDeviceShape.Strip:
                Path(dc, 36, 7, t => new Point(12 + 96 * t, 45 + 20 * Math.Sin(t * Math.PI * 2.5)));
                break;
            case RoomDeviceShape.Bars:
                for (int bar = 0; bar < 2; bar++)
                {
                    double x = bar == 0 ? 36 : 72;
                    dc.DrawRoundedRectangle(Body, Edge, new Rect(x - 5, 74, 22, 6), 3, 3);
                    Tube(dc, new Rect(x, 10, 12, 65), bar / 2.0, bar / 2.0 + 0.5);
                }
                break;
            case RoomDeviceShape.WallBars:
                for (int bar = 0; bar < 6; bar++)
                    Tube(dc, new Rect(12 + bar * 17, 14 + (bar % 3) * 7, 10, 48), bar / 6.0, (bar + 1) / 6.0);
                break;
            case RoomDeviceShape.Panels:
                foreach (var (x, y, t) in new[] { (26, 34, 0.0), (49, 47, 0.25), (72, 34, 0.5), (95, 47, 0.75), (49, 21, 0.4), (72, 60, 0.6) })
                    dc.DrawGeometry(Fill(t), Edge, Hexagon(x, y, 14));
                break;
            case RoomDeviceShape.Backlight:
                // Around the back of the screen: up the left side, across, down the right side
                Path(dc, 30, 9, t => t < 0.25 ? new Point(20, 72 - 208 * t) : t < 0.75 ? new Point(20 + 160 * (t - 0.25), 20) : new Point(100, 20 + 208 * (t - 0.75)));
                dc.DrawRoundedRectangle(Body, Edge, new Rect(22, 22, 76, 47), 4, 4);
                dc.DrawRoundedRectangle(Body, Edge, new Rect(48, 74, 24, 4), 2, 2);
                break;
            case RoomDeviceShape.Bulb:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(50, 58, 20, 20), 4, 4);
                dc.DrawEllipse(Fill(0.5), Edge, new Point(60, 37), 23, 23);
                dc.DrawEllipse(Frozen(new RadialGradientBrush(Color.FromArgb(Lit ? (byte)(0xB0 * Light(At(0.5))) : (byte)0x20, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))), null, new Point(60, 37), 17, 17);
                break;
            case RoomDeviceShape.Lamp:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(40, 78, 40, 5), 2.5, 2.5);
                Tube(dc, new Rect(55, 6, 10, 72), 0, 1);
                break;
            case RoomDeviceShape.Keyboard:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(8, 24, 104, 42), 5, 5);
                for (int row = 0; row < 4; row++)
                    for (int key = 0; key < 12; key++)
                        dc.DrawRoundedRectangle(Fill(key / 11.0), null, new Rect(12.5 + key * 8, 28.5 + row * 8.6, 6.4, 7), 1.5, 1.5);
                break;
            case RoomDeviceShape.Mouse:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(42, 14, 36, 62), 18, 18);
                dc.DrawRoundedRectangle(Fill(0.2), null, new Rect(57, 22, 6, 14), 3, 3);
                dc.DrawEllipse(Fill(0.8), null, new Point(60, 58), 7, 7);
                break;
            case RoomDeviceShape.Headset:
                Arc(dc, new Point(60, 46), 30, 180, 360, 16, 6, 0, 1);
                dc.DrawRoundedRectangle(Fill(0), Edge, new Rect(22, 44, 14, 28), 6, 6);
                dc.DrawRoundedRectangle(Fill(1), Edge, new Rect(84, 44, 14, 28), 6, 6);
                break;
            case RoomDeviceShape.Memory:
                for (int stick = 0; stick < 4; stick++)
                {
                    dc.DrawRoundedRectangle(Body, Edge, new Rect(24 + stick * 20, 18, 12, 58), 2, 2);
                    dc.DrawRoundedRectangle(Fill(stick / 3.0), null, new Rect(24 + stick * 20, 14, 12, 12), 3, 3);
                }
                break;
            case RoomDeviceShape.Fan:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(24, 9, 72, 72), 10, 10);
                Arc(dc, new Point(60, 45), 28, 0, 360, 28, 7, 0, 1);
                dc.DrawEllipse(Fill(0.5), null, new Point(60, 45), 8, 8);
                break;
            case RoomDeviceShape.TurnUp:
                dc.DrawRoundedRectangle(Body, Edge, new Rect(4, 24, 112, 42), 7, 7);
                for (int knob = 0; knob < 5; knob++)
                {
                    var center = new Point(16 + knob * 22, 46);
                    Arc(dc, center, 8, 180, 360, 3, 4, knob / 5.0, (knob + 1) / 5.0);
                    dc.DrawEllipse(Body, Edge, center, 5, 5);
                }
                break;
        }
    }

    /// <summary>A light tube, its colors running bottom to top.</summary>
    private void Tube(DrawingContext dc, Rect r, double from, double to)
    {
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
        for (int i = 0; i <= 4; i++) fill.GradientStops.Add(new GradientStop(At(from + (to - from) * i / 4.0), i / 4.0));
        dc.DrawRoundedRectangle(Frozen(fill), Edge, r, r.Width / 2, r.Width / 2);
    }

    private void Path(DrawingContext dc, int steps, double width, Func<double, Point> at)
    {
        for (int i = 0; i < steps; i++)
            dc.DrawLine(Stroke((i + 0.5) / steps, width), at(i / (double)steps), at((i + 1.0) / steps));
    }

    private void Arc(DrawingContext dc, Point center, double radius, double fromDeg, double toDeg, int steps, double width, double from, double to)
    {
        Point On(double deg) => new(center.X + radius * Math.Cos(deg * Math.PI / 180), center.Y + radius * Math.Sin(deg * Math.PI / 180));
        for (int i = 0; i < steps; i++)
            dc.DrawLine(Stroke(from + (to - from) * (i + 0.5) / steps, width), On(fromDeg + (toDeg - fromDeg) * i / steps), On(fromDeg + (toDeg - fromDeg) * (i + 1) / steps));
    }

    private static Geometry Hexagon(double x, double y, double r)
    {
        var points = Enumerable.Range(0, 6).Select(i => new Point(x + r * Math.Cos(i * Math.PI / 3), y + r * Math.Sin(i * Math.PI / 3))).ToArray();
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(points[0], true, true);
            c.PolyLineTo(points[1..], true, true);
        }
        g.Freeze();
        return g;
    }
}
