using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>The palette picked for a scene, ready to paint with. Very dark colors are lifted: on a light they'd just look off.</summary>
public sealed class SceneColors
{
    internal readonly RoomScenes.Rgb[] Stops;

    private SceneColors(RoomScenes.Rgb[] stops) => Stops = stops;

    public static SceneColors From(ColorPalette palette)
    {
        var stops = new RoomScenes.Rgb[9];
        for (int i = 0; i < stops.Length; i++)
        {
            var (r, g, b) = palette.Sample(i / 8f);
            float max = Math.Max(r, Math.Max(g, b)) / 255f;
            float lift = max is > 0.03f and < 0.6f ? 0.6f / max : 1f;
            stops[i] = new RoomScenes.Rgb(r / 255f * lift, g / 255f * lift, b / 255f * lift);
        }
        return new SceneColors(stops);
    }
}

/// <summary>
/// The older effects as pictures for the room lights. They keep their idea and follow the palette, but every section
/// of a light gets its own color and nothing goes black for long. The knobs still play the strips.
/// </summary>
public static partial class RoomScenes
{
    /// <summary>Colors to paint with: the effect's own, or the palette picked on the Room page.</summary>
    private readonly struct Paint
    {
        private readonly Rgb[] _stops;
        public Paint(Rgb[] stops) => _stops = stops;
        public Rgb At(float v) => Ramp(_stops, v);

        /// <summary>Goes round: the last color runs back into the first.</summary>
        public Rgb Loop(float v)
        {
            float at = Frac(v) * _stops.Length;
            int i = Math.Min((int)at, _stops.Length - 1);
            return Mix(_stops[i], _stops[(i + 1) % _stops.Length], at - i);
        }
    }

    private static Rgb[] Row(params int[] colors) => Array.ConvertAll(colors, Hex);

    private static readonly Rgb White = new(1f, 1f, 1f);

    private static readonly Rgb[] Spectrum = Row(0xFF0000, 0xFF8C00, 0xDCFF00, 0x00FF3C, 0x00DCFF, 0x1E32FF, 0xA000FF, 0xFF00A0);
    private static readonly Rgb[] Flames = Row(0x960000, 0xE61400, 0xFF4600, 0xFF8200, 0xFFBE28, 0xFFE678);
    private static readonly Rgb[] Dawn = Row(0x2814A0, 0x8C1EB4, 0xFF2864, 0xFF6E1E, 0xFFB932, 0xFFE68C);
    private static readonly Rgb[] Vivid = Row(0xFF1E64, 0xFF7800, 0xFFD200, 0x00E678, 0x00B4FF, 0x7828FF);
    private static readonly Rgb[] Cool = Row(0x1E28FF, 0x0082FF, 0x00D2FF, 0x5A3CFF, 0xBE28FF);

    /// <summary>The colors each effect was designed with.</summary>
    private static readonly Dictionary<LightEffect, Rgb[]> OwnColors = new()
    {
        [LightEffect.Scanner] = Row(0xFF0A28, 0xFF3C00, 0xFF0078, 0x7800FF),
        [LightEffect.RainbowScanner] = Spectrum,
        [LightEffect.MeteorRain] = Row(0x283CFF, 0x00B4FF, 0x8C3CFF, 0xFF50C8, 0xFFB450),
        [LightEffect.CometTrail] = Row(0x78FFFF, 0x00B4FF, 0x283CFF, 0x8C14FF, 0xDC1E96),
        [LightEffect.ColorWave] = Row(0x00C8FF, 0x2846FF, 0x9628FF, 0xFF28AA, 0xFF7850),
        [LightEffect.SparkleRain] = Row(0x3228DC, 0x0078FF, 0x00D2E6, 0xA03CFF, 0xFF64C8),
        [LightEffect.Sparkle] = Row(0x4628D2, 0x8C32FF, 0xFF46B4, 0xFFA03C),
        [LightEffect.ColorTwinkle] = Vivid,
        [LightEffect.Starfield] = Row(0x1428C8, 0x3C28E6, 0x7828DC, 0x0078FF),
        [LightEffect.StarlightCanopy] = Row(0x0050E6, 0x3C28FF, 0x8C28F0, 0xE628B4, 0x00B4C8),
        [LightEffect.Breathing] = Cool,
        [LightEffect.BreathingSync] = Row(0x00D2C8, 0x0082FF, 0x5032FF, 0xBE32FF, 0xFF50A0),
        [LightEffect.Fire] = Flames,
        [LightEffect.FireWall] = Flames,
        [LightEffect.Candle] = Row(0xC83200, 0xFF6400, 0xFF8C1E, 0xFFBE50),
        [LightEffect.DualRacer] = Row(0x00BEFF, 0x3C3CFF, 0xC81EDC, 0xFF1E3C),
        [LightEffect.Collision] = Row(0x00A0FF, 0x5A3CFF, 0xFF28B4, 0xFF6400, 0xFFC828),
        [LightEffect.Lightning] = Row(0x1432C8, 0x2850FF, 0x5A32F0, 0x9632F0),
        [LightEffect.Rainfall] = Row(0x0046DC, 0x008CFF, 0x00C8F0, 0x5A5AFF),
        [LightEffect.Drip] = Row(0x0064FF, 0x00C8FF, 0x00F0B4, 0x7850FF),
        [LightEffect.PoliceLights] = Row(0xFF0014, 0x003CFF),
        [LightEffect.Matrix] = Row(0x008C1E, 0x00D232, 0x28FF50, 0x00B464),
        [LightEffect.Shockwave] = Spectrum,
        [LightEffect.RippleRoom] = Row(0x0050FF, 0x00A0FF, 0x00E6DC, 0x7850FF, 0xE650DC),
        [LightEffect.NovaBurst] = Row(0xFFC83C, 0xFF5A1E, 0xFF1E8C, 0x8228FF, 0x1E50FF),
        [LightEffect.Vortex] = Row(0x5A14FF, 0x1478FF, 0x00E1E6, 0xE628DC, 0xFF2878),
        [LightEffect.Tidal] = Row(0x0A14B4, 0x0050FF, 0x0096FF, 0x00D2DC, 0x00FFB4),
        [LightEffect.Glitch] = Row(0x00FFDC, 0x0064FF, 0xAA00FF, 0xFF0096),
        [LightEffect.Bloom] = Row(0x9632E6, 0xE63CC8, 0xFF5078, 0xFF965A, 0xFFD278),
        [LightEffect.FireflyGarden] = Row(0x005A78, 0x008C50, 0x32B428, 0xC8FF28, 0xFFC828),
        [LightEffect.Sparkler] = Row(0xFF5000, 0xFFA01E, 0xFFDC64, 0xFF3C8C),
        [LightEffect.BlackHole] = Row(0x4614DC, 0x9628FF, 0xFF3CB4, 0xFF7828, 0xFFC850),
        [LightEffect.SpotsFade] = Row(0x00DC8C, 0x00B4FF, 0x5A46FF, 0xDC3CDC, 0xFF6464, 0xFFB43C),
        [LightEffect.FractalMotion] = Row(0x0050FF, 0x00D2D2, 0x7832FF, 0xFF3CA0, 0xFFA03C),
        [LightEffect.NoiseMap] = Row(0x1E3CDC, 0x00AADC, 0x00D278, 0xC8DC28, 0xFF7828),
        [LightEffect.ColorMelt] = Row(0xFF2850, 0xFF7814, 0xFFBE28, 0xFF46A0, 0x8C32FF),
        [LightEffect.Sunrise] = Dawn,
        [LightEffect.SunsetGlow] = Dawn,
        [LightEffect.Lava] = Row(0x960000, 0xD21400, 0xFF3C00, 0xFF8200, 0xFFD250),
        [LightEffect.LavaLamp] = Row(0x7814DC, 0xE61E8C, 0xFF3C3C, 0xFF8214, 0xFFC83C),
        [LightEffect.CloudShift] = Row(0x3C5AFF, 0x64A0FF, 0xA078FF, 0xFF8CC8, 0xFFB48C),
        [LightEffect.ColorClouds] = Row(0x283CFF, 0x00B4FF, 0x8232FF, 0xFF32BE, 0xFF7850),
        [LightEffect.Heartbeat] = Row(0x960032, 0xE60028, 0xFF1E3C, 0xFF5064),
        [LightEffect.PingPong] = Row(0x00E6B4, 0x00A0FF, 0x6446FF, 0xFF3CB4),
        [LightEffect.Wheel] = Row(0x7850FF, 0x00B4FF, 0x00E6A0, 0xFFC828, 0xFF3C82),
        [LightEffect.TheaterChase] = Row(0xFF1E3C, 0xFFB41E, 0xFF3CAA, 0x5A46FF, 0x00BEFF),
        [LightEffect.Kaleidoscope] = Vivid,
        [LightEffect.Mirage] = Row(0xFF6432, 0xFFAA46, 0xFF5A8C, 0xA050F0, 0x3C82FF),
        [LightEffect.SpectrumPulse] = Spectrum,
        [LightEffect.MovingPanes] = Row(0x0096FF, 0x00DCC8, 0x7846FF, 0xFF46AA, 0xFFA03C),
    };

