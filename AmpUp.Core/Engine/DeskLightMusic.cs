using AmpUp.Core.Services;

namespace AmpUp.Core.Engine;

/// <summary>
/// Music on a light with one or two spots, such as a mouse: the bass hits the logo, and the second light takes the
/// high notes. The colors come from the room effect, at full strength, so a dark effect doesn't leave it black.
/// Not thread-safe: one render thread only.
/// </summary>
public sealed class DeskLightMusic
{
    private int _kicks = -1, _snares = -1, _hats = -1;
    private float _bass, _high, _loud, _playing;

    /// <summary>One step in time.</summary>
    public void Advance(BeatSnapshot beat, float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.25f);
        float fade = MathF.Exp(-dt / 0.17f);
        _bass *= fade;
        _high *= fade;
        if (IsNew(beat.Kick, ref _kicks)) _bass = Math.Max(_bass, 0.6f + 0.4f * Math.Min(beat.Kick.Strength, 1f));
        if (IsNew(beat.Snare, ref _snares)) _high = Math.Max(_high, 0.6f + 0.4f * Math.Min(beat.Snare.Strength, 1f));
        if (IsNew(beat.Hat, ref _hats)) _high = Math.Max(_high, 0.35f + 0.35f * Math.Min(beat.Hat.Strength, 1f));
        float loud = beat.Playing ? Math.Clamp(Math.Max(beat.Low, beat.Mid) * 0.8f + beat.High * 0.2f, 0f, 1f) : 0f;
        _loud += (loud - _loud) * (1f - MathF.Exp(-dt / (loud > _loud ? 0.03f : 0.2f)));
        _playing += ((beat.Playing ? 1f : 0f) - _playing) * (1f - MathF.Exp(-dt / 0.5f));
    }

    private static bool IsNew(BeatHit hit, ref int seen)
    {
        bool isNew = seen >= 0 && hit.Count != seen;
        seen = hit.Count;
        return isNew;
    }

    /// <param name="highs">This spot follows the high notes.</param>
    /// <param name="fill">VU Fill: as bright as the music is loud, on every spot.</param>
    public (byte R, byte G, byte B) Light((byte R, byte G, byte B) color, bool highs, bool fill)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B));
        if (max < 6) { color = (255, 255, 255); max = 255; } // black has no color to play with
        float level = fill ? _loud : Math.Max(highs ? _high : _bass, _loud * 0.25f);
        level = 0.14f + 0.86f * level;
        level = 0.5f + (level - 0.5f) * _playing; // a calm glow while it's quiet
        float k = level * level * 255f / max;
        byte B(int v) => (byte)Math.Clamp(v * k + 0.5f, 0f, 255f);
        return (B(color.R), B(color.G), B(color.B));
    }

    /// <summary>Only a mouse splits them: its second light is small. The sides of speakers or a headset go together.</summary>
    public static bool TakesHighs(LogitechDevice device, int zone) =>
        device.Kind == LogitechKind.Mouse && device.Zones.Length > 1 && zone != LogoOf(device);

    private static int LogoOf(LogitechDevice device) => Math.Max(0, Array.FindIndex(device.Zones, z => z.Location == 2));
}
