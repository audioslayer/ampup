using System.Runtime.InteropServices;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using AmpUp.Core.Models;
using Material.Icons;
using Material.Icons.WPF;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingBrush = System.Drawing.SolidBrush;
using DrawingColor = System.Drawing.Color;
using DrawingFont = System.Drawing.Font;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingGraphicsUnit = System.Drawing.GraphicsUnit;
using DrawingImage = System.Drawing.Image;
using DrawingPen = System.Drawing.Pen;
using DrawingRectangleF = System.Drawing.RectangleF;
using DrawingStringAlignment = System.Drawing.StringAlignment;
using DrawingStringFormat = System.Drawing.StringFormat;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Newtonsoft.Json;

namespace AmpUp;

internal sealed class StreamControllerDeviceAnimation
{
    public required byte[][] Frames { get; init; }
    public required int[] FrameDelaysMs { get; init; }
}

/// <summary>
/// GIF-backed editor preview — per-frame BitmapSources at the editor's
/// render resolution (not the 60x60 device resolution). Both the chassis
/// LCD tile and the right-pane preview card consume this to animate.
/// </summary>
public sealed class StreamControllerEditorAnimation
{
    public required BitmapSource[] Frames { get; init; }
    public required int[] FrameDelaysMs { get; init; }
}

internal readonly record struct HardwareMetricDisplay(string Label, string ValueText, bool IsAvailable, float GaugeFraction = -1f);

internal static class StreamControllerDisplayRenderer
{
    private const int RenderCanvasSize = 126;
    private const int DeviceCanvasSize = 60;
    private const int GifFrameDelayPropertyTag = 0x5100;
    private const int MaxEditorScrollingFrames = 64;

    /// <summary>
    /// Optional state resolver used by <see cref="DisplayKeyType.DynamicState"/> keys.
    /// Wired up at app startup so the renderer can ask "is this source active?" without
    /// taking a hard dependency on OBS / AudioMixer.
    /// </summary>
    public static Func<string, bool>? DynamicStateResolver { get; set; }

    /// <summary>Path to the cached Spotify album-art JPG. Set by the app
    /// when Spotify is connected; read by SpotifyNowPlaying DisplayType.</summary>
    public static string? SpotifyNowPlayingImagePath { get; set; }

    /// <summary>Live title + artist for the current Spotify track. Set by
    /// the app; called by the renderer on every compose of a SpotifyNowPlaying
    /// key so the overlay reflects the latest poll.</summary>
    public static Func<(string Title, string Subtitle)>? SpotifyNowPlayingTitleProvider { get; set; }

    /// <summary>Live hardware metric resolver for HardwareMonitor keys.
    /// Args: metric source id, gauge full-scale override (0 = auto).</summary>
    public static Func<string, float, HardwareMetricDisplay>? HardwareMetricProvider { get; set; }

    public static BitmapSource CreatePreview(StreamControllerDisplayKeyConfig key)
    {
        using var bitmap = ComposeImage(ResolveEffectiveKey(key));
        return ToBitmapSource(bitmap);
    }

    /// <summary>
    /// Render a high-resolution preview for in-app UI at the requested
    /// <paramref name="size"/>. Skips the 60x60 JPEG round-trip that
    /// <see cref="CreateHardwarePreview"/> uses, so vector icons render
    /// crisply at any size and bitmap sources aren't downscaled first.
    /// </summary>
    public static BitmapSource CreateEditorPreview(StreamControllerDisplayKeyConfig key, int size = 256)
    {
        using var bitmap = ComposeImage(ResolveEffectiveKey(key), size);
        return ToBitmapSource(bitmap);
    }

    /// <summary>
    /// Return editor-resolution animation frames for a GIF-backed key, or
    /// null if the key isn't animated. Same compose pipeline as
    /// CreateEditorPreview so overlays (title, glow, brightness) match.
    /// </summary>
    public static StreamControllerEditorAnimation? CreateEditorPreviewAnimation(
        StreamControllerDisplayKeyConfig key, int size = 256)
    {
        var effectiveKey = ResolveEffectiveKey(key);

        if (ShouldScrollTitle(effectiveKey, size))
        {
            var deviceAnimation = CreateScrollingTitleAnimation(effectiveKey, size, encodeDeviceFrames: false);
            if (deviceAnimation.EditorFrames == null || deviceAnimation.EditorFrames.Length == 0)
                return null;

            return new StreamControllerEditorAnimation
            {
                Frames = deviceAnimation.EditorFrames,
                FrameDelaysMs = deviceAnimation.FrameDelaysMs,
            };
        }

        // Source file: explicit ImagePath wins, otherwise resolve via the
        // PresetIconKind custom-pack mapping (fx_, neon_, retro_, etc.).
        string sourcePath = effectiveKey.ImagePath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            if (!TryResolveCustomPackImagePath(effectiveKey.PresetIconKind, out sourcePath))
                return null;
        }
        if (!string.Equals(Path.GetExtension(sourcePath), ".gif", StringComparison.OrdinalIgnoreCase))
            return null;

        using var source = DrawingImage.FromFile(sourcePath);
        if (source.FrameDimensionsList.Length == 0) return null;

        var dimension = new FrameDimension(source.FrameDimensionsList[0]);
        int frameCount = source.GetFrameCount(dimension);
        if (frameCount <= 1) return null;

        var delays = GetGifFrameDelaysMs(source, frameCount);
        var frames = new BitmapSource[frameCount];
        string title = effectiveKey.Title?.Trim() ?? "";

        for (int i = 0; i < frameCount; i++)
        {
            source.SelectActiveFrame(dimension, i);
            using var frameBitmap = new DrawingBitmap(source);
            using var canvas = RenderSourceToCanvasCover(frameBitmap, size);
            FinalizeComposedBitmap(canvas, effectiveKey, size, title);
            frames[i] = ToBitmapSource(canvas);
        }