    /// <summary>Repainted effects that always keep their own colors.</summary>
    public static bool KeepsOwnColors(LightEffect effect) => effect is LightEffect.Matrix or LightEffect.FireWall or LightEffect.RainbowScanner
        or LightEffect.Shockwave or LightEffect.Vortex or LightEffect.Tidal or LightEffect.Glitch;

    private static Rgb Look(LightEffect effect, float x, float y, float t, SceneColors? colors)
    {
        if (!OwnColors.TryGetValue(effect, out var own)) return default;
        var p = new Paint(colors == null || KeepsOwnColors(effect) ? own : colors.Stops);
        return effect switch
        {
            LightEffect.Scanner => Sweep(p, x, y, t, false),
            LightEffect.RainbowScanner => Sweep(p, x, y, t, true),
            LightEffect.MeteorRain => Meteors(p, x, y, t),
            LightEffect.CometTrail => BigComet(p, x, y, t),
            LightEffect.ColorWave => Waves(p, x, y, t),
            LightEffect.SparkleRain => Twinkles(p, x, y + t * 0.22f, t, 0.62f, 0.75f) + Glow(p, x, y, t, 0.10f),
            LightEffect.Sparkle => Twinkles(p, x, y, t * 1.6f, 0.72f, 0.9f) + Glow(p, x, y, t, 0.10f),
            LightEffect.ColorTwinkle => Twinkles(p, x, y, t, 0.12f, 0.12f),
            LightEffect.Starfield => Stars(p, x, y, t, false),
            LightEffect.StarlightCanopy => Stars(p, x, y, t, true),
            LightEffect.Breathing => Breathe(p, x, y, t, 0f),
            LightEffect.BreathingSync => Breathe(p, x, y, t, 0.75f),
            LightEffect.Fire => Burn(p, x, y, t, 0.95f),
            LightEffect.FireWall => Burn(p, x, y, t * 1.25f, 1.25f),
            LightEffect.Candle => Candles(p, x, y, t),
            LightEffect.DualRacer => Racers(p, x, y, t),
            LightEffect.Collision => Collide(p, x, y, t),
            LightEffect.Lightning => Bolts(p, x, y, t),
            LightEffect.Rainfall => Drops(p, x, y, t, 11, 1.15f, 0.26f),
            LightEffect.Drip => Drops(p, x, y, t, 6, 2.6f, 0.30f),
            LightEffect.PoliceLights => Police(p, x, y, t),
            LightEffect.Matrix => Code(p, x, y, t),
            LightEffect.Shockwave => Shocks(p, x, y, t),
            LightEffect.RippleRoom => Ripples(p, x, y, t),
            LightEffect.NovaBurst => Nova(p, x, y, t),
            LightEffect.Vortex => Swirl(p, x, y, t),
            LightEffect.Tidal => Tide(p, x, y, t),
            LightEffect.Glitch => Broken(p, x, y, t),
            LightEffect.Bloom => Flowers(p, x, y, t),
            LightEffect.FireflyGarden => Fireflies(p, x, y, t),
            LightEffect.Sparkler => Sparks(p, x, y, t),
            LightEffect.BlackHole => Hole(p, x, y, t),
            LightEffect.SpotsFade => Spots(p, x, y, t),
            LightEffect.FractalMotion => Folds(p, x, y, t),
            LightEffect.NoiseMap => Heights(p, x, y, t),
            LightEffect.ColorMelt => Melt(p, x, y, t),
            LightEffect.Sunrise => Sun(p, x, y, t, 0.5f - 0.5f * MathF.Cos(MathF.Tau * t / 48f)),
            LightEffect.SunsetGlow => Sun(p, x, y, t, 0.42f + 0.12f * MathF.Sin(t * 0.2f)),
            LightEffect.Lava => Crust(p, x, y, t),
            LightEffect.LavaLamp => Wax(p, x, y, t),
            LightEffect.CloudShift => Clouds(p, x, y, t, 0.9f),
            LightEffect.ColorClouds => Clouds(p, x, y, t, 1.7f),
            LightEffect.Heartbeat => Beat(p, x, y, t),
            LightEffect.PingPong => Ball(p, x, y, t),
            LightEffect.Wheel => Spokes(p, x, y, t),
            LightEffect.TheaterChase => Marquee(p, x, y, t),
            LightEffect.Kaleidoscope => Mirrors(p, x, y, t),
            LightEffect.Mirage => Haze(p, x, y, t),
            LightEffect.SpectrumPulse => Pulses(p, x, y, t),
            LightEffect.MovingPanes => Panes(p, x, y, t),
            _ => default,
        };
    }

