using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>User settings for <see cref="MusicReactiveRenderer"/>.</summary>
/// <param name="Style">How hits are drawn.</param>
/// <param name="Sensitivity">1–100. Low = gentle glow with soft swells, high = dark room with full punches.</param>
/// <param name="Speed">1–100. Sets fade length, wave speed, color movement and how often a hit may fire.</param>
/// <param name="MultiColor">True = a moving spread of colors; false = the room effect's own colors.</param>
public readonly record struct MusicReactiveSettings(
    MusicReactiveStyle Style, int Sensitivity, int Speed, bool MultiColor);

/// <summary>
/// Turns beats into room light. Bass Flash lights the whole room on bass hits only. In the other
/// styles kicks swell brightness and move the colors along, snares and vocals send a wave through
/// the room, and hats add sparkle. With no music playing it relaxes to a
/// calm glow. Time based, so it looks the same at any frame rate. Not thread-safe: one render
/// thread only.
/// </summary>
public sealed class MusicReactiveRenderer
{
    private const int Leds = 15;
    private const float Center = (Leds - 1) / 2f;

    private sealed class Wave
    {
        public float Distance, Strength;
        public bool Inward;
    }

    /// <summary>Accepts a band's hits: strong enough, and not too soon after the last one.</summary>
    private struct HitGate
    {
        private int _handled;
        private bool _primed;
        private float _wait;

        public void Advance(float dt) => _wait = Math.Max(0f, _wait - dt);

        public bool Accept(BeatHit hit, float minStrength, float gap)
        {
            if (!_primed) { _primed = true; _handled = hit.Count; return false; }
            if (hit.Count == _handled || hit.Strength < minStrength) return false;
            _handled = hit.Count;
            if (_wait > 0f || hit.AgeMs > 150f) return false;
            _wait = gap;
            return true;
        }
    }

    private readonly List<Wave> _waves = new();
    private readonly float[] _sparkle = new float[Leds];
    private readonly Random _random = new();
    private HitGate _kickGate, _snareGate, _hatGate;
    private float _kick, _kickTarget, _snare, _snareTarget;
    private float _loudness, _calm = 1f, _sinceKick = 10f;
    private float _shift, _shiftTarget; // color travel, in LEDs

    /// <param name="frame">45 bytes: 15 LEDs × RGB from the room effect.</param>
    /// <param name="beat">Latest reading from <see cref="BeatTracker"/>.</param>
    /// <param name="settings">Style, sensitivity, speed and color mode.</param>
    /// <param name="dt">Seconds since the previous frame.</param>
    public byte[] Render(byte[] frame, BeatSnapshot beat, MusicReactiveSettings settings, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        var style = settings.Style;
        float sense = Math.Clamp(settings.Sensitivity, 1, 100) / 100f;
        // 1% = 0.15, 50% = 0.45, 100% = 1.4
        float tempo = 0.45f * MathF.Pow(2f, (Math.Clamp(settings.Speed, 1, 100) / 100f - 0.5f) * 3.2f);

        bool bassOnly = style == MusicReactiveStyle.BassFlash;

        float minStrength = (bassOnly ? 0.40f : 0.55f) * (1f - sense * 0.9f);
        // A flash must land on every bass hit, so it only drops near-doubles
        float gap = (bassOnly ? 0.08f : 0.16f) / tempo;
        // Sensitivity trades a steady glow for contrast, so every step of the slider shows
        float rest = 0.42f - sense * 0.38f;
        float depth = 0.12f + sense * 0.88f;
        if (bassOnly)
        {
            rest = 0.24f - sense * 0.22f;
            depth = 0.35f + sense * 0.65f;
        }

        Advance(dt, tempo, bassOnly);

        _sinceKick += dt;
        if (_kickGate.Accept(beat.Kick, minStrength, gap))
        {
            _sinceKick = 0f;
            _kickTarget = 0.45f + 0.55f * beat.Kick.Strength;
            _shiftTarget += bassOnly ? 2.5f : 0.8f + tempo * 2f;
            if (style == MusicReactiveStyle.Waves) Launch(_kickTarget, inward: false);
        }
        if (_snareGate.Accept(beat.Snare, minStrength, gap * 1.5f) && !bassOnly)
        {
            _snareTarget = 0.45f + 0.55f * beat.Snare.Strength;
            Launch(_snareTarget, inward: style == MusicReactiveStyle.Waves);
        }
        if (_hatGate.Accept(beat.Hat, minStrength, gap * 0.7f) && !bassOnly)
            _sparkle[_random.Next(Leds)] = 0.4f + 0.6f * beat.Hat.Strength;

        float target = beat.Low * 0.5f + beat.Mid * 0.4f + beat.High * 0.1f;
        _loudness += (target - _loudness) * Ease(dt, (target > _loudness ? 0.10f : 0.25f) / tempo);
        // Wake fast with the music, relax slowly so short gaps inside a song stay dark
        _calm = beat.Playing
            ? _calm * MathF.Exp(-dt / 0.3f)
            : _calm + (1f - _calm) * Ease(dt, 1.6f);

        // No kick for a while (vocals, acoustic, breakdowns): let the snare band lead instead
        float lead = Math.Clamp((_sinceKick - 1f) / 1.5f, 0f, 1f);
        float punch = bassOnly ? _kick : Math.Max(_kick, _snare * lead);
        float glow = bassOnly ? 0f : _loudness * 0.18f;

        var output = new byte[Leds * 3];
        for (int led = 0; led < Leds; led++)
        {
            float wave = WaveAt(led);
            float hit = style switch
            {
                MusicReactiveStyle.BassFlash => punch,
                MusicReactiveStyle.Waves => punch * 0.12f + wave * 0.90f,
                _ => punch * 0.65f + wave * 0.45f,
            };
            hit = Math.Clamp(hit, 0f, 1f) * depth;
            float bright = Math.Clamp(rest + glow + hit, 0f, 1f);
            bright = bright * (1f - _calm) + Math.Max(bright, 0.55f) * _calm;

            // Waves carry a different color with them instead of only being brighter
            var (r, g, b) = settings.MultiColor
                ? Hue((led + _shift) * 17f + wave * depth * 70f)
                : EffectColor(frame, led + _shift, hit);

            float white = 255f * _sparkle[led] * depth * 0.30f;
            output[led * 3] = ToByte(r * bright + white);
            output[led * 3 + 1] = ToByte(g * bright + white);
            output[led * 3 + 2] = ToByte(b * bright + white);
        }
        return output;
    }

