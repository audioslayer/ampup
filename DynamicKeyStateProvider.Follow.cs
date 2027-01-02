using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using AmpUp.Core.Models;
using NAudio.CoreAudioApi;

namespace AmpUp;

/// <summary>
/// The states that belong to one thing a key controls: "is this app open", "is this device muted"…
/// Stored as a prefix and a name, and filled in from the key's own action.
/// </summary>
internal static partial class DynamicKeyStateProvider
{
    public const string RoomEffectPrefix = "room_effect:";
    public const string GoveeOnPrefix = "govee_on:";
    private const string VuFillPrefix = "room_vu_fill:", MusicPrefix = "room_music_reactive:", RoomLightPrefix = "room_light:", ScreenSoundPrefix = "room_screen_sound:", FanModePrefix = "fan_mode:";
    private const string AppOpen = "app_open:", AppMuted = "app_muted:", DeviceMuted = "device_muted:", DeviceInUse = "device_in_use:",
        ProfileActive = "profile:", ObsScene = "obs_scene:", ObsMuted = "obs_muted:", StripMuted = "vm_strip_muted:", BusMuted = "vm_bus_muted:", SpotifyPlaylist = "spotify_playlist:";

    private const string PocketCasts = "pocket casts"; // its process name

    private static readonly string[] BoundPrefixes =
        { RoomEffectPrefix, GoveeOnPrefix, VuFillPrefix, MusicPrefix, RoomLightPrefix, ScreenSoundPrefix, FanModePrefix, AppOpen, AppMuted, DeviceMuted, DeviceInUse, ProfileActive, ObsScene, ObsMuted, StripMuted, BusMuted, SpotifyPlaylist };

    /// <summary>Where Spaces are looked up; tests put their own here.</summary>
    internal static Func<AppConfig?> Settings = () => App.Config;

    private static bool IsBoundSource(string source) => BoundPrefixes.Any(p => source.StartsWith(p, StringComparison.Ordinal));

    /// <summary>False when there is nothing to follow, so the key can't be on or off.</summary>
    public static bool HasSource(string? source) => !string.IsNullOrWhiteSpace(source) && !BoundPrefixes.Contains(source);

    /// <summary>What a key with this button follows, or empty when it has no on/off state (yet).</summary>
    public static string DeriveSource(ButtonConfig? button)
    {
        string about = button?.Action switch
        {
            null => "",
            "launch_exe" => ProcessOf(button.Path),
            "close_program" => Regex.Replace((button.Path ?? "").Trim(), @"\.exe$", "", RegexOptions.IgnoreCase).ToLowerInvariant(),
            "open_folder" => AppOfSpace(button.FolderName),
            "mute_device" or "mute_input_device" or "select_output" or "select_input" => button.DeviceId ?? "",
            "switch_profile" => button.ProfileName ?? "",
            "spotify_playlist" => AmpUp.Core.Services.SpotifyLink.TryParse(button.Path, out _, out var playlist) ? playlist : "",
            _ => button.Path ?? "",
        };
        string source = DeriveSourceFromAction(button?.Action, about);
        return HasSource(source) ? source : "";
    }

