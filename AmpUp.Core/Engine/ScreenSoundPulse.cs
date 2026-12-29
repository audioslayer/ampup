using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Lets the sound play on the colors of Screen Sync: the screen says which color, the sound how bright. Lights sit a
/// little lower while there are hits and jump up on each one; without them they ease back to plain Screen Sync.
/// Time based. Not thread-safe: one render thread only.
/// </summary>
public sealed class ScreenSoundPulse
{
    private const float MinStrength = 0.35f; // softer hits are left out
    private const float HitGap = 0.16f;      // gunfire must not become a strobe
    private const float WaveTime = 1.1f;     // seconds from the first light to the last

    private sealed class Wave { public float At, Strength; }

    private readonly List<Wave> _waves = new();
    private ScreenSoundMode _mode;
    private float _strength;
    private int _kicks = -1, _snares = -1;
    private float _sinceHit = 10f, _sinceKick = 10f;
    private float _calm = 1f, _calmTarget = 1f; // 1 = plain Screen Sync
    private float _flash, _loud;

    /// <summary>One step in time. Call it once per frame, before <see cref="Light"/>.</summary>
    /// <param name="strength">1–100, from a gentle pulse to a full flash.</param>
    public void Advance(BeatSnapshot beat, ScreenSoundMode mode, int strength, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        if (mode != _mode) _waves.Clear();
        _mode = mode;
        _strength = Math.Clamp(strength, 1, 100) / 100f;

        _sinceHit += dt;
        _sinceKick += dt;
        _flash *= MathF.Exp(-dt / 0.15f);
        for (int i = _waves.Count - 1; i >= 0; i--)
            if ((_waves[i].At += dt / WaveTime) > 1.4f) _waves.RemoveAt(i);

        float hit = 0f;
        if (IsNew(beat.Kick, ref _kicks)) { hit = beat.Kick.Strength; _sinceKick = 0f; }
        // Waves also follow voices and snares while there is no bass
        if (IsNew(beat.Snare, ref _snares) && mode == ScreenSoundMode.Waves && _sinceKick > 1.5f) hit = Math.Max(hit, beat.Snare.Strength * 0.8f);
        if (hit > 0f && _sinceHit >= HitGap)
        {
            _sinceHit = 0f;
            float level = 0.45f + 0.55f * Math.Min(hit, 1f);
            _flash = Math.Max(_flash, level);
            _calmTarget *= 0.5f; // a single shot hardly dims the lights afterwards, a steady beat does
            if (mode == ScreenSoundMode.Waves)
            {
                if (_waves.Count >= 4) _waves.RemoveAt(0);
                _waves.Add(new Wave { Strength = level });
            }
        }

        float loud = beat.Playing ? Math.Clamp(Math.Max(beat.Low, beat.Mid) * 0.8f + beat.High * 0.2f, 0f, 1f) : 0f;
        _loud += (loud - _loud) * Ease(dt, loud > _loud ? 0.03f : 0.22f);

        if (mode == ScreenSoundMode.VuFill) _calmTarget = beat.Playing ? 0f : 1f;
        else if (_sinceHit > 1.5f || !beat.Playing) _calmTarget += (1f - _calmTarget) * Ease(dt, 0.6f);
        _calm += (_calmTarget - _calm) * Ease(dt, _calmTarget < _calm ? 0.10f : 0.5f);
    }

    /// <summary>A screen color with the sound on it.</summary>
    /// <param name="place">Where the spot is on the way through all lights, 0–1 (waves).</param>
    /// <param name="along">Where it is on its own light, 0–1 from the end that fills first (VU fill).</param>
    /// <param name="soft">For lights that can't follow quickly: a smaller pulse.</param>
    public (byte R, byte G, byte B) Light((byte R, byte G, byte B) color, float place, float along, bool soft = false)
    {
        float level = _mode switch
        {
            ScreenSoundMode.BassFlash => _flash,
            ScreenSoundMode.Waves => WaveAt(place),
            ScreenSoundMode.VuFill => soft ? _loud : Math.Clamp((_loud * 1.1f - along) * 6f, 0f, 1f),
            _ => 0f,
        };
        float amount = soft ? _strength * 0.6f : _strength;
        float rest = 1f - 0.75f * amount;
        float bright = rest + (1f - rest) * level;
        bright += (1f - bright) * _calm;

        float punch = level * amount * (_mode == ScreenSoundMode.VuFill ? 0.4f : 1f);
        float peak = Math.Max(color.R, Math.Max(color.G, color.B));
        // Up towards full light in its own color. Limited, or the noise in a dark picture would turn into bright spots
        float lifted = Math.Min(peak + (255f - peak) * 0.6f * punch, peak * 3f);
        float scale = peak > 0f ? bright * lifted / peak : 0f;
        // A dark screen has no color to light up: a small soft glow
        float glow = 44f * punch * Math.Clamp(1f - peak / 70f, 0f, 1f);
        return (LedColor.ToByte(color.R * scale + glow), LedColor.ToByte(color.G * scale + glow), LedColor.ToByte(color.B * scale + glow));
    }

    private float WaveAt(float place)
    {
        float level = 0f;
        foreach (var wave in _waves)
        {
            float behind = wave.At - place;
            level = Math.Max(level, wave.Strength * MathF.Exp(behind < 0f ? -behind * behind / 0.0016f : -behind / 0.14f));
        }
        return level;
    }

    /// <summary>Each hit counts once. Its strength can still rise after it was first reported, so a soft start isn't the end.</summary>
    private static bool IsNew(BeatHit hit, ref int seen)
    {
        if (seen < 0) seen = hit.Count; // whatever played before
        if (hit.Count == seen || hit.Strength < MinStrength || hit.AgeMs > 150f) return false;
        seen = hit.Count;
        return true;
    }

    private static float Ease(float dt, float seconds) => 1f - MathF.Exp(-dt / seconds);
}
