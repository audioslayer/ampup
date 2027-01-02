using System.Windows;
using System.Windows.Media;

namespace AmpUp.Controls;

public enum RoomDeviceShape { Strip, Bars, WallBars, Panels, Backlight, Bulb, Lamp, Keyboard, Mouse, Headset, Memory, Fan, TurnUp, Rope, GamingBacklight, FanController, LinkHub, GamingMouse, Dac, RamSticks, Motherboard }

/// <summary>
/// A room light as it looks on the wall or desk, glowing in the colors it's showing. Drawn in a
/// 120 x 90 box and scaled to fit. Grey while it's off.
/// </summary>
public sealed class RoomDevicePicture : FrameworkElement
{
    private const double BoxW = 120, BoxH = 90;

    private static readonly Color BodyColor = Color.FromRgb(0x2B, 0x2E, 0x34);
    private static readonly Brush Body = Down(Color.FromRgb(0x4B, 0x50, 0x59), BodyColor, Color.FromRgb(0x1A, 0x1C, 0x20));
    private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x18)));
    private static readonly Brush Metal = Across(Color.FromRgb(0x6E, 0x74, 0x7E), Color.FromRgb(0xE4, 0xE8, 0xEE), Color.FromRgb(0x5A, 0x60, 0x6A));
    private static readonly Brush Plastic = Across(Color.FromRgb(0x9A, 0xA0, 0xAA), Color.FromRgb(0xEE, 0xF1, 0xF5), Color.FromRgb(0x84, 0x8A, 0x95));
    /// <summary>Laid over a light so it looks round: bright along one side, darker at the other.</summary>
    private static readonly Brush Round = Across(Color.FromArgb(0x10, 255, 255, 255), Color.FromArgb(0x78, 255, 255, 255), Color.FromArgb(0x00, 0, 0, 0), Color.FromArgb(0x58, 0, 0, 0));
    private static readonly Brush Glass = Frozen(new LinearGradientBrush(Color.FromRgb(0x2A, 0x30, 0x3A), Color.FromRgb(0x0B, 0x0D, 0x11), 55));
    private static readonly Color Milk = Color.FromRgb(0x46, 0x4C, 0x58); // a light's cover in a dark room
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

    /// <summary>In full color like on its box, whatever it's doing now; grey while it's off.</summary>
    /// <param name="brightness">0-100, dims the colors a little.</param>
    public void ShowProduct(bool on, int brightness = 100)
    {
        double bright = 0.6 + 0.4 * Math.Clamp(brightness, 0, 100) / 100;
        Show(on ? ProductColors(_shape).Select(c => Color.FromRgb((byte)(c.R * bright), (byte)(c.G * bright), (byte)(c.B * bright))).ToArray() : null);
    }

    private static Color[] ProductColors(RoomDeviceShape shape)
    {
        static Color[] Of(params uint[] colors) => colors.Select(c => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)).ToArray();
        return shape switch
        {
            RoomDeviceShape.Bulb => Of(0xA855F7),
            RoomDeviceShape.GamingMouse => Of(0x22D3EE, 0x00B8FC),
            RoomDeviceShape.Dac => Of(0xA855F7, 0x22D3EE),
            RoomDeviceShape.Bars => Of(0x22D3EE, 0x3B82F6, 0xA855F7, 0xEC4899, 0xFB7185),
            RoomDeviceShape.WallBars => Of(0x22D3EE, 0x3B82F6, 0x8B5CF6, 0xEC4899, 0xF97316, 0xFACC15),
            RoomDeviceShape.Rope => Of(0x2DD4BF, 0x3B82F6, 0xA855F7, 0xF43F5E, 0xFB923C),
            RoomDeviceShape.Backlight or RoomDeviceShape.GamingBacklight => Of(0x22D3EE, 0x6366F1, 0xD946EF, 0xF43F5E),
            _ => Of(0xF43F5E, 0xFACC15, 0x22C55E, 0x22D3EE, 0x6366F1, 0xD946EF),
        };
    }

    /// <summary>Live colors, bright enough for a small picture. The brightest one becomes full, unless it's nearly black.</summary>
    public void ShowBright(Color[]? colors)
    {
        int max = colors is { Length: > 0 } ? colors.Max(c => Math.Max(c.R, Math.Max(c.G, c.B))) : 0;
        double gain = max == 0 ? 1 : Math.Min(5, 255.0 / max);
        Show(colors?.Select(c => Brighten(c, gain)).ToArray());
    }

    /// <summary>Brighter, and a little more colorful.</summary>
    public static Color Brighten(Color c, double gain)
    {
        double r = c.R * gain, g = c.G * gain, b = c.B * gain, grey = (r + g + b) / 3;
        byte Strong(double v) => (byte)Math.Clamp(grey + (v - grey) * 1.5, 0, 255);
        return Color.FromRgb(Strong(r), Strong(g), Strong(b));
    }

    /// <summary>The drawing that fits a Govee model, by model number and then by name.</summary>
    public static RoomDeviceShape ShapeFor(GoveeDeviceConfig dev)
    {
        string text = $"{AmbienceSync.GetProductName(dev.Sku)} {dev.Name}".ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);
        if (Has("dreamview g1", "g1s", "gaming light")) return RoomDeviceShape.GamingBacklight;
        if (Has("backlight", "dreamview")) return RoomDeviceShape.Backlight;
        if (Has("wall light")) return RoomDeviceShape.WallBars;
        if (Has("light bar")) return RoomDeviceShape.Bars;
        if (Has("panel", "glide")) return RoomDeviceShape.Panels;
        if (Has("bulb", "flood")) return RoomDeviceShape.Bulb;
        if (Has("lamp", "aura")) return RoomDeviceShape.Lamp;
        if (Has("rope", "neon")) return RoomDeviceShape.Rope;
        if (Has("strip", "string", "curtain", "outdoor")) return RoomDeviceShape.Strip;
        return AmbienceSync.GetSegmentCount(dev) > 1 ? RoomDeviceShape.Strip : RoomDeviceShape.Bulb;
    }

    public static RoomDeviceShape ShapeFor(CorsairDevice dev) => dev.Type switch
    {
        "keyboard" => RoomDeviceShape.Keyboard,
        "mouse" or "mousemat" => RoomDeviceShape.Mouse,
        "headset" => RoomDeviceShape.Headset,
        "memory" => RoomDeviceShape.Memory,
        _ when dev.Name.Contains("Commander", StringComparison.OrdinalIgnoreCase) || dev.Name.Contains("Lighting Node", StringComparison.OrdinalIgnoreCase) => RoomDeviceShape.FanController,
        _ when dev.Name.Contains("Hub", StringComparison.OrdinalIgnoreCase) => RoomDeviceShape.LinkHub,
        _ => RoomDeviceShape.Fan,
    };

    private static Brush Down(params Color[] colors) => Gradient(new Point(0, 1), colors);

    private static Brush Across(params Color[] colors) => Gradient(new Point(1, 0), colors);

    private static Brush Gradient(Point end, Color[] colors)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = end };
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(colors[i], i / (colors.Length - 1.0)));
        return Frozen(brush);
    }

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

    /// <summary>The light's milky cover with its color behind it, so it can still be seen when the light is dark.</summary>
    private Color Cover(double t)
    {
        if (!Lit) return Unlit;
        var c = At(t);
        static byte Mix(byte light, byte milk) => (byte)(255 - (255 - light) * (255 - milk) / 255);
        double dim = 1 - Light(c) * 0.75; // a bright light hides its cover
        return Color.FromRgb(Mix(c.R, (byte)(Milk.R * dim)), Mix(c.G, (byte)(Milk.G * dim)), Mix(c.B, (byte)(Milk.B * dim)));
    }

    private Brush Fill(double t) => Frozen(new SolidColorBrush(Cover(t)));

    private Pen Stroke(double t, double width, byte alpha = 255) => Frozen(new Pen(Frozen(new SolidColorBrush(ThemeManager.WithAlpha(Cover(t), alpha))), width)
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
                Point OnStrip(double t) => new(12 + 96 * t, 45 + 20 * Math.Sin(t * Math.PI * 2.5));
                Path(dc, 36, 9, OnStrip);
                for (int led = 0; led < 13; led++)
                    dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb((byte)(0x50 + (Lit ? 0xA0 * Light(At(led / 12.0)) : 0)), 255, 255, 255))), null, OnStrip(0.02 + led * 0.08), 1.7, 1.7);
                break;
            case RoomDeviceShape.Rope:
                // A coil lying down, from the outer loop to the inner one
                static Point OnRope(double t)
                {
                    double angle = 0.5 + t * Math.PI * 2 * 2.85, size = 1 - 0.56 * t;
                    return new Point(60 - 9 * t + 50 * size * Math.Cos(angle), 43 + 5 * t + 27 * size * Math.Sin(angle));
                }
                var side = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x22, 0x25, 0x2B))), 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                var shine = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255))), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                const int parts = 90;
                for (int i = 0; i < parts; i++)
                    dc.DrawLine(side, OnRope(i / (double)parts) + new Vector(0, 3.2), OnRope((i + 1.0) / parts) + new Vector(0, 3.2));
                Path(dc, parts, 6.5, OnRope);
                var top = new StreamGeometry(); // in one go, or the see-through ends show where they overlap
                using (var c = top.Open())
                {
                    c.BeginFigure(OnRope(0) - new Vector(0, 1.7), false, false);
                    c.PolyLineTo(Enumerable.Range(1, parts).Select(i => OnRope(i / (double)parts) - new Vector(0, 1.7)).ToArray(), true, true);
                }
                top.Freeze();
                dc.DrawGeometry(null, shine, top);
                break;
            case RoomDeviceShape.Bars:
                for (int bar = 0; bar < 2; bar++)
                    StandingBar(dc, bar == 0 ? 38 : 82, 6, 68, 17, bar / 2.0, bar / 2.0 + 0.5);
                break;
            case RoomDeviceShape.WallBars:
                // Six half-round tubes in a white housing, hung at an angle
                for (int bar = 0; bar < 6; bar++)
                {
                    dc.PushTransform(new RotateTransform(24, 18 + bar * 17, 45));
                    var tube = new Rect(13 + bar * 17 - 0.5, 14, 10, 62);
                    dc.DrawRoundedRectangle(Plastic, null, new Rect(tube.X - 0.8, tube.Y - 2, tube.Width + 1.6, tube.Height + 4), 2.5, 2.5);
                    Tube(dc, tube, bar / 6.0, (bar + 1) / 6.0);
                    dc.Pop();
                }
                break;
            case RoomDeviceShape.Panels:
                foreach (var (x, y, t) in new[] { (26, 34, 0.0), (49, 47, 0.25), (72, 34, 0.5), (95, 47, 0.75), (49, 21, 0.4), (72, 60, 0.6) })
                {
                    dc.DrawGeometry(Plastic, null, Hexagon(x, y, 14.4));
                    dc.DrawGeometry(Fill(t), null, Hexagon(x, y, 13));
                    dc.DrawGeometry(PanelShine, null, Hexagon(x, y, 13));
                }
                break;
            case RoomDeviceShape.Backlight:
                Monitor(dc, new Rect(14, 10, 92, 56), camera: false);
                break;
            case RoomDeviceShape.GamingBacklight:
                // Light strip behind the screen, camera on top, a slim bar at each side, all on one desk
                Monitor(dc, new Rect(21, 17, 78, 46), camera: true);
                SlimBar(dc, 8.5, 0.12, 0);
                SlimBar(dc, 111.5, 0.88, 1);
                break;
            case RoomDeviceShape.Bulb:
                dc.DrawRoundedRectangle(Metal, null, new Rect(50.5, 66, 19, 14), 2, 2);
                for (int thread = 0; thread < 3; thread++)
                    dc.DrawLine(new Pen(Dark, 1), new Point(50.5, 70.5 + thread * 3.6), new Point(69.5, 69 + thread * 3.6));
                dc.DrawRoundedRectangle(Dark, null, new Rect(55, 80, 10, 4), 2, 2);
                dc.DrawGeometry(Plastic, null, BulbNeck);
                dc.DrawGeometry(Fill(0.5), null, BulbDome);
                dc.DrawGeometry(BulbShade, null, BulbDome);
                dc.DrawEllipse(Frozen(new RadialGradientBrush(Color.FromArgb(Lit ? (byte)(0x60 + 0x80 * Light(At(0.5))) : (byte)0x48, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))), null, new Point(52, 24), 14, 13);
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
            case RoomDeviceShape.GamingMouse:
                // Seen from above: a wide thumb rest, split buttons, a metal wheel, three bars beside it and the logo in the palm
                dc.DrawGeometry(Body, Edge, MouseShell);
                dc.DrawGeometry(Dark, null, MouseGrip);
                dc.DrawGeometry(MouseShine, null, MouseShell);
                var seam = new Pen(Dark, 1.4);
                dc.DrawLine(seam, new Point(61, 7), new Point(61, 40));
                dc.DrawLine(seam, new Point(41, 41), new Point(61, 40));
                dc.DrawLine(seam, new Point(61, 40), new Point(81, 41));
                dc.DrawRoundedRectangle(Dark, null, new Rect(56.5, 12, 9, 20), 4.5, 4.5);
                dc.DrawRoundedRectangle(Plastic, null, new Rect(58, 14, 6, 16), 3, 3);
                for (int notch = 0; notch < 4; notch++) dc.DrawLine(new Pen(Dark, 0.9), new Point(58, 17 + notch * 3.4), new Point(64, 17 + notch * 3.4));
                for (int bar = 0; bar < 3; bar++) dc.DrawRoundedRectangle(Fill(0), null, new Rect(44.5, 17 + bar * 6, 2.8, 4.4), 1.2, 1.2);
                dc.DrawEllipse(Stroke(1, 1, 60).Brush, null, new Point(61, 62), 10.5, 10.5);
                dc.DrawGeometry(null, Stroke(1, 3), MouseLogo);
                break;
            case RoomDeviceShape.Dac:
                // A low metal box with an antenna, a light on top, a dark display and a glowing ring around each knob
                dc.DrawRoundedRectangle(Dark, Edge, new Rect(33, 9, 4, 32), 2, 2);
                dc.DrawRoundedRectangle(Dark, null, new Rect(24, 68, 72, 7), 2, 2);
                dc.DrawRoundedRectangle(Plastic, Edge, new Rect(6, 37, 108, 34), 5, 5);
                dc.DrawRoundedRectangle(Fill(0), null, new Rect(46, 34.6, 28, 3.2), 1.6, 1.6);
                dc.DrawRoundedRectangle(Dark, null, new Rect(38, 45, 44, 18), 9, 9);
                foreach (double bar in new[] { 0, 1, 2, 3, 4, 5 })
                {
                    double high = new[] { 4, 7, 9, 6, 8, 3.5 }[(int)bar];
                    dc.DrawRoundedRectangle(Fill(1), null, new Rect(50 + bar * 3.6, 54 - high / 2, 1.9, high), 0.9, 0.9);
                }
                foreach (double x in new[] { 22.0, 98.0 })
                {
                    dc.DrawEllipse(Dark, null, new Point(x, 54), 12, 12);
                    dc.DrawEllipse(Plastic, Stroke(1, 2.6), new Point(x, 54), 10.2, 10.2);
                    dc.DrawLine(new Pen(Dark, 1.4), new Point(x, 46.5), new Point(x, 50));
                }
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
            case RoomDeviceShape.RamSticks:
                // Two sticks side by side, standing in their slots, with the light bar along the whole top edge
                foreach (double left in new[] { 27.0, 65.0 })
                {
                    dc.DrawRoundedRectangle(Dark, null, new Rect(left - 3, 4, 34, 82), 3, 3);
                    dc.DrawRoundedRectangle(Body, Edge, new Rect(left + 9, 7, 19, 76), 2, 2);
                    for (int fin = 0; fin < 4; fin++) dc.DrawRoundedRectangle(Dark, null, new Rect(left + 14, 13 + fin * 17.5, 9, 11), 1.5, 1.5);
                    for (int led = 0; led < 15; led++) dc.DrawRectangle(Fill(led / 14.0), null, new Rect(left, 78 - led * 5.07, 8, 5.2));
                }
                break;
            case RoomDeviceShape.Motherboard:
                // Socket, memory slots, cooled chipset and the light along the right edge
                dc.DrawRoundedRectangle(Body, Edge, new Rect(24, 4, 72, 82), 3, 3);
                dc.DrawRoundedRectangle(Metal, null, new Rect(28, 8, 8, 30), 2, 2);
                dc.DrawRoundedRectangle(Plastic, Edge, new Rect(42, 13, 22, 22), 2, 2);
                dc.DrawRectangle(Dark, null, new Rect(46, 17, 14, 14));
                for (int slot = 0; slot < 4; slot++) dc.DrawRoundedRectangle(Dark, null, new Rect(69 + slot * 4.6, 9, 3, 32), 1, 1);
                for (int slot = 0; slot < 3; slot++) dc.DrawRoundedRectangle(Dark, null, new Rect(30, 48 + slot * 12, 38, 4), 1.5, 1.5);
                dc.DrawRoundedRectangle(Metal, Edge, new Rect(73, 52, 17, 17), 3, 3);
                dc.DrawRoundedRectangle(Fill(0), null, new Rect(93, 44, 3.4, 38), 1.7, 1.7);
                dc.DrawRoundedRectangle(Fill(0), null, new Rect(73, 72, 17, 2.6), 1.3, 1.3);
                break;
            case RoomDeviceShape.Fan:
                Fan(dc, new Rect(23, 8, 74, 74));
                break;
            case RoomDeviceShape.FanController:
                // The box, in front of a fan it runs: the fans carry the lights
                Fan(dc, new Rect(8, 4, 62, 62));
                var box = new Rect(42, 40, 72, 43);
                dc.DrawRoundedRectangle(Body, Edge, box, 3, 3);
                for (int port = 0; port < 6; port++)
                {
                    dc.DrawRectangle(Dark, null, new Rect(box.X + 7 + port * 9, box.Y, 6.5, 4.5));
                    dc.DrawRectangle(Dark, null, new Rect(box.X + 7 + port * 9, box.Bottom - 4.5, 6.5, 4.5));
                    dc.DrawRectangle(Fill(port / 5.0), null, new Rect(box.X + 7 + port * 9, box.Y + 7, 6.5, 1.6));
                }
                dc.DrawRectangle(Dark, null, new Rect(box.Right - 4, box.Y + 13, 4, 7));
                dc.DrawRectangle(Dark, null, new Rect(box.Right - 4, box.Y + 25, 4, 7));
                break;
            case RoomDeviceShape.LinkHub:
                Fan(dc, new Rect(8, 4, 66, 66));
                var cable = Frozen(new Pen(Dark, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                dc.DrawLine(cable, new Point(76, 80), new Point(60, 86));
                dc.DrawLine(cable, new Point(104, 46), new Point(112, 32));
                var hub = new Rect(70, 42, 42, 42);
                dc.DrawRoundedRectangle(Body, Edge, hub, 6, 6);
                dc.DrawRoundedRectangle(null, Edge, new Rect(hub.X + 6, hub.Y + 6, 30, 30), 4, 4);
                dc.DrawRectangle(Dark, null, new Rect(hub.X, hub.Y + 13, 4, 16));
                dc.DrawRectangle(Dark, null, new Rect(hub.X + 13, hub.Bottom - 4, 16, 4));
                dc.DrawRoundedRectangle(Fill(0.5), null, new Rect(hub.X + 13, hub.Y + 19, 16, 3), 1.5, 1.5);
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

    private static readonly Geometry MouseShell = Frozen(Geometry.Parse("M 47,7 C 52,4 70,4 75,7 C 81,13 83,28 82,42 C 86,56 82,74 73,81 C 66,86 54,86 47,81 C 40,76 30,68 29,58 C 28,51 36,48 39,42 C 39,28 41,13 47,7 Z"));
    private static readonly Geometry MouseGrip = Frozen(Geometry.Parse("M 38.5,45 C 41,54 41,66 46,77 C 38,72 32,65 31,58 C 30.5,52.5 36,50 38.5,45 Z"));
    /// <summary>A plain ring where the logo glows.</summary>
    private static readonly Geometry MouseLogo = Frozen(Geometry.Parse("M 67.5,62 A 6.5,6.5 0 1 1 54.5,62 A 6.5,6.5 0 1 1 67.5,62 Z"));
    private static readonly Brush MouseShine = Frozen(new LinearGradientBrush(Color.FromArgb(0x30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 75));
    private static readonly Geometry BulbDome = Frozen(Geometry.Parse("M 60,5 C 75,5 84,16 84,29 C 84,42 73,48 71.5,58 L 48.5,58 C 47,48 36,42 36,29 C 36,16 45,5 60,5 Z"));
    private static readonly Geometry BulbNeck = Frozen(Geometry.Parse("M 47.5,56 L 72.5,56 L 70,67 L 50,67 Z"));
    private static readonly Brush BulbShade = Frozen(new RadialGradientBrush(new GradientStopCollection
        { new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(0x50, 0, 0, 0), 1) }) { Center = new Point(0.42, 0.36), GradientOrigin = new Point(0.42, 0.36), RadiusX = 0.72, RadiusY = 0.72 });
    private static readonly Brush PanelShine = Frozen(new LinearGradientBrush(Color.FromArgb(0x50, 255, 255, 255), Color.FromArgb(0x28, 0, 0, 0), 70));

    /// <summary>A light bar on its round foot: black body, glowing face.</summary>
    private void StandingBar(DrawingContext dc, double x, double top, double height, double width, double from, double to)
    {
        double bottom = top + height;
        dc.DrawEllipse(Body, Edge, new Point(x, bottom + 6), width * 0.95, 4);
        dc.DrawRoundedRectangle(Body, null, new Rect(x - width * 0.32, bottom - 6, width * 0.64, 11), 2, 2);
        dc.DrawRoundedRectangle(Body, Edge, new Rect(x - width / 2, top, width, height), 3, 3);
        Tube(dc, new Rect(x - width / 2 + 2, top + 2.5, width - 4, height - 5), from, to);
    }

    /// <summary>A thin light bar on a small flat foot, as tall as the screen beside it.</summary>
    private void SlimBar(DrawingContext dc, double x, double from, double to)
    {
        dc.DrawRoundedRectangle(Body, Edge, new Rect(x - 6.5, 73, 13, 3.5), 1.5, 1.5);
        dc.DrawRectangle(Body, null, new Rect(x - 2, 69, 4, 5));
        dc.DrawRoundedRectangle(Body, null, new Rect(x - 4, 17, 8, 53), 3, 3);
        Tube(dc, new Rect(x - 3, 18.5, 6, 50), from, to);
    }

    /// <summary>A screen from the front, with the light behind it showing around the edges.</summary>
    private void Monitor(DrawingContext dc, Rect r, bool camera)
    {
        // Up the left side, across, down the right side
        Point Around(double t) => t < 0.25 ? new Point(r.Left + 2, r.Bottom - 5 - (r.Height - 7) * t * 4)
            : t < 0.75 ? new Point(r.Left + 2 + (r.Width - 4) * (t - 0.25) * 2, r.Top + 2) : new Point(r.Right - 2, r.Top + 2 + (r.Height - 7) * (t - 0.75) * 4);
        if (Lit) // spreads out over the wall
            for (int i = 0; i < 14; i++)
            {
                var c = At((i + 0.5) / 14);
                var glow = new RadialGradientBrush(ThemeManager.WithAlpha(c, (byte)(0x80 * Light(c))), ThemeManager.WithAlpha(c, 0));
                dc.DrawEllipse(Frozen(glow), null, Around((i + 0.5) / 14), 15, 15);
            }
        Path(dc, 30, 6, Around);
        double middle = r.X + r.Width / 2;
        dc.DrawRectangle(Body, null, new Rect(middle - 4, r.Bottom - 1, 8, 11));
        dc.DrawRoundedRectangle(Body, Edge, new Rect(middle - 16, r.Bottom + 10, 32, 3.5), 1.5, 1.5);
        dc.DrawRoundedRectangle(Dark, Edge, r, 2.5, 2.5);
        var picture = new Rect(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 5.5);
        dc.DrawRoundedRectangle(Glass, null, picture, 1.5, 1.5);
        if (Lit) // the screen shows about what the light behind it does
        {
            var shown = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.35) };
            for (int i = 0; i <= 4; i++) shown.GradientStops.Add(new GradientStop(ThemeManager.WithAlpha(At(i / 4.0), 0x70), i / 4.0));
            dc.DrawRoundedRectangle(Frozen(shown), null, picture, 1.5, 1.5);
        }
        if (!camera) return;
        dc.DrawRoundedRectangle(Body, Edge, new Rect(middle - 6, r.Top - 5.5, 12, 6.5), 2, 2);
        dc.DrawEllipse(Dark, Edge, new Point(middle, r.Top - 2.3), 1.9, 1.9);
    }

    private void Fan(DrawingContext dc, Rect r)
    {
        double s = r.Width / 74;
        var middle = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        dc.DrawRoundedRectangle(Body, Edge, r, 7 * s, 7 * s);
        foreach (double x in new[] { r.Left + 6 * s, r.Right - 6 * s })
            foreach (double y in new[] { r.Top + 6 * s, r.Bottom - 6 * s })
                dc.DrawEllipse(Dark, null, new Point(x, y), 2.4 * s, 2.4 * s);
        dc.DrawEllipse(Dark, null, middle, 34 * s, 34 * s);
        Arc(dc, middle, 31.5 * s, 0, 360, 32, 4.5 * s, 0, 1);
        // Curved blades, a little lit by the ring
        for (int blade = 0; blade < 9; blade++)
        {
            double a = blade * Math.PI * 2 / 9;
            Point On(double angle, double radius) => new(middle.X + radius * s * Math.Cos(angle), middle.Y + radius * s * Math.Sin(angle));
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(On(a, 9), true, true);
                c.QuadraticBezierTo(On(a + 0.15, 20), On(a + 0.55, 28), true, true);
                c.LineTo(On(a + 1.08, 28), true, true);
                c.QuadraticBezierTo(On(a + 0.7, 19), On(a + 0.6, 9), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(Frozen(new SolidColorBrush(ThemeManager.Mix(Color.FromRgb(0x3A, 0x3E, 0x46), Cover((a + 0.8) % (Math.PI * 2) / (Math.PI * 2)), Lit ? 0.3 : 0))), null, g);
        }
        dc.DrawEllipse(Body, Edge, middle, 10 * s, 10 * s);
    }

    /// <summary>A light tube, its colors running bottom to top.</summary>
    private void Tube(DrawingContext dc, Rect r, double from, double to)
    {
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
        for (int i = 0; i <= 4; i++) fill.GradientStops.Add(new GradientStop(Cover(from + (to - from) * i / 4.0), i / 4.0));
        double corner = Math.Min(r.Width / 2, 3);
        dc.DrawRoundedRectangle(Frozen(fill), null, r, corner, corner);
        dc.DrawRoundedRectangle(Round, null, r, corner, corner);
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
