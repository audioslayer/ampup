using System;
using System.Text.RegularExpressions;

namespace AmpUp.Core.Services;

/// <summary>
/// What a "Play playlist" key plays. Stored as "Name | spotify:playlist:ID"; a bare link or URI that was
/// pasted in works too. Playlists, albums, artists and Liked Songs.
/// </summary>
public static class SpotifyLink
{
    public const string LikedSongs = "spotify:collection";

    /// <summary>Spotify's DJ. Other apps can't start it: the call only stops the music.</summary>
    public const string Dj = "spotify:playlist:37i9dQZF1EYkqdzj48dyYq";

    private static readonly Regex Web = new(@"open\.spotify\.com/(?:intl-[a-z\-]+/)?(?:user/[^/]+/)?(playlist|album|artist)/([A-Za-z0-9]{10,40})", RegexOptions.IgnoreCase);
    private static readonly Regex Uri = new(@"^spotify:(?:user:[^:]+:)?(playlist|album|artist):([A-Za-z0-9]{10,40})$", RegexOptions.IgnoreCase);
    private static readonly Regex Liked = new(@"^spotify:(?:user:[^:]+:)?collection$|open\.spotify\.com/(?:intl-[a-z\-]+/)?collection/tracks", RegexOptions.IgnoreCase);

    public static string Store(string name, string uri) => string.IsNullOrWhiteSpace(name) ? uri : $"{name.Trim()} | {uri}";

    /// <summary>False when the text isn't something Spotify can play. The name is empty when only a link is known.</summary>
    public static bool TryParse(string? text, out string name, out string uri)
    {
        name = uri = "";
        text = (text ?? "").Trim();
        int bar = text.LastIndexOf(" | ", StringComparison.Ordinal); // the name may have one too
        string link = bar >= 0 ? text[(bar + 3)..].Trim() : text;
        if (Liked.IsMatch(link)) uri = LikedSongs;
        else if (Web.Match(link) is { Success: true } w) uri = $"spotify:{w.Groups[1].Value.ToLowerInvariant()}:{w.Groups[2].Value}";
        else if (Uri.Match(link) is { Success: true } u) uri = $"spotify:{u.Groups[1].Value.ToLowerInvariant()}:{u.Groups[2].Value}";
        else return false;
        name = bar >= 0 ? text[..bar].Trim() : uri == LikedSongs ? "Liked Songs" : "";
        return true;
    }

    /// <summary>The name to show for a stored value, or empty when nothing is chosen.</summary>
    public static string NameOf(string? stored) => !TryParse(stored, out var name, out var uri) ? ""
        : name.Length > 0 ? name : uri.StartsWith("spotify:album:", StringComparison.Ordinal) ? "Album" : uri.StartsWith("spotify:artist:", StringComparison.Ordinal) ? "Artist" : "Playlist";

    /// <summary>Spotify reports the same playlist in more than one spelling.</summary>
    public static bool Same(string? a, string? b) => TryParse(a, out _, out var x) && TryParse(b, out _, out var y) && x == y;

    /// <summary>The page on open.spotify.com, for looking up a name and cover.</summary>
    public static string WebAddress(string uri) => "https://open.spotify.com/" + uri["spotify:".Length..].Replace(':', '/');
}
