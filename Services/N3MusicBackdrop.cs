using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using DrawingBitmap = System.Drawing.Bitmap;

namespace AmpUp.Services;

/// <summary>
/// Lights the background behind the N3's key icons with the room's music colors. Each key's icon
/// and text are cut out once (StreamControllerDisplayRenderer.ComposeDeviceCutout) and laid over
/// the live color. Runs only while music frames arrive, then restores the normal keys.
/// The N3 takes tens of ms per image, so it sends only keys whose color changed and keeps the
/// brightest color seen since the last pass, so a short flash is never skipped.
/// </summary>
public sealed class N3MusicBackdrop : IDisposable
{
    public const int Size = 60;
    public const int Keys = 6;
    private const int FrameBytes = 45;
    private const int MinPassMs = 45;
    private const int IdleStopMs = 1200;

    private readonly SemaphoreSlim _gate;
    private readonly Func<bool> _ready;
    private readonly Func<int, byte[], bool> _send;
    private readonly Func<bool> _commit;
    private readonly Action _restore;

    private readonly object _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private byte[]? _held;
    private bool _running;
    private volatile bool _disposed;
    private volatile bool _active;
    private long _pauseUntil;

    // Guarded by _gate, like every other write to the N3 screens
    private readonly byte[]?[] _cutouts = new byte[Keys][];
    private readonly (byte R, byte G, byte B)?[] _shown = new (byte, byte, byte)?[Keys];

    /// <param name="gate">The lock shared with every other N3 display write.</param>
    /// <param name="ready">True while the N3 is connected, awake and in use.</param>
    /// <param name="send">Sends a JPEG to a key without committing.</param>
    /// <param name="commit">Shows the images sent so far.</param>
    /// <param name="restore">Repaints the normal keys. Called without the gate held.</param>
    public N3MusicBackdrop(SemaphoreSlim gate, Func<bool> ready, Func<int, byte[], bool> send,
        Func<bool> commit, Action restore)
    {
        _gate = gate;
        _ready = ready;
        _send = send;
        _commit = commit;
        _restore = restore;
    }

    /// <summary>True while an N3 is there to show the effect.</summary>
    public bool Available => _ready();

    /// <summary>True while a music mode owns the key backgrounds.</summary>
    public bool Active => _active;