    private void Advance(float dt, float tempo, bool bassOnly)
    {
        _kickGate.Advance(dt);
        _snareGate.Advance(dt);
        _hatGate.Advance(dt);
        // A flash snaps on at any speed; Speed only sets how long it fades
        Follow(ref _kick, ref _kickTarget, dt, bassOnly ? 0.008f : 0.012f / tempo, (bassOnly ? 0.10f : 0.16f) / tempo);
        Follow(ref _snare, ref _snareTarget, dt, 0.012f / tempo, 0.13f / tempo);
        for (int i = 0; i < Leds; i++) _sparkle[i] *= MathF.Exp(-dt * tempo / 0.07f);

        _shiftTarget += dt * tempo * 1.5f; // colors keep drifting between beats
        _shift += (_shiftTarget - _shift) * Ease(dt, 0.10f / tempo);

        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            _waves[i].Distance += dt * 24f * tempo;
            _waves[i].Strength *= MathF.Exp(-dt * tempo / 0.45f);
            if (_waves[i].Distance > Center + 3f) _waves.RemoveAt(i);
        }
    }

    /// <summary>Rises to a hit, then fades. Times are in seconds.</summary>
    private static void Follow(ref float value, ref float target, float dt, float attack, float fade)
    {
        if (target > value) value += (target - value) * Ease(dt, attack);
        else value *= MathF.Exp(-dt / fade);
        if (value >= target * 0.92f) target = 0f;
    }

    private void Launch(float strength, bool inward)
    {
        if (_waves.Count >= 4) _waves.RemoveAt(0);
        _waves.Add(new Wave { Strength = strength, Inward = inward });
    }

    private float WaveAt(int led)
    {
        float fromCenter = Math.Abs(led - Center);
        float level = 0f;
        foreach (var wave in _waves)
        {
            float front = wave.Inward ? Center - wave.Distance : wave.Distance;
            float offset = (fromCenter - front) * (wave.Inward ? -1f : 1f);
            // Sharper leading edge, soft tail
            float width = offset > 0f ? 1.4f : 2.8f;
            level = Math.Max(level, wave.Strength * MathF.Exp(-offset * offset / (width * width)));
        }
        return level;
    }

    private static float Ease(float dt, float seconds) => 1f - MathF.Exp(-dt / seconds);

    /// <summary>The effect's color, with its dark spots lifted on a hit so the whole room takes part.</summary>
    private static (float R, float G, float B) EffectColor(byte[] frame, float position, float hit)
    {
        // Mirrored at the ends so moving the colors along never shows a seam
        const float last = Leds - 1;
        position %= last * 2f;
        if (position < 0f) position += last * 2f;
        if (position > last) position = last * 2f - position;
        int low = Math.Min((int)position, Leds - 2);
        float f = position - low;
        int a = low * 3, c = a + 3;
        float r = frame[a] + (frame[c] - frame[a]) * f;
        float g = frame[a + 1] + (frame[c + 1] - frame[a + 1]) * f;
        float b = frame[a + 2] + (frame[c + 2] - frame[a + 2]) * f;
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak <= 8f) return (r, g, b);
        float lift = 1f + (255f / peak - 1f) * hit * 0.75f;
        return (r * lift, g * lift, b * lift);
    }

    /// <summary>Fully saturated color for a hue in degrees (any range).</summary>
    private static (float R, float G, float B) Hue(float degrees)
    {
        float h = degrees % 360f;
        if (h < 0f) h += 360f;
        h /= 60f;
        static float Channel(float x) => 255f * Math.Clamp(x, 0f, 1f);
        return (Channel(MathF.Abs(h - 3f) - 1f), Channel(2f - MathF.Abs(h - 2f)), Channel(2f - MathF.Abs(h - 4f)));
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
}