        return new StreamControllerEditorAnimation
        {
            Frames = frames,
            FrameDelaysMs = delays,
        };
    }

    /// <summary>
    /// Stable identity for sharing immutable editor animation frames. Use the
    /// resolved key so live DynamicState and Spotify changes invalidate the
    /// frame set even when the saved configuration itself did not change.
    /// </summary>
    public static string CreateEditorPreviewAnimationSignature(
        StreamControllerDisplayKeyConfig key, int size)
    {
        var effectiveKey = ResolveEffectiveKey(key);
        long sourceStamp = 0;
        if (!string.IsNullOrWhiteSpace(effectiveKey.ImagePath)
            && File.Exists(effectiveKey.ImagePath))
        {
            sourceStamp = File.GetLastWriteTimeUtc(effectiveKey.ImagePath).Ticks;
        }

        return $"{size}|{sourceStamp}|{JsonConvert.SerializeObject(effectiveKey, Formatting.None)}";
    }

    public static BitmapSource CreateHardwarePreview(StreamControllerDisplayKeyConfig key)
    {
        var jpeg = CreateDeviceJpeg(key);
        using var stream = new MemoryStream(jpeg);
        using var bitmap = new DrawingBitmap(stream);
        bitmap.RotateFlip(System.Drawing.RotateFlipType.Rotate270FlipNone);
        return ToBitmapSource(bitmap);
    }

    private static BitmapSource ToBitmapSource(DrawingBitmap bitmap)
    {
        var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(
            rect,
            ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            int stride = data.Stride;
            IntPtr scan0 = data.Scan0;
            if (stride < 0)
            {
                scan0 = IntPtr.Add(scan0, stride * (bitmap.Height - 1));
                stride = -stride;
            }

            var image = BitmapSource.Create(
                bitmap.Width,
                bitmap.Height,
                96,
                96,
                PixelFormats.Pbgra32,
                null,
                scan0,
                checked(stride * bitmap.Height),
                stride);
            image.Freeze();
            return image;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    public static byte[] CreateDeviceJpeg(StreamControllerDisplayKeyConfig key)
    {
        using var bitmap = ComposeImage(ResolveEffectiveKey(key));
        return EncodeForDevice(bitmap);
    }

    /// <summary>
    /// Build a device-ready animation from a GIF-backed key.
    /// Frames are rendered through the same overlay/brightness path as static
    /// keys and encoded once up-front to reduce per-tick work.
    /// </summary>
    public static StreamControllerDeviceAnimation? CreateDeviceAnimation(StreamControllerDisplayKeyConfig key)
    {
        var effectiveKey = ResolveEffectiveKey(key);
        if (ShouldScrollTitle(effectiveKey, RenderCanvasSize))
        {
            var scrolling = CreateScrollingTitleAnimation(effectiveKey, RenderCanvasSize, encodeDeviceFrames: true);
            if (scrolling.DeviceFrames == null || scrolling.DeviceFrames.Length == 0)
                return null;

            return new StreamControllerDeviceAnimation
            {
                Frames = scrolling.DeviceFrames,
                FrameDelaysMs = scrolling.FrameDelaysMs,
            };
        }

        if (string.IsNullOrWhiteSpace(effectiveKey.ImagePath)
            || !File.Exists(effectiveKey.ImagePath)
            || !string.Equals(Path.GetExtension(effectiveKey.ImagePath), ".gif", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        using var source = DrawingImage.FromFile(effectiveKey.ImagePath);
        if (source.FrameDimensionsList.Length == 0) return null;

        var dimension = new FrameDimension(source.FrameDimensionsList[0]);
        int frameCount = source.GetFrameCount(dimension);
        if (frameCount <= 1) return null;

        var delays = GetGifFrameDelaysMs(source, frameCount);
        var frames = new byte[frameCount][];
        string title = effectiveKey.Title?.Trim() ?? "";

        for (int i = 0; i < frameCount; i++)
        {
            source.SelectActiveFrame(dimension, i);
            using var frameBitmap = new DrawingBitmap(source);
            using var canvas = RenderSourceToCanvasCover(frameBitmap, RenderCanvasSize);
            FinalizeComposedBitmap(canvas, effectiveKey, RenderCanvasSize, title);
            frames[i] = EncodeForDevice(canvas);
        }

        return new StreamControllerDeviceAnimation
        {
            Frames = frames,
            FrameDelaysMs = delays,
        };
    }

    /// <summary>
    /// UI-thread-only step: compose the RAW device-resolution bitmap for a
    /// key. The caller is responsible for disposing the returned bitmap.
    /// Split out from <see cref="CreateDeviceJpeg"/> so the slow JPEG
    /// encode + HID send can run on a background task — the WPF render
    /// must stay on the UI thread, but the encode/send doesn't.
    /// </summary>
    public static DrawingBitmap ComposeDeviceBitmap(StreamControllerDisplayKeyConfig key)
    {
        return ComposeImage(ResolveEffectiveKey(key));
    }

    /// <summary>
    /// The key's icon and text alone, cut out of their background (transparent elsewhere), so
    /// something live can be shown behind them. Must run on the UI thread, like ComposeDeviceBitmap.
    /// </summary>
    public static DrawingBitmap ComposeDeviceCutout(StreamControllerDisplayKeyConfig source)
    {
        var key = ResolveEffectiveKey(source);
        const int canvas = RenderCanvasSize;
        string title = key.Title?.Trim() ?? "";

        DrawingBitmap bitmap;
        string? imagePath = !string.IsNullOrWhiteSpace(key.ImagePath) && File.Exists(key.ImagePath)
            ? key.ImagePath
            : TryResolveCustomPackImagePath(key.PresetIconKind, out var packPath) ? packPath : null;
        if (imagePath != null)
        {
            using var image = DrawingImage.FromFile(imagePath);
            bitmap = CutOutImage(image, canvas);
        }
        else if (TryParseMaterialIconKind(key.PresetIconKind, out var presetKind))
            bitmap = RenderPresetIconCanvas(key, presetKind, canvas, title, iconOnly: true);
        else
            bitmap = new DrawingBitmap(canvas, canvas, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        if (key.DisplayType == DisplayKeyType.HardwareMonitor)
            DrawHardwareMetricOverlay(bitmap, key, canvas, canvas, onTransparent: true);
        else if (title.Length > 0 && key.TextPosition != DisplayTextPosition.Hidden)
            DrawTextOverlay(bitmap, key, canvas, canvas, title, onTransparent: true);

        int brightness = Math.Clamp(key.Brightness, 0, 100);
        if (brightness < 100)
            ApplyBrightness(bitmap, brightness);
        return bitmap;
    }

    /// <summary>
    /// Removes an image's background. Images with their own transparency are used as they are. An
    /// even color around the edge counts as the background and is keyed out everywhere, including
    /// inside rings. A picture that fills the frame has none, so it is shown smaller instead.
    /// </summary>
    private static DrawingBitmap CutOutImage(DrawingImage source, int size)
    {
        var format = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
        var bitmap = new DrawingBitmap(size, size, format);
        using (var g = DrawingGraphics.FromImage(bitmap))
        {
            ConfigureGraphics(g);
            float scale = Math.Max(size / (float)source.Width, size / (float)source.Height);
            float w = source.Width * scale, h = source.Height * scale;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY); // keeps resampling from fading the edge
            g.DrawImage(source,
                new[] { new System.Drawing.PointF((size - w) / 2, (size - h) / 2), new System.Drawing.PointF((size + w) / 2, (size - h) / 2), new System.Drawing.PointF((size - w) / 2, (size + h) / 2) },
                new DrawingRectangleF(0, 0, source.Width, source.Height), DrawingGraphicsUnit.Pixel, attributes);
        }

        var area = new System.Drawing.Rectangle(0, 0, size, size);
        var data = bitmap.LockBits(area, ImageLockMode.ReadWrite, format);
        bool fullPicture = false;
        try
        {
            var px = new byte[size * size * 4];
            Marshal.Copy(data.Scan0, px, 0, px.Length);

            var edge = new List<int>();
            for (int i = 0; i < size; i++)
                for (int d = 0; d < 3; d++)
                {
                    edge.Add((d * size + i) * 4);
                    edge.Add(((size - 1 - d) * size + i) * 4);
                    edge.Add((i * size + d) * 4);
                    edge.Add((i * size + size - 1 - d) * 4);
                }
            if (edge.Count(i => px[i + 3] < 128) > edge.Count / 2)
                return bitmap; // already cut out

            int Median(int channel) => edge.Select(i => (int)px[i + channel]).OrderBy(v => v).ElementAt(edge.Count / 2);
            int b0 = Median(0), g0 = Median(1), r0 = Median(2);
            int Distance(int i) => Math.Max(Math.Abs(px[i] - b0), Math.Max(Math.Abs(px[i + 1] - g0), Math.Abs(px[i + 2] - r0)));

            if (edge.Count(i => Distance(i) < 36) < edge.Count * 0.72)
                fullPicture = true;
            else
            {
                for (int i = 0; i < px.Length; i += 4)
                {
                    float alpha = Math.Clamp((Distance(i) - 22) / 80f, 0f, 1f);
                    // Take the old background out of half-covered pixels so no fringe is left
                    if (alpha > 0f)
                    {
                        px[i] = Unmix(px[i], b0, alpha);
                        px[i + 1] = Unmix(px[i + 1], g0, alpha);
                        px[i + 2] = Unmix(px[i + 2], r0, alpha);
                    }
                    px[i + 3] = (byte)(px[i + 3] * alpha);
                }
                Marshal.Copy(px, 0, data.Scan0, px.Length);
            }
        }
        finally { bitmap.UnlockBits(data); }
        if (!fullPicture) return bitmap;

        var framed = new DrawingBitmap(size, size, format);
        using (bitmap)
        using (var g = DrawingGraphics.FromImage(framed))
        using (var path = new GraphicsPath())
        using (var brush = new System.Drawing.TextureBrush(bitmap))
        {
            ConfigureGraphics(g);
            float inset = size * 0.12f, side = size - inset * 2, r = size * 0.2f;
            path.AddArc(inset, inset, r, r, 180, 90);
            path.AddArc(inset + side - r, inset, r, r, 270, 90);
            path.AddArc(inset + side - r, inset + side - r, r, r, 0, 90);
            path.AddArc(inset, inset + side - r, r, r, 90, 90);
            path.CloseFigure();
            brush.TranslateTransform(inset, inset);
            brush.ScaleTransform(side / size, side / size);
            g.FillPath(brush, path);
        }
        return framed;

        static byte Unmix(byte value, int background, float alpha) =>
            (byte)Math.Clamp((value - background * (1f - alpha)) / alpha, 0f, 255f);
    }

    /// <summary>Thread-safe: encode a composed device bitmap to the wire JPEG.</summary>
    public static byte[] EncodeDeviceBitmap(DrawingBitmap bitmap) => EncodeForDevice(bitmap);

    /// <summary>
    /// Returns a key config with DisplayType-specific overrides baked in:
    ///   Clock        — title becomes the current time, images/icons are cleared.
    ///   DynamicState — when active, swap icon + title to the configured active values.
    ///   Normal       — returned as-is.
    /// </summary>
    private static StreamControllerDisplayKeyConfig ResolveEffectiveKey(StreamControllerDisplayKeyConfig key)
    {
        if (key.DisplayType == DisplayKeyType.Normal)
            return key;

        // Clone so we don't mutate the user's config.
        var clone = new StreamControllerDisplayKeyConfig
        {
            Idx = key.Idx,
            ImagePath = key.ImagePath,
            PresetIconKind = key.PresetIconKind,
            Title = key.Title,
            Subtitle = key.Subtitle,
            BackgroundColor = key.BackgroundColor,
            AccentColor = key.AccentColor,
            TextPosition = key.TextPosition,
            TextSize = key.TextSize,
            TextColor = key.TextColor,
            IconColor = key.IconColor,
            FontFamily = key.FontFamily,
            Brightness = key.Brightness,
            DisplayType = key.DisplayType,
            ClockFormat = key.ClockFormat,
            DynamicStateSource = key.DynamicStateSource,
            DynamicStateActiveIcon = key.DynamicStateActiveIcon,
            DynamicStateActiveTitle = key.DynamicStateActiveTitle,
            DynamicStateInactiveBrightness = key.DynamicStateInactiveBrightness,
            DynamicStateDimWhenActive = key.DynamicStateDimWhenActive,
            DynamicStateGlowColor = key.DynamicStateGlowColor,
            SpotifyAlbumArtLayout = key.SpotifyAlbumArtLayout,
            HardwareMetricSource = key.HardwareMetricSource,
            HardwareMetricLabel = key.HardwareMetricLabel,
            HardwareMetricLabelSize = key.HardwareMetricLabelSize,
            HardwareMetricLabelColor = key.HardwareMetricLabelColor,
            HardwareMetricLayout = key.HardwareMetricLayout,
            HardwareGaugeMax = key.HardwareGaugeMax,
            HardwareGaugeColorByValue = key.HardwareGaugeColorByValue,
        };

        if (key.DisplayType == DisplayKeyType.Solid)
        {
            // Flat fill — strip every icon/image source so ComposeImage
            // falls through to the solid-BackgroundColor branch. Title
            // still overlays if the user left one set.
            clone.ImagePath = "";
            clone.PresetIconKind = "";
            return clone;
        }

        if (key.DisplayType == DisplayKeyType.SpotifyNowPlaying)
        {
            // Swap ImagePath to the cached Spotify album art. Title /
            // subtitle resolution lives in SpotifyNowPlayingTitle so the
            // app can inject the currently-playing track + artist.
            clone.PresetIconKind = "";
            clone.ImagePath = SpotifyNowPlayingImagePath ?? "";
            if (SpotifyNowPlayingTitleProvider != null)
            {
                var info = SpotifyNowPlayingTitleProvider();
                if (!string.IsNullOrEmpty(info.Title)) clone.Title = info.Title;
                if (!string.IsNullOrEmpty(info.Subtitle)) clone.Subtitle = info.Subtitle;
            }
            // Title position + size defaults for the "card" look.
            if (clone.TextPosition == DisplayTextPosition.Top || clone.TextPosition == DisplayTextPosition.Middle)
                clone.TextPosition = DisplayTextPosition.Bottom;
            if (clone.TextSize < 9) clone.TextSize = 10;
            return clone;
        }

        if (key.DisplayType == DisplayKeyType.Clock)
        {
            string fmt = string.IsNullOrWhiteSpace(key.ClockFormat) ? "HH:mm" : key.ClockFormat;
            string rendered;
            try { rendered = DateTime.Now.ToString(fmt); }
            catch { rendered = DateTime.Now.ToString("HH:mm"); }

            clone.Title = rendered;
            clone.ImagePath = "";
            clone.PresetIconKind = "";
            // Center the time, but respect user-selected small sizes. The
            // device is only 60x60, so a forced large clock clips quickly.
            clone.TextPosition = DisplayTextPosition.Middle;
            if (clone.TextSize == 14) clone.TextSize = 16;
            return clone;
        }

        if (key.DisplayType == DisplayKeyType.HardwareMonitor)
        {
            var metric = HardwareMetricProvider?.Invoke(key.HardwareMetricSource, key.HardwareGaugeMax)
                ?? new HardwareMetricDisplay("Hardware", "--", false);
            clone.Title = "";
            clone.Subtitle = "";
            clone.ImagePath = "";
            clone.PresetIconKind = "";
            clone.TextPosition = DisplayTextPosition.Middle;
            if (clone.TextSize == 14) clone.TextSize = 20;
            if (clone.HardwareMetricLabelSize <= 0) clone.HardwareMetricLabelSize = 10;
            if (string.IsNullOrWhiteSpace(clone.HardwareMetricLabelColor)) clone.HardwareMetricLabelColor = "#FFFFFF";
            if (!metric.IsAvailable)
                clone.Brightness = Math.Clamp((int)Math.Round(key.Brightness * 0.55), 0, 100);
            return clone;
        }

        if (key.DisplayType == DisplayKeyType.DynamicState)
        {
            bool active = false;
            try
            {
                active = DynamicStateResolver?.Invoke(key.DynamicStateSource) ?? false;
            }
            catch
            {
                active = false;
            }

            if (active)
            {
                if (!string.IsNullOrWhiteSpace(key.DynamicStateActiveIcon))
                {
                    clone.PresetIconKind = key.DynamicStateActiveIcon;
                    clone.ImagePath = "";
                }
                if (!string.IsNullOrWhiteSpace(key.DynamicStateActiveTitle))
                    clone.Title = key.DynamicStateActiveTitle;
            }

            // Dim pass — DynamicStateDimWhenActive selects which half of
            // the binary state is the "dim" side. Default = dim when
            // INACTIVE (lights off / not muted / not recording / etc.).
            bool shouldDim = key.DynamicStateDimWhenActive ? active : !active;
            if (shouldDim)
            {
                int dim = Math.Clamp(key.DynamicStateInactiveBrightness, 0, 100);
                // Multiply with any per-key brightness the user already set.
                int combined = Math.Clamp((int)Math.Round(key.Brightness * (dim / 100.0)), 0, 100);
                clone.Brightness = combined;
                // Glow only applies in the "bright" state — clear it here.
                clone.DynamicStateGlowColor = "";
            }
            return clone;
        }

        return clone;
    }

    public static byte[] CreateDeviceJpegFromPath(string imagePath)
    {
        using var source = DrawingImage.FromFile(imagePath);
        using var canvas = RenderSourceToCanvasCover(source, RenderCanvasSize);
        return EncodeForDevice(canvas);
    }

    public static bool IsSpotifyAlbumArtSpanned(StreamControllerDisplayKeyConfig key)
        => key.DisplayType == DisplayKeyType.SpotifyNowPlaying
           && key.SpotifyAlbumArtLayout != SpotifyAlbumArtLayout.Single;

    public static int[] GetSpotifyAlbumArtCoveredSlots(StreamControllerDisplayKeyConfig key)
    {
        return key.SpotifyAlbumArtLayout switch
        {
            SpotifyAlbumArtLayout.FourLeft => new[] { 0, 1, 3, 4 },
            SpotifyAlbumArtLayout.FourRight => new[] { 1, 2, 4, 5 },
            SpotifyAlbumArtLayout.SixFull => new[] { 0, 1, 2, 3, 4, 5 },
            _ => Array.Empty<int>(),
        };
    }

    public static bool HasDeviceAnimation(StreamControllerDisplayKeyConfig key)
    {
        var effectiveKey = ResolveEffectiveKey(key);
        if (ShouldScrollTitle(effectiveKey, RenderCanvasSize))
            return true;

        string sourcePath = effectiveKey.ImagePath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            if (!TryResolveCustomPackImagePath(effectiveKey.PresetIconKind, out sourcePath))
                return false;
        }

        return string.Equals(Path.GetExtension(sourcePath), ".gif", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CoversSpotifyAlbumArtSlot(StreamControllerDisplayKeyConfig key, int physicalSlot)
        => GetSpotifyAlbumArtCoveredSlots(key).Contains(physicalSlot);

    public static bool ShouldDrawSpotifySpanTitle(
        StreamControllerDisplayKeyConfig spanKey,
        IEnumerable<StreamControllerDisplayKeyConfig> activeKeys,
        int pageOffset)
    {
        if (!IsSpotifyAlbumArtSpanned(spanKey))
            return true;

        var keyed = activeKeys.ToDictionary(k => k.Idx, k => k);
        foreach (int coveredSlot in GetSpotifyAlbumArtCoveredSlots(spanKey))
        {
            int coveredIdx = pageOffset + coveredSlot;
            if (coveredIdx == spanKey.Idx)
                continue;
            if (keyed.TryGetValue(coveredIdx, out var coveredKey)
                && !string.IsNullOrWhiteSpace(coveredKey.Title))
            {
                return false;
            }
        }

        return true;
    }

    public static BitmapSource CreateSpotifyAlbumArtTilePreview(
        StreamControllerDisplayKeyConfig key, int physicalSlot, int size = 256, bool drawSpanTitle = true)
    {
        using var bitmap = ComposeSpotifyAlbumArtTileBitmap(key, key, physicalSlot, size, drawSpanTitle);
        return ToBitmapSource(bitmap);
    }

    public static BitmapSource CreateSpotifyAlbumArtTilePreview(
        StreamControllerDisplayKeyConfig spanKey,
        StreamControllerDisplayKeyConfig overlayKey,
        int physicalSlot,
        int size = 256,
        bool drawSpanTitle = true)
    {
        using var bitmap = ComposeSpotifyAlbumArtTileBitmap(spanKey, overlayKey, physicalSlot, size, drawSpanTitle);
        return ToBitmapSource(bitmap);
    }

    public static BitmapSource CreateSpotifyAlbumArtCompositePreview(
        StreamControllerDisplayKeyConfig key, int tileSize = 120, bool drawSpanTitle = true)
    {
        using var bitmap = ComposeSpotifyAlbumArtCompositeBitmap(key, tileSize, drawSpanTitle);
        return ToBitmapSource(bitmap);
    }

    public static DrawingBitmap ComposeSpotifyAlbumArtDeviceBitmap(
        StreamControllerDisplayKeyConfig key, int physicalSlot, bool drawSpanTitle = true)
    {
        return ComposeSpotifyAlbumArtTileBitmap(key, key, physicalSlot, DeviceCanvasSize, drawSpanTitle);
    }

    public static DrawingBitmap ComposeSpotifyAlbumArtDeviceBitmap(
        StreamControllerDisplayKeyConfig spanKey,
        StreamControllerDisplayKeyConfig overlayKey,
        int physicalSlot,
        bool drawSpanTitle = true)
    {
        return ComposeSpotifyAlbumArtTileBitmap(spanKey, overlayKey, physicalSlot, DeviceCanvasSize, drawSpanTitle);
    }

    private static DrawingBitmap ComposeImage(StreamControllerDisplayKeyConfig key, int? size = null)
    {
        int canvas = size ?? RenderCanvasSize;
        string title = key.Title?.Trim() ?? "";
        bool hasText = !string.IsNullOrWhiteSpace(title);

        DrawingBitmap bitmap;

        if (!string.IsNullOrWhiteSpace(key.ImagePath) && File.Exists(key.ImagePath))
        {
            using var source = DrawingImage.FromFile(key.ImagePath);
            bitmap = RenderSourceToCanvasCover(source, canvas);
        }
        else if (TryResolveCustomPackImagePath(key.PresetIconKind, out var customPackImagePath))
        {
            using var source = DrawingImage.FromFile(customPackImagePath);
            bitmap = RenderSourceToCanvasCover(source, canvas);
        }
        else if (TryParseMaterialIconKind(key.PresetIconKind, out var presetKind))
        {
            bitmap = RenderPresetIconCanvas(key, presetKind, canvas, title);
        }
        else
        {
            bitmap = new DrawingBitmap(canvas, canvas);
            using var graphics = DrawingGraphics.FromImage(bitmap);
            ConfigureGraphics(graphics);
            graphics.Clear(ParseColor(key.BackgroundColor, DrawingColor.FromArgb(0x1C, 0x1C, 0x1C)));
        }

        // Glow ring — drawn BEHIND the final text overlay, in front of the
        // icon/image. ResolveEffectiveKey clears it on the dim side of a
        // DynamicState key. Keep the display-type guard here because a key can
        // retain its dynamic settings after the user switches it back to Normal;
        // dormant glow must not leak into static keys as a colored edge stripe.
        if (key.DisplayType == DisplayKeyType.DynamicState
            && !string.IsNullOrWhiteSpace(key.DynamicStateGlowColor))
        {
            var glowRgb = ParseColor(key.DynamicStateGlowColor, DrawingColor.FromArgb(0x00, 0xE6, 0x76));
            DrawGlowRing(bitmap, canvas, glowRgb);
        }

        // Draw text overlay on all key types
        if (key.DisplayType == DisplayKeyType.HardwareMonitor)
            DrawHardwareMetricOverlay(bitmap, key, canvas, canvas);
        else if (hasText && key.TextPosition != DisplayTextPosition.Hidden)
            DrawTextOverlay(bitmap, key, canvas, title);

        // Per-key brightness — final multiply pass. 100 = unchanged, 0 = black.
        int brightness = Math.Clamp(key.Brightness, 0, 100);
        if (brightness < 100)
            ApplyBrightness(bitmap, brightness);

        return bitmap;
    }

    private sealed class ScrollingTitleAnimation
    {
        public byte[][]? DeviceFrames { get; init; }
        public BitmapSource[]? EditorFrames { get; init; }
        public required int[] FrameDelaysMs { get; init; }
    }

    private static bool ShouldScrollTitle(StreamControllerDisplayKeyConfig key, int size)
    {
        if (key.TextPosition == DisplayTextPosition.Hidden) return false;

        string title = key.Title?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title)) return false;
        if (title.Contains('\n') || title.Contains('\r')) return false;

        using var probe = new DrawingBitmap(size, size);
        using var graphics = DrawingGraphics.FromImage(probe);
        ConfigureGraphics(graphics);
        using var font = CreateTitleFont(key, size);
        float scale = size / 60f;
        float availableWidth = Math.Max(1f, size - 4 * scale);
        using var format = CreateSingleLineMeasureFormat();
        float titleWidth = graphics.MeasureString(title, font, new System.Drawing.PointF(0, 0), format).Width;
        float comfortMargin = Math.Max(2f * scale, availableWidth * 0.06f);
        return titleWidth > availableWidth + comfortMargin;
    }

    private static ScrollingTitleAnimation CreateScrollingTitleAnimation(
        StreamControllerDisplayKeyConfig key,
        int size,
        bool encodeDeviceFrames)
    {
        var noTextKey = CloneDisplayKey(key);
        noTextKey.TextPosition = DisplayTextPosition.Hidden;
        using var baseBitmap = ComposeImage(noTextKey, size);

        using var probe = new DrawingBitmap(size, size);
        using var probeGraphics = DrawingGraphics.FromImage(probe);
        ConfigureGraphics(probeGraphics);
        using var font = CreateTitleFont(key, size);
        string title = key.Title?.Trim() ?? "";
        float scale = size / 60f;
        float availableWidth = Math.Max(1f, size - 4 * scale);
        using var format = CreateSingleLineMeasureFormat();
        float titleWidth = probeGraphics.MeasureString(title, font, new System.Drawing.PointF(0, 0), format).Width;
        float gap = Math.Max(12f * scale, availableWidth * 0.35f);
        float step = Math.Max(1f, 1.25f * scale);
        int naturalMovingFrames = Math.Clamp((int)Math.Ceiling((titleWidth + gap) / step), 20, 128);
        int pauseFrames = 6;
        int movingFrames = encodeDeviceFrames
            ? naturalMovingFrames
            : Math.Min(naturalMovingFrames, MaxEditorScrollingFrames - pauseFrames);
        int frameCount = pauseFrames + movingFrames;
        int movingDelay = encodeDeviceFrames
            ? 80
            : Math.Max(80, (int)Math.Round(naturalMovingFrames * 80d / movingFrames));
        var delays = Enumerable.Repeat(movingDelay, frameCount).ToArray();
        for (int i = 0; i < pauseFrames; i++)
            delays[i] = 180;

        // Preserve the hardware animation exactly. Editor previews use fewer
        // frames while covering the same distance over the same duration.
        float editorStep = encodeDeviceFrames
            ? step
            : (titleWidth + gap) / movingFrames;

        byte[][]? deviceFrames = encodeDeviceFrames ? new byte[frameCount][] : null;
        BitmapSource[]? editorFrames = encodeDeviceFrames ? null : new BitmapSource[frameCount];

        for (int i = 0; i < frameCount; i++)
        {
            float offset = i < pauseFrames ? 0f : (i - pauseFrames) * editorStep;
            using var frame = new DrawingBitmap(baseBitmap);
            DrawScrollingTextOverlay(frame, key, size, size, title, offset);

            if (encodeDeviceFrames)
                deviceFrames![i] = EncodeForDevice(frame);
            else
                editorFrames![i] = ToBitmapSource(frame);
        }

        return new ScrollingTitleAnimation
        {
            DeviceFrames = deviceFrames,
            EditorFrames = editorFrames,
            FrameDelaysMs = delays,
        };
    }

    private static StreamControllerDisplayKeyConfig CloneDisplayKey(StreamControllerDisplayKeyConfig key) => new()
    {
        Idx = key.Idx,
        ImagePath = key.ImagePath ?? "",
        PresetIconKind = key.PresetIconKind ?? "",
        Title = key.Title ?? "",
        Subtitle = key.Subtitle ?? "",
        BackgroundColor = key.BackgroundColor ?? "",
        AccentColor = key.AccentColor ?? "",
        TextPosition = key.TextPosition,
        TextSize = key.TextSize,
        TextColor = key.TextColor ?? "",
        IconColor = key.IconColor ?? "",
        FontFamily = key.FontFamily ?? "",
        Brightness = key.Brightness,
        DisplayType = key.DisplayType,
        ClockFormat = key.ClockFormat ?? "",
        DynamicStateSource = key.DynamicStateSource ?? "",
        DynamicStateActiveIcon = key.DynamicStateActiveIcon ?? "",
        DynamicStateActiveTitle = key.DynamicStateActiveTitle ?? "",
        DynamicStateInactiveBrightness = key.DynamicStateInactiveBrightness,
        DynamicStateDimWhenActive = key.DynamicStateDimWhenActive,
        DynamicStateGlowColor = key.DynamicStateGlowColor ?? "",
        SpotifyAlbumArtLayout = key.SpotifyAlbumArtLayout,
        HardwareMetricSource = key.HardwareMetricSource ?? "cpu_temp",
        HardwareMetricLabel = key.HardwareMetricLabel ?? "",
        HardwareMetricLabelSize = key.HardwareMetricLabelSize,
        HardwareMetricLabelColor = key.HardwareMetricLabelColor ?? "",
        HardwareMetricLayout = key.HardwareMetricLayout,
    };

    private static DrawingBitmap ComposeSpotifyAlbumArtTileBitmap(
        StreamControllerDisplayKeyConfig spanKey,
        StreamControllerDisplayKeyConfig overlayKey,
        int physicalSlot,
        int tileSize,
        bool drawSpanTitle)
    {
        var effectiveSpanKey = ResolveEffectiveKey(spanKey);
        var effectiveOverlayKey = ResolveTextOverlayKey(overlayKey);
        if (!TryGetSpotifyAlbumArtCrop(effectiveSpanKey.SpotifyAlbumArtLayout, physicalSlot, tileSize,
                out int compositeWidth, out int compositeHeight, out var sourceRect))
        {
            return ComposeImage(effectiveOverlayKey, tileSize);
        }

        using var composite = ComposeSpotifyAlbumArtCompositeBitmap(effectiveSpanKey, tileSize, drawSpanTitle);
        var tile = new DrawingBitmap(tileSize, tileSize);
        using var graphics = DrawingGraphics.FromImage(tile);
        ConfigureGraphics(graphics);
        graphics.Clear(ParseColor(effectiveSpanKey.BackgroundColor, DrawingColor.FromArgb(0x1C, 0x1C, 0x1C)));
        graphics.DrawImage(
            composite,
            new System.Drawing.Rectangle(0, 0, tileSize, tileSize),
            sourceRect,
            DrawingGraphicsUnit.Pixel);

        bool overlayIsSpanMaster = overlayKey.Idx == spanKey.Idx;
        string overlayTitle = effectiveOverlayKey.Title?.Trim() ?? "";
        if (!overlayIsSpanMaster
            && !string.IsNullOrWhiteSpace(overlayTitle)
            && effectiveOverlayKey.TextPosition != DisplayTextPosition.Hidden)
        {
            DrawTextOverlay(tile, effectiveOverlayKey, tileSize, overlayTitle);
        }

        int brightness = Math.Clamp(effectiveSpanKey.Brightness, 0, 100);
        if (brightness < 100)
            ApplyBrightness(tile, brightness);

        return tile;
    }

    private static StreamControllerDisplayKeyConfig ResolveTextOverlayKey(StreamControllerDisplayKeyConfig key)
    {
        var overlay = ResolveEffectiveKey(key);
        overlay.ImagePath = "";
        overlay.PresetIconKind = "";
        overlay.DynamicStateGlowColor = "";
        return overlay;
    }

    private static DrawingBitmap ComposeSpotifyAlbumArtCompositeBitmap(
        StreamControllerDisplayKeyConfig key, int tileSize, bool drawSpanTitle)
    {
        var effectiveKey = ResolveEffectiveKey(key);
        GetSpotifyAlbumArtDimensions(effectiveKey.SpotifyAlbumArtLayout, out int cols, out int rows);
        int width = Math.Max(cols, 1) * tileSize;
        int height = Math.Max(rows, 1) * tileSize;

        DrawingBitmap bitmap;

        if (!string.IsNullOrWhiteSpace(effectiveKey.ImagePath) && File.Exists(effectiveKey.ImagePath))
        {
            using var source = DrawingImage.FromFile(effectiveKey.ImagePath);
            bitmap = RenderSourceToCanvasCover(source, width, height);
        }
        else if (TryResolveCustomPackImagePath(effectiveKey.PresetIconKind, out var customPackImagePath))
        {
            using var source = DrawingImage.FromFile(customPackImagePath);
            bitmap = RenderSourceToCanvasCover(source, width, height);
        }
        else
        {
            bitmap = new DrawingBitmap(width, height);
            using var graphics = DrawingGraphics.FromImage(bitmap);
            ConfigureGraphics(graphics);
            graphics.Clear(ParseColor(effectiveKey.BackgroundColor, DrawingColor.FromArgb(0x1C, 0x1C, 0x1C)));
        }

        string title = effectiveKey.Title?.Trim() ?? "";
        if (drawSpanTitle
            && !string.IsNullOrWhiteSpace(title)
            && effectiveKey.TextPosition != DisplayTextPosition.Hidden)
        {
            var titleKey = new StreamControllerDisplayKeyConfig
            {
                Idx = effectiveKey.Idx,
                ImagePath = effectiveKey.ImagePath ?? "",
                PresetIconKind = effectiveKey.PresetIconKind ?? "",
                Title = effectiveKey.Title ?? "",
                Subtitle = effectiveKey.Subtitle ?? "",
                BackgroundColor = effectiveKey.BackgroundColor ?? "",
                AccentColor = effectiveKey.AccentColor ?? "",
                TextPosition = DisplayTextPosition.Top,
                TextSize = effectiveKey.TextSize,
                TextColor = effectiveKey.TextColor ?? "",
                IconColor = effectiveKey.IconColor ?? "",
                FontFamily = effectiveKey.FontFamily ?? "",
                Brightness = effectiveKey.Brightness,
                DisplayType = effectiveKey.DisplayType,
                ClockFormat = effectiveKey.ClockFormat ?? "",
                DynamicStateSource = effectiveKey.DynamicStateSource ?? "",
                DynamicStateActiveIcon = effectiveKey.DynamicStateActiveIcon ?? "",
                DynamicStateActiveTitle = effectiveKey.DynamicStateActiveTitle ?? "",
                DynamicStateInactiveBrightness = effectiveKey.DynamicStateInactiveBrightness,
                DynamicStateDimWhenActive = effectiveKey.DynamicStateDimWhenActive,
                DynamicStateGlowColor = effectiveKey.DynamicStateGlowColor ?? "",
                SpotifyAlbumArtLayout = effectiveKey.SpotifyAlbumArtLayout,
            };
            DrawTextOverlayInRegion(bitmap, titleKey, 0, 0, width, tileSize, title);
        }

        return bitmap;
    }

    private static void DrawTextOverlayInRegion(
        DrawingBitmap bitmap,
        StreamControllerDisplayKeyConfig key,
        int x,
        int y,
        int width,
        int height,
        string title)
    {
        using var region = new DrawingBitmap(width, height);
        using (var regionGraphics = DrawingGraphics.FromImage(region))
        {
            ConfigureGraphics(regionGraphics);
            regionGraphics.DrawImage(
                bitmap,
                new System.Drawing.Rectangle(0, 0, width, height),
                new System.Drawing.Rectangle(x, y, width, height),
                DrawingGraphicsUnit.Pixel);
        }

        DrawTextOverlay(region, key, width, height, title);

        using var graphics = DrawingGraphics.FromImage(bitmap);
        ConfigureGraphics(graphics);
        graphics.DrawImage(region, x, y, width, height);
    }

    private static void GetSpotifyAlbumArtDimensions(SpotifyAlbumArtLayout layout, out int cols, out int rows)
    {
        switch (layout)
        {
            case SpotifyAlbumArtLayout.FourLeft:
            case SpotifyAlbumArtLayout.FourRight:
                cols = 2;
                rows = 2;
                break;
            case SpotifyAlbumArtLayout.SixFull:
                cols = 3;
                rows = 2;
                break;
            default:
                cols = 1;
                rows = 1;
                break;
        }
    }

    private static bool TryGetSpotifyAlbumArtCrop(
        SpotifyAlbumArtLayout layout,
        int physicalSlot,
        int tileSize,
        out int compositeWidth,
        out int compositeHeight,
        out System.Drawing.Rectangle sourceRect)
    {
        compositeWidth = tileSize;
        compositeHeight = tileSize;
        sourceRect = new System.Drawing.Rectangle(0, 0, tileSize, tileSize);

        if (physicalSlot < 0 || physicalSlot >= 6)
            return false;

        int row = physicalSlot / 3;
        int col = physicalSlot % 3;
        int cols;
        int rows;
        int startCol;

        switch (layout)
        {
            case SpotifyAlbumArtLayout.FourLeft:
                cols = 2;
                rows = 2;
                startCol = 0;
                break;
            case SpotifyAlbumArtLayout.FourRight:
                cols = 2;
                rows = 2;
                startCol = 1;
                break;
            case SpotifyAlbumArtLayout.SixFull:
                cols = 3;
                rows = 2;
                startCol = 0;
                break;
            default:
                return false;
        }

        if (row >= rows || col < startCol || col >= startCol + cols)
            return false;

        int localCol = col - startCol;
        int localRow = row;
        compositeWidth = cols * tileSize;
        compositeHeight = rows * tileSize;
        sourceRect = new System.Drawing.Rectangle(localCol * tileSize, localRow * tileSize, tileSize, tileSize);
        return true;
    }

    /// <summary>Soft radial-ish glow inset from the edge — three
    /// concentric rounded-rect strokes at decreasing alpha to fake a
    /// blurred neon halo. Works on both the editor canvas (larger) and
    /// the 60x60 device canvas.</summary>
    private static void DrawGlowRing(DrawingBitmap bitmap, int canvas, DrawingColor glow)
    {
        using var g = DrawingGraphics.FromImage(bitmap);
        ConfigureGraphics(g);
        // Inset from the outer edge so the rings aren't clipped. A thin crisp ring on
        // top of two wide, faint passes reads as a lit edge with a soft glow; the old
        // stack of medium-alpha passes read as a thick frame that crowded the icon.
        float inset = Math.Max(1f, canvas * 0.025f);
        float cornerR = canvas * 0.22f;
        float[] widths = { canvas * 0.09f, canvas * 0.055f, canvas * 0.022f };
        int[] alphas   = { 22, 45, 235 };
        for (int i = 0; i < widths.Length; i++)
        {
            using var pen = new DrawingPen(DrawingColor.FromArgb(alphas[i], glow), widths[i]);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            float x = inset + widths[i] * 0.5f;
            float y = inset + widths[i] * 0.5f;
            float w = canvas - (inset * 2f) - widths[i];
            float h = canvas - (inset * 2f) - widths[i];
            float r = Math.Min(cornerR, Math.Min(w, h) * 0.5f);
            path.AddArc(x, y, r * 2, r * 2, 180, 90);
            path.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            path.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            g.DrawPath(pen, path);
        }
    }

    private static bool TryResolveCustomPackImagePath(string? kind, out string imagePath)
    {
        imagePath = string.Empty;
        if (string.IsNullOrWhiteSpace(kind))
            return false;

        if (!(kind.StartsWith("neon_", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("material_", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("retro_", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("synthwave_", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("cyber_", StringComparison.OrdinalIgnoreCase)
            || kind.StartsWith("fx_", StringComparison.OrdinalIgnoreCase)))
            return false;

        // Check both extensions — existing packs ship as .jpg, the FX pack
        // is PNG so alpha-punched shapes render without a blocky background.
        foreach (var ext in new[] { ".gif", ".png", ".jpg" })
        {
            var candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Icons", kind + ext);
            if (File.Exists(candidate))
            {
                imagePath = candidate;
                return true;
            }
        }

        return false;
    }

    private static void FinalizeComposedBitmap(DrawingBitmap bitmap, StreamControllerDisplayKeyConfig key, int canvasSize, string title)
    {
        if (!string.IsNullOrWhiteSpace(title) && key.TextPosition != DisplayTextPosition.Hidden)
            DrawTextOverlay(bitmap, key, canvasSize, title);

        int brightness = Math.Clamp(key.Brightness, 0, 100);
        if (brightness < 100)
            ApplyBrightness(bitmap, brightness);
    }

    /// <summary>
    /// Multiply every pixel's RGB by <paramref name="brightnessPct"/>/100.
    /// Iterates a locked byte buffer for speed — avoids per-pixel GetPixel
    /// which is ~100x slower on 126x126 images.
    /// </summary>
    private static void ApplyBrightness(DrawingBitmap bitmap, int brightnessPct)
    {
        var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(data.Stride) * data.Height;
            var buffer = new byte[bytes];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buffer, 0, bytes);

            // Format32bppArgb is B, G, R, A in memory (little-endian).
            for (int i = 0; i + 3 < bytes; i += 4)
            {
                buffer[i]     = (byte)((buffer[i]     * brightnessPct) / 100);
                buffer[i + 1] = (byte)((buffer[i + 1] * brightnessPct) / 100);
                buffer[i + 2] = (byte)((buffer[i + 2] * brightnessPct) / 100);
                // leave alpha alone
            }

            System.Runtime.InteropServices.Marshal.Copy(buffer, 0, data.Scan0, bytes);
        }
        finally { bitmap.UnlockBits(data); }
    }

    private static DrawingBitmap RenderSourceToCanvas(DrawingImage source, int size)
    {
        var canvas = new DrawingBitmap(size, size);
        using var graphics = DrawingGraphics.FromImage(canvas);
        ConfigureGraphics(graphics);
        graphics.Clear(DrawingColor.Black);

        float scale = Math.Min(size / (float)source.Width, size / (float)source.Height);
        float drawWidth = source.Width * scale;
        float drawHeight = source.Height * scale;
        float x = (size - drawWidth) * 0.5f;
        float y = (size - drawHeight) * 0.5f;
        graphics.DrawImage(source, x, y, drawWidth, drawHeight);
        return canvas;
    }

    private static DrawingBitmap RenderSourceToCanvasCover(DrawingImage source, int size)
    {
        var canvas = new DrawingBitmap(size, size);
        using var graphics = DrawingGraphics.FromImage(canvas);
        ConfigureGraphics(graphics);
        graphics.Clear(DrawingColor.Black);

        float scale = Math.Max(size / (float)source.Width, size / (float)source.Height);
        float drawWidth = source.Width * scale;
        float drawHeight = source.Height * scale;
        float x = (size - drawWidth) * 0.5f;
        float y = (size - drawHeight) * 0.5f;
        graphics.DrawImage(source, x, y, drawWidth, drawHeight);
        return canvas;
    }

    private static DrawingBitmap RenderSourceToCanvasCover(DrawingImage source, int width, int height)
    {
        var canvas = new DrawingBitmap(width, height);
        using var graphics = DrawingGraphics.FromImage(canvas);
        ConfigureGraphics(graphics);
        graphics.Clear(DrawingColor.Black);

        float scale = Math.Max(width / (float)source.Width, height / (float)source.Height);
        float drawWidth = source.Width * scale;
        float drawHeight = source.Height * scale;
        float x = (width - drawWidth) * 0.5f;
        float y = (height - drawHeight) * 0.5f;
        graphics.DrawImage(source, x, y, drawWidth, drawHeight);
        return canvas;
    }

    private static int[] GetGifFrameDelaysMs(DrawingImage source, int frameCount)
    {
        var delays = Enumerable.Repeat(100, frameCount).ToArray();
        if (!source.PropertyIdList.Contains(GifFrameDelayPropertyTag)) return delays;

        try
        {
            var property = source.GetPropertyItem(GifFrameDelayPropertyTag);
            if (property?.Value == null) return delays;
            int availableFrames = Math.Min(frameCount, property.Len / 4);
            for (int i = 0; i < availableFrames; i++)
            {
                int centiseconds = BitConverter.ToInt32(property.Value, i * 4);
                delays[i] = Math.Clamp(centiseconds * 10, 80, 5000);
            }
        }
        catch
        {
            // Fall back to the default 100 ms delay when the GIF metadata is missing
            // or malformed.
        }

        return delays;
    }

    private static DrawingBitmap RenderPresetIconCanvas(
        StreamControllerDisplayKeyConfig key,
        MaterialIconKind presetKind,
        int size,
        string title,
        bool iconOnly = false)
    {
        bool showText = !string.IsNullOrWhiteSpace(title) && key.TextPosition != DisplayTextPosition.Hidden;
        var accent = TryParseMediaColor(key.AccentColor, System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
        var bg = TryParseMediaColor(key.BackgroundColor, System.Windows.Media.Color.FromRgb(0x12, 0x12, 0x12));
        var bg2 = System.Windows.Media.Color.FromRgb(
            (byte)Math.Max(0, bg.R * 0.52),
            (byte)Math.Max(0, bg.G * 0.52),
            (byte)Math.Max(0, bg.B * 0.52));

        var root = new Grid
        {
            Width = size,
            Height = size,
            Background = iconOnly ? null : new System.Windows.Media.LinearGradientBrush(bg, bg2, 55),
            ClipToBounds = true
        };

        var accentGlow = new Border
        {
            Width = size * 1.16,
            Height = size * 1.16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(size * 0.58),
            Background = new RadialGradientBrush(
                System.Windows.Media.Color.FromArgb(0x86, accent.R, accent.G, accent.B),
                System.Windows.Media.Color.FromArgb(0x00, accent.R, accent.G, accent.B))
        };
        if (!iconOnly) root.Children.Add(accentGlow);

        var edgeGlow = new Border
        {
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new System.Windows.Media.LinearGradientBrush(
                System.Windows.Media.Color.FromArgb(0x28, 255, 255, 255),
                System.Windows.Media.Color.FromArgb(0x00, 255, 255, 255),
                90)
        };
        edgeGlow.OpacityMask = new RadialGradientBrush(
            System.Windows.Media.Color.FromArgb(0x00, 255, 255, 255),
            System.Windows.Media.Color.FromArgb(0xFF, 255, 255, 255))
        {
            Center = new System.Windows.Point(0.5, 0.5),
            GradientOrigin = new System.Windows.Point(0.5, 0.5),
            RadiusX = 0.88,
            RadiusY = 0.88
        };
        if (!iconOnly) root.Children.Add(edgeGlow);

        var iconTint = TryParseMediaColor(key.IconColor, System.Windows.Media.Color.FromRgb(0xF7, 0xF7, 0xF7));
        var icon = new MaterialIcon
        {
            Kind = presetKind,
            Width = size * (showText ? 0.52 : 0.68),
            Height = size * (showText ? 0.52 : 0.68),
            Foreground = new SolidColorBrush(iconTint),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        // Shift icon up if text at bottom, down if text at top
        if (showText && key.TextPosition == DisplayTextPosition.Bottom)
            icon.Margin = new Thickness(0, size * -0.12, 0, 0);
        else if (showText && key.TextPosition == DisplayTextPosition.Top)
            icon.Margin = new Thickness(0, size * 0.12, 0, 0);
        root.Children.Add(icon);

        return RenderElementToDrawingBitmap(root, size, size);
    }

    private static void DrawTextOverlay(DrawingBitmap bitmap, StreamControllerDisplayKeyConfig key, int size, string title)
        => DrawTextOverlay(bitmap, key, size, size, title);

    private static void DrawTextOverlay(
        DrawingBitmap bitmap,
        StreamControllerDisplayKeyConfig key,
        int width,
        int height,
        string title,
        bool onTransparent = false)
    {
        using var graphics = DrawingGraphics.FromImage(bitmap);
        ConfigureGraphics(graphics);
        if (onTransparent) graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType needs an opaque background

        float scale = height / 60f;
        var textColor = ParseColor(key.TextColor, DrawingColor.White);
        using var titleFont = CreateTitleFont(key, height);
        using var textBrush = new DrawingBrush(textColor);

        // Split on both Windows and Unix newlines; cap at 3 lines so long
        // paragraphs don't run off the tile. Extra lines past 3 are joined
        // onto the third line with an ellipsis suffix.
        var lines = title.Replace("\r\n", "\n").Split('\n');
        if (lines.Length > 3)
        {
            var truncated = new string[3];
            Array.Copy(lines, 0, truncated, 0, 3);
            lines = truncated;
        }

        var format = new DrawingStringFormat
        {
            Alignment = DrawingStringAlignment.Center,
            LineAlignment = DrawingStringAlignment.Center,
            Trimming = System.Drawing.StringTrimming.EllipsisCharacter,
            FormatFlags = System.Drawing.StringFormatFlags.NoWrap
        };

        float lineH = graphics.MeasureString("Ag", titleFont).Height; // ascender+descender sample
        float lineSpacing = 2f * scale;
        float totalH = (lineH * lines.Length) + lineSpacing * Math.Max(0, lines.Length - 1);
        float pad = 4f * scale;

        int shade = onTransparent ? 70 : 180; // a cutout already has a dark edge around its text
        float textY;
        switch (key.TextPosition)
        {
            case DisplayTextPosition.Top:
                textY = pad;
                // Dark gradient at top for readability
                using (var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.PointF(0, 0),
                    new System.Drawing.PointF(0, totalH + pad * 3),
                    DrawingColor.FromArgb(shade, 0, 0, 0),
                    DrawingColor.FromArgb(0, 0, 0, 0)))
                    graphics.FillRectangle(grad, 0, 0, width, totalH + pad * 3);
                break;
            case DisplayTextPosition.Middle:
                textY = (height - totalH) * 0.5f;
                // Subtle center darkening
                using (var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.PointF(0, textY - pad * 2),
                    new System.Drawing.PointF(0, textY + totalH + pad * 2),
                    DrawingColor.FromArgb(0, 0, 0, 0),
                    DrawingColor.FromArgb(120, 0, 0, 0)))
                    graphics.FillRectangle(grad, 0, textY - pad * 2, width, pad * 2);
                using (var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.PointF(0, textY),
                    new System.Drawing.PointF(0, textY + totalH + pad * 2),
                    DrawingColor.FromArgb(120, 0, 0, 0),
                    DrawingColor.FromArgb(0, 0, 0, 0)))
                    graphics.FillRectangle(grad, 0, textY, width, totalH + pad * 2);
                break;
            default: // Bottom
                textY = height - totalH - pad;
                // Dark gradient at bottom for readability
                using (var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.PointF(0, textY - pad * 3),
                    new System.Drawing.PointF(0, height),
                    DrawingColor.FromArgb(0, 0, 0, 0),
                    DrawingColor.FromArgb(shade, 0, 0, 0)))
                    graphics.FillRectangle(grad, 0, textY - pad * 3, width, height - textY + pad * 3);
                break;
        }

        // Draw each line centered horizontally, stacked vertically.
        for (int li = 0; li < lines.Length; li++)
        {
            float lineY = textY + li * (lineH + lineSpacing);
            graphics.DrawString(lines[li], titleFont, textBrush,
                new DrawingRectangleF(2 * scale, lineY, width - 4 * scale, lineH),
                format);
        }
    }

    private static DrawingFont CreateTitleFont(StreamControllerDisplayKeyConfig key, int height)
    {
        float scale = height / 60f;
        float baseFontSize = Math.Clamp(key.TextSize, 6, 28);
        var fontName = string.IsNullOrWhiteSpace(key.FontFamily) ? "Segoe UI" : key.FontFamily;
        try
        {
            return new DrawingFont(fontName, baseFontSize * scale, System.Drawing.FontStyle.Bold, DrawingGraphicsUnit.Pixel);
        }
        catch
        {
            return new DrawingFont("Segoe UI", baseFontSize * scale, System.Drawing.FontStyle.Bold, DrawingGraphicsUnit.Pixel);
        }
    }

    private static void DrawHardwareMetricOverlay(
        DrawingBitmap bitmap,
        StreamControllerDisplayKeyConfig key,
        int width,
        int height,
        bool onTransparent = false)
    {
        var metric = HardwareMetricProvider?.Invoke(key.HardwareMetricSource, key.HardwareGaugeMax)
            ?? new HardwareMetricDisplay("Hardware", "--", false);

        string value = metric.ValueText?.Trim() ?? "--";
        string label = string.IsNullOrWhiteSpace(key.HardwareMetricLabel)
            ? metric.Label
            : key.HardwareMetricLabel.Trim();

        using var graphics = DrawingGraphics.FromImage(bitmap);
        ConfigureGraphics(graphics);
        if (onTransparent) graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType needs an opaque background

        float scale = height / 60f;
        string fontName = string.IsNullOrWhiteSpace(key.FontFamily) ? "Segoe UI" : key.FontFamily;
        using var valueFont = CreateSizedFont(fontName, Math.Clamp(key.TextSize, 6, 32) * scale, System.Drawing.FontStyle.Bold);
        using var labelFont = CreateSizedFont(fontName, Math.Clamp(key.HardwareMetricLabelSize <= 0 ? 10 : key.HardwareMetricLabelSize, 6, 24) * scale, System.Drawing.FontStyle.Bold);
        using var valueBrush = new DrawingBrush(ParseColor(key.TextColor, DrawingColor.White));
        using var labelBrush = new DrawingBrush(ParseColor(key.HardwareMetricLabelColor, DrawingColor.White));
        using var format = new System.Drawing.StringFormat
        {
            Alignment = System.Drawing.StringAlignment.Center,
            LineAlignment = System.Drawing.StringAlignment.Center,
            Trimming = System.Drawing.StringTrimming.EllipsisCharacter,
            FormatFlags = System.Drawing.StringFormatFlags.NoWrap,
        };

        float pad = Math.Max(2f, 3f * scale);
        float spacing = Math.Max(1f, 2f * scale);
        var layout = key.HardwareMetricLayout;
        bool showValue = layout != HardwareMetricLayout.LabelOnly;
        bool showLabel = layout != HardwareMetricLayout.ValueOnly && !string.IsNullOrWhiteSpace(label);

        if (layout == HardwareMetricLayout.Gauge)
        {
            // 270° arc gauge opening at the bottom — value centered in the ring,
            // label tucked into the bottom gap.
            float stroke = Math.Max(3f, 5f * scale);
            float diameter = Math.Min(width, height) - stroke - pad * 2f;
            float gx = (width - diameter) * 0.5f;
            float gy = (height - diameter) * 0.5f;
            const float gaugeStart = 135f;
            const float gaugeSweep = 270f;

            // Track must stay clearly dimmer than the fill or a near-empty gauge
            // reads as full (the ring itself looks like the filled part).
            var accent = ParseColor(key.TextColor, DrawingColor.White);
            using (var trackPen = new DrawingPen(DrawingColor.FromArgb(26, 255, 255, 255), stroke)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round,
            })
            {
                graphics.DrawArc(trackPen, gx, gy, diameter, diameter, gaugeStart, gaugeSweep);
            }

            float fraction = metric.IsAvailable ? metric.GaugeFraction : -1f;
            if (fraction >= 0f)
            {
                // Optional traffic-light fill: green under 50%, yellow to 80%, red above
                var fillColor = accent;
                if (key.HardwareGaugeColorByValue)
                {
                    fillColor = fraction < 0.5f ? DrawingColor.FromArgb(0x00, 0xE6, 0x76)
                        : fraction < 0.8f ? DrawingColor.FromArgb(0xFF, 0xB8, 0x00)
                        : DrawingColor.FromArgb(0xFF, 0x44, 0x44);
                }
                using var fillPen = new DrawingPen(fillColor, stroke)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round,
                };
                float sweep = Math.Max(4f, gaugeSweep * Math.Clamp(fraction, 0f, 1f));
                graphics.DrawArc(fillPen, gx, gy, diameter, diameter, gaugeStart, sweep);
            }

            float inset = stroke + 1f * scale;
            graphics.DrawString(value, valueFont, valueBrush,
                new DrawingRectangleF(gx + inset, gy, diameter - inset * 2f, diameter), format);

            if (!string.IsNullOrWhiteSpace(label))
            {
                float gaugeLabelH = graphics.MeasureString("CPU", labelFont).Height;
                graphics.DrawString(label, labelFont, labelBrush,
                    new DrawingRectangleF(0, height - gaugeLabelH - 1f * scale, width, gaugeLabelH), format);
            }
            return;
        }
        float valueH = showValue ? graphics.MeasureString("88°", valueFont).Height : 0;
        float labelH = showLabel ? graphics.MeasureString("CPU", labelFont).Height : 0;
        float totalH = layout == HardwareMetricLayout.SideBySide
            ? Math.Max(valueH, labelH)
            : valueH + labelH + (showValue && showLabel ? spacing : 0);
        float y = (height - totalH) * 0.5f;
        float contentX = pad;
        float contentW = width - pad * 2;

        if (layout == HardwareMetricLayout.SideBySide && showValue && showLabel)
        {
            float split = contentW * 0.58f;
            graphics.DrawString(value, valueFont, valueBrush,
                new DrawingRectangleF(contentX, y, split, totalH), format);
            graphics.DrawString(label, labelFont, labelBrush,
                new DrawingRectangleF(contentX + split, y, contentW - split, totalH), format);
            return;
        }

        void DrawValue(float lineY)
        {
            if (!showValue) return;
            graphics.DrawString(value, valueFont, valueBrush,
                new DrawingRectangleF(contentX, lineY, contentW, valueH), format);
        }

        void DrawLabel(float lineY)
        {
            if (!showLabel) return;
            graphics.DrawString(label, labelFont, labelBrush,
                new DrawingRectangleF(contentX, lineY, contentW, labelH), format);
        }

        if (layout == HardwareMetricLayout.LabelAboveValue)
        {
            DrawLabel(y);
            DrawValue(y + labelH + (showValue && showLabel ? spacing : 0));
        }
        else
        {
            DrawValue(y);
            DrawLabel(y + valueH + (showValue && showLabel ? spacing : 0));
        }
    }

    private static DrawingFont CreateSizedFont(string fontName, float size, System.Drawing.FontStyle style)
    {
        try
        {
            return new DrawingFont(fontName, size, style, DrawingGraphicsUnit.Pixel);
        }
        catch
        {
            return new DrawingFont("Segoe UI", size, style, DrawingGraphicsUnit.Pixel);
        }
    }

    private static void DrawScrollingTextOverlay(
        DrawingBitmap bitmap,
        StreamControllerDisplayKeyConfig key,
        int width,
        int height,
        string title,
        float offset)
    {
        using var graphics = DrawingGraphics.FromImage(bitmap);
        ConfigureGraphics(graphics);

        float scale = height / 60f;
        float pad = Math.Max(2f, 3f * scale);
        using var titleFont = CreateTitleFont(key, height);
        using var textBrush = new DrawingBrush(ParseColor(key.TextColor, DrawingColor.White));
        float lineH = graphics.MeasureString("Ag", titleFont).Height;
        float regionX = 2 * scale;
        float regionW = width - 4 * scale;
        float regionH = lineH;
        float textY;

        switch (key.TextPosition)
        {
            case DisplayTextPosition.Top:
                textY = pad;
                FillTextReadabilityGradient(graphics, width, height, textY, regionH, pad, top: true);
                break;
            case DisplayTextPosition.Middle:
                textY = (height - regionH) * 0.5f;
                FillTextReadabilityGradient(graphics, width, height, textY, regionH, pad, top: false);
                break;
            default:
                textY = height - regionH - pad;
                FillTextReadabilityGradient(graphics, width, height, textY, regionH, pad, top: false);
                break;
        }

        var clip = new System.Drawing.RectangleF(regionX, textY - pad, regionW, regionH + pad * 2);
        var oldClip = graphics.Clip;
        graphics.SetClip(clip);
        try
        {
            float titleWidth = graphics.MeasureString(title, titleFont).Width;
            float gap = Math.Max(12f * scale, regionW * 0.35f);
            float firstX = regionX - offset;
            graphics.DrawString(title, titleFont, textBrush, firstX, textY);
            graphics.DrawString(title, titleFont, textBrush, firstX + titleWidth + gap, textY);
        }
        finally
        {
            graphics.Clip = oldClip;
            oldClip.Dispose();
        }
    }

    private static DrawingStringFormat CreateSingleLineMeasureFormat()
    {
        return new DrawingStringFormat(DrawingStringFormat.GenericTypographic)
        {
            FormatFlags = System.Drawing.StringFormatFlags.MeasureTrailingSpaces
                          | System.Drawing.StringFormatFlags.NoWrap,
            Trimming = System.Drawing.StringTrimming.None,
        };
    }

    private static void FillTextReadabilityGradient(
        DrawingGraphics graphics,
        int width,
        int height,
        float textY,
        float totalH,
        float pad,
        bool top)
    {
        float y = top ? 0 : Math.Max(0, textY - pad * 3);
        float h = top ? Math.Min(height, textY + totalH + pad * 3) : Math.Min(height - y, totalH + pad * 4);
        using var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
            new System.Drawing.PointF(0, y),
            new System.Drawing.PointF(0, y + Math.Max(1, h)),
            top ? DrawingColor.FromArgb(180, 0, 0, 0) : DrawingColor.FromArgb(0, 0, 0, 0),
            top ? DrawingColor.FromArgb(0, 0, 0, 0) : DrawingColor.FromArgb(180, 0, 0, 0));
        graphics.FillRectangle(grad, 0, y, width, h);
    }

    private static byte[] EncodeForDevice(DrawingImage image)
    {
        using var deviceSized = new DrawingBitmap(DeviceCanvasSize, DeviceCanvasSize);
        using (var graphics = DrawingGraphics.FromImage(deviceSized))
        {
            ConfigureGraphics(graphics);
            graphics.Clear(DrawingColor.Black);
            graphics.DrawImage(image, 0, 0, DeviceCanvasSize, DeviceCanvasSize);

            // Note: earlier versions zeroed the four 4x4 corners on the
            // assumption a rounded-corner UI mask would hide them. The N3
            // LCD shows the full pixel rectangle with no hardware mask, so
            // those fills appear as visible black boxes in the corners —
            // kept disabled here.
        }

        deviceSized.RotateFlip(System.Drawing.RotateFlipType.Rotate90FlipNone);

        using var stream = new MemoryStream();
        var codec = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
        using var encoderParams = new EncoderParameters(1);
        // Quality 98 gives cleaner sharp edges on icon art at the 60x60
        // device resolution — output is still only ~4-6 KB vs ~3-4 KB at
        // q92, well within HID bandwidth.
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, 98L);
        deviceSized.Save(stream, codec, encoderParams);
        return stream.ToArray();
    }

    private static void ConfigureGraphics(DrawingGraphics graphics)
    {
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    private static DrawingColor ParseColor(string hex, DrawingColor fallback)
    {
        try
        {
            return System.Drawing.ColorTranslator.FromHtml(hex);
        }
        catch
        {
            return fallback;
        }
    }

    private static DrawingBitmap RenderElementToDrawingBitmap(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return new DrawingBitmap(stream);
    }

    private static bool TryParseMaterialIconKind(string? kind, out MaterialIconKind presetKind)
    {
        if (!string.IsNullOrWhiteSpace(kind) && Enum.TryParse(kind, out presetKind))
            return true;

        presetKind = default;
        return false;
    }

    private static System.Windows.Media.Color TryParseMediaColor(string hex, System.Windows.Media.Color fallback)
    {
        try
        {
            var parsed = ColorConverter.ConvertFromString(hex);
            if (parsed is System.Windows.Media.Color color)
                return color;
        }
        catch
        {
        }

        return fallback;
    }
}
