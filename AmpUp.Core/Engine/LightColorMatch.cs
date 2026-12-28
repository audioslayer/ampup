namespace AmpUp.Core.Engine;

/// <summary>What one light needs to show the color on the screen. Set by "Match colors".</summary>
public interface ILightColorMatch
{
    int WhiteBalanceR { get; set; }
    int WhiteBalanceG { get; set; }
    int WhiteBalanceB { get; set; }
    /// <summary>1 = send the color as it is; higher takes more of the weaker channels out.</summary>
    float ColorDepth { get; set; }
    /// <summary>1 = dim colors as they are; higher makes them darker, bright ones stay.</summary>
    float DimCurve { get; set; }
}

/// <summary>Turns a screen color into what a light has to be sent to look the same.</summary>
public static class LightColorMatch
{
    /// <summary>
    /// LEDs show weak channels much stronger than a monitor does (red 220,40,50 turns pink). 2.2 would be
    /// a full display gamma, but that made orange red on most lights, so 1.5 until the light is matched.
    /// The white mixed into a color gets more than this, see <see cref="WhiteDepth"/>.
    /// </summary>
    public const float DefaultDepth = 1.5f;
    public const float DefaultDim = 1f;
    public const int MinWhite = 30;
    public const float MinDepth = 1f, MaxDepth = 3f, MinDim = 0.7f, MaxDim = 2.4f;

    /// <summary>
    /// Depth for the white mixed into a color (its weakest channel). That is what turns red pink, and
    /// taking it out doesn't move orange toward red. 1.5 gives 2.2, a display's gamma; 1 stays 1.
    /// </summary>
    private static float WhiteDepth(float depth) => Math.Max(depth, Math.Min(1f + (depth - 1f) * 2.4f, 2.6f));

    public static (byte R, byte G, byte B) Apply((byte R, byte G, byte B) c, ILightColorMatch light)
        => Apply(c, light.ColorDepth, light.DimCurve, light.WhiteBalanceR, light.WhiteBalanceG, light.WhiteBalanceB);

    public static (byte R, byte G, byte B) Apply((byte R, byte G, byte B) c, float depth = DefaultDepth, float dim = DefaultDim,
        int whiteR = 100, int whiteG = 100, int whiteB = 100)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max == 0) return c;
        depth = float.IsFinite(depth) ? Math.Clamp(depth, MinDepth, MaxDepth) : DefaultDepth;
        dim = float.IsFinite(dim) ? Math.Clamp(dim, MinDim, MaxDim) : DefaultDim;
        // The strongest channel sets how bright it is, the others relative to it set the color
        float level = MathF.Pow(max / 255f, dim) * 255f;
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        // Blue in a red shows as pink long before green shows as orange, so it eases off later
        float easeOff = max == c.R && c.B > c.G ? 1f : 0.5f;
        float whiteDepth = WhiteDepth(depth);
        // The further a channel is above the white part, the more it belongs to the hue itself
        float DepthOf(byte v) => max == min ? depth
            : whiteDepth + (depth - whiteDepth) * Math.Min(1f, (v - min) / (float)(max - min) / easeOff);
        byte Channel(byte v, int white) =>
            (byte)Math.Clamp(MathF.Pow(v / (float)max, DepthOf(v)) * level * Math.Clamp(white, 0, 100) / 100f + 0.5f, 0f, 255f);
        return (Channel(c.R, whiteR), Channel(c.G, whiteG), Channel(c.B, whiteB));
    }

    /// <summary>Makes a color brighter or darker. Stops where the first channel is full, so the hue stays.</summary>
    public static (byte R, byte G, byte B) Scale((byte R, byte G, byte B) c, float factor)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max > 0) factor = Math.Min(factor, 255f / max);
        return ((byte)(c.R * factor + 0.5f), (byte)(c.G * factor + 0.5f), (byte)(c.B * factor + 0.5f));
    }

    /// <param name="warmth">-1 (cooler) to 1 (warmer).</param>
    /// <param name="tint">-1 (greener) to 1 (pinker).</param>
    public static (int R, int G, int B) WhiteFor(double warmth, double tint)
    {
        double r = 1, g = 1, b = 1;
        if (warmth > 0) { b -= 0.6 * warmth; g -= 0.25 * warmth; }
        else { r += 0.6 * warmth; g += 0.2 * warmth; }
        if (tint > 0) g *= 1 - 0.45 * tint;
        else { r *= 1 + 0.45 * tint; b *= 1 + 0.45 * tint; }
        double max = Math.Max(r, Math.Max(g, b)); // one channel stays full, so white keeps its brightness
        int Percent(double v) => Math.Max(MinWhite, (int)Math.Round(v / max * 100));
        return (Percent(r), Percent(g), Percent(b));
    }

    /// <summary>The slider positions closest to a white balance.</summary>
    public static (double Warmth, double Tint) FindWhite(int r, int g, int b)
    {
        double max = Math.Max(1, Math.Max(r, Math.Max(g, b)));
        (double, double) best = (0, 0);
        double bestError = double.MaxValue;
        for (int w = -50; w <= 50; w++)
            for (int t = -50; t <= 50; t++)
            {
                var c = WhiteFor(w / 50.0, t / 50.0);
                double error = Math.Pow(c.R - r / max * 100, 2) + Math.Pow(c.G - g / max * 100, 2) + Math.Pow(c.B - b / max * 100, 2)
                    + (Math.Abs(w) + Math.Abs(t)) * 1e-4; // the simplest of equal answers
                if (error >= bestError) continue;
                bestError = error;
                best = (w / 50.0, t / 50.0);
            }
        return best;
    }

    public static bool IsMatched(ILightColorMatch light) =>
        light.WhiteBalanceR != 100 || light.WhiteBalanceG != 100 || light.WhiteBalanceB != 100
        || Math.Abs(light.ColorDepth - DefaultDepth) > 0.01f || Math.Abs(light.DimCurve - DefaultDim) > 0.01f;

    public static void Copy(ILightColorMatch from, ILightColorMatch to)
        => (to.WhiteBalanceR, to.WhiteBalanceG, to.WhiteBalanceB, to.ColorDepth, to.DimCurve)
            = (from.WhiteBalanceR, from.WhiteBalanceG, from.WhiteBalanceB, from.ColorDepth, from.DimCurve);

    public static void Reset(ILightColorMatch light)
        => (light.WhiteBalanceR, light.WhiteBalanceG, light.WhiteBalanceB, light.ColorDepth, light.DimCurve)
            = (100, 100, 100, DefaultDepth, DefaultDim);
}
