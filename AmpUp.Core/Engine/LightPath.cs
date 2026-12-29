namespace AmpUp.Core.Engine;

/// <summary>
/// One line through every light that is on, each light (and each half of a pair) with a piece of its own. What moves
/// in an effect follows it, so a comet leaves one light and comes out of the next instead of crossing each of them.
/// </summary>
public sealed class LightPath
{
    /// <summary>A light, or one half of a pair, with the sections it has.</summary>
    /// <param name="Order">Where it hangs, from low to high.</param>
    public readonly record struct Stop(string Id, bool Second, int Sections, bool Reversed, float Order);

    private readonly Dictionary<(string Id, bool Second), (float Start, float End, bool Reversed)> _pieces = new();

    public LightPath(IEnumerable<Stop> stops)
    {
        var line = stops.OrderBy(s => s.Order).ToArray();
        float all = line.Sum(s => Length(s.Sections)), at = 0f;
        foreach (var stop in line)
        {
            float next = at + Length(stop.Sections) / all;
            _pieces[(stop.Id, stop.Second)] = (at, next, stop.Reversed);
            at = next;
        }
    }

    /// <summary>A bulb is passed quickly, a long rope takes a little longer than a bar.</summary>
    private static float Length(int sections) => sections <= 1 ? 0.5f : Math.Clamp(sections / 12f, 0.8f, 1.6f);

    /// <summary>The place on the path (0–1) of each section of a light, or null if the light isn't on it.</summary>
    public float[]? Of(string id, int sections)
    {
        if (!_pieces.TryGetValue((id, false), out var first)) return null;
        bool pair = _pieces.TryGetValue((id, true), out var second) && sections > 1;
        int half = pair ? sections / 2 : sections;
        var places = new float[sections];
        for (int s = 0; s < sections; s++)
        {
            bool late = s >= half;
            places[s] = On(late ? second : first, late ? s - half : s, late ? sections - half : half);
        }
        return places;
    }

    /// <summary>The same for a light that knows where its parts are (0–1 along it).</summary>
    public float? At(string id, float along) =>
        _pieces.TryGetValue((id, false), out var p) ? p.Start + along * (p.End - p.Start) : null;

    private static float On((float Start, float End, bool Reversed) piece, int section, int count)
    {
        float along = (section + 0.5f) / count;
        return piece.Start + (piece.Reversed ? 1f - along : along) * (piece.End - piece.Start);
    }
}
