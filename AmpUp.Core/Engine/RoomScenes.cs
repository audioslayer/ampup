using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>The scene that is playing and how far it is, so every light can draw its own part of it.</summary>
/// <param name="Time">Seconds, already scaled by the Speed slider.</param>
/// <param name="Beat">What Music Reactive does to it right now, or null.</param>
/// <param name="Colors">The palette picked for it, or null for its own colors.</param>
public readonly record struct RoomScene(LightEffect Effect, float Time, BeatLight? Beat = null, SceneColors? Colors = null)
{
    /// <summary>The picture this one is fading in over, or null.</summary>
    public SceneUnder? Under { get; init; }

    /// <summary>A plain 15-LED effect taking part in a fade, instead of a painted one.</summary>
    private byte[]? Strip { get; init; }

    /// <summary>The way through the lights, for what travels in the effect. Null = every light on its own.</summary>
    public LightPath? Path { get; init; }

    private bool StripTravels { get; init; }

    /// <param name="travels">Run once through all lights instead of along each one.</param>
    public static RoomScene FromStrip(byte[] frame45, bool travels = false) => new(default, 0f) { Strip = frame45, StripTravels = travels };

    private (byte R, byte G, byte B) Picture(float x, float y, float jump, float? path)
    {
        (byte R, byte G, byte B) c;
        if (Strip is { } strip)
        {
            // Strips run along each light too, about as they do when they play on their own
            float led = StripTravels && path is { } way ? way * 14f : Math.Clamp(x * 14f + (y - 0.5f) * 6f, 0f, 14f);
            int low = Math.Min((int)led, 13);
            float t = led - low;
            byte Of(int channel) => (byte)(strip[low * 3 + channel] + (strip[low * 3 + 3 + channel] - strip[low * 3 + channel]) * t + 0.5f);
            c = (Of(0), Of(1), Of(2));
        }
        else c = RoomScenes.At(Effect, x, y, Time + jump, Colors, path);
        if (Under is not { Amount: < 1f } under) return c;
        var old = under.Scene.Picture(x, y, jump, path);
        byte Mix(byte from, byte to) => (byte)(from + (to - from) * under.Amount + 0.5f);
        return (Mix(old.R, c.R), Mix(old.G, c.G), Mix(old.B, c.B));
    }

    /// <summary>The color for a place in the room, with the music in it.</summary>
    /// <param name="path">Its place on <see cref="Path"/>, or null to use x.</param>
    public (byte R, byte G, byte B) At(float x, float y, float? path = null)
    {
        var (r, g, b) = Picture(x, y, Beat?.Jump ?? 0f, path);
        if (Beat == null) return (r, g, b);
        // The beat also travels along each light, not only from light to light
        float led = Math.Clamp(Beat.Travels && path is { } way ? way : x + (y - 0.5f) * 0.45f, 0f, 1f) * 14f;
        int low = Math.Min((int)led, 13);
        float t = led - low;
        float level = Beat.Level[low] * (1f - t) + Beat.Level[low + 1] * t, white = Beat.White[low] * (1f - t) + Beat.White[low + 1] * t;
        return (LedColor.ToByte(r * level + white), LedColor.ToByte(g * level + white), LedColor.ToByte(b * level + white));
    }
}

/// <summary>What a Music Reactive style does to the picture under it, per LED of the 15-LED strip.</summary>
/// <param name="Level">Brightness, 0–1.</param>
/// <param name="White">Added white, 0–255.</param>
/// <param name="Jump">Seconds the picture is ahead: every Color Drop moves it on.</param>
/// <param name="Travels">It shoots through all lights, one after the other.</param>
public sealed record BeatLight(float[] Level, float[] White, float Jump, bool Travels = false);

/// <summary>
/// Room effects drawn as a picture instead of a strip: a color for any place in the room at any moment.
/// The 15-LED frame is one line through it, and lights with many sections ask for each section on its own, so a
/// wall light shows real detail instead of the one or two LEDs it happens to hang under. Every scene has its own
/// colors and is a pure function of place and time: no state, any thread, any frame rate.
/// </summary>
public static partial class RoomScenes
{
    /// <summary>A color in 0–1. Scenes may go over 1; the result is clamped.</summary>
    internal readonly record struct Rgb(float R, float G, float B)
    {
        public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
        public static Rgb operator *(Rgb a, float k) => new(a.R * k, a.G * k, a.B * k);
    }