    /// <summary>
    /// Follows the music mode. Either way the keys are repainted at once: switching on sends them
    /// with fresh cutouts, switching off puts the normal keys back without waiting for a timeout.
    /// </summary>
    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (!active) lock (_lock) _held = null;
        _restore();
    }

    /// <summary>Set a key's cutout (null = leave that key alone). Hold the gate.</summary>
    public void SetCutout(int slot, byte[]? pixels)
    {
        if (slot < 0 || slot >= Keys) return;
        _cutouts[slot] = pixels;
        _shown[slot] = null; // the plain image was just sent
    }

    /// <summary>Let button presses and page changes through first.</summary>
    public void NotifyInput() => Volatile.Write(ref _pauseUntil, Environment.TickCount64 + 350);

    /// <summary>Feed one 15-LED room frame. Cheap; safe from any thread.</summary>
    public void Submit(byte[] frame)
    {
        if (_disposed || !_active || frame.Length < FrameBytes || !_ready()) return;
        lock (_lock)
        {
            if (_held == null) _held = frame.AsSpan(0, FrameBytes).ToArray();
            else
                for (int i = 0; i < FrameBytes; i += 3)
                    if (Peak(frame, i) > Peak(_held, i))
                        Array.Copy(frame, i, _held, i, 3);

            if (!_running)
            {
                _running = true;
                new Thread(Run) { IsBackground = true, Name = "AmpUp N3 music backdrop" }.Start();
            }
        }
        _wake.Set();
    }

    private void Run()
    {
        int passes = 0, images = 0;
        long busyMs = 0, lastLog = Environment.TickCount64;
        var timer = new Stopwatch();
        while (true)
        {
            bool signaled = _wake.WaitOne(IdleStopMs);
            byte[]? frame;
            lock (_lock)
            {
                frame = _held;
                _held = null;
                if (_disposed || (!signaled && frame == null))
                {
                    _running = false;
                    break;
                }
            }
            if (frame == null) continue;
            if (!_ready() || Environment.TickCount64 < Volatile.Read(ref _pauseUntil))
            {
                Thread.Sleep(MinPassMs);
                continue;
            }

            timer.Restart();
            int sent = 0;
            try { sent = Pass(frame); }
            catch (Exception ex)
            {
                Logger.Log($"N3 music backdrop failed: {ex.Message}");
                Thread.Sleep(1000);
            }
            long took = timer.ElapsedMilliseconds;
            if (sent > 0) { passes++; images += sent; busyMs += took; }

            if (Environment.TickCount64 - lastLog >= 10_000)
            {
                if (passes > 0)
                    Logger.Log($"[N3 music] {passes} updates in 10 s, {images / (float)passes:F1} keys and {busyMs / passes} ms each");
                passes = images = 0;
                busyMs = 0;
                lastLog = Environment.TickCount64;
            }
            if (took < MinPassMs) Thread.Sleep((int)(MinPassMs - took));
        }

        if (_disposed) return;
        _gate.Wait();
        bool tinted;
        try
        {
            tinted = _shown.Any(x => x != null);
            Array.Clear(_shown);
        }
        finally { _gate.Release(); }
        if (tinted) _restore();
    }

    private int Pass(byte[] frame)
    {
        if (!_gate.Wait(500)) return 0;
        try
        {
            int sent = 0;
            for (int slot = 0; slot < Keys; slot++)
            {
                if (!_active) break; // switched off: the normal keys are waiting for the gate
                var pixels = _cutouts[slot];
                if (pixels == null) continue;
                var color = ColorFor(frame, slot);
                if (_shown[slot] is { } last && Distance(color, last) < 14) continue;
                if (!_send(slot, Encode(pixels, color))) break;
                _shown[slot] = color;
                sent++;
            }
            if (sent > 0) _commit();
            return sent;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Keys take their colors across the room strip, left to right and top to bottom.</summary>
    public static (byte R, byte G, byte B) ColorFor(byte[] frame, int slot)
    {
        int led = (int)MathF.Round(slot * 14f / (Keys - 1)) * 3;
        return (frame[led], frame[led + 1], frame[led + 2]);
    }

    /// <summary>
    /// A cutout as premultiplied BGRA pixels, turned the way the N3 wants them, with a soft dark
    /// edge around the artwork so it stays readable on a background of its own color.
    /// </summary>
    public static byte[] CaptureCutout(DrawingBitmap cutout)
    {
        using var small = new DrawingBitmap(Size, Size, PixelFormat.Format32bppPArgb);
        using (var g = System.Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(cutout, 0, 0, Size, Size);
        }
        small.RotateFlip(System.Drawing.RotateFlipType.Rotate90FlipNone);
        var pixels = new byte[Size * Size * 4];
        var data = small.LockBits(new(0, 0, Size, Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { small.UnlockBits(data); }

        var alpha = new byte[Size * Size];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
        const int reach = 3;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float sum = 0f, weights = 0f;
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        float weight = MathF.Exp(-(dx * dx + dy * dy) / 5f);
                        weights += weight;
                        int px = x + dx, py = y + dy;
                        if (px >= 0 && py >= 0 && px < Size && py < Size) sum += alpha[py * Size + px] * weight;
                    }
                float shadow = Math.Min(sum / weights * 3f, 255f) * 0.7f;
                int at = y * Size + x;
                pixels[at * 4 + 3] = (byte)(alpha[at] + shadow * (255 - alpha[at]) / 255f);
            }
        return pixels;
    }

    /// <summary>Cutout of an empty key: the whole key shows the color.</summary>
    public static byte[] EmptyCutout() => new byte[Size * Size * 4];

    /// <summary>Lays a cutout over a solid color.</summary>
    public static byte[] Compose(byte[] cutout, (byte R, byte G, byte B) color)
    {
        var output = new byte[cutout.Length];
        for (int i = 0; i + 3 < cutout.Length; i += 4)
        {
            int through = 255 - cutout[i + 3];
            output[i] = (byte)Math.Min(255, cutout[i] + color.B * through / 255);
            output[i + 1] = (byte)Math.Min(255, cutout[i + 1] + color.G * through / 255);
            output[i + 2] = (byte)Math.Min(255, cutout[i + 2] + color.R * through / 255);
            output[i + 3] = 255;
        }
        return output;
    }

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);

    private static byte[] Encode(byte[] pixels, (byte R, byte G, byte B) color)
    {
        using var bitmap = new DrawingBitmap(Size, Size, PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(new(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(Compose(pixels, color), 0, data.Scan0, pixels.Length); }
        finally { bitmap.UnlockBits(data); }
        using var stream = new MemoryStream();
        using var options = new EncoderParameters(1);
        // Smaller than the normal quality 98: fewer USB packets matter more while it moves
        options.Param[0] = new EncoderParameter(Encoder.Quality, 85L);
        bitmap.Save(stream, JpegCodec, options);
        return stream.ToArray();
    }

    private static int Peak(byte[] f, int i) => Math.Max(f[i], Math.Max(f[i + 1], f[i + 2]));

    private static int Distance((byte R, byte G, byte B) a, (byte R, byte G, byte B) b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    public void Dispose()
    {
        _disposed = true;
        _wake.Set();
    }
}
