using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Draws the six VU Fill modes over a room effect, which supplies the colors unless multicolor is on.
/// Beat modes follow the user's Beat Freq window (<see cref="BeatSnapshot.Focus"/>), Voice Glow follows
/// the vocal band, and the two EQ modes draw the live spectrum. Time based, so it looks the same at any
/// frame rate. Not thread-safe: one render thread only.
/// </summary>
public sealed class VuFillRenderer
{
    public const int Leds = 15;

    private readonly float[] _mask = new float[Leds];
    private readonly float[] _spectrum = new float[Leds];
    private readonly float[] _spectrumPeak = new float[Leds];
    private readonly float[] _rain = new float[Leds];
    private readonly float[] _rainHue = new float[Leds];
    private float _spectrumAutoPeak = 0.04f, _density;
    private float _baseline, _level, _flash, _flashTarget;
    private float _rainHueCursor, _rainStep;
    private float _bloomRadius = 20f, _bloomStrength;
    private float _peakDot, _peakVelocity;
    private float _hueShift, _hueTarget, _time;
    private int _handledHit;
    private bool _primed;

    /// <param name="frame">45 bytes: 15 LEDs × RGB from the room effect.</param>
    /// <param name="beat">Latest reading from <see cref="BeatTracker"/>.</param>
    /// <param name="rawSpectrum">15 logarithmic bands, low to high.</param>
    /// <param name="cfg">VU Fill settings.</param>
    /// <param name="speed">1–100 room Speed: how fast drops, blooms, the peak dot and colors move.</param>
    /// <param name="palette">Color to use where the effect itself is dark (position 0–1).</param>
    /// <param name="dt">Seconds since the previous frame.</param>
    public byte[] Render(byte[] frame, BeatSnapshot beat, ReadOnlySpan<float> rawSpectrum,
        AmbienceConfig cfg, int speed, Func<float, (byte R, byte G, byte B)> palette, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        float sense = Math.Clamp(cfg.MusicSensitivity, 1, 100) / 100f;
        float gain = 0.40f + sense * 1.20f;
        float gate = Math.Clamp(cfg.VuBeatGate / 100f, 0f, 0.95f);
        float tempo = MathF.Pow(2f, (Math.Clamp(speed, 1, 100) / 100f - 0.5f) * 3.2f);
        var mode = cfg.VuFillMode;
        _time += dt * tempo;

        UpdateSpectrum(rawSpectrum, beat.Playing, gain, gate, cfg, dt);

        bool voice = mode == VuFillMode.Classic;
        float heard = Gate(voice ? beat.Mid : beat.FocusLevel, gate);
        // A moving floor takes out the sustained loudness of mastered music and leaves the movement
        _baseline += (heard - _baseline) * Ease(dt, heard < _baseline ? 0.35f : 2.5f);
        float energy = Math.Clamp((heard - _baseline * 0.8f) / Math.Max(1f - _baseline * 0.8f, 0.2f) * gain, 0f, 1f);

        bool hit = AcceptHit(voice ? beat.Snare : beat.Focus, 0.5f * (1f - sense * 0.9f));
        if (hit)
        {
            _flashTarget = Math.Clamp((0.40f + 0.60f * (voice ? beat.Snare : beat.Focus).Strength) * gain, 0f, 1f);
            _hueTarget += 25f;
        }
        Envelope(ref _flash, _flashTarget, cfg.VuAttackMs * 0.5f, cfg.VuReleaseMs * 0.55f, dt);
        if (_flash >= _flashTarget * 0.9f) _flashTarget = 0f;
        energy = Math.Max(energy, _flashTarget);
        Envelope(ref _level, energy, cfg.VuAttackMs, cfg.VuReleaseMs, dt);

        _hueTarget += dt * tempo * 12f;
        _hueShift += (_hueTarget - _hueShift) * Ease(dt, 0.15f);
        if (_hueShift > 360f) { _hueShift -= 360f; _hueTarget -= 360f; }

        switch (mode)
        {
            case VuFillMode.Split: MirrorEq(); break;
            case VuFillMode.Rainfall: BeatRain(hit, energy, cfg, tempo, dt); break;
            case VuFillMode.Pulse: BassBloom(hit, energy, cfg, tempo, dt); break;
            case VuFillMode.Spectrum: Array.Copy(_spectrum, _mask, Leds); break;
            case VuFillMode.Drip: Gravimeter(cfg, tempo, dt); break;
            default:
                for (int i = 0; i < Leds; i++)
                    _mask[i] = _level * (0.82f + 0.18f * MathF.Sin(_time * 4f + i * 0.72f + _density * 3f));
                break;
        }
        return Paint(frame, cfg, palette);
    }

