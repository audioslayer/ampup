using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AmpUp.Core.Models;

namespace AmpUp.Controls;

/// <summary>
/// A small picture of the real thing playing a light effect: one knob, the whole Turn Up or a room.
/// The colors come from the same engine that drives the lights, so the picture does what they do.
/// Mute, music and the like are acted out, since the effects would stand still without them.
/// </summary>
public sealed class MiniLights : FrameworkElement
{
    public enum Scene { Knob, TurnUp, Room }

    public static Size SizeOf(Scene scene) => scene switch
    {
        Scene.Knob => new Size(76, 60),
        Scene.TurnUp => new Size(104, 48),
        _ => new Size(98, 61),
    };

    private const int RoomLights = 7;

    private readonly Scene _scene;
    private RgbController? _engine; // made when the picture is first shown; most pickers stay hidden
    private Color _color1, _color2;
    private readonly LightEffect _effect;
    private readonly float[] _positions = new float[5];
    private readonly LinearGradientBrush[] _rings;
    private readonly RadialGradientBrush[] _glows;
    private readonly SolidColorBrush[] _lights = Enumerable.Range(0, RoomLights).Select(_ => new SolidColorBrush(Unlit)).ToArray();
    private readonly RotateTransform[] _pointers = Enumerable.Range(0, 5).Select(_ => new RotateTransform()).ToArray();
    private ScrollViewer? _scroller;
    private bool _inView = true;

    public MiniLights(Scene scene, LightEffect effect)
    {
        _scene = scene;
        _effect = effect;
        (Width, Height) = (SizeOf(scene).Width, SizeOf(scene).Height);
        IsHitTestVisible = false;
        _rings = Enumerable.Range(0, scene == Scene.Knob ? 1 : 5).Select(_ => new LinearGradientBrush(
            new GradientStopCollection { new(Unlit, 0), new(Unlit, 0.5), new(Unlit, 1) }, 0)).ToArray();
        _glows = Enumerable.Range(0, scene == Scene.Knob ? 3 : 5).Select(_ => new RadialGradientBrush(Colors.Transparent, Colors.Transparent)).ToArray();

        ResetColors();

        IsVisibleChanged += (_, _) => Watch(IsVisible);
        Loaded += (_, _) =>
        {
            _scroller = null;
            for (DependencyObject? up = this; up != null && _scroller == null; up = VisualTreeHelper.GetParent(up)) _scroller = up as ScrollViewer;
            Watch(IsVisible);
        };
        Unloaded += (_, _) => Watch(false);
    }

    // ── Colors ────────────────────────────────────────────────────────

    private static readonly Color Unlit = Color.FromRgb(0x1A, 0x1C, 0x22), MutedRed = Color.FromRgb(0xFF, 0x2D, 0x3D);

    /// <summary>The colors an effect is shown in until it has its own.</summary>
    private static (Color, Color) ColorsOf(LightEffect effect)
    {
        var c1 = EffectPickerControl.EffectColors.GetValueOrDefault(effect, ThemeManager.Accent);
        return effect switch
        {
            LightEffect.MicStatus => (Color.FromRgb(0x22, 0xC5, 0x5E), MutedRed),
            LightEffect.DeviceMute => (Color.FromRgb(0x38, 0xBD, 0xF8), MutedRed),
            LightEffect.ProgramMute or LightEffect.AppGroupMute => (Vivid(c1), MutedRed),
            LightEffect.ObsLive => (Color.FromRgb(0x30, 0x30, 0x40), Color.FromRgb(0xFF, 0x10, 0x20)),
            LightEffect.ColorBlendMute => (Color.FromRgb(0xA8, 0x55, 0xF7), Color.FromRgb(0x22, 0xD3, 0xEE)),
            LightEffect.PositionBlendMute => (Color.FromRgb(0xFB, 0x92, 0x3C), Color.FromRgb(0x34, 0xD3, 0x99)),
            _ => (Vivid(c1), Vivid(EffectPickerControl.GetCompanionColor(effect, c1))),
        };
    }

