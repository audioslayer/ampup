using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using SpotifyAPI.Web;

namespace AmpUp.Core.Services;

/// <param name="Songs">Null when Spotify didn't say.</param>
public sealed record SpotifyPlaylist(string Name, string Uri, string CoverUrl, int? Songs, string Owner);

public enum SpotifyPlayResult { Playing, Paused, NotConnected, NoDevice, NeedsPremium, Failed, Busy }

/// <summary>Playlists: the list to choose from, and playing one.</summary>
public sealed partial class SpotifyIntegration
{
    private const int MaxPlaylists = 1000;
    private readonly SemaphoreSlim _playing = new(1, 1);
    private string _userId = "";

    /// <summary>The user's own and followed playlists, in Spotify's order. Throws when Spotify can't be reached.</summary>
    public async Task<List<SpotifyPlaylist>> GetPlaylistsAsync(CancellationToken ct = default)
    {
        var all = new List<SpotifyPlaylist>();
        for (int offset = 0; offset < MaxPlaylists; offset += 50)
        {
            var (page, more) = ReadPlaylists(await GetJsonAsync($"https://api.spotify.com/v1/me/playlists?limit=50&offset={offset}", ct));
            all.AddRange(page);
            if (!more) break;
        }
        return all.GroupBy(p => p.Uri).Select(g => g.First()).ToList();
    }

    /// <summary>One page of the answer. Entries can be null, and the song count has moved from "tracks" to "items".</summary>
    internal static (List<SpotifyPlaylist> Page, bool More) ReadPlaylists(string json)
    {
        var root = JObject.Parse(json);
        var page = new List<SpotifyPlaylist>();
        foreach (var entry in (root["items"] as JArray ?? new JArray()).OfType<JObject>())
        {
            string uri = (string?)entry["uri"] ?? "", name = ((string?)entry["name"] ?? "").Trim();
            if (!SpotifyLink.TryParse(uri, out _, out uri)) continue;
            page.Add(new SpotifyPlaylist(name.Length > 0 ? name : "Untitled playlist", uri, PickCover(entry["images"] as JArray),
                (int?)((entry["tracks"] as JObject)?["total"] ?? (entry["items"] as JObject)?["total"]),
                (string?)(entry["owner"] as JObject)?["display_name"] ?? ""));
        }
        return (page, root["next"] is { Type: JTokenType.String });
    }

    /// <summary>The smallest picture that is still sharp on a key and in the list; own covers come without a size.</summary>
    private static string PickCover(JArray? images)
    {
        var known = (images ?? new JArray()).OfType<JObject>().Select(i => (Url: (string?)i["url"] ?? "", Width: (int?)i["width"] ?? 0)).Where(i => i.Url.Length > 0).ToList();
        var big = known.Where(i => i.Width >= 200).OrderBy(i => i.Width).ToList();
        return big.Count > 0 ? big[0].Url : known.Count > 0 ? known[0].Url : "";
    }