    private bool AcceptHit(BeatHit hit, float minStrength)
    {
        if (!_primed) { _primed = true; _handledHit = hit.Count; return false; }
        if (hit.Count == _handledHit || hit.Strength < minStrength) return false;
        _handledHit = hit.Count;
        return hit.AgeMs < 150f;
    }

    private void UpdateSpectrum(ReadOnlySpan<float> raw, bool playing, float gain, float gate, AmbienceConfig cfg, float dt)
    {
        float max = 0f;
        if (playing)
            foreach (float value in raw) max = Math.Max(max, value);
        // One shared auto gain keeps the shape; per-band gain would flatten every band to 100%
        _spectrumAutoPeak = max > _spectrumAutoPeak
            ? max
            : Math.Max(0.006f, _spectrumAutoPeak + (max - _spectrumAutoPeak) * Ease(dt, 12f));

        float change = 0f;
        for (int i = 0; i < Leds; i++)
        {
            float value = playing && i < raw.Length ? raw[i] : 0f;
            float target = Gate(MathF.Sqrt(Math.Clamp(value / _spectrumAutoPeak * gain * 0.8f, 0f, 1f)), gate);
            Envelope(ref _spectrum[i], target, cfg.VuAttackMs, cfg.VuReleaseMs, dt);
            _spectrumPeak[i] = Math.Max(_spectrum[i], _spectrumPeak[i] * MathF.Exp(-dt / 1.3f));
            if (i > 0) change += Math.Abs(_spectrum[i] - _spectrum[i - 1]);
        }
        _density = Math.Clamp(change / (Leds - 1) * 2.2f, 0f, 1f);
    }

    private void MirrorEq()
    {
        const int center = Leds / 2;
        for (int i = 0; i < Leds; i++)
        {
            int band = Math.Abs(i - center) * 2;
            float level = _spectrum[band];
            float spark = Math.Max(0f, _spectrumPeak[band] - level) * 0.65f
                + MathF.Pow(level, 3f) * (0.10f + _density * 0.28f);
            _mask[i] = Math.Clamp(level * 0.82f + spark, 0f, 1f);
        }
    }

    private void BeatRain(bool hit, float energy, AmbienceConfig cfg, float tempo, float dt)
    {
        float trail = Math.Clamp(cfg.VuTrailLength / 100f, 0.1f, 1f);
        float fade = MathF.Exp(-dt / (0.25f + trail * 1.2f));
        for (int i = 0; i < Leds; i++) _rain[i] *= fade;

        _rainStep += dt * tempo * 8f; // LEDs fallen
        while (_rainStep >= 1f)
        {
            _rainStep -= 1f;
            for (int i = 0; i < Leds - 1; i++)
            {
                // A drop moves down one LED and leaves its glow behind
                float left = _rain[i] * (0.42f + trail * 0.38f);
                if (_rain[i + 1] >= left) { _rain[i] = _rain[i + 1]; _rainHue[i] = _rainHue[i + 1]; }
                else _rain[i] = left;
            }
            _rain[Leds - 1] = 0f;
        }

        if (hit)
        {
            int drops = 1 + (int)MathF.Round(energy * (Math.Clamp(cfg.VuDropDensity, 1, 5) - 1));
            for (int drop = 0; drop < drops; drop++)
            {
                int position = Leds - 1 - drop * 2;
                _rainHueCursor = (_rainHueCursor + 0.13f + _density * 0.16f) % 1f;
                _rain[position] = Math.Max(_rain[position], 0.64f + energy * 0.36f - drop * 0.08f);
                _rainHue[position] = _rainHueCursor;
            }
        }
        Array.Copy(_rain, _mask, Leds);
    }

