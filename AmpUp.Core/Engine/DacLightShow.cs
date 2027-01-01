using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>
/// Picks colors for a DAC that has two lights and only seven fixed colors. Each change is one Bluetooth write, and the
/// DAC may store it, so there are few of them: the knob changes on a kick, the top light every few kicks, and beats
/// that come too soon are skipped. Not thread-safe.
/// </summary>
public sealed class DacLightShow
{
    /// <summary>In the order of the rainbow, white last. Id is FiiO's number for the color.</summary>
    public static readonly (byte Id, string Name, (byte R, byte G, byte B) Color)[] Palette =
    {
        (1, "Red", (255, 30, 30)), (5, "Yellow", (255, 200, 0)), (7, "Green", (30, 255, 60)), (3, "Turquoise", (0, 230, 210)),
        (2, "Blue", (30, 90, 255)), (4, "Purple", (180, 50, 255)), (6, "White", (255, 255, 255)),
    };
    private static readonly float[] Hues = { 0, 50, 125, 175, 225, 285 };

    private const float MinStrength = 0.35f; // like the other lights: softer hits are left out
    private int _kicks = -1, _step;
    private long _topAt = long.MinValue / 2, _knobAt = long.MinValue / 2, _kickAt = long.MinValue / 2;

    public byte Top { get; private set; }
    public byte Knob { get; private set; }

    public static (byte R, byte G, byte B) ColorOf(byte id) => Palette.FirstOrDefault(p => p.Id == id).Color;

    /// <summary>Shortest time between two changes of the knob light.</summary>
    public static int GapMs(FiioPace pace) => pace switch { FiioPace.Calm => 2000, FiioPace.Medium => 950, _ => 450 };

    /// <summary>The closest of the seven colors, or 0 for a color too dark to tell.</summary>
    /// <param name="current">Stays unless another one is clearly closer, so a color in between doesn't flicker.</param>
    public static byte Nearest((byte R, byte G, byte B) c, byte current = 0)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 20) return 0;
        float saturation = (max - min) / (float)max;
        if (saturation < (current == 6 ? 0.35f : 0.25f)) return 6;
        float span = max - min;
        float hue = 60f * (max == c.R ? (c.G - c.B) / span : max == c.G ? 2f + (c.B - c.R) / span : 4f + (c.R - c.G) / span);
        if (hue < 0) hue += 360f;
        int best = 0;
        float closest = float.MaxValue;
        for (int i = 0; i < Hues.Length; i++)
        {
            float away = Math.Abs(hue - Hues[i]);
            away = Math.Min(away, 360f - away) - (Palette[i].Id == current ? 12f : 0f);
            if (away < closest) (best, closest) = (i, away);
        }
        return Palette[best].Id;
    }

    /// <param name="colorAt">The color of the room from left (0) to right (1).</param>
    /// <param name="beat">Null when the lights don't follow music.</param>
    public void Step(Func<float, (byte R, byte G, byte B)> colorAt, BeatSnapshot? beat, FiioPace pace, long now)
    {
        int gap = GapMs(pace);
        bool kick = false;
        if (beat is { } b)
        {
            if (_kicks < 0) _kicks = b.Kick.Count; // whatever played before
            // The strength can still rise after the hit was first reported
            kick = b.Playing && b.Kick.Count != _kicks && b.Kick.Strength >= MinStrength && b.Kick.AgeMs <= 150f;
            if (kick) (_kicks, _kickAt) = (b.Kick.Count, now);
        }
        else _kicks = -1;

        if (beat != null && now - _kickAt < 4000)
        {
            if (!kick) return;
            if (now - _knobAt >= gap) (Knob, _knobAt) = (Other(colorAt, Knob), now);
            if (now - _topAt >= gap * 4L) (Top, _topAt) = (Other(colorAt, Top), now);
            return;
        }
        // No beat to follow: the color of the effect, now and then
        if (now - _knobAt >= gap * 3L && Nearest(colorAt(0.7f), Knob) is > 0 and var knob && knob != Knob) (Knob, _knobAt) = (knob, now);
        if (now - _topAt >= gap * 3L && Nearest(colorAt(0.3f), Top) is > 0 and var top && top != Top) (Top, _topAt) = (top, now);
    }

    /// <summary>Another color of the effect, or the one next to it in the rainbow when the effect has only one.</summary>
    private byte Other(Func<float, (byte R, byte G, byte B)> colorAt, byte current)
    {
        for (int i = 0; i < 6; i++)
        {
            _step++;
            byte found = Nearest(colorAt(_step * 0.618034f % 1f));
            if (found != 0 && found != current) return found;
        }
        int at = Math.Max(0, Array.FindIndex(Palette, p => p.Id == current));
        if (at == 6) return (byte)(_step % 2 == 0 ? 2 : 3); // white: to blue or turquoise
        return Palette[(at + (_step / 6 % 2 == 0 ? 1 : 5)) % 6].Id;
    }
}