    /// <summary>A soft drifting backdrop in the effect's colors, so no light is ever just off.</summary>
    private static Rgb Glow(Paint p, float x, float y, float t, float level) =>
        p.At(Noise(x * 2.4f + t * 0.12f, y * 1.8f - t * 0.09f, 301) * 1.2f - 0.1f) * (level * (0.7f + 0.6f * Noise(x * 4f - t * 0.15f, y * 3f, 302)));

    /// <summary>Distance in the room. A light's own height counts less than its place.</summary>
    private static float Far(float x, float y, float cx, float cy) => MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy) * 0.22f);

    private static float Swing(float v) => 1f - MathF.Abs(2f * Frac(v) - 1f);

    private static Rgb Sweep(Paint p, float x, float y, float t, bool rainbow)
    {
        float turn = Frac(t / 4.4f), at = Swing(turn) * 1.2f - 0.1f;
        float d = (x + 0.12f * (y - 0.5f) - at) * (turn < 0.5f ? -1f : 1f); // above zero = behind the eye
        float light = d > 0f ? MathF.Exp(-d / 0.24f) : Bump(d, 0.05f);
        var c = rainbow ? p.Loop(x * 0.9f + y * 0.25f + t * 0.05f) : p.At(MathF.Abs(d) * 2.2f);
        var back = rainbow ? c * 0.20f : Glow(p, x, y, t, 0.27f);
        return Mix(back + c * (light * 1.05f), White, Bump(d, 0.04f) * 0.7f);
    }

    private static Rgb Meteors(Paint p, float x, float y, float t)
    {
        var c = Glow(p, x, y, t, 0.27f);
        for (int n = 0; n < 6; n++)
        {
            float length = 1.8f + 1.8f * Hash(n, 311), clock = t / length + Hash(n, 312);
            int id = n * 19 + (int)MathF.Floor(clock);
            float d = Frac(clock) * 2.1f - 0.2f - x, height = Hash(id, 313) - (Frac(clock) - 0.5f) * 0.6f;
            float near = Bump(y - height, 0.34f), tail = d > 0f ? MathF.Exp(-d / 0.26f) : Bump(d, 0.03f);
            c += p.At(Hash(id, 314)) * (tail * near);
            c = Mix(c, White, Bump(d, 0.035f) * near * 0.85f);
        }
        return c;
    }

    private static Rgb BigComet(Paint p, float x, float y, float t)
    {
        float turn = Frac(t / 6f), at = Swing(turn) * 1.3f - 0.15f, d = (x - at) * (turn < 0.5f ? -1f : 1f);
        float lane = Bump(y - (0.5f + 0.3f * MathF.Sin(t * 1.1f - Math.Max(d, 0f) * 6f)), 0.30f + Math.Max(d, 0f) * 0.9f);
        float tail = d > 0f ? MathF.Exp(-d / 0.40f) : Bump(d, 0.05f);
        float dust = 0.6f + 0.7f * MathF.Pow(Noise(x * 19f, y * 13f + t * 1.5f, 321), 2f);
        var c = Glow(p, x, y, t, 0.26f) + p.At(Math.Max(d, 0f) * 1.7f) * (tail * dust * (0.35f + 0.65f * lane));
        return Mix(c, White, Bump(d, 0.05f) * lane * 0.9f);
    }

    private static Rgb Waves(Paint p, float x, float y, float t)
    {
        float roll = x * 1.1f + 0.35f * y + 0.10f * MathF.Sin(t * 0.4f + y * 3f);
        float crest = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (roll * 1.5f - t * 0.24f));
        return p.Loop(roll * 0.8f - t * 0.09f) * (0.34f + 0.70f * crest * crest);
    }

    /// <param name="rest">Part of the cells that stay in the backdrop.</param>
    /// <param name="white">How white a twinkle gets.</param>
    private static Rgb Twinkles(Paint p, float x, float y, float t, float rest, float white)
    {
        int cell = (int)MathF.Floor(x * 26f) * 61 + (int)MathF.Floor(y * 12f);
        float clock = t / (1.3f + 1.7f * Hash(cell, 331)) + Hash(cell, 332);
        int turn = (int)MathF.Floor(clock);
        float glow = MathF.Sin(MathF.PI * Frac(clock)), on = Hash(cell, turn + 333) > rest ? glow * glow : 0f;
        var c = p.At(Hash(cell, turn + 334));
        return Mix(c * (0.24f + 0.78f * on), White, on * on * white);
    }

    private static Rgb Stars(Paint p, float x, float y, float t, bool canopy)
    {
        float haze = Noise(x * 2.6f - t * 0.10f, y * 2f + t * 0.07f, 341), thick = Noise(x * 5f + t * 0.12f, y * 3.5f, 342);
        var c = p.At((haze - 0.15f) * 1.4f) * ((canopy ? 0.32f : 0.20f) + (canopy ? 0.62f : 0.42f) * thick);
        for (int layer = 0; layer < 2; layer++)
        {
            float sx = x + t * (canopy ? 0f : 0.018f + 0.03f * layer);
            int cell = (int)MathF.Floor(sx * 24f) * 57 + (int)MathF.Floor(y * 12f) + layer * 9001;
            float clock = t / (1.6f + 2.4f * Hash(cell, 343)) + Hash(cell, 344);
            float star = Hash(cell, (int)MathF.Floor(clock) + 345) > (canopy ? 0.87f : 0.90f) ? MathF.Sin(MathF.PI * Frac(clock)) : 0f;
            c = Mix(c, Hash(cell, 346) > 0.5f ? White : Hex(0xC8DCFF), star * star * 0.95f);
        }
        // A shooting star now and then
        float shot = Frac(t / 7f) * 7f;
        if (shot > 1.3f) return c;
        float d = shot * 1.3f - 0.15f - x, lane = Bump(y - (0.9f - shot * 0.6f), 0.28f);
        return Mix(c, White, (d > 0f ? MathF.Exp(-d / 0.16f) : Bump(d, 0.03f)) * lane);
    }

    private static Rgb Breathe(Paint p, float x, float y, float t, float travel)
    {
        float breath = 0.5f - 0.5f * MathF.Cos(MathF.Tau * (t / 4.6f - x * travel));
        return p.Loop(t * 0.045f + x * 0.45f + y * 0.35f) * (0.22f + 0.78f * MathF.Pow(breath, 1.4f) * (0.8f + 0.2f * MathF.Sin(MathF.PI * y)));
    }

    private static Rgb Burn(Paint p, float x, float y, float t, float height)
    {
        float lick = Noise(x * 7f + 0.4f * MathF.Sin(t * 0.7f), y * 2.6f - t * 1.7f, 351), body = Noise(x * 3f - t * 0.2f, y * 1.3f - t * 0.9f, 352);
        float heat = Math.Clamp(height * (0.22f + 1.25f * lick * body + 0.25f * body) - y * 0.62f + 0.16f, 0f, 1f);
        var c = p.At(heat) * (0.34f + 0.80f * heat);
        int cell = (int)MathF.Floor(x * 22f) * 41 + (int)MathF.Floor((y - t * 0.5f) * 11f);
        return Mix(c, p.At(1f), Hash(cell, 353) > 0.965f ? 0.8f : 0f); // sparks on their way up
    }

    private static Rgb Candles(Paint p, float x, float y, float t)
    {
        int n = (int)MathF.Floor(x * 5.999f);
        float gust = 0.72f + 0.28f * Noise(t * 2.6f, n * 3.1f, 361) + 0.16f * (Noise(t * 8f, n * 5.3f, 362) - 0.5f);
        float sway = (Noise(t * 1.4f, n * 7.7f, 363) - 0.5f) * 0.10f, d = Frac(x * 5.999f) - 0.5f - sway;
        float flame = Bump(d, 0.42f) * Bump(y - 0.42f * gust, 0.30f) * gust;
        return Mix(p.At(0.15f + 0.45f * gust * (1f - y * 0.5f)) * (0.34f + 0.34f * gust), p.At(1f), flame);
    }

    private static Rgb Racers(Paint p, float x, float y, float t)
    {
        float s = x * 0.9f + y * 0.10f;
        float a = Frac(t / 2.9f) * 1.7f - 0.2f - s, b = s - (1.2f - Frac(t / 2.4f + 0.3f) * 1.7f);
        float one = a > 0f ? MathF.Exp(-a / 0.30f) : Bump(a, 0.03f), two = b > 0f ? MathF.Exp(-b / 0.30f) : Bump(b, 0.03f);
        var c = Mix(p.At(1f - Math.Clamp(b, 0f, 0.4f)), p.At(Math.Clamp(a, 0f, 0.4f)), Smooth((one - two) / 0.2f + 0.5f)) * (0.24f + Math.Max(one, two));
        return Mix(c, White, Math.Min(1f, Bump(a, 0.035f) + Bump(b, 0.035f) + Smooth(one * two * 2f - 0.8f)) * 0.8f);
    }

    private static Rgb Collide(Paint p, float x, float y, float t)
    {
        const float cycle = 3.6f, crash = 1.5f;
        float age = Frac(t / cycle) * cycle;
        int n = (int)MathF.Floor(t / cycle);
        float middle = 0.35f + 0.3f * Hash(n, 371), d = MathF.Abs(x - middle);
        var c = Glow(p, x, y, t, 0.27f);
        if (age < crash)
        {
            float gap = (1f - age / crash) * 0.75f, behind = d - gap;
            float light = behind > 0f ? MathF.Exp(-behind / 0.24f) : Bump(behind, 0.03f);
            return Mix(c + p.At(x < middle ? 0f : 1f) * light, White, Bump(behind, 0.035f) * 0.8f);
        }
        float after = age - crash, front = after * 0.85f - d - 0.08f * (Noise(y * 6f, x * 9f + n, 372) - 0.5f);
        float fire = front > 0f ? MathF.Exp(-front / 0.55f) * MathF.Exp(-after / 1.1f) : 0f;
        c += p.At(front * 1.5f + 0.3f * (Noise(x * 9f, y * 6f - after * 2f, 373) - 0.4f)) * (fire * 1.35f);
        return Mix(c, White, Math.Min(1f, Bump(front, 0.06f) * MathF.Exp(-after / 0.5f) + MathF.Exp(-after / 0.10f) * MathF.Exp(-d / 0.3f)));
    }

    private static Rgb Bolts(Paint p, float x, float y, float t)
    {
        float cloud = Noise(x * 3.4f + t * 0.22f, y * 2f, 381), deep = Noise(x * 7f - t * 0.18f, y * 3.4f + t * 0.1f, 382);
        var c = p.At((cloud - 0.1f) * 1.3f) * (0.18f + 0.36f * deep);
        const float every = 2.3f;
        for (int back = 0; back < 2; back++)
        {
            int n = (int)MathF.Floor(t / every) - back;
            float age = t - n * every - Hash(n, 383) * 1.2f;
            if (age < 0f) continue;
            // The bolt itself is a jagged line down the lights, the sky around it flashes along
            float path = Hash(n, 384) + 0.22f * (Noise(y * 5f, n * 2.3f, 385) - 0.5f) + 0.07f * (Noise(y * 13f, n * 4.1f, 386) - 0.5f), d = MathF.Abs(x - path);
            float strike = MathF.Exp(-age / 0.10f) + (age > 0.19f ? 0.8f * MathF.Exp(-(age - 0.19f) / 0.13f) : 0f);
            c += p.At(0.6f + 0.4f * Hash(n, 387)) * (MathF.Exp(-age / 0.6f) * (0.12f + 0.9f * MathF.Exp(-d / 0.22f)));
            c = Mix(c, Hex(0xEBF0FF), Math.Min(1f, strike * (1.3f * MathF.Exp(-d / 0.13f) + 0.20f)));
        }
        return c;
    }

    private static Rgb Drops(Paint p, float x, float y, float t, int lanes, float seconds, float back)
    {
        var c = Glow(p, x, y, t, back);
        int lane = (int)MathF.Floor(x * (lanes - 0.001f));
        for (int drop = 0; drop < 2; drop++)
        {
            int id = lane * 23 + drop * 149;
            float clock = t / (seconds * (0.8f + 0.7f * Hash(id, 391))) + Hash(id, 392), fall = Frac(clock);
            int n = (int)MathF.Floor(clock);
            var color = p.At(Hash(id, n + 393));
            float head = 1.1f - fall * fall * 1.5f - fall * 0.2f, above = y - head;
            c += color * (above < 0f ? Bump(above, 0.04f) : MathF.Exp(-above / 0.22f));
            c = Mix(c, White, Bump(above, 0.045f) * 0.6f);
            if (head < 0f) c += color * (MathF.Exp(head / 0.15f) * MathF.Exp(-y / 0.16f)); // splash
        }
        return c;
    }

    private static Rgb Police(Paint p, float x, float y, float t)
    {
        const float cycle = 1.3f;
        float at = Frac(t / cycle);
        bool left = x < 0.5f;
        float mine = Frac(at + (left ? 0f : 0.5f));
        // Two flashes, then the other side's turn, with a beam that turns past
        float flash = mine < 0.5f ? MathF.Pow(MathF.Abs(MathF.Sin(MathF.Tau * mine * 2f)), 0.7f) : 0f;
        float beam = MathF.Pow(0.5f + 0.5f * MathF.Cos(MathF.Tau * (x * 0.9f + y * 0.35f - t / 2.1f)), 5f);
        var c = p.At(left ? 0f : 1f) * (0.20f + 0.85f * flash) + p.At(left ? 1f : 0f) * (beam * 0.35f * (1f - flash));
        return Mix(c, White, beam * flash * 0.5f);
    }

    private static Rgb Code(Paint p, float x, float y, float t)
    {
        int column = (int)MathF.Floor(x * 12.999f), row = (int)MathF.Floor(y * 11.999f);
        float sign = 0.55f + 0.45f * Hash(column * 31 + row, (int)MathF.Floor(t * (3f + 4f * Hash(column, 401)) + row) + 402);
        float light = 0f, head = 0f;
        for (int n = 0; n < 2; n++)
        {
            int id = column * 13 + n * 71;
            float above = (row + 0.5f) / 12f - (1.15f - Frac(t / (1.7f + 1.6f * Hash(id, 403)) + Hash(id, 404)) * 1.7f);
            light = Math.Max(light, above < 0f ? Bump(above, 0.03f) : MathF.Exp(-above / 0.38f));
            head = Math.Max(head, Bump(above, 0.06f));
        }
        return Mix(p.At(Noise(x * 4f, y * 3f + t * 0.4f, 405)) * ((0.20f + 0.90f * light) * sign), Hex(0xD2FFDC), head * 0.8f);
    }

    private static Rgb Shocks(Paint p, float x, float y, float t)
    {
        const float every = 1.7f;
        int newest = (int)MathF.Floor(t / every);
        var c = Glow(p, x, y, t, 0.16f);
        for (int n = newest - 2; n <= newest; n++)
        {
            float age = t - n * every, behind = age * 0.62f - Far(x, y, 0.15f + 0.7f * Hash(n, 411), 0.5f);
            if (behind < -0.15f) continue;
            float fade = MathF.Exp(-age / 1.9f), wake = behind > 0f ? MathF.Exp(-behind / 0.34f) : Bump(behind, 0.04f);
            c = Mix(c, p.Loop(n * 0.37f + behind * 0.55f), Math.Min(1f, wake * fade * 1.5f));
            c = Mix(c, White, Bump(behind, 0.035f) * fade * 0.85f);
        }
        return c;
    }

    private static Rgb Ripples(Paint p, float x, float y, float t)
    {
        const float every = 0.9f;
        int newest = (int)MathF.Floor(t / every);
        var c = Glow(p, x, y, t, 0.42f);
        for (int n = newest - 4; n <= newest; n++)
        {
            float age = t - n * every, r = Far(x, y, Hash(n, 421), Hash(n, 422)), behind = age * 0.26f - r;
            if (behind < -0.12f) continue;
            float rings = MathF.Exp(-MathF.Max(behind, 0f) / 0.12f) * (0.5f + 0.5f * MathF.Cos(MathF.Tau * behind / 0.095f)) * (behind < 0f ? Bump(behind, 0.03f) : 1f);
            float fade = MathF.Exp(-age / 1.9f);
            c += p.At(Hash(n, 423)) * (rings * fade * 1.25f);
            c = Mix(c, White, Bump(r, 0.05f) * MathF.Exp(-age / 0.2f) + Bump(behind, 0.02f) * fade * 0.5f);
        }
        return c;
    }

    private static Rgb Nova(Paint p, float x, float y, float t)
    {
        const float cycle = 4.2f;
        var c = Glow(p, x, y, t, 0.27f);
        for (int star = 0; star < 2; star++)
        {
            float clock = t / cycle + star * 0.5f, age = Frac(clock) * cycle;
            int n = (int)MathF.Floor(clock) * 2 + star;
            float r = Far(x, y, 0.1f + 0.8f * Hash(n, 431), 0.3f + 0.4f * Hash(n, 432));
            if (age < 1f) { c = Mix(c, White, Bump(r, 0.03f + 0.07f * age) * age * age); continue; }
            age -= 1f;
            float front = 0.75f * (1f - MathF.Exp(-age / 0.8f)), behind = front - r, fade = MathF.Exp(-age / 1.2f);
            float cloud = behind > 0f ? 0.45f + 0.75f * Noise(x * 9f, y * 6f + age, 433) : Bump(behind, 0.05f);
            c += p.At(age * 0.38f + behind * 0.6f) * (cloud * fade * 1.15f);
            c = Mix(c, White, Math.Min(1f, Bump(behind, 0.05f) * fade * 0.7f + MathF.Exp(-age / 0.12f) * MathF.Exp(-r / 0.25f)));
        }
        return c;
    }

    private static Rgb Swirl(Paint p, float x, float y, float t)
    {
        float dx = (x - 0.5f - 0.08f * MathF.Sin(t * 0.3f)) * 1.5f, dy = (y - 0.5f) * 0.8f, r = MathF.Sqrt(dx * dx + dy * dy);
        float turn = MathF.Atan2(dy, dx) / MathF.Tau + 0.9f * MathF.Log(r + 0.12f) + t * 0.22f;
        float arm = 0.5f + 0.5f * MathF.Cos(MathF.Tau * 2f * turn);
        return Mix(p.Loop(turn + r * 0.8f) * (0.24f + 0.85f * MathF.Pow(arm, 1.6f)), White, Bump(r, 0.10f) * 0.7f);
    }

    private static Rgb Tide(Paint p, float x, float y, float t)
    {
        float level = 0.52f + 0.36f * MathF.Sin(t * 0.62f + x * 2.2f) + 0.10f * MathF.Sin(t * 1.7f - x * 9f) + 0.08f * (Noise(x * 9f, t * 0.9f, 441) - 0.5f);
        float under = level - y;
        var sky = Mix(Hex(0x5A1EC8), Hex(0xFF5078), Smooth(0.9f - (y - level) * 1.3f)) * 0.42f;
        var water = p.At(0.85f - under * 1.1f) * (0.60f + 0.45f * Noise(x * 7f + t * 0.5f, y * 5f - t * 0.3f, 442));
        return Mix(Mix(sky, water, Smooth(under / 0.05f + 0.5f)), Hex(0xE6FFFF), Bump(under, 0.055f) * 0.85f);
    }

    private static Rgb Broken(Paint p, float x, float y, float t)
    {
        int moment = (int)MathF.Floor(t * 5f), row = (int)MathF.Floor(y * 6f), column = (int)MathF.Floor(x * 9f);
        bool storm = Noise(t * 0.55f, 3.3f, 451) > 0.46f; // calm for a while, then it falls apart
        float tear = storm && Hash(row + column * 5, moment + 452) > 0.62f ? Hash(row * 7 + column, moment + 453) - 0.5f : 0f;
        var c = p.Loop(x * 0.7f + y * 0.35f - t * 0.10f + tear) * (0.52f + 0.26f * MathF.Sin(MathF.Tau * (y * 3f - t * 0.8f)));
        if (!storm) return c;
        float block = Hash(row * 13 + column * 3, moment + 454);
        return block > 0.93f ? White * 0.9f : block > 0.84f ? Hex(0xFF0050) : block < 0.10f ? c * 0.12f : c;
    }

    private static Rgb Flowers(Paint p, float x, float y, float t)
    {
        var c = Glow(p, x, y, t, 0.32f);
        for (int n = 0; n < 5; n++)
        {
            float clock = t / 6.5f + n * 0.2f, open = Frac(clock);
            int id = n * 17 + (int)MathF.Floor(clock);
            float cx = (n * 0.41f + Hash(id, 461) * 0.3f) % 1f, cy = 0.2f + 0.6f * Hash(id, 462), r = Far(x, y, cx, cy);
            float size = 0.26f * Smooth(open * 2f), life = Smooth(open * 5f) * Smooth((1f - open) * 3f);
            float petals = 0.75f + 0.25f * MathF.Cos(5f * MathF.Atan2((y - cy) * 0.47f, x - cx) + t * 0.5f), inside = size * petals - r;
            if (inside < -0.08f) continue;
            c = Mix(c, p.At(Hash(id, 463) * 0.7f + r * 1.4f), Smooth(inside / 0.05f + 0.5f) * life * 0.95f);
            c = Mix(c, Hex(0xFFF0C8), Bump(r, 0.05f) * life * 0.8f);
        }
        return c;
    }

    private static Rgb Fireflies(Paint p, float x, float y, float t)
    {
        float leaves = Noise(x * 6f + 0.5f * MathF.Sin(t * 0.4f), y * 4f, 471);
        var c = p.At(y * 0.18f + leaves * 0.34f) * (0.20f + 0.36f * leaves);
        for (int n = 0; n < 14; n++)
        {
            float a = Hash(n, 472) * 9f, fx = Hash(n, 473) + 0.13f * MathF.Sin(t * (0.25f + 0.25f * Hash(n, 474)) + a), fy = Hash(n, 475) + 0.28f * MathF.Sin(t * (0.35f + 0.3f * Hash(n, 476)) + a * 2f);
            float glow = 0.5f + 0.5f * MathF.Sin(t * (1.1f + 0.9f * Hash(n, 477)) + a * 3f), r = Far(x, y, fx, fy);
            glow *= glow;
            c += p.At(0.62f + 0.38f * Hash(n, 478)) * (Bump(r, 0.085f) * glow * 0.95f);
            c = Mix(c, Hex(0xFFFFD2), Bump(r, 0.03f) * glow * 0.8f);
        }
        return c;
    }

    private static Rgb Sparks(Paint p, float x, float y, float t)
    {
        float cx = 0.5f + 0.38f * MathF.Sin(t * 0.55f), cy = 0.5f + 0.25f * MathF.Sin(t * 0.9f), r = Far(x, y, cx, cy);
        float spray = Noise(MathF.Atan2((y - cy) * 0.47f, x - cx) * 5f, r * 13f - t * 7f, 481);
        float light = MathF.Exp(-r / 0.30f);
        var c = Glow(p, x, y, t, 0.26f) + p.At(r * 2.2f) * (light * (0.30f + 0.5f * spray));
        c = Mix(c, Hex(0xFFF5D7), Smooth((spray - 0.62f) / 0.16f) * Math.Min(1f, light * 1.6f));
        return Mix(c, White, Bump(r, 0.07f) * (0.7f + 0.3f * Noise(t * 9f, 1f, 482)));
    }

    private static Rgb Hole(Paint p, float x, float y, float t)
    {
        float cx = 0.5f + 0.10f * MathF.Sin(t * 0.21f), dx = x - cx, dy = (y - 0.5f) * 0.47f, r = MathF.Sqrt(dx * dx + dy * dy);
        float turn = MathF.Atan2(dy, dx) / MathF.Tau, gas = Noise(Swing(turn + 0.35f * MathF.Log(r + 0.06f) + t * 0.16f) * 5f, r * 9f + t * 0.5f, 491);
        float disc = MathF.Exp(-Math.Max(0f, r - 0.15f) / 0.24f) * Smooth((r - 0.06f) / 0.07f);
        var c = p.At(1.05f - r * 2.3f + (gas - 0.5f) * 0.5f) * ((0.22f + 0.95f * disc) * (0.45f + 0.75f * gas));
        c = c * (0.12f + 0.88f * Smooth((r - 0.04f) / 0.06f)); // nothing gets out of the middle
        float ring = Bump(r - 0.135f - 0.008f * MathF.Sin(t * 1.3f), 0.022f);
        return Mix(c, Hex(0xFFF0DC), ring * (0.55f + 0.35f * gas));
    }

    private static Rgb Spots(Paint p, float x, float y, float t)
    {
        var c = Glow(p, x, y, t, 0.32f);
        for (int n = 0; n < 11; n++)
        {
            float clock = t / (3.6f + 3f * Hash(n, 501)) + Hash(n, 502), life = MathF.Sin(MathF.PI * Frac(clock));
            int id = n * 29 + (int)MathF.Floor(clock);
            float r = Far(x, y, (n * 0.37f + 0.35f * Hash(id, 503)) % 1f, Hash(id, 504));
            c = Mix(c, p.At(Hash(id, 505)), Math.Min(1f, Bump(r, 0.10f + 0.07f * Hash(id, 506)) * life * 1.25f));
        }
        return c;
    }

    private static Rgb Folds(Paint p, float x, float y, float t)
    {
        float a = Noise(x * 2.2f + t * 0.14f, y * 1.8f - t * 0.08f, 511), b = Noise(x * 4.4f + a * 2.6f, y * 3.4f + t * 0.17f, 512), d = Noise(x * 9f - b * 2f - t * 0.2f, y * 7f + a * 2f, 513);
        return p.At((a * 0.55f + b * 0.6f - 0.22f) * 1.35f) * (0.32f + 0.55f * b + 0.45f * d * d);
    }

    private static Rgb Heights(Paint p, float x, float y, float t)
    {
        float h = 0.7f * Noise(x * 2.8f + t * 0.12f, y * 2f + t * 0.06f, 521) + 0.3f * Noise(x * 6f - t * 0.13f, y * 4f, 522);
        float line = MathF.Abs(Frac(h * 6f - t * 0.12f) - 0.5f); // like the height lines on a map
        return Mix(p.At((h - 0.18f) * 1.55f) * (0.50f + 0.42f * h), White, Bump(line, 0.09f) * 0.55f);
    }

    private static Rgb Melt(Paint p, float x, float y, float t)
    {
        float run = Noise(x * 8f, 0.4f * t, 531), v = x * 0.35f + 0.55f * y + 0.55f * run + t * 0.11f;
        float shine = MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * (v * 2.2f)), 4f);
        return Mix(p.Loop(v) * (0.62f + 0.36f * Noise(x * 6f, y * 3f + t * 0.5f, 532)), White, shine * 0.22f);
    }

    /// <param name="day">How far the sun is up: 0 = night, 1 = full light.</param>
    private static Rgb Sun(Paint p, float x, float y, float t, float day)
    {
        float cloud = Noise(x * 3.2f - t * 0.24f, y * 5f + t * 0.05f, 541), veil = Noise(x * 7f + t * 0.30f, y * 8f, 542);
        float warm = day * 1.05f + 0.22f - y * 0.55f + 0.34f * (cloud - 0.5f);
        var c = p.At(warm) * (0.36f + 0.34f * day + 0.42f * veil * (0.4f + cloud));
        float sun = Far(x, y, 0.5f, day * 0.9f - 0.15f), rays = 0.6f + 0.4f * MathF.Sin(t * 0.7f + 9f * MathF.Atan2(y + 0.2f, x - 0.5f));
        c += p.At(0.85f) * (MathF.Exp(-sun / 0.24f) * rays * day * 0.5f);
        return Mix(c, Hex(0xFFF5D2), Bump(sun, 0.10f) * day * 0.85f);
    }

    private static Rgb Crust(Paint p, float x, float y, float t)
    {
        float warp = Noise(x * 2.6f + t * 0.10f, y * 2f - t * 0.12f, 551), rock = Noise(x * 6f + warp * 2f, y * 4f - t * 0.22f + warp, 552);
        float crack = MathF.Pow(1f - MathF.Abs(2f * rock - 1f), 4f), heat = 0.5f + 0.5f * MathF.Sin(t * 0.8f + warp * 9f);
        return p.At(0.12f + 0.40f * warp + 0.62f * crack * (0.55f + 0.45f * heat)) * (0.34f + 0.30f * warp + 0.60f * crack);
    }

    private static Rgb Wax(Paint p, float x, float y, float t)
    {
        float field = 0f, color = 0f;
        for (int n = 0; n < 9; n++)
        {
            float speed = 0.22f + 0.22f * Hash(n, 561), by = 0.5f + 0.62f * MathF.Sin(t * speed + Hash(n, 562) * 9f), bx = (n + 0.5f) / 9f + 0.05f * MathF.Sin(t * 0.3f + n * 2f);
            float dx = (x - bx) / (0.07f + 0.04f * Hash(n, 563)), dy = (y - by) / (0.22f + 0.08f * MathF.Sin(t * 0.5f + n)), blob = MathF.Exp(-dx * dx - dy * dy);
            field += blob;
            color += blob * (0.35f + 0.65f * Hash(n, 564));
        }
        var glass = p.At(0.28f * y + 0.10f * MathF.Sin(t * 0.3f + x * 4f)) * (0.36f + 0.12f * (1f - y));
        return Mix(glass, p.At(color / Math.Max(field, 0.001f)) * (0.85f + 0.2f * Math.Min(field, 1f)), Smooth((field - 0.22f) / 0.25f));
    }

    private static Rgb Clouds(Paint p, float x, float y, float t, float detail)
    {
        float bend = Noise(x * 1.8f + t * 0.11f, y * 1.5f, 571), a = Noise(x * 2.4f * detail - t * 0.26f + bend, y * 1.9f * detail + t * 0.07f, 572), b = Noise(x * 4.6f * detail - t * 0.42f, y * 3.4f + bend, 573);
        return Mix(p.At((a - 0.14f) * 1.4f), White, b * b * b * 0.35f / detail) * (0.42f + 0.40f * a + 0.36f * b);
    }

    private static Rgb Beat(Paint p, float x, float y, float t)
    {
        float r = Far(x, y, 0.5f, 0.5f), age = Frac(t / 1.25f) * 1.25f;
        // Lub-dub, running out from the middle of the room
        float push = Thump(age - r * 0.45f) + 0.65f * Thump(age - 0.28f - r * 0.45f);
        var c = p.At(0.15f + 0.6f * push + 0.25f * Noise(x * 4f, y * 3f + t * 0.4f, 581)) * (0.26f + 0.85f * push);
        return Mix(c, White, push * push * 0.25f);
        static float Thump(float a) => a < 0f ? 0f : Smooth(a / 0.05f) * MathF.Exp(-a / 0.20f);
    }

    private static Rgb Ball(Paint p, float x, float y, float t)
    {
        const float half = 1.35f;
        var c = Glow(p, x, y, t, 0.27f);
        for (int back = 11; back >= 0; back--)
        {
            float then = t - back * 0.055f, at = Swing(then / (half * 2f)), high = 0.12f + 0.76f * MathF.Abs(MathF.Sin(MathF.PI * then / half * 1.5f));
            float dx = (x - at) / 0.075f, dy = (y - high) / 0.28f;
            c = Mix(c, p.At(back / 11f), MathF.Exp(-dx * dx - dy * dy) * (1f - back / 13f));
            if (back == 0) c = Mix(c, White, MathF.Exp(-2.5f * (dx * dx + dy * dy)) * 0.8f);
        }
        float hit = Frac(t / half) * half;
        bool right = ((int)MathF.Floor(t / half) & 1) == 1;
        return c + p.At(right ? 0.9f : 0.1f) * (MathF.Exp(-hit / 0.35f) * MathF.Exp(-(right ? 1f - x : x) / 0.20f));
    }

    private static Rgb Spokes(Paint p, float x, float y, float t)
    {
        float turn = MathF.Atan2((y - 0.5f) * 0.6f, x - 0.5f) / MathF.Tau - t * 0.13f, spoke = 0.5f + 0.5f * MathF.Cos(MathF.Tau * 4f * turn);
        return p.Loop(turn * 2f + 0.5f * MathF.Abs(x - 0.5f)) * (0.26f + 0.80f * MathF.Pow(spoke, 1.5f));
    }

    private static Rgb Marquee(Paint p, float x, float y, float t)
    {
        float along = x * 18f + y * 9f;
        int bulb = (int)MathF.Floor(along), step = (int)MathF.Floor(t * 3.2f);
        float since = Frac(t * 3.2f) / 3.2f;
        bool on = ((bulb - step) % 3 + 3) % 3 == 0, was = ((bulb - step + 1) % 3 + 3) % 3 == 0;
        float light = on ? Smooth(since / 0.08f) : was ? MathF.Exp(-since / 0.12f) : 0f;
        return Mix(p.Loop(bulb * 0.085f - t * 0.05f) * (0.30f + 0.75f * light), Hex(0xFFF5DC), light * Bump(Frac(along) - 0.5f, 0.25f) * 0.35f);
    }

    private static Rgb Mirrors(Paint p, float x, float y, float t)
    {
        float dx = x - 0.5f, dy = (y - 0.5f) * 0.6f, r = MathF.Sqrt(dx * dx + dy * dy), slice = Swing(MathF.Atan2(dy, dx) / MathF.Tau * 4f + t * 0.08f);
        float shard = Noise(slice * 2.2f + t * 0.20f, r * 6f - t * 0.30f, 591), other = Noise(slice * 5f - t * 0.2f, r * 8f + t * 0.3f, 592);
        return Mix(p.Loop(shard * 1.5f + t * 0.03f), White, Smooth((other - 0.74f) / 0.14f) * 0.6f) * (0.42f + 0.62f * other);
    }

    private static Rgb Haze(Paint p, float x, float y, float t)
    {
        float air = 0.10f * MathF.Sin(MathF.Tau * (y * 1.7f - t * 0.42f) + x * 7f) + 0.06f * MathF.Sin(MathF.Tau * (y * 3.3f - t * 0.63f) - x * 5f);
        float v = x * 0.55f + y * 0.50f + air * 1.7f - t * 0.045f;
        return p.Loop(v) * (0.55f + 0.42f * Noise(x * 6f + air * 9f, y * 4f - t * 0.8f, 601));
    }

    private static Rgb Pulses(Paint p, float x, float y, float t)
    {
        float r = Far(x, y, 0.5f, 0.5f), wave = Frac(t / 1.6f - r * 1.5f), light = MathF.Exp(-wave / 0.33f);
        return Mix(p.Loop(r * 1.1f - t * 0.13f + y * 0.15f) * (0.24f + 0.80f * light), White, Bump(wave, 0.06f) * 0.5f);
    }

    private static Rgb Panes(Paint p, float x, float y, float t)
    {
        var c = p.At(0.5f + 0.5f * MathF.Sin(t * 0.11f)) * 0.26f;
        for (int layer = 0; layer < 3; layer++)
        {
            float wide = 0.34f - layer * 0.07f, at = (x + (layer - 1) * 0.25f * y) / wide + (layer == 1 ? -1f : 1f) * t * (0.16f + 0.07f * layer);
            int pane = (int)MathF.Floor(at) + layer * 50;
            float inside = Frac(at), clear = Hash(pane, 611) > 0.35f ? 0.80f : 0.15f;
            c = Mix(c, p.At(Hash(pane, 612)), clear * Edge(inside, 0.05f));
            c = Mix(c, White, Bump(inside - 0.05f, 0.03f) * clear * 0.7f); // light catching the edge of the glass
        }
        return c;
    }
}