    /// <summary>Lights shine stronger than the soft colors used for icons.</summary>
    private static Color Vivid(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 1 || (max - min) / max < 0.12) return c; // white and grey stay as they are
        double floor = min * 0.45;
        byte Pull(byte v) => (byte)Math.Clamp((floor + (v - min) / (max - min) * (max - floor)) * 255 / max, 0, 255);
        return Color.FromRgb(Pull(c.R), Pull(c.G), Pull(c.B));
    }

    /// <summary>Back to the effect's usual colors.</summary>
    public void ResetColors()
    {
        var usual = EffectPickerControl.EffectColors.GetValueOrDefault(_effect, ThemeManager.Accent);
        // The Room page plays effects in exactly these
        var (c1, c2) = _scene == Scene.Room ? (usual, EffectPickerControl.GetCompanionColor(_effect, usual)) : ColorsOf(_effect);
        SetColors(c1, c2);
    }

    /// <summary>Play the effect in these colors.</summary>
    public void SetColors(Color c1, Color c2)
    {
        if (_engine != null && c1 == _color1 && c2 == _color2) return;
        (_color1, _color2) = (c1, c2);
        if (_engine != null) Configure(_engine);
    }

    private RgbController StartEngine()
    {
        var engine = new RgbController { RoomLook = _scene == Scene.Room };
        engine.SetBrightness(100);
        engine.SetAudioBandsProvider(ActedMusic);
        engine.SetKnobLevelProvider(_ => ActedMusic()[1]);
        Configure(engine);
        return engine;
    }

    private void Configure(RgbController engine)
    {
        var (c1, c2) = (_color1, _color2);
        if (_scene != Scene.Knob)
        {
            engine.UpdateGlobalConfig(new GlobalLightConfig
            {
                Enabled = true, Effect = _effect, R = c1.R, G = c1.G, B = c1.B, R2 = c2.R, G2 = c2.G, B2 = c2.B,
            });
            return;
        }
        engine.UpdateConfig(new List<LightConfig>
        {
            new()
            {
                Idx = 0, Effect = _effect, R = c1.R, G = c1.G, B = c1.B, R2 = c2.R, G2 = c2.G, B2 = c2.B, ProgramName = "app",
                ProgramStatusUnmutedEffect = LightEffect.SingleColor,
                DeviceColors =
                {
                    new DeviceColorEntry { DeviceId = "a", R = 0x22, G = 0xD3, B = 0xEE },
                    new DeviceColorEntry { DeviceId = "b", R = 0xF5, G = 0x9E, B = 0x0B },
                },
            },
        });
    }

    // ── Acting ────────────────────────────────────────────────────────

    private static double s_time;

    /// <summary>Two beats a second, with the higher tones moving on their own.</summary>
    private static float[] ActedMusic()
    {
        double beat = Math.Exp(-(s_time % 0.5) * 6), t = s_time;
        float Tone(double speed, double shift) => (float)Math.Clamp(0.45 + 0.35 * Math.Sin(t * speed + shift) + 0.2 * Math.Sin(t * speed * 2.7 + shift * 3), 0.05, 1);
        return new[] { (float)(0.15 + 0.85 * beat), (float)(0.2 + 0.6 * beat), Tone(5.1, 0), Tone(6.7, 2), Tone(8.3, 4) };
    }

    private static bool FollowsKnob(LightEffect e) => e is LightEffect.ColorBlend or LightEffect.ColorBlendMute or LightEffect.PositionFill
        or LightEffect.PositionBlend or LightEffect.BlendSweep or LightEffect.PositionBlendMute or LightEffect.CycleFill or LightEffect.RainbowFill
        or LightEffect.AudioPositionBlend or LightEffect.DevicePositionFill;

    private void Act(RgbController engine)
    {
        // The room has no knobs: its effects run as if they were all the way up.
        float position = _scene == Scene.Room ? 1 : FollowsKnob(_effect) ? (float)(0.56 + 0.44 * Math.Sin(s_time * 1.25)) : 0.72f;
        Array.Fill(_positions, position);
        bool muted = s_time % 4 > 2.6;
        engine.SetMicMuted(muted);
        engine.SetMasterMuted(muted);
        engine.SetObsLive(s_time % 5 > 1.5);
        engine.SetDefaultOutputDevice(s_time % 5 > 2.5 ? "b" : "a");
        for (int k = 0; k < (_scene == Scene.Knob ? 1 : 5); k++)
        {
            engine.SetTargetMuted(k, muted);
            if (_effect == LightEffect.ProgramStatus) engine.SetProgramState(k, s_time % 6 < 4.4, s_time % 6 is > 2.4 and < 4.4);
            else engine.SetProgramMuted(k, muted);
            engine.SetAppGroupMuted(k, muted);
        }
    }

    // ── Playing ───────────────────────────────────────────────────────

    private static readonly HashSet<MiniLights> s_shown = new();
    private static readonly DispatcherTimer s_timer = MakeTimer();
    private static int s_frame;

    private static DispatcherTimer MakeTimer()
    {
        // The Turn Up shows 20 frames a second as well
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            s_frame++;
            s_time += 0.05;
            foreach (var picture in s_shown.ToArray())
            {
                if (Window.GetWindow(picture) is not { WindowState: not WindowState.Minimized }) continue;
                if (s_frame % 5 == 0) picture._inView = picture.IsInView();
                if (picture._inView) picture.Paint();
            }
        };
        return timer;
    }

    private void Watch(bool on)
    {
        if (on)
        {
            _inView = IsInView();
            if (_inView) Paint(); // no dark tiles until the next frame
            s_shown.Add(this);
            s_timer.Start();
        }
        else if (s_shown.Remove(this) && s_shown.Count == 0) s_timer.Stop();
    }

    /// <summary>Pictures scrolled out of sight don't have to play.</summary>
    private bool IsInView()
    {
        if (_scroller == null || !_scroller.IsAncestorOf(this)) return true;
        var spot = TransformToAncestor(_scroller).TransformBounds(new Rect(0, 0, Width, Height));
        return spot.Bottom > 0 && spot.Top < _scroller.ActualHeight;
    }

    private void Paint()
    {
        _engine ??= StartEngine();
        Act(_engine);
        if (_engine.RenderOffline(_positions) is not { } frame) return;
        // A real light still looks bright at a level that is nearly black on a screen
        Color Led(int i)
        {
            var (r, g, b) = (frame[i * 3], frame[i * 3 + 1], frame[i * 3 + 2]);
            double max = Math.Max(r, Math.Max(g, b)), lift = max < 1 ? 1 : Math.Pow(max / 255, -0.55);
            return Color.FromRgb((byte)Math.Min(255, r * lift), (byte)Math.Min(255, g * lift), (byte)Math.Min(255, b * lift));
        }
        // A light that's off looks like dark glass, not a hole
        static Color Glass(Color c) => Color.FromRgb(Math.Max(c.R, Unlit.R), Math.Max(c.G, Unlit.G), Math.Max(c.B, Unlit.B));
        static void Glow(RadialGradientBrush brush, Color c, byte strength)
        {
            byte alpha = (byte)(strength * Math.Max(c.R, Math.Max(c.G, c.B)) / 255);
            brush.GradientStops[0].Color = Color.FromArgb(alpha, c.R, c.G, c.B);
            brush.GradientStops[1].Color = Color.FromArgb(0, c.R, c.G, c.B);
        }

        if (_scene == Scene.Room)
        {
            for (int i = 0; i < RoomLights; i++) _lights[i].Color = Glass(Led(i * 14 / (RoomLights - 1)));
            for (int i = 0; i < 5; i++) Glow(_glows[i], Led(i * 14 / 4), 0xA8);
            return;
        }
        for (int k = 0; k < _rings.Length; k++)
        {
            for (int led = 0; led < 3; led++) _rings[k].GradientStops[led].Color = Glass(Led(k * 3 + led));
            _pointers[k].Angle = -135 + 270 * _positions[k];
        }
        for (int i = 0; i < _glows.Length; i++) Glow(_glows[i], Led(_scene == Scene.Knob ? i : i * 3 + 1), 0x78);
    }

    // ── Drawing ───────────────────────────────────────────────────────

    private static readonly Brush CapFill = Frozen(new LinearGradientBrush(Color.FromRgb(0x45, 0x49, 0x51), Color.FromRgb(0x17, 0x19, 0x1D), 90));
    private static readonly Brush Plate = Frozen(new LinearGradientBrush(Color.FromRgb(0x24, 0x27, 0x2D), Color.FromRgb(0x0A, 0x0B, 0x0F), 90));
    private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x06, 0x0B, 0x12)));
    private static readonly Brush Furniture = Frozen(new SolidColorBrush(Color.FromRgb(0x3E, 0x45, 0x51)));
    private static readonly Pen CapEdge = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0x5F, 0x6A)), 1));
    private static readonly Pen PlateEdge = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x3E, 0x42, 0x4B)), 1));

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }

    // Drawn once: from then on only the colors and angles of the brushes change.
    protected override void OnRender(DrawingContext dc)
    {
        switch (_scene)
        {
            case Scene.Knob:
                for (int i = 0; i < 3; i++) dc.DrawEllipse(_glows[i], null, new Point(14 + i * 24, i == 1 ? 13 : 30), 24, 24);
                DrawKnob(dc, 0, new Point(38, 34), 25.5, 9, 18.5);
                break;
            case Scene.TurnUp:
                dc.DrawRoundedRectangle(Plate, PlateEdge, new Rect(0.5, 0.5, 103, 47), 9, 9);
                for (int k = 0; k < 5; k++) dc.DrawEllipse(_glows[k], null, new Point(13 + k * 19.5, 20), 13, 15);
                for (int k = 0; k < 5; k++)
                {
                    double x = 13 + k * 19.5;
                    DrawKnob(dc, k, new Point(x, 22), 7.6, 3.4, 5.2);
                    dc.DrawRoundedRectangle(CapFill, null, new Rect(x - 3.5, 34, 7, 7), 1.5, 1.5);
                }
                break;
            default:
                DrawRoom(dc);
                break;
        }
    }

    private void DrawKnob(DrawingContext dc, int k, Point center, double radius, double thickness, double cap)
    {
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(center.X - radius, center.Y), false, false);
            g.ArcTo(new Point(center.X + radius, center.Y), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        dc.DrawGeometry(null, new Pen(_rings[k], thickness), arc);
        dc.DrawEllipse(CapFill, CapEdge, center, cap, cap);
        (_pointers[k].CenterX, _pointers[k].CenterY) = (center.X, center.Y);
        dc.PushTransform(_pointers[k]);
        double width = Math.Max(1.2, cap * 0.12);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(center.X - width / 2, center.Y - cap * 0.84, width, cap * 0.42), width / 2, width / 2);
        dc.Pop();
    }

    /// <summary>A desk with a lamp, light bars, a screen, wall lights and a PC, lit from left to right.</summary>
    private void DrawRoom(DrawingContext dc)
    {
        Pen Line(int light, double width) => new(_lights[light], width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.PushClip(Frozen(new RectangleGeometry(new Rect(0, 0, 98, 61), 9, 9)));
        dc.DrawRectangle(Dark, null, new Rect(0, 0, 98, 61));
        for (int i = 0; i < 5; i++) dc.DrawEllipse(_glows[i], null, new Point(9 + i * 20, i is 0 or 4 ? 32 : 22), 30, 40);

        dc.DrawRoundedRectangle(Furniture, null, new Rect(5, 51, 88, 2.4), 1.2, 1.2);
        for (int i = 0; i < 4; i++) dc.DrawLine(Line(i < 2 ? 2 : i + 1, 3), new Point(34 + i * 9, 16), new Point(37.5 + i * 9, 8));
        dc.DrawRectangle(Furniture, null, new Rect(9.4, 38, 1.8, 13));
        dc.DrawEllipse(_lights[0], null, new Point(10.3, 34), 5.6, 5.6);
        dc.DrawRoundedRectangle(_lights[1], null, new Rect(20, 26, 4.6, 25), 2.3, 2.3);
        dc.DrawRoundedRectangle(_lights[5], null, new Rect(73.4, 26, 4.6, 25), 2.3, 2.3);
        dc.DrawRectangle(Furniture, null, new Rect(46, 45, 6, 6));
        dc.DrawRoundedRectangle(Dark, new Pen(_lights[3], 1.8), new Rect(30, 23, 38, 22), 2.5, 2.5);
        dc.DrawRoundedRectangle(CapFill, null, new Rect(83, 31, 11, 20), 2, 2);
        dc.DrawEllipse(null, new Pen(_lights[6], 1.9), new Point(88.5, 40), 3.6, 3.6);
        dc.Pop();
    }
}
