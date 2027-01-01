using AmpUp.Core.Engine;
using AmpUp.Core.Models;

namespace AmpUp.Core.Services;

// Lights that are painted dot by dot and reached another way than the network (DreamView G1S Pro, over Bluetooth).
public sealed partial class DreamSyncController
{
    /// <summary>The dots of a light that follows the screen through <see cref="OnPointColors"/>. Null = it doesn't.</summary>
    public Func<GoveeDeviceConfig, LightPoint[]?>? PointsOf { get; set; }

    /// <summary>The screen colors for each dot of such a light, on the capture thread.</summary>
    public event Action<GoveeDeviceConfig, (byte R, byte G, byte B)[]>? OnPointColors;

    private void SendPoints((byte R, byte G, byte B)[,] grid, int cols, int rows, AmbienceConfig amb, ScreenSyncConfig cfg, TestColor? test)
    {
        if (PointsOf is not { } pointsOf || OnPointColors is not { } send) return;
        foreach (var dev in amb.GoveeDevices.ToArray())
        {
            if (!string.IsNullOrWhiteSpace(dev.Ip) || !dev.PoweredOn || !dev.SyncWithAmpUp) continue;
            if (pointsOf(dev) is not { Length: > 0 } points) continue;

            var colors = PointColors(grid, cols, rows, points, dev.ColorVariety == LightColorVariety.Vivid ? VividOf(dev.DeviceId) : null);
            if (test?.Lights(dev.DeviceId) == false) Array.Clear(colors);
            colors = SmoothColors(dev.DeviceId, colors, cfg.Sensitivity);
            if (_sound != null)
                for (int i = 0; i < colors.Length; i++)
                    colors[i] = _sound.Light(colors[i], _soundPath?.At(dev.DeviceId, points[i].X) ?? points[i].X, points[i].Y);

            _shown[dev.DeviceId] = Enumerable.Range(0, points.Length).OrderBy(i => points[i].X).Select(i => colors[i]).ToArray();
            for (int i = 0; i < colors.Length; i++) colors[i] = LightColorMatch.Apply(colors[i], dev);
            send(dev, colors);
        }
    }

    /// <summary>The screen right next to each dot. Vivid looks further around it and lets the strongest color win.</summary>
    public static (byte R, byte G, byte B)[] PointColors((byte R, byte G, byte B)[,] grid, int cols, int rows, LightPoint[] points, VividColor? vivid)
    {
        float spread = vivid != null ? 0.17f : 0.09f; // of the screen's width
        var seg = new float[points.Length * 3];
        for (int p = 0; p < points.Length; p++)
        {
            float r = 0, g = 0, b = 0, sum = 0;
            vivid?.Begin();
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < cols; col++)
                {
                    float dx = (col + 0.5f) / cols - points[p].ScreenX, dy = ((row + 0.5f) / rows - points[p].ScreenY) * 0.5f;
                    float w = MathF.Exp(-(dx * dx + dy * dy) / (2 * spread * spread));
                    if (w < 0.01f) continue;
                    var c = grid[row, col];
                    if (vivid != null) { vivid.Add(Lin(c.R), Lin(c.G), Lin(c.B), w); continue; }
                    r += Lin(c.R) * w; g += Lin(c.G) * w; b += Lin(c.B) * w; sum += w;
                }
            if (vivid != null) (r, g, b) = vivid.Pick((-1, 0, p));
            else if (sum > 0) { r /= sum; g /= sum; b /= sum; }
            (seg[p * 3], seg[p * 3 + 1], seg[p * 3 + 2]) = (r, g, b);
        }
        if (vivid != null) AddContrast(seg);
        var result = new (byte R, byte G, byte B)[points.Length];
        for (int p = 0; p < points.Length; p++) result[p] = (UnLin(seg[p * 3]), UnLin(seg[p * 3 + 1]), UnLin(seg[p * 3 + 2]));
        return result;
    }
}
