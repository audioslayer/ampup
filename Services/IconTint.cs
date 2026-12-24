using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawingBitmap = System.Drawing.Bitmap;

namespace AmpUp.Services;

/// <summary>
/// Gives a picture icon another color. A one-color icon simply gets the color. In a colorful one the
/// colored parts change and the white and black parts stay, so a logo or a neon icon keeps its look.
/// </summary>
internal static class IconTint
{
    /// <param name="pixels">B, G, R, A for each pixel, not premultiplied.</param>
    public static void Apply(byte[] pixels, Color color)
    {
        int brightest = 0;
        double vivid = 0, seen = 0;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 32) continue;
            var (max, min) = Range(pixels, i);
            brightest = Math.Max(brightest, max);
            seen++;
            if (max > 60 && max - min > max * 0.25) vivid++;
        }
        if (seen == 0) return;
        bool colorful = vivid / seen > 0.01; // a few stray pixels, like from JPEG, don't count
        bool dark = brightest < 64; // a black icon is a shape to fill in
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0) continue;
            var (max, min) = Range(pixels, i);
            double light = dark ? 1 : max / (double)brightest;
            double amount = colorful ? Math.Min(1, (max - min) / (max * 0.6 + 0.001)) : 1; // how much of it is color
            pixels[i] = Mix(color.B);
            pixels[i + 1] = Mix(color.G);
            pixels[i + 2] = Mix(color.R);
            byte Mix(byte to) => (byte)Math.Clamp(light * (255 + (to - 255) * amount), 0, 255);
        }
    }

    private static (int Max, int Min) Range(byte[] p, int i) => (Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])), Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])));

    public static BitmapSource Apply(BitmapSource image, Color color)
    {
        var plain = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int stride = plain.PixelWidth * 4;
        var pixels = new byte[stride * plain.PixelHeight];
        plain.CopyPixels(pixels, stride, 0);
        Apply(pixels, color);
        var result = BitmapSource.Create(plain.PixelWidth, plain.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    public static void Apply(DrawingBitmap image, Color color)
    {
        var data = image.LockBits(new System.Drawing.Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            Apply(pixels, color);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { image.UnlockBits(data); }
    }
}