    /// <summary>The process a launch command ends up as, or empty when that can't be told (web links, shortcuts, files).</summary>
    internal static string ProcessOf(string? command)
    {
        command = (command ?? "").Trim();
        // Discord and the like start through an updater
        if (Regex.Match(command, @"--processStart\s+""?([^""\s]+)", RegexOptions.IgnoreCase) is { Success: true } start)
            return Path.GetFileNameWithoutExtension(start.Groups[1].Value).ToLowerInvariant();
        int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe < 0 || command.Contains("://")) return "";
        string path = command[..exe].TrimStart('"');
        string name = Path.GetFileName(path);
        if (name.Equals("Update", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        return name.ToLowerInvariant();
    }

    /// <summary>A Space named after an app it has keys for, like Spotify, follows that app.</summary>
    private static string AppOfSpace(string? space)
    {
        var folder = Settings()?.N3?.Folders?.FirstOrDefault(f => string.Equals(f.Name, space, StringComparison.OrdinalIgnoreCase));
        if (folder == null) return "";
        string name = Plain(folder.Name);
        foreach (var button in folder.Buttons)
        {
            string app = button.Action switch
            {
                "launch_exe" => ProcessOf(button.Path),
                { } a when a.StartsWith("spotify_") => "spotify",
                { } a when a.StartsWith("discord_") => "discord",
                { } a when a.StartsWith("obs_") => "obs64",
                { } a when a.StartsWith("pocketcasts_") => PocketCasts,
                { } a when a.StartsWith("chrome_") => "chrome",
                _ => "",
            };
            string plain = Plain(app).Replace("obs64", "obs");
            if (plain.Length >= 3 && name.Length >= 3 && (name.Contains(plain) || plain.Contains(name))) return app;
        }
        return "";
    }

    private static string Plain(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    // ── Reading the states ────────────────────────────────────────────

    private static readonly object _readLock = new();
    private static readonly Dictionary<string, (long Tick, bool On)> _recent = new();
    private static HashSet<string> _processes = new();
    private static long _processesTick = -1;

    private static bool? IsBoundActive(string source, ObsIntegration? obs)
    {
        string prefix = BoundPrefixes.FirstOrDefault(p => source.StartsWith(p, StringComparison.Ordinal)) ?? "", name = source[prefix.Length..];
        if (name.Length == 0) return false;
        switch (prefix)
        {
            case RoomEffectPrefix: return IsRoomEffectPlaying(name);
            case GoveeOnPrefix: return IsGoveeDeviceOn(name);
            case VuFillPrefix:
                return (System.Windows.Application.Current as App)?.MainWindowRoomView?.IsVuFillOn == true
                    && string.Equals(App.Config?.Ambience.VuFillMode.ToString(), name, StringComparison.OrdinalIgnoreCase)
                    && AreRoomLightsOn();
            case MusicPrefix:
                return (System.Windows.Application.Current as App)?.MainWindowRoomView?.IsMusicReactiveOn == true
                    && string.Equals(App.Config?.Ambience.MusicStyle.ToString(), name, StringComparison.OrdinalIgnoreCase)
                    && AreRoomLightsOn();
            case FanModePrefix: return App.Fans?.Mode == name;
            case ScreenSoundPrefix:
                return App.Config?.Ambience.ScreenSync is { Enabled: true } sync && string.Equals(sync.SoundMode.ToString(), name, StringComparison.OrdinalIgnoreCase);
            case RoomLightPrefix:
                return IsRoomEffectPlaying("__temperature__")
                    && (System.Windows.Application.Current as App)?.MainWindowRoomView is not ({ IsVuFillOn: true } or { IsMusicReactiveOn: true }) && App.Config?.Ambience.RoomTemperatureKelvin.ToString() == name;
            case SpotifyPlaylist: return App.Spotify?.CurrentTrack is { IsPlaying: true } now && AmpUp.Core.Services.SpotifyLink.Same(now.ContextUri, name);
            case AppOpen: return IsAppOpen(name);
            case AppMuted: return Recent(source, () => IsAppMuted(name));
            case DeviceMuted: return Recent(source, () => IsDeviceMuted(name));
            case DeviceInUse: return Recent(source, () => IsDeviceInUse(name));
            case ProfileActive: return string.Equals(App.Config?.ActiveProfile, name, StringComparison.OrdinalIgnoreCase);
            case ObsScene: return obs?.IsAvailable == true && string.Equals(obs.CurrentScene, name, StringComparison.OrdinalIgnoreCase);
            case ObsMuted: return obs?.IsAvailable == true && obs.TryGetMuted(name, out bool muted) && muted;
            case StripMuted: return int.TryParse(name, out int strip) && App.VoiceMeeter is { IsAvailable: true } a && a.TryGetStripMuted(strip, out bool s) && s;
            case BusMuted: return int.TryParse(name, out int bus) && App.VoiceMeeter is { IsAvailable: true } b && b.TryGetBusMuted(bus, out bool m) && m;
            default: return null;
        }
    }

    /// <summary>One refresh asks for the same state several times; ask Windows once.</summary>
    private static bool Recent(string source, Func<bool> read)
    {
        lock (_readLock)
        {
            if (_recent.TryGetValue(source, out var last) && Environment.TickCount64 - last.Tick < 250) return last.On;
            bool on = read();
            _recent[source] = (Environment.TickCount64, on);
            return on;
        }
    }

    private static bool IsAppOpen(string process)
    {
        lock (_readLock)
        {
            if (_processesTick < 0 || Environment.TickCount64 - _processesTick > 1000)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses())
                    using (p)
                        try { names.Add(p.ProcessName); } catch { } // just closed
                (_processes, _processesTick) = (names, Environment.TickCount64);
            }
            return _processes.Contains(process);
        }
    }

    /// <summary>Finds the app the same way the Mute app action does.</summary>
    private static bool IsAppMuted(string name)
    {
        using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var sessions = device.AudioSessionManager.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            try
            {
                int pid = (int)session.GetProcessID;
                if (pid == 0) continue;
                using var process = Process.GetProcessById(pid);
                if (process.ProcessName.Replace(" ", "").Contains(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) return session.SimpleAudioVolume.Mute;
            }
            catch { } // just closed
        }
        return false;
    }

    private static bool IsDeviceMuted(string id)
    {
        using var device = _enumerator.GetDevice(id);
        return device.State == DeviceState.Active && device.AudioEndpointVolume.Mute;
    }

    private static bool IsDeviceInUse(string id)
    {
        foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
        {
            if (!_enumerator.HasDefaultAudioEndpoint(flow, Role.Multimedia)) continue;
            using var device = _enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            if (device.ID == id) return true;
        }
        return false;
    }

    // ── Names ─────────────────────────────────────────────────────────

    /// <summary>What a source means, or empty if unknown.</summary>
    public static string GetSourceLabel(string? source)
    {
        if (!HasSource(source)) return "";
        foreach (var (s, l) in Sources)
            if (s == source) return l;
        string prefix = BoundPrefixes.FirstOrDefault(p => source!.StartsWith(p, StringComparison.Ordinal)) ?? "", name = source![prefix.Length..];
        string App() => name == "obs64" ? "OBS" : System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name);
        return prefix switch
        {
            RoomEffectPrefix => "This effect is playing",
            GoveeOnPrefix => "This light is on",
            FanModePrefix => "The fans are set to this",
            AppOpen => $"{App()} is open",
            AppMuted => $"{App()} is muted",
            DeviceMuted => "This device is muted",
            DeviceInUse => "This device is in use",
            ProfileActive => $"Profile {name} is active",
            ObsScene => $"Scene {name} is live",
            ObsMuted => $"{name} is muted in OBS",
            SpotifyPlaylist => "This playlist is playing",
            StripMuted or BusMuted => "It's muted in VoiceMeeter",
            _ => "",
        };
    }
}