    /// <summary>Older effects that get a picture on the room lights. The knobs keep the strip they always had.</summary>
    public static bool HasRoomLook(LightEffect effect) => effect is LightEffect.Ocean or LightEffect.Aurora or LightEffect.NebulaDrift || OwnColors.ContainsKey(effect);

    public static bool Has(LightEffect effect) => effect is >= LightEffect.Synthwave and <= LightEffect.Toxic;

    /// <param name="x">Place in the room, 0 = left, 1 = right.</param>
    /// <param name="y">Place on the light itself, 0 = its start or bottom, 1 = its end or top.</param>
    /// <param name="t">Scene time in seconds.</param>
    /// <param name="colors">The palette to use, for effects that follow one.</param>
    /// <param name="path">Place on the way through all lights, 0–1. Whatever travels (a comet, a wave, a car) goes by this.</param>
    public static (byte R, byte G, byte B) At(LightEffect effect, float x, float y, float t, SceneColors? colors = null, float? path = null)
    {
        float w = path ?? x;
        var c = effect switch
        {
            LightEffect.Synthwave => Synthwave(x, y, t, w),
            LightEffect.NeonCity => NeonCity(x, y, t, w),
            LightEffect.StormFront => StormFront(x, y, t),
            LightEffect.GlowTide => GlowTide(x, y, t, w),
            LightEffect.FusionCore => FusionCore(x, y, t, w),
            LightEffect.Hologram => Hologram(x, y, t),
            LightEffect.InkDrop => InkDrop(x, y, t),
            LightEffect.MoltenGold => MoltenGold(x, y, t),
            LightEffect.NeonRain => NeonRain(x, y, t),
            LightEffect.CrystalCave => CrystalCave(x, y, t),
            LightEffect.Sakura => Sakura(x, y, t),
            LightEffect.Circuit => Circuit(x, y, t, w),
            LightEffect.Clash => Clash(x, y, t, w),
            LightEffect.MidnightDrive => MidnightDrive(x, y, t, w),
            LightEffect.Jellyfish => Jellyfish(x, y, t, w),
            LightEffect.Toxic => Toxic(x, y, t),
            LightEffect.Ocean => Ocean(x, y, t, w),
            LightEffect.Aurora => Aurora(x, y, t),
            LightEffect.NebulaDrift => Nebula(x, y, t),
            _ => Look(effect, x, y, t, colors, w),
        };
        static byte B(float v) => (byte)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);
        return (B(c.R), B(c.G), B(c.B));
    }

    // ── Scenes ────────────────────────────────────────────────────────

    private static readonly Rgb[] Sea = { Hex(0x0A14B4), Hex(0x0050FF), Hex(0x0096FF), Hex(0x00D2DC), Hex(0x00FFB4) };

    /// <summary>Under water: indigo at the bottom, turquoise at the top, sunlight dancing on it, and a foam crest that rolls through.</summary>
    private static Rgb Ocean(float x, float y, float t, float w)
    {
        float swell = 0.16f * MathF.Sin(MathF.Tau * (x * 0.9f - t * 0.11f)) + 0.09f * MathF.Sin(MathF.Tau * (x * 2.1f + t * 0.08f));
        float depth = 0.08f + y * 0.62f + swell + 0.34f * (Noise(x * 3f + t * 0.16f, y * 2.2f - t * 0.13f, 201) - 0.35f);
        var c = Ramp(Sea, depth) * (0.62f + 0.38f * Noise(x * 4f - t * 0.2f, y * 3f + t * 0.1f, 202));
        // Two nets of light sliding over each other are bright where they cross
        float net = MathF.Pow(1f - MathF.Abs(2f * Noise(x * 6f + t * 0.32f, y * 4.5f, 203) - 1f), 5f) * MathF.Pow(1f - MathF.Abs(2f * Noise(x * 5f - t * 0.27f, y * 5f + t * 0.12f, 204) - 1f), 2f);
        c = Mix(c, Hex(0x78FFF0), net * 0.85f);
        float crest = w - (Frac(t / 9f) * 1.7f - 0.35f);
        c = Mix(c, Hex(0x00FFD2), crest < 0f ? 0.65f * MathF.Exp(crest / 0.16f) : 0f);
        return Mix(c, Hex(0xE6FFFF), 0.9f * Bump(crest, 0.045f));
    }

    private static readonly Rgb[] Sky = { Hex(0x00FF78), Hex(0x00FFBE), Hex(0x00AAFF), Hex(0x6432FF), Hex(0xD21EFF), Hex(0xFF3CA0) };

    /// <summary>Northern lights: curtains that fold and drift, green at the hem, through cyan and violet to pink at the top.</summary>
    private static Rgb Aurora(float x, float y, float t)
    {
        float fold = x + 0.13f * MathF.Sin(t * 0.33f + y * 2.4f) + 0.07f * MathF.Sin(t * 0.21f + x * 9f);
        float curtain = MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * (fold * 1.5f - t * 0.055f)), 1.5f);
        float rays = 0.62f + 0.38f * Noise(fold * 13f - t * 0.55f, t * 0.35f, 211);
        float height = y * 0.66f + 0.38f * (Noise(x * 2.2f + t * 0.10f, t * 0.09f, 212) - 0.3f) + 0.16f * (1f - curtain);
        var c = Ramp(Sky, height) * ((0.26f + 0.80f * curtain) * rays);
        var night = Mix(Hex(0x0A1EA0), Hex(0x5A0AB4), y) * 0.42f; // never black between the curtains
        return c + night * (1f - curtain);
    }

    private static readonly Rgb[] Gas = { Hex(0x1428FF), Hex(0x00B4FF), Hex(0x7828FF), Hex(0xFF1EC8), Hex(0xFF3C64), Hex(0xFF8C3C) };

    /// <summary>Glowing gas clouds in blue, violet, pink and a little orange, with stars coming through.</summary>
    private static Rgb Nebula(float x, float y, float t)
    {
        float bend = Noise(x * 2f + t * 0.06f, y * 1.6f - t * 0.05f, 221);
        float gas = Noise(x * 2.8f + bend * 1.6f - t * 0.09f, y * 2.1f + bend + t * 0.04f, 222);
        float dense = Noise(x * 5f - bend * 2f + t * 0.10f, y * 3.4f + t * 0.08f, 223);
        var c = Ramp(Gas, (gas - 0.15f) * 1.45f) * (0.34f + 0.72f * dense);
        int cell = (int)MathF.Floor(x * 24f) * 57 + (int)MathF.Floor(y * 12f);
        float clock = t / (2.5f + 3f * Hash(cell, 224)) + Hash(cell, 225);
        float star = Hash(cell, (int)MathF.Floor(clock) + 226) > 0.86f ? MathF.Sin(MathF.PI * Frac(clock)) : 0f;
        return Mix(c, Hex(0xF0EBFF), star * star * 0.9f);
    }

    private static readonly Rgb[] Retro = { Hex(0x2A00FF), Hex(0x8A00FF), Hex(0xFF0A8C), Hex(0xFF5A1F) };

    /// <summary>An 80s sunset: violet to hot pink to orange, with cyan grid lines rolling through.</summary>
    private static Rgb Synthwave(float x, float y, float t, float w)
    {
        float sky = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (x * 0.55f + y * 0.35f - t * 0.07f));
        var c = Ramp(Retro, sky) * (0.62f + 0.38f * Noise(x * 3f - t * 0.3f, y * 2f, 11));
        float d = Frac(t / 5.5f) * 1.5f - 0.2f - w; // above zero = the line has passed
        float line = Bump(d, 0.035f), echo = d > 0f ? 0.55f * MathF.Exp(-d / 0.09f) : 0f;
        return Mix(c, Hex(0x18F0FF), Math.Min(1f, line + echo));
    }

    private static readonly Rgb[] Signs = { Hex(0xFF1470), Hex(0x00DCFF), Hex(0xFF7A00), Hex(0x9A28FF), Hex(0xFF1470), Hex(0x14FFB0) };

    /// <summary>Blocks of neon signs that buzz when they change, and a car's headlights passing now and then.</summary>
    private static Rgb NeonCity(float x, float y, float t, float w)
    {
        int col = (int)MathF.Floor(x * 5.999f), row = (int)MathF.Floor(y * 2.999f), sign = col * 7 + row * 31;
        float clock = t / (6f + 5f * Hash(sign, 3)) + Hash(sign, 5);
        int turn = (int)MathF.Floor(clock);
        float age = Frac(clock) * (6f + 5f * Hash(sign, 3));
        var c = Signs[(int)(Hash(sign, turn * 13 + 7) * Signs.Length) % Signs.Length];
        // A tube that has just been switched on stutters for half a second
        float on = age < 0.55f ? (Hash(sign, (int)(age * 11f) + turn * 97) > 0.45f ? 1f : 0.12f) : 0.88f + 0.08f * MathF.Sin(t * 9f + sign);
        float gap = Math.Min(Edge(Frac(x * 5.999f), 0.10f), Edge(Frac(y * 2.999f), 0.08f));
        float car = Bump(w - (Frac(t / 9f) * 2.3f - 0.3f), 0.06f);
        return c * (on * (0.60f + 0.40f * gap)) + Hex(0xFFE2B8) * (car * 0.85f);
    }

    private static readonly Rgb[] Thunder = { Hex(0x00A0B4), Hex(0x0A28C8), Hex(0x2850FF), Hex(0x6428F0), Hex(0xB41EDC) };

    /// <summary>Slow indigo clouds; every few seconds lightning flickers inside one of them and leaves a violet glow.</summary>
    private static Rgb StormFront(float x, float y, float t)
    {
        float cloud = Noise(x * 3.2f + t * 0.16f, y * 1.8f + t * 0.05f, 21);
        float deep = Noise(x * 6.5f - t * 0.11f, y * 3f, 22);
        var c = Ramp(Thunder, (cloud - 0.12f) * 1.3f + 0.22f * (y - 0.5f)) * (0.26f + 0.66f * deep);
        const float every = 4.2f;
        for (int back = 0; back < 2; back++)
        {
            int n = (int)MathF.Floor(t / every) - back;
            float age = t - n * every - Hash(n, 31) * 2.2f;
            if (age < 0f) continue;
            float where = Hash(n, 33), reach = 0.16f + 0.24f * Hash(n, 35);
            float near = MathF.Exp(-MathF.Abs(x - where) / reach) * (0.55f + 0.45f * Noise(x * 9f + n, y * 5f, 23));
            // Two or three strokes, each fading fast, then an afterglow
            float strokes = Stroke(age) + 0.75f * Stroke(age - 0.24f) + (Hash(n, 37) > 0.4f ? 0.9f * Stroke(age - 0.62f) : 0f);
            c = Mix(c, Hex(0xE6ECFF), Math.Min(1f, strokes * near * 1.6f));
            c += Hex(0x7A2CFF) * (MathF.Exp(-age / 1.1f) * near * 0.95f);
        }
        return c;
        static float Stroke(float age) => age < 0f ? 0f : MathF.Exp(-age / 0.085f);
    }

    /// <summary>A dark sea. Each wave lights up the plankton it touches: white-cyan crest, electric blue wake.</summary>
    private static Rgb GlowTide(float x, float y, float t, float w)
    {
        var c = Mix(Hex(0x000A2E), Hex(0x003C8C), Noise(x * 2.4f - t * 0.12f, y * 2f, 41)) * 0.55f;
        const float every = 5.4f, crossing = 4.4f;
        for (int back = 0; back < 3; back++)
        {
            int n = (int)MathF.Floor(t / every) - back;
            bool left = (n & 1) == 0;
            float along = (left ? w : 1f - w) + 0.02f * (Noise(y * 3f, n * 1.7f, 42) - 0.5f);
            float age = t - n * every - along * crossing;
            if (age < -0.4f) continue;
            float crest = age < 0f ? MathF.Exp(age / 0.10f) : MathF.Exp(-age / 0.22f);
            float wake = age < 0f ? 0f : MathF.Exp(-age / 1.7f);
            float plankton = 0.25f + 0.95f * MathF.Pow(Noise(x * 17f + n * 5f, y * 13f + t * 0.9f, 43), 1.6f);
            c += Mix(Hex(0x0050FF), Hex(0x00FFC8), wake * wake) * (wake * plankton);
            c = Mix(c, Hex(0xB4FFF5), crest * 0.9f);
        }
        return c;
    }

    /// <summary>A reactor: rings run into the middle faster and faster, then it lets go in a shockwave.</summary>
    private static Rgb FusionCore(float x, float y, float t, float w)
    {
        const float cycle = 5.2f, release = 0.70f;
        float p = Frac(t / cycle), d = MathF.Abs(w - 0.5f) * 1.8f + MathF.Abs(y - 0.5f) * 0.06f;
        float charge = Math.Min(p / release, 1f);
        if (p < release)
        {
            float rings = MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * (d * 2.6f + charge * charge * 7f)), 3f);
            var c = Mix(Hex(0x1400A0), Hex(0x007BFF), charge) * (0.14f + rings * (0.25f + 0.65f * charge));
            float core = Bump(d, 0.10f + 0.24f * charge) * (0.35f + 0.65f * charge);
            c = Mix(c, Hex(0x00C8FF), core);
            return Mix(c, new Rgb(1f, 1f, 1f), core * core * charge * charge * 0.8f);
        }
        float after = (p - release) * cycle, front = after * 1.6f;
        float shock = Bump(d - front, 0.12f + after * 0.10f) * MathF.Exp(-after / 0.9f);
        float embers = MathF.Exp(-Math.Max(0f, after - d * 0.6f) / 0.75f) * Smooth((front - d) / 0.1f + 0.5f);
        var glow = Mix(Hex(0xFF5000), Hex(0x6400FF), Smooth(after / 0.9f)) * (0.10f + embers);
        return Mix(glow, Hex(0xE8FBFF), Math.Min(1f, shock * 1.3f));
    }

    private static readonly Rgb[] Foil = { Hex(0x00E5FF), Hex(0x4A6BFF), Hex(0xB13CFF), Hex(0xFF3CC8), Hex(0xFF7AA0), Hex(0x3CFFD2), Hex(0x00E5FF) };

    /// <summary>Holographic foil tilting in the light: cyan, violet and pink sliding over each other, with sharp glints.</summary>
    private static Rgb Hologram(float x, float y, float t)
    {
        float bend = Noise(x * 2.2f + t * 0.10f, y * 1.6f - t * 0.07f, 51);
        float film = x * 0.9f + y * 0.55f + bend * 0.9f + t * 0.055f + 0.12f * MathF.Sin(t * 0.5f + x * 5f);
        var c = Ramp(Foil, Frac(film)) * (0.62f + 0.38f * MathF.Sin(MathF.Tau * (film * 1.5f)) * 0.5f + 0.10f);
        float glint = MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * (x * 1.3f - y * 0.6f - t * 0.17f + bend * 0.5f)), 26f);
        return Mix(c, new Rgb(1f, 1f, 1f), glint * 0.8f);
    }

    private static readonly Rgb[] Inks = { Hex(0xFF0A5A), Hex(0x1E3CFF), Hex(0xFF6A00), Hex(0x00C8B4), Hex(0x9600FF), Hex(0xFFB400) };

    /// <summary>Drops of ink fall in and spread through each other until the next color takes over.</summary>
    private static Rgb InkDrop(float x, float y, float t)
    {
        const float every = 2.3f;
        const int layers = 6;
        int newest = (int)MathF.Floor(t / every);
        var c = Color(newest - layers) * 0.82f;
        for (int n = newest - layers + 1; n <= newest; n++)
        {
            float age = t - n * every;
            float dx = (x - Hash(n, 61)) * 1.0f, dy = (y - Hash(n, 63)) * 0.55f;
            float curl = (Noise(x * 6f + n * 3f, y * 5f + age * 0.35f, 64) - 0.5f) * 0.30f;
            float inside = MathF.Sqrt(Math.Max(0f, age)) * 0.40f - MathF.Sqrt(dx * dx + dy * dy) - curl;
            float cover = Smooth(inside / 0.16f + 0.5f);
            float rim = Bump(inside - 0.02f, 0.05f) * MathF.Exp(-age / 1.5f);
            c = Mix(c, Color(n) * (0.82f + 0.18f * MathF.Exp(-age / 2f)), cover);
            c = Mix(c, Color(n) + new Rgb(0.35f, 0.35f, 0.35f), rim * 0.6f);
        }
        return c;
        static Rgb Color(int n) => Inks[((n % Inks.Length) + Inks.Length) % Inks.Length];
    }

    private static readonly Rgb[] Gold = { Hex(0x3C0A00), Hex(0xB43200), Hex(0xFF7800), Hex(0xFFB428), Hex(0xFFE696) };

    /// <summary>Slow liquid gold: warm folds of amber with a bright sheen gliding over them.</summary>
    private static Rgb MoltenGold(float x, float y, float t)
    {
        float warp = Noise(x * 2.2f + t * 0.13f, y * 1.8f - t * 0.09f, 71);
        float fold = Noise(x * 4.2f + warp * 2.4f - t * 0.16f, y * 3f + warp * 1.6f, 72);
        float sheen = MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * (x * 0.9f + y * 0.45f + warp * 0.8f - t * 0.11f)), 5f);
        return Ramp(Gold, Math.Clamp(0.10f + Smooth(fold) * 0.62f + sheen * 0.42f, 0f, 1f));
    }

    private static readonly Rgb[] RainColors = { Hex(0xFF0F87), Hex(0x00D2FF), Hex(0x8C32FF), Hex(0x00D2FF) };

    /// <summary>Glowing drops run down every light, each with a tail, and splash at the bottom.</summary>
    private static Rgb NeonRain(float x, float y, float t)
    {
        var c = Mix(Hex(0x0A0030), Hex(0x2C0066), Noise(x * 3f, y * 2f + t * 0.2f, 81)) * 0.55f;
        int lane = (int)MathF.Floor(x * 8.999f);
        for (int drop = 0; drop < 2; drop++)
        {
            int id = lane * 17 + drop * 131;
            float length = 1.5f + 1.3f * Hash(id, 83);
            float clock = t / length + Hash(id, 85);
            int n = (int)MathF.Floor(clock);
            float head = 1.12f - Frac(clock) * 1.45f; // falls from the top and out of the bottom
            var color = RainColors[(int)(Hash(id, n + 87) * RainColors.Length) % RainColors.Length];
            float above = y - head;
            float tail = above < 0f ? Bump(above, 0.035f) : MathF.Exp(-above / 0.20f);
            c += color * (tail * 0.95f);
            c = Mix(c, new Rgb(1f, 1f, 1f), Bump(above, 0.045f) * 0.65f);
            if (head < 0f) c += color * (MathF.Exp(head / 0.10f) * MathF.Exp(-y / 0.10f) * 0.8f);
        }
        return c;
    }

    private static readonly Rgb[] Ice = { Hex(0x0032FF), Hex(0x00A0FF), Hex(0x00F0E6), Hex(0x6E3CFF), Hex(0xC850FF) };

    /// <summary>Facets of ice and amethyst, each catching the light at its own moment.</summary>
    private static Rgb CrystalCave(float x, float y, float t)
    {
        // The nearest of a few crystals decides the facet
        float px = x * 6f, py = y * 3.4f, best = 99f, second = 99f;
        int facet = 0;
        for (int gx = (int)MathF.Floor(px) - 1; gx <= (int)MathF.Floor(px) + 1; gx++)
            for (int gy = (int)MathF.Floor(py) - 1; gy <= (int)MathF.Floor(py) + 1; gy++)
            {
                int id = gx * 73 + gy * 179;
                float dx = gx + Hash(id, 91) - px, dy = gy + Hash(id, 92) - py, d = dx * dx + dy * dy;
                if (d < best) { second = best; best = d; facet = id; }
                else if (d < second) second = d;
            }
        float edge = Smooth((MathF.Sqrt(second) - MathF.Sqrt(best)) / 0.22f);
        float turn = 0.5f + 0.5f * MathF.Sin(t * (0.45f + 0.5f * Hash(facet, 93)) + Hash(facet, 94) * MathF.Tau);
        var c = Ramp(Ice, Frac(Hash(facet, 95) + t * 0.012f)) * ((0.24f + 0.76f * turn * turn) * (0.45f + 0.55f * edge));
        float glint = MathF.Pow(turn, 40f);
        return Mix(c, Hex(0xE6FAFF), glint * 0.85f);
    }

    private static readonly Rgb[] Blossom = { Hex(0x8C28DC), Hex(0xD21482), Hex(0xFF1E78), Hex(0xFF508C), Hex(0xFF8C5A) };

    /// <summary>Cherry trees in a warm breeze: soft pinks, and pale petals drifting down across them.</summary>
    private static Rgb Sakura(float x, float y, float t)
    {
        float breeze = Noise(x * 2.4f - t * 0.22f, y * 1.6f + t * 0.06f, 101);
        var c = Ramp(Blossom, (breeze - 0.18f) * 1.5f) * (0.58f + 0.38f * Noise(x * 5f + t * 0.17f, y * 3f, 102));
        float petals = 0f;
        for (int n = 0; n < 9; n++)
        {
            float length = 5f + 4f * Hash(n, 103), clock = t / length + Hash(n, 104);
            int fall = (int)MathF.Floor(clock);
            float p = Frac(clock);
            float px = Hash(n * 7 + fall, 105) * 1.2f - 0.25f + p * 0.35f + 0.04f * MathF.Sin(t * 1.6f + n), py = 1.1f - p * 1.25f;
            float dx = (x - px) / 0.045f, dy = (y - py) / 0.11f;
            petals = Math.Max(petals, MathF.Exp(-dx * dx - dy * dy) * (0.7f + 0.3f * MathF.Sin(t * 4f + n * 2f)));
        }
        return Mix(c, Hex(0xFFD8E0), petals);
    }

    /// <summary>A living circuit board: a cyan and an orange packet run through all lights in opposite directions and flash where they meet.</summary>
    private static Rgb Circuit(float x, float y, float t, float w)
    {
        float s = x * 0.82f + y * 0.18f;
        float node = Bump(Frac(s * 9f) - 0.5f, 0.10f) * (0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * MathF.Sin(t * 1.3f + MathF.Floor(s * 9f) * 2.1f), 3f));
        var c = Hex(0x005078) * 0.55f + Hex(0x00A0C8) * (node * 0.45f);
        float a = Frac(t / 5f) * 1.5f - 0.2f - w, b = w - (1.2f - Frac(t / 6.2f + 0.4f) * 1.5f);
        float right = a > 0f ? MathF.Exp(-a / 0.14f) : Bump(a, 0.018f), left = b > 0f ? MathF.Exp(-b / 0.14f) : Bump(b, 0.018f);
        // The nearer packet wins, or cyan and orange would mix to grey
        float who = Smooth((right - left) / 0.16f + 0.5f);
        c += Mix(Hex(0xFF4600), Hex(0x00D7FF), who) * Math.Max(left, right);
        float meet = right * left;
        return Mix(c, new Rgb(1f, 1f, 1f), Smooth((meet - 0.45f) / 0.35f));
    }

    /// <summary>Red against blue. The line between them is pushed back and forth, and it sparks.</summary>
    private static Rgb Clash(float x, float y, float t, float w)
    {
        float front = 0.5f + 0.22f * MathF.Sin(t * 0.43f) + 0.13f * MathF.Sin(t * 1.17f + 1.3f) + 0.06f * (Noise(y * 5f, t * 2.4f, 111) - 0.5f);
        float d = w - front;
        float push = MathF.Pow(Noise(x * 5f + (d < 0f ? -t : t) * 1.5f, y * 3f, d < 0f ? 112 : 113), 1.4f);
        var red = Mix(Hex(0xC80014), Hex(0xFF5A00), push) * (0.20f + 0.85f * push);
        var blue = Mix(Hex(0x1E00DC), Hex(0x00AAFF), push) * (0.20f + 0.85f * push);
        var c = Mix(red, blue, Smooth(d / 0.05f + 0.5f));
        float spark = Bump(d, 0.045f) * (0.55f + 0.45f * Noise(t * 7f, y * 6f, 114));
        return Mix(c, Hex(0xFFF0FF), Math.Min(1f, spark * 1.1f));
    }

    /// <summary>A late drive home: amber street lights slide by over a deep blue night, with a car coming the other way.</summary>
    private static Rgb MidnightDrive(float x, float y, float t, float w)
    {
        var c = Mix(Hex(0x04063C), Hex(0x1428AA), Noise(x * 2f + t * 0.10f, y * 2f, 121)) * 0.55f;
        // Street lights come quicker or slower as the road does
        float road = t * 0.19f + 0.18f * MathF.Sin(t * 0.21f);
        for (int n = 0; n < 2; n++)
        {
            float d = w - (1.35f - Frac(road + n * 0.5f) * 1.7f);
            c += Hex(0xFF7814) * (d > 0f ? MathF.Exp(-d / 0.15f) : Bump(d, 0.06f));
        }
        float oncoming = Frac(t / 9.5f) * 9.5f;
        if (oncoming < 3f) c = Mix(c, Hex(0xDCEBFF), Bump(w - (oncoming / 3f * 1.5f - 0.25f), 0.06f) * 0.9f);
        float braking = Frac(t / 13f) > 0.80f ? 1f : 0.35f;
        c += Hex(0xFF0010) * (MathF.Exp(-x / 0.10f) * braking * 0.7f);
        return c;
    }

    /// <summary>A jellyfish swimming: its bell squeezes in a slow rhythm and sends a ripple of light down the arms.</summary>
    private static Rgb Jellyfish(float x, float y, float t, float w)
    {
        const float beat = 2.9f;
        float p = Frac(t / beat), squeeze = p < 0.18f ? Smooth(p / 0.18f) : MathF.Exp(-(p - 0.18f) * 3.2f);
        float center = 0.5f + 0.24f * MathF.Sin(t * 0.17f), d = MathF.Abs(x - center) + MathF.Abs(y - 0.6f) * 0.22f;
        var c = Mix(Hex(0x00083C), Hex(0x0046AA), Noise(x * 2.6f, y * 2f - t * 0.15f, 131)) * 0.45f;
        float bell = Bump(d, 0.25f - 0.09f * squeeze) * (0.45f + 0.55f * squeeze);
        c = c * (1f - bell) + Mix(Hex(0x8C14FF), Hex(0xFF46C8), squeeze) * bell;
        float ripple = Bump(MathF.Abs(w - center) - (p * 0.80f + 0.08f), 0.055f) * (1f - p);
        c += Hex(0x00D2FF) * (ripple * 0.95f);
        return Mix(c, Hex(0xFFD2FA), Bump(d, 0.06f) * squeeze * 0.7f);
    }

    /// <summary>Something is leaking: acid green slime oozes and bubbles over dark violet.</summary>
    private static Rgb Toxic(float x, float y, float t)
    {
        float ooze = Noise(x * 4f + 0.35f * MathF.Sin(t * 0.3f), y * 2.2f + t * 0.30f, 141);
        float slime = Smooth((ooze - 0.42f) / 0.20f);
        var c = Mix(Hex(0x46008C) * 0.55f, Mix(Hex(0x1EB400), Hex(0xAAFF00), Smooth((ooze - 0.5f) / 0.35f)) * 0.95f, slime);
        for (int n = 0; n < 5; n++)
        {
            float length = 2.6f + 2f * Hash(n, 143), clock = t / length + Hash(n, 144);
            float p = Frac(clock), bx = Hash(n * 11 + (int)MathF.Floor(clock), 145), by = Hash(n * 13 + (int)MathF.Floor(clock), 146);
            float r = MathF.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by) * 0.18f);
            float bubble = p < 0.8f ? Bump(r - p * 0.07f, 0.022f) * p : Bump(r - 0.07f - (p - 0.8f) * 0.5f, 0.04f) * (1f - p) * 4f;
            c = Mix(c, Hex(0xE6FF8C), Math.Min(1f, bubble));
        }
        return c;
    }

    // ── Helpers ───────────────────────────────────────────────────────

    private static Rgb Hex(int rgb) => new((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);

    private static Rgb Mix(Rgb a, Rgb b, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return new(a.R + (b.R - a.R) * amount, a.G + (b.G - a.G) * amount, a.B + (b.B - a.B) * amount);
    }

    private static Rgb Ramp(Rgb[] stops, float at)
    {
        at = Math.Clamp(at, 0f, 1f) * (stops.Length - 1);
        int i = Math.Min((int)at, stops.Length - 2);
        return Mix(stops[i], stops[i + 1], at - i);
    }

    private static float Frac(float v) => v - MathF.Floor(v);

    private static float Smooth(float v)
    {
        v = Math.Clamp(v, 0f, 1f);
        return v * v * (3f - 2f * v);
    }

    /// <summary>1 at zero, fading out over about <paramref name="width"/>.</summary>
    private static float Bump(float distance, float width) => MathF.Exp(-distance * distance / (width * width));

    /// <summary>0 at both ends of a cell, 1 inside it.</summary>
    private static float Edge(float inCell, float width) => Smooth(Math.Min(inCell, 1f - inCell) / width);

    private static float Hash(int a, int b)
    {
        uint h = (uint)a * 374761393u + (uint)b * 668265263u;
        h = (h ^ h >> 13) * 1274126177u;
        return ((h ^ h >> 16) & 0xFFFFFF) / 16777216f;
    }

    /// <summary>Soft noise, 0–1 with an average of a half.</summary>
    private static float Noise(float x, float y, int salt)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = Smooth(x - ix), fy = Smooth(y - iy);
        float At(int cx, int cy) => Hash(cx * 1619 + cy * 31337, salt);
        float bottom = At(ix, iy) + (At(ix + 1, iy) - At(ix, iy)) * fx;
        float top = At(ix, iy + 1) + (At(ix + 1, iy + 1) - At(ix, iy + 1)) * fx;
        return bottom + (top - bottom) * fy;
    }
}
