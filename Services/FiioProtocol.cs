namespace AmpUp.Services;

/// <summary>One of the two lights of a FiiO K13 R2R.</summary>
public readonly record struct FiioLight(bool On, byte Mode, byte Color);

/// <summary>The lights of a FiiO K13 R2R over Bluetooth LE, as worked out and tested for Wolf EQ.</summary>
public static class FiioProtocol
{
    public static readonly Guid ServiceId = Guid.Parse("00001100-04a5-1000-1000-40ed981a04a5");
    public static readonly Guid WriteId = Guid.Parse("00001101-04a5-1000-1000-40ed981a04a5");
    public static readonly Guid NotifyId = Guid.Parse("00001102-04a5-1000-1000-40ed981a04a5");

    public const byte Top = 2, Knob = 3;
    public const byte Switch = 1, Mode = 2, Color = 3;

    public static byte[] Get(byte what, byte light) => new byte[] { 0xF1, 0x10, 0x00, 8, 0x05, what, light, 0xFF };
    public static byte[] Set(byte what, byte light, byte value) => new byte[] { 0xF1, 0x10, 0x00, 9, 0x15, what, light, value, 0xFF };

    /// <summary>The DAC repeats the command in its answer.</summary>
    public static bool IsAnswer(byte[] got, byte[] asked) => got.Length >= 7 && got[0] == 0xF1 && got.AsSpan(4, 3).SequenceEqual(asked.AsSpan(4, 3));

    public static bool IsOurs(string? name) => name != null && name.Contains("K13 R2R", StringComparison.OrdinalIgnoreCase);

    /// <summary>The DAC's own lights, kept in the settings until it has them back.</summary>
    public static string Pack(FiioLight top, FiioLight knob) => string.Join(";", new[] { top, knob }.Select(l => $"{(l.On ? 1 : 0)},{l.Mode},{l.Color}"));

    public static (FiioLight Top, FiioLight Knob)? Unpack(string? saved)
    {
        var lights = (saved ?? "").Split(';').Select(part =>
        {
            var n = part.Split(',');
            return n.Length == 3 && byte.TryParse(n[0], out var on) && on <= 1 && byte.TryParse(n[1], out var mode) && mode <= 1 && byte.TryParse(n[2], out var color) && color <= 8
                ? new FiioLight(on == 1, mode, color) : (FiioLight?)null;
        }).ToArray();
        return lights.Length == 2 && lights[0] is { } top && lights[1] is { } knob ? (top, knob) : null;
    }
}
