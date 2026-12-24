using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Brightness of the Turn Up LEDs while Music Reactive or VU Fill runs and the knobs keep their
/// own effects: dimmed between beats, full on a hit. Not thread-safe: one render thread only.
/// </summary>
public sealed class KnobMusicPulse
{
    private float _calm = 1f; // 1 = no music, effects at their normal brightness

    /// <summary>Music Reactive: pulse on kicks. The styles other than Bass Flash also follow snares.</summary>
    /// <param name="beat">Latest reading from <see cref="BeatTracker"/>.</param>
    /// <param name="style">The room's Music Reactive style.</param>
    /// <param name="sensitivity">1–100. Higher dims more between beats and reacts to softer hits.</param>
    /// <param name="dt">Seconds since the previous frame.</param>
    public float Music(BeatSnapshot beat, MusicReactiveStyle style, int sensitivity, float dt)
    {
        float sense = Math.Clamp(sensitivity, 1, 100) / 100f;
        float minStrength = 0.4f * (1f - sense * 0.9f);
        float level = Hit(beat.Kick, minStrength);
        if (style != MusicReactiveStyle.BassFlash)
            level = Math.Max(level, 0.7f * Hit(beat.Snare, minStrength));
        return Blend(level, 0.75f - sense * 0.5f, beat.Playing, dt);
    }

    /// <summary>VU Fill: follow the level and hits of the sound picked under Reacts To.</summary>
    public float Vu(BeatSnapshot beat, float dt)
        => Blend(Math.Max(Hit(beat.Focus, 0.1f), beat.FocusLevel * beat.FocusLevel), 0.45f, beat.Playing, dt);

    private float Blend(float level, float rest, bool playing, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        // Start with the music at once; ease back to normal when it stops
        _calm = playing ? _calm * MathF.Exp(-dt / 0.15f) : _calm + (1f - _calm) * (1f - MathF.Exp(-dt / 0.6f));
        float bright = rest + (1f - rest) * Math.Clamp(level, 0f, 1f);
        return bright + (1f - bright) * _calm;
    }

    // Held for one 50 ms LED frame, so every hit is seen at its peak, then fades
    private static float Hit(BeatHit hit, float minStrength)
        => hit.Strength < minStrength ? 0f
            : (0.55f + 0.45f * hit.Strength) * MathF.Exp(-Math.Max(0f, hit.AgeMs - 50f) / 140f);
}