    private void BassBloom(bool hit, float energy, AmbienceConfig cfg, float tempo, float dt)
    {
        if (hit)
        {
            _bloomRadius = 0f;
            _bloomStrength = 0.5f + energy * 0.5f;
        }
        _bloomRadius = Math.Min(_bloomRadius + dt * tempo * 14f, 20f);
        float strength = Math.Clamp(cfg.VuBeatFlash / 100f, 0f, 1f);
        for (int i = 0; i < Leds; i++)
        {
            float distance = Math.Abs(i - Leds / 2);
            float offset = distance - _bloomRadius;
            float ring = MathF.Exp(-offset * offset / 1.8f) * _bloomStrength * strength;
            float core = MathF.Exp(-distance * 0.35f) * _level * 0.65f;
            _mask[i] = Math.Clamp(core + ring, 0f, 1f);
        }
    }

    private void Gravimeter(AmbienceConfig cfg, float tempo, float dt)
    {
        float column = _level * Leds;
        if (column >= _peakDot)
        {
            _peakDot = column;
            _peakVelocity = 0f;
        }
        else
        {
            float hold = cfg.VuTrailLength / 100f;
            float gravity = 17.25f * MathF.Pow(Math.Clamp(cfg.VuDropDensity, 1, 5) / 3f, 1.6f);
            _peakVelocity += gravity * (1.15f - hold * 0.75f) * tempo * dt;
            _peakDot = Math.Max(column, _peakDot - _peakVelocity * dt);
        }

        for (int i = 0; i < Leds; i++)
        {
            float fill = Math.Clamp(column - i, 0f, 1f);
            _mask[i] = fill * 0.92f;
            float fromPeak = Math.Abs(i - PeakLed);
            if (_peakDot > 0.3f && fromPeak < 1.15f)
                _mask[i] = Math.Max(_mask[i], 1f - fromPeak / 1.15f);
        }
    }

    private float PeakLed => Math.Clamp(_peakDot - 0.5f, 0f, Leds - 1);

