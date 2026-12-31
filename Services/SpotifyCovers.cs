using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AmpUp.Core.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Services;

/// <summary>Playlist covers: small ones for the list, and a file for the key. A playlist without a cover gets a drawn one.</summary>
internal static class SpotifyCovers
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Loading = new(6, 6);
    private static readonly ConcurrentDictionary<string, BitmapSource> Small = new();

    /// <summary>Same folder as the downloaded key icons.</summary>
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmpUp", "IconCache");

    private static string Prefix(string uri) => uri.Replace(':', '_') + "_"; // spotify_playlist_ID_

    /// <summary>True for a picture this class made, so another playlist may replace it.</summary>
    public static bool IsCover(string? path)
        => !string.IsNullOrEmpty(path) && Path.GetFileName(path).StartsWith("spotify_", StringComparison.Ordinal)
           && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "IconCache", StringComparison.OrdinalIgnoreCase);

    /// <summary>The cover saved when the playlist was chosen, or null.</summary>
    public static string? SavedPath(string uri)
    {
        try { return Directory.Exists(Folder) ? new DirectoryInfo(Folder).GetFiles(Prefix(uri) + "*").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName : null; }
        catch (IOException) { return null; }
    }

    public static ImageSource? Saved(string uri)
    {
        try { return SavedPath(uri) is { } path ? Decode(File.ReadAllBytes(path), 96) : null; }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A cover for the list, or null when there is none.</summary>
    public static async Task<BitmapSource?> LoadAsync(string url, CancellationToken ct)
    {
        if (url.Length == 0) return null;
        if (Small.TryGetValue(url, out var known)) return known;
        try
        {
            await Loading.WaitAsync(ct);
            try
            {
                var bytes = await ReadAsync(url, ct);
                var image = await Task.Run(() => Decode(bytes, 240), ct);
                return Small[url] = image;
            }
            finally { Loading.Release(); }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException) { return null; }
    }

    /// <summary>Saves the cover for a key and returns its path; empty when even the drawn one can't be written. Call it on the UI thread.</summary>
    public static async Task<string> SaveAsync(SpotifyPlaylist playlist)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            // A changed cover gets a new name, so no key keeps showing the old one
            string path = Path.Combine(Folder, Prefix(playlist.Uri) + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(playlist.CoverUrl)))[..8]);
            if (playlist.CoverUrl.Length > 0)
                try
                {
                    string jpg = path + ".jpg";
                    if (File.Exists(jpg)) File.SetLastWriteTimeUtc(jpg, DateTime.UtcNow);
                    else
                    {
                        var bytes = await ReadAsync(playlist.CoverUrl, default);
                        Decode(bytes, 32); // throws when it isn't a picture
                        await File.WriteAllBytesAsync(jpg, bytes);
                    }
                    return jpg;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException)
                {
                    Logger.Log($"Spotify cover failed: {ex.Message}");
                }

            var art = Drawn(playlist.Uri, 300);
            art.Measure(new Size(300, 300));
            art.Arrange(new Rect(0, 0, 300, 300));
            art.UpdateLayout();
            var bitmap = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(art);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path + ".png");
            png.Save(file);
            return path + ".png";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Log($"Spotify cover not saved: {ex.Message}");
            return "";
        }
    }

    /// <summary>Heart on violet for Liked Songs, a note on green for a playlist without a cover.</summary>
    public static FrameworkElement Drawn(string uri, double size)
    {
        bool liked = uri == SpotifyLink.LikedSongs;
        return new System.Windows.Controls.Border
        {
            Width = size, Height = size,
            Background = new LinearGradientBrush(liked ? Color.FromRgb(0x45, 0x0A, 0xF5) : Color.FromRgb(0x1D, 0xB9, 0x54), liked ? Color.FromRgb(0xB8, 0xE0, 0xD8) : Color.FromRgb(0x0B, 0x3D, 0x26), 45),
            Child = new MaterialIcon { Kind = liked ? MaterialIconKind.Heart : MaterialIconKind.MusicNote, Width = size * 0.42, Height = size * 0.42, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    private static async Task<byte[]> ReadAsync(string url, CancellationToken ct)
        => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? await Http.GetByteArrayAsync(url, ct) : throw new HttpRequestException("Not a web picture");

    private static BitmapSource Decode(byte[] bytes, int width)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