    private async Task<string> GetJsonAsync(string url, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken);
            using var response = await Http.SendAsync(request, ct);
            string body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return body;
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) throw new HttpRequestException($"Spotify answered {(int)response.StatusCode}", null, response.StatusCode);
            await PollOnceAsync(ct); // renews the login
        }
    }

    /// <summary>Name and cover behind a pasted link. Needs no login and also knows Spotify's own playlists. Null when there is no such page.</summary>
    public static async Task<SpotifyPlaylist?> LookUpAsync(string uri, CancellationToken ct = default)
    {
        if (uri == SpotifyLink.LikedSongs) return new SpotifyPlaylist("Liked Songs", uri, "", null, "");
        try
        {
            using var response = await Http.GetAsync("https://open.spotify.com/oembed?url=" + System.Uri.EscapeDataString(SpotifyLink.WebAddress(uri)), ct);
            if (!response.IsSuccessStatusCode) return null;
            var root = JObject.Parse(await response.Content.ReadAsStringAsync(ct));
            string name = ((string?)root["title"] ?? "").Trim();
            return name.Length == 0 ? null : new SpotifyPlaylist(name, uri, (string?)root["thumbnail_url"] ?? "", null, "");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Newtonsoft.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Plays a playlist. When it's the one that is on already, it pauses or goes on instead.
    /// Without an active player this PC's Spotify is used, and <paramref name="startSpotify"/> opens it when it's closed.
    /// </summary>
    public async Task<SpotifyPlayResult> PlayContextAsync(string uri, Func<bool>? startSpotify = null)
    {
        if (_client is not { } client) return SpotifyPlayResult.NotConnected;
        if (!await _playing.WaitAsync(0)) return SpotifyPlayResult.Busy; // still busy with the last press
        try
        {
            if (SpotifyLink.Same(CurrentTrack?.ContextUri, uri))
            {
                bool pause = CurrentTrack!.IsPlaying;
                try
                {
                    if (pause) await client.Player.PausePlayback();
                    else await client.Player.ResumePlayback();
                    return pause ? SpotifyPlayResult.Paused : SpotifyPlayResult.Playing;
                }
                catch (APIException ex) when (!IsPremiumError(ex)) { } // changed in the Spotify app since; start it below
            }

            string context = uri == SpotifyLink.LikedSongs && _userId.Length > 0 ? $"spotify:user:{_userId}:collection" : uri;
            try
            {
                await client.Player.ResumePlayback(new PlayerResumePlaybackRequest { ContextUri = context });
                return SpotifyPlayResult.Playing;
            }
            catch (APIException ex) when (ex.Response?.StatusCode == HttpStatusCode.NotFound) { } // nothing is active

            string? device = PickDevice(await DevicesAsync(client), Environment.MachineName);
            if (device == null && startSpotify?.Invoke() == true)
                for (int i = 0; i < 15 && device == null; i++)
                {
                    await Task.Delay(1000);
                    device = PickDevice(await DevicesAsync(client), Environment.MachineName);
                }
            if (device == null) return SpotifyPlayResult.NoDevice;
            await client.Player.ResumePlayback(new PlayerResumePlaybackRequest { ContextUri = context, DeviceId = device });
            return SpotifyPlayResult.Playing;
        }
        catch (APIException ex) when (IsPremiumError(ex)) { return SpotifyPlayResult.NeedsPremium; }
        catch (Exception ex)
        {
            Logger.Log($"Spotify play playlist failed: {ex.Message}");
            return SpotifyPlayResult.Failed;
        }
        finally
        {
            _playing.Release();
            _ = Task.Run(async () => { await Task.Delay(350); try { await PollOnceAsync(default); } catch { } });
        }
    }

    private static bool IsPremiumError(APIException ex) => ex.Response?.StatusCode == HttpStatusCode.Forbidden
        && (ex.Message.Contains("premium", StringComparison.OrdinalIgnoreCase) || ex.Response.Body?.ToString()?.Contains("PREMIUM_REQUIRED", StringComparison.Ordinal) == true);

    private static async Task<List<(string Id, string Name, string Type)>> DevicesAsync(SpotifyClient client)
        => ((await client.Player.GetAvailableDevices()).Devices ?? new()).Where(d => !d.IsRestricted && !string.IsNullOrEmpty(d.Id)).Select(d => (d.Id, d.Name ?? "", d.Type ?? "")).ToList();

    /// <summary>This PC, else another computer. Never a phone or a speaker: it would start in some other room.</summary>
    internal static string? PickDevice(List<(string Id, string Name, string Type)> devices, string thisPc)
    {
        var computers = devices.Where(d => d.Type.Equals("Computer", StringComparison.OrdinalIgnoreCase)).ToList();
        var here = computers.Where(d => d.Name.Equals(thisPc, StringComparison.OrdinalIgnoreCase)).ToList();
        return here.Count > 0 ? here[0].Id : computers.Count > 0 ? computers[0].Id : null;
    }
}