    private byte[] Paint(byte[] frame, AmbienceConfig cfg, Func<float, (byte R, byte G, byte B)> palette)
    {
        var mode = cfg.VuFillMode;
        float strength = Math.Clamp(cfg.VuBeatFlash / 100f, 0f, 1f);
        float flash = mode switch
        {
            VuFillMode.Rainfall => _flash * strength * 0.30f,
            VuFillMode.Drip => _flash * strength * 0.10f,
            VuFillMode.Pulse => _flash * strength * 0.08f,
            VuFillMode.Split or VuFillMode.Spectrum => _flash * 0.24f,
            _ => _flash * 0.18f,
        };
        float background = mode == VuFillMode.Classic ? 0.025f : 0.012f;

        var output = new byte[Leds * 3];
        for (int led = 0; led < Leds; led++)
        {
            float position = led / (float)(Leds - 1);
            float brightness = Math.Clamp(_mask[led], 0f, 1f);
            float r, g, b;
            if (cfg.VuMultiColor)
            {
                float hue = mode switch
                {
                    VuFillMode.Rainfall when _rain[led] > 0.02f => _rainHue[led] * 360f,
                    VuFillMode.Split => Math.Abs(led - Leds / 2) * 34f + _hueShift,
                    _ => led * 17f + _hueShift,
                };
                (r, g, b) = LedColor.Hue(hue);
            }
            else
            {
                float at = mode switch
                {
                    VuFillMode.Rainfall => _rain[led] > 0.02f ? _rainHue[led] : (position + _rainHueCursor) % 1f,
                    VuFillMode.Split => (Math.Abs(led - Leds / 2) / 7f + _density * 0.18f) % 1f,
                    VuFillMode.Spectrum => (position + _density * 0.28f) % 1f,
                    VuFillMode.Pulse => (position * 0.64f + _flash * 0.23f) % 1f,
                    VuFillMode.Drip => (position * 0.82f + _density * 0.18f) % 1f,
                    _ => (position + _time * 0.075f + _density * 0.18f) % 1f,
                };
                (r, g, b) = VividColor(frame, at, palette);
            }

            float white = mode switch
            {
                VuFillMode.Split or VuFillMode.Spectrum => MathF.Pow(brightness, 4f) * _density * 0.10f + _flash * 0.07f,
                VuFillMode.Drip when Math.Abs(led - PeakLed) < 1.1f => _flash * strength * 0.24f,
                VuFillMode.Classic => _flash * 0.12f,
                _ => 0f,
            };
            float level = Math.Clamp(background + brightness * 0.96f + flash, 0f, 1f);
            output[led * 3] = LedColor.ToByte(r * level + 255f * white);
            output[led * 3 + 1] = LedColor.ToByte(g * level + 255f * white);
            output[led * 3 + 2] = LedColor.ToByte(b * level + 255f * white);
        }
        return output;
    }

    /// <summary>The effect's color at a position, at full brightness: the mask decides the brightness.</summary>
    private static (float R, float G, float B) VividColor(
        byte[] frame, float position, Func<float, (byte R, byte G, byte B)> palette)
    {
        var (r, g, b) = LedColor.Sample(frame, Math.Clamp(position, 0f, 1f) * (Leds - 1));
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak < 10f)
        {
            (r, g, b) = palette(position);
            peak = Math.Max(r, Math.Max(g, b));
        }
        float scale = peak > 0f ? 255f / peak : 0f;
        return (r * scale, g * scale, b * scale);
    }

    private static float Gate(float value, float gate) =>
        value <= gate ? 0f : Math.Clamp((value - gate) / Math.Max(1f - gate, 0.05f), 0f, 1f);

    private static float Ease(float dt, float seconds) => 1f - MathF.Exp(-dt / seconds);

    private static void Envelope(ref float value, float target, float attackMs, float releaseMs, float dt)
    {
        float ms = target > value ? Math.Max(attackMs, 1f) : Math.Max(releaseMs, 1f);
        value += (target - value) * Ease(dt, ms / 1000f);
    }
}

/// <summary>Color helpers shared by the 15-LED music renderers.</summary>
internal static class LedColor
{
    /// <summary>Linear blend between the two LEDs around a position (0–14).</summary>
    public static (float R, float G, float B) Sample(byte[] frame, float position)
    {
        int low = Math.Clamp((int)position, 0, 13);
        float f = position - low;
        int a = low * 3, c = a + 3;
        return (frame[a] + (frame[c] - frame[a]) * f,
            frame[a + 1] + (frame[c + 1] - frame[a + 1]) * f,
            frame[a + 2] + (frame[c + 2] - frame[a + 2]) * f);
    }

    /// <summary>Fully saturated color for a hue in degrees (any range).</summary>
    public static (float R, float G, float B) Hue(float degrees)
    {
        float h = degrees % 360f;
        if (h < 0f) h += 360f;
        h /= 60f;
        static float Channel(float x) => 255f * Math.Clamp(x, 0f, 1f);
        return (Channel(MathF.Abs(h - 3f) - 1f), Channel(2f - MathF.Abs(h - 2f)), Channel(2f - MathF.Abs(h - 4f)));
    }

    public static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
}
