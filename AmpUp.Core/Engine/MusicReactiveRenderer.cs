using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Makes the selected room effect dance to the music. The effect stays the color source;
/// kicks punch brightness and shove the colors along, snares and vocals send a wave through the
/// room, hats add sparkle. With no music playing it relaxes to a calm version of the effect.
/// Time based, so it looks the same at any frame rate. Not thread-safe: one render thread only.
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

    /// <summary>Reports each of a band's hits once, as soon as it is strong enough.</summary>
    private struct HitFollower
    {
        private int _handled;
        private bool _primed;

        public bool IsNew(BeatHit hit, float minStrength)
        {
            if (!_primed) { _primed = true; _handled = hit.Count; return false; }
            if (hit.Count == _handled || hit.Strength < minStrength) return false;
            _handled = hit.Count;
            return hit.AgeMs < 150f;
        }
    }

    private readonly List<Wave> _waves = new();
    private readonly float[] _sparkle = new float[Leds];
    private readonly Random _random = new();
    private HitFollower _kickHits, _snareHits, _hatHits;
    private float _kick, _snare, _loudness, _calm = 1f;
    private float _shift, _shiftTarget;
    private float _sinceKick = 10f;

    /// <param name="frame">45 bytes: 15 LEDs × RGB from the room effect.</param>
    /// <param name="beat">Latest reading from <see cref="BeatTracker"/>.</param>
    /// <param name="style">How hits are drawn.</param>
    /// <param name="sensitivity">1–100. Higher reacts to softer hits and punches harder.</param>
    /// <param name="dt">Seconds since the previous frame.</param>
    public byte[] Render(byte[] frame, BeatSnapshot beat, MusicReactiveStyle style, int sensitivity, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        float sense = Math.Clamp(sensitivity, 1, 100) / 100f;
        float minStrength = 0.50f - sense * 0.42f;
        float gain = 0.65f + sense * 0.70f;

        Advance(dt);

        _sinceKick += dt;
        if (_kickHits.IsNew(beat.Kick, minStrength))
        {
            _sinceKick = 0f;
            _shiftTarget += 1.2f + beat.Kick.Strength * 1.6f;
            if (style == MusicReactiveStyle.Waves) Launch(beat.Kick.Strength * gain, inward: false);
        }
        if (beat.Kick.AgeMs < 60f && beat.Kick.Strength >= minStrength)
            _kick = Math.Max(_kick, Punch(beat.Kick.Strength, gain));

        if (_snareHits.IsNew(beat.Snare, minStrength) && style != MusicReactiveStyle.Pulse)
            Launch(beat.Snare.Strength * gain, inward: style == MusicReactiveStyle.Waves);
        if (beat.Snare.AgeMs < 60f && beat.Snare.Strength >= minStrength)
            _snare = Math.Max(_snare, Punch(beat.Snare.Strength, gain));

        if (_hatHits.IsNew(beat.Hat, minStrength) && style != MusicReactiveStyle.Pulse)
        {
            int count = 1 + (int)(beat.Hat.Strength * 2f);
            for (int i = 0; i < count; i++)
                _sparkle[_random.Next(Leds)] = Math.Clamp(beat.Hat.Strength * gain, 0.3f, 1f);
        }

        float target = beat.Low * 0.5f + beat.Mid * 0.4f + beat.High * 0.1f;
        _loudness += (target - _loudness) * Ease(dt, target > _loudness ? 0.06f : 0.30f);
        // Wake fast with the music, relax slowly so short gaps inside a song stay dark
        _calm = beat.Playing
            ? _calm * MathF.Exp(-dt / 0.15f)
            : _calm + (1f - _calm) * Ease(dt, 1.6f);

        // No kick for a while (vocals, acoustic, breakdowns): let the snare band lead instead
        float lead = Math.Clamp((_sinceKick - 1f) / 1.5f, 0f, 1f);
        float punch = Math.Max(_kick, _snare * lead);

        var output = new byte[Leds * 3];
        for (int led = 0; led < Leds; led++)
        {
            float wave = WaveAt(led);
            float bright = style switch
            {
                MusicReactiveStyle.Pulse => 0.07f + _loudness * 0.18f + punch * 0.80f + _snare * 0.28f,
                MusicReactiveStyle.Waves => 0.05f + _loudness * 0.16f + punch * 0.14f + wave * 0.90f,
                _ => 0.09f + _loudness * 0.26f + punch * 0.62f + wave * 0.48f,
            };
            bright = Math.Clamp(bright, 0f, 1f);
            bright = bright * (1f - _calm) + Math.Max(bright, 0.55f) * _calm;

            var (r, g, b) = Sample(frame, led + _shift);
            // On a hit, lift the effect's own dark spots so the whole room takes part
            float peak = Math.Max(r, Math.Max(g, b));
            float hit = Math.Clamp(Math.Max(punch, wave), 0f, 1f);
            if (peak > 8f)
            {
                float lift = 1f + (255f / peak - 1f) * hit * 0.75f;
                r *= lift;
                g *= lift;
                b *= lift;
            }

            float white = 255f * (_sparkle[led] * 0.30f + Math.Max(0f, _kick - 0.8f) * 0.35f);
            output[led * 3] = ToByte(r * bright + white);
            output[led * 3 + 1] = ToByte(g * bright + white);
            output[led * 3 + 2] = ToByte(b * bright + white);
        }
        return output;
    }

    private void Advance(float dt)
    {
        _kick *= MathF.Exp(-dt / 0.16f);
        _snare *= MathF.Exp(-dt / 0.12f);
        for (int i = 0; i < Leds; i++) _sparkle[i] *= MathF.Exp(-dt / 0.07f);

        _shift += (_shiftTarget - _shift) * Ease(dt, 0.09f);
        // The mirrored sample position repeats every 28 LEDs; keep the numbers small
        if (_shift > 28f) { _shift -= 28f; _shiftTarget -= 28f; }

        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            _waves[i].Distance += dt * 24f; // center to edge in ~0.3 s
            _waves[i].Strength *= MathF.Exp(-dt / 0.45f);
            if (_waves[i].Distance > Center + 3f) _waves.RemoveAt(i);
        }
    }

    private void Launch(float strength, bool inward)
    {
        if (_waves.Count >= 6) _waves.RemoveAt(0);
        _waves.Add(new Wave { Strength = Math.Clamp(0.35f + strength * 0.75f, 0f, 1f), Inward = inward });
    }

    private float WaveAt(int led)
    {
        float fromCenter = Math.Abs(led - Center);
        float level = 0f;
        foreach (var wave in _waves)
        {
            float front = wave.Inward ? Center - wave.Distance : wave.Distance;
            float offset = (fromCenter - front) * (wave.Inward ? -1f : 1f);
            // Sharp leading edge, soft tail
            float width = offset > 0f ? 1.1f : 2.6f;
            level = Math.Max(level, wave.Strength * MathF.Exp(-offset * offset / (width * width)));
        }
        return level;
    }

    private static float Punch(float strength, float gain) =>
        Math.Clamp((0.25f + 0.75f * strength) * gain, 0f, 1f);

    private static float Ease(float dt, float seconds) => 1f - MathF.Exp(-dt / seconds);

    /// <summary>Samples the effect at any position, mirrored at the ends so a shift has no seam.</summary>
    private static (float R, float G, float B) Sample(byte[] frame, float position)
    {
        const float last = Leds - 1;
        position %= last * 2f;
        if (position < 0f) position += last * 2f;
        if (position > last) position = last * 2f - position;
        int low = Math.Min((int)position, Leds - 2);
        float f = position - low;
        int a = low * 3, b = a + 3;
        return (frame[a] + (frame[b] - frame[a]) * f,
            frame[a + 1] + (frame[b + 1] - frame[a + 1]) * f,
            frame[a + 2] + (frame[b + 2] - frame[a + 2]) * f);
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
}
