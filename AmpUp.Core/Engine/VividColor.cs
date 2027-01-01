namespace AmpUp.Core.Engine;

/// <summary>
/// The color of a part of the screen when the most colorful thing in it should win. Averaging a red sign and a blue
/// sky gives purple, which is nowhere on the screen. Here every spot votes for its hue, and the spots near the winning
/// hue decide the color. The last winner gets a head start, so two equally strong colors don't flicker.
/// The voting follows theoryofchao/govee-tv-backlight-sync (MIT, see THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed class VividColor
{
    private const int Hues = 24;
    private const float HeadStart = 1.35f;

    private readonly Dictionary<(int Edge, int Row, int Col), int> _winners = new();
    private readonly float[] _votes = new float[Hues];
    private readonly List<(float R, float G, float B, float Share, float Vote, float Hue)> _spots = new();

    /// <summary>Starts a new part of the screen.</summary>
    public void Begin() => _spots.Clear();

    /// <summary>A spot in linear light (0–1).</summary>
    /// <param name="share">How much it counts by its place.</param>
    public void Add(float r, float g, float b, float share)
    {
        if (share <= 0f) return;
        // Hue and colorfulness as the eye sees them, so not in linear light
        float er = MathF.Sqrt(r), eg = MathF.Sqrt(g), eb = MathF.Sqrt(b);
        float max = MathF.Max(er, MathF.Max(eg, eb)), chroma = max - MathF.Min(er, MathF.Min(eg, eb));
        float hue = chroma < 0.001f ? 0f
            : max == er ? (eg - eb) / chroma
            : max == eg ? 2f + (eb - er) / chroma
            : 4f + (er - eg) / chroma;
        hue = hue / 6f;
        if (hue < 0f) hue += 1f;
        _spots.Add((r, g, b, share, chroma * MathF.Sqrt(chroma) * share, hue));
    }

    /// <param name="key">Which part of the light this is, to remember its winner.</param>
    public (float R, float G, float B) Pick((int Edge, int Row, int Col) key)
    {
        Array.Clear(_votes);
        foreach (var s in _spots)
        {
            float at = s.Hue * Hues;
            int low = (int)at;
            _votes[low % Hues] += s.Vote * (1f - (at - low));
            _votes[(low + 1) % Hues] += s.Vote * (at - low);
        }

        int last = _winners.TryGetValue(key, out int w) ? w : -1, best = -1;
        float most = 0f;
        for (int h = 0; h < Hues; h++)
        {
            float sum = _votes[h] + _votes[(h + 1) % Hues] + _votes[(h + Hues - 1) % Hues]
                + 0.5f * (_votes[(h + 2) % Hues] + _votes[(h + Hues - 2) % Hues]);
            if (h == last) sum *= HeadStart;
            if (sum > most) (most, best) = (sum, h);
        }
        if (best >= 0) _winners[key] = best;

        float r = 0f, g = 0f, b = 0f, all = 0f;
        foreach (var s in _spots)
        {
            float away = MathF.Abs(s.Hue - best / (float)Hues);
            away = MathF.Min(away, 1f - away);
            float bright = MathF.Sqrt(MathF.Max(s.R, MathF.Max(s.G, s.B)));
            // Grey has no hue to vote with, but keeps a small say: a white wall with one faint tint stays white
            float weight = s.Vote * MathF.Max(0.1f, 1f - 5f * away) + 0.06f * (0.3f + 0.7f * bright) * s.Share;
            r += s.R * weight; g += s.G * weight; b += s.B * weight; all += weight;
        }
        return all > 0f ? (r / all, g / all, b / all) : default;
    }
}
