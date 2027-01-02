namespace AmpUp.Services;

/// <summary>The last minute of each hardware reading that a key draws as a line.</summary>
public static class HardwareHistory
{
    public const int Length = 45; // one a second
    private static readonly Dictionary<string, (long Tick, List<float> Values)> _lines = new();

    /// <summary>Adds a reading (0 to 1), at most one a second. After a long break the line starts again.</summary>
    public static void Add(string source, float level, long now)
    {
        if (level < 0f || float.IsNaN(level)) return;
        lock (_lines)
        {
            if (!_lines.TryGetValue(source, out var line)) line = (long.MinValue / 2, new());
            if (now - line.Tick < 800) return;
            if (now - line.Tick > 20_000) line.Values.Clear();
            line.Values.Add(Math.Clamp(level, 0f, 1f));
            if (line.Values.Count > Length) line.Values.RemoveAt(0);
            _lines[source] = (now, line.Values);
        }
    }

    public static float[] Of(string source)
    {
        lock (_lines) return _lines.TryGetValue(source, out var line) ? line.Values.ToArray() : Array.Empty<float>();
    }

    /// <summary>Changes with every reading, so a key knows when to draw again.</summary>
    public static long Version(string source)
    {
        lock (_lines) return _lines.TryGetValue(source, out var line) ? line.Tick : 0;
    }
}
