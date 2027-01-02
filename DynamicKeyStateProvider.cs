using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using AmpUp.Core.Services;

namespace AmpUp;

/// <summary>
/// Resolves "is this dynamic state active right now?" for Stream Controller
/// LCD keys configured with <c>DisplayKeyType.DynamicState</c>.
///
/// Supported sources:
///   mute_master       — default render endpoint is muted
///   mute_mic          — default communications capture endpoint is muted
///   obs_recording     — OBS is recording
///   obs_streaming     — OBS is streaming
///   spotify_playing   — Spotify has an active (non-paused) audio session on the default output
///   pocketcasts_playing - the same for Pocket Casts
///   discord_mic       — Discord self mute (cached from Discord RPC, polled every 2s)
///   discord_deafen / discord_ptt / discord_agc / discord_echo_cancellation / discord_noise_suppression
/// </summary>
internal static partial class DynamicKeyStateProvider
{
    private static readonly MMDeviceEnumerator _enumerator = new();
    private static readonly object _enumLock = new();

    public static bool IsActive(string source, ObsIntegration? obs, AudioMixer? mixer)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;

        try
        {
            switch (source)
            {
                case "mute_master":
                    return GetDefaultEndpointMute(DataFlow.Render, Role.Multimedia);

                case "mute_mic":
                    return GetDefaultEndpointMute(DataFlow.Capture, Role.Communications);

                case "obs_recording":
                    return obs?.IsRecording == true;

                case "obs_streaming":
                    return obs?.IsStreaming == true;

                case "obs_virtualcam":
                    return obs?.IsVirtualCamActive == true;

                case "obs_replay_buffer":
                    return obs?.IsReplayBufferActive == true;

                case "obs_record_paused":
                    return obs?.IsRecordingPaused == true;

                case "spotify_playing":
                    return IsProcessSessionActive("spotify");

                case "pocketcasts_playing":
                    return IsProcessSessionActive("Pocket Casts");

                case "discord_mic":
                    return App.DiscordRpc?.LastKnownMute == true;

                case "discord_deafen":
                    return App.DiscordRpc?.LastKnownDeafen == true;

                case "discord_ptt":
                    return App.DiscordRpc?.LastKnownPushToTalk == true;

                case "discord_agc":
                    return App.DiscordRpc?.LastKnownAutomaticGainControl == true;

                case "discord_echo_cancellation":
                    return App.DiscordRpc?.LastKnownEchoCancellation == true;

                case "discord_noise_suppression":
                    return App.DiscordRpc?.LastKnownNoiseSuppression == true;

                case "room_screen_sync":
                    return App.Config?.Ambience.ScreenSync.Enabled == true;

                case "room_screen_sound":
                    return App.Config?.Ambience.ScreenSync is { Enabled: true, SoundMode: not AmpUp.Core.Models.ScreenSoundMode.Off };

                case "room_vu_fill":
                    return (System.Windows.Application.Current as App)?.MainWindowRoomView?.IsVuFillOn == true;

                case "room_music_reactive":
                    return (System.Windows.Application.Current as App)?.MainWindowRoomView?.IsMusicReactiveOn == true;

                case "room_game_mode":
                    return App.Config?.Ambience.GameModeEnabled == true;

                case "corsair_on":
                    return App.Config?.Corsair.Enabled == true;

                case "room_lights_on":
                    // Any Govee device currently powered on, or Corsair
                    // active in a non-off mode, counts as "lights on".
                    return AreRoomLightsOn();

                default:
                    return IsBoundActive(source, obs) == true;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// For a DynamicState key, fill in (or refresh) a source that follows the bound button:
    /// empty sources are derived from the action, and per-effect / per-light sources are
    /// re-derived so they always name the effect or light the key currently controls.
    /// Sources the user picked by hand are left alone.
    /// </summary>
    public static void SyncBoundSource(AmpUp.Core.Models.StreamControllerDisplayKeyConfig key, AmpUp.Core.Models.ButtonConfig? button)
    {
        if (key.DisplayType != AmpUp.Core.Models.DisplayKeyType.DynamicState) return;
        string current = key.DynamicStateSource ?? "";
        if (button == null) return;
        // A plain "VU Fill" key that got one mode has to follow that mode from now on
        bool plainMode = current is "room_vu_fill" or "room_music_reactive" or "room_screen_sound" && current == button.Action;
        if (current.Length > 0 && !IsBoundSource(current) && !plainMode) return;
        string derived = DeriveSource(button);
        if (derived != current)
            key.DynamicStateSource = derived;
    }

    /// <summary>The effect is the room's current effect and nothing else has the lights
    /// (Screen Sync, the Amp Up knob mirror) and they're on.</summary>
    private static bool IsRoomEffectPlaying(string effect)
    {
        var amb = App.Config?.Ambience;
        if (amb == null || string.IsNullOrWhiteSpace(effect)) return false;
        if (amb.ScreenSync.Enabled || amb.LinkToLights) return false;
        return string.Equals(amb.RoomEffect, effect, StringComparison.OrdinalIgnoreCase) && AreRoomLightsOn();
    }

    private static bool IsGoveeDeviceOn(string target)
    {
        var devices = App.Config?.Ambience.GoveeDevices;
        if (devices == null || string.IsNullOrWhiteSpace(target)) return false;
        var dev = target.StartsWith("cloud:", StringComparison.OrdinalIgnoreCase)
            ? devices.FirstOrDefault(d => string.Equals(d.DeviceId, target.Substring(6), StringComparison.OrdinalIgnoreCase))
            : devices.FirstOrDefault(d => string.Equals(d.Ip, target, StringComparison.OrdinalIgnoreCase));
        return dev?.PoweredOn == true;
    }

    private static bool GetDefaultEndpointMute(DataFlow flow, Role role)
    {
        try
        {
            MMDevice? dev;
            lock (_enumLock)
                dev = _enumerator.GetDefaultAudioEndpoint(flow, role);
            if (dev == null) return false;
            bool muted = dev.AudioEndpointVolume.Mute;
            dev.Dispose();
            return muted;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True when any WASAPI session on the default render endpoint whose process name
    /// contains <paramref name="processNameFragment"/> reports <c>AudioSessionStateActive</c>
    /// (i.e. producing audio right now — not paused or inactive).
    /// </summary>
    private static bool IsProcessSessionActive(string processNameFragment)
    {
        try
        {
            MMDevice? device;
            lock (_enumLock)
                device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (device == null) return false;
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var s = sessions[i];
                    try
                    {
                        if (s.State != AudioSessionState.AudioSessionStateActive) continue;
                        var pid = (int)s.GetProcessID;
                        if (pid == 0) continue;
                        using var process = Process.GetProcessById(pid);
                        var procName = process.ProcessName;
                        if (procName.Contains(processNameFragment, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>Labels for the editor UI. Keep order stable.</summary>
    public static readonly (string Source, string Label)[] Sources =
    {
        ("mute_master",     "Speakers are muted"),
        ("mute_mic",        "Mic is muted"),
        ("obs_recording",   "OBS is recording"),
        ("obs_streaming",   "OBS is streaming"),
        ("obs_virtualcam",  "OBS virtual camera is on"),
        ("obs_replay_buffer", "OBS replay buffer is on"),
        ("obs_record_paused", "OBS recording is paused"),
        ("spotify_playing", "Spotify is playing"),
        ("pocketcasts_playing", "Pocket Casts is playing"),
        ("discord_mic",     "Discord mic is muted"),
        ("discord_deafen",  "Discord is deafened"),
        ("discord_ptt",     "Discord push to talk is on"),
        ("discord_agc",     "Discord auto gain control is on"),
        ("discord_echo_cancellation", "Discord echo cancellation is on"),
        ("discord_noise_suppression", "Discord noise suppression is on"),
        ("room_lights_on",  "Room lights are on"),
        ("room_screen_sync", "Screen Sync is on"),
        ("room_screen_sound", "Screen Sync with sound is on"),
        ("room_vu_fill",    "VU Fill is on"),
        ("room_music_reactive", "Music Reactive is on"),
        ("room_game_mode",  "Game Mode is on"),
        ("corsair_on",      "Corsair lights are on"),
    };

    /// <summary>
    /// Auto-derive the dynamic state source that matches a bound button action.
    /// Returns empty string if the action has no meaningful on/off state to track.
    /// </summary>
    public static string DeriveSourceFromAction(string? action, string? path = null)
    {
        if (string.IsNullOrWhiteSpace(action)) return "";
        switch (action)
        {
            case "room_effect":
                return RoomEffectPrefix + (path ?? "").Trim();
            case "govee_toggle":
                return GoveeOnPrefix + (path ?? "").Trim();
            case "launch_exe":
            case "close_program":
            case "open_folder":
                return AppOpen + (path ?? "").Trim();
            case "mute_program":
                return AppMuted + (path ?? "").Trim();
            case "mute_device":
            case "mute_input_device":
                return DeviceMuted + (path ?? "").Trim();
            case "select_output":
            case "select_input":
                return DeviceInUse + (path ?? "").Trim();
            case "switch_profile":
                return ProfileActive + (path ?? "").Trim();
            case "obs_scene":
                return ObsScene + (path ?? "").Trim();
            case "obs_mute":
                return ObsMuted + (path ?? "").Trim();
            case "vm_mute_strip":
                return StripMuted + (path ?? "").Trim();
            case "vm_mute_bus":
                return BusMuted + (path ?? "").Trim();
            case "corsair_toggle":
                return "corsair_on";
            case "mute_master":
                return "mute_master";
            case "mute_mic":
                return "mute_mic";
            case "discord_toggle_mute":
            case "discord_mute_on":
            case "discord_mute_off":
                return "discord_mic";
            case "discord_toggle_deafen":
            case "discord_deafen_on":
            case "discord_deafen_off":
                return "discord_deafen";
            case "discord_toggle_ptt":
                return "discord_ptt";
            case "discord_toggle_agc":
                return "discord_agc";
            case "discord_toggle_echo_cancellation":
                return "discord_echo_cancellation";
            case "discord_toggle_noise_suppression":
                return "discord_noise_suppression";
            case "obs_record":
                return "obs_recording";
            case "obs_stream":
                return "obs_streaming";
            case "obs_virtualcam":
                return "obs_virtualcam";
            case "obs_replay_buffer":
            case "obs_replay_save":
                return "obs_replay_buffer";
            case "obs_record_pause":
                return "obs_record_paused";
            case "spotify_playlist":
                return SpotifyPlaylist + (path ?? "").Trim();
            case "spotify_play_pause":
            case "spotify_next":
            case "spotify_prev":
            case "spotify_shuffle":
            case "spotify_like":
                return "spotify_playing";
            case "pocketcasts_open":
                return AppOpen + PocketCasts;
            case "pocketcasts_play_pause":
            case "pocketcasts_skip_back":
            case "pocketcasts_skip_forward":
                return "pocketcasts_playing";
            case "room_vu_fill":
                return string.IsNullOrWhiteSpace(path) ? action : VuFillPrefix + path.Trim();
            case "room_music_reactive":
                return string.IsNullOrWhiteSpace(path) ? action : MusicPrefix + path.Trim();
            case "room_screen_sound":
                return string.IsNullOrWhiteSpace(path) ? action : ScreenSoundPrefix + path.Trim();
            case "room_light":
                return RoomLightPrefix + AmpUp.Services.RoomKeyChoices.KelvinOf(path);
            case "fan_mode":
                return FanModePrefix + AmpUp.Services.FanKnobs.ModeOf(path);
            case "room_screen_sync":
            case "room_game_mode":
                return action;
            case "room_toggle":
            case "govee_white_toggle":
            case "govee_color":
            case "govee_scene":
            case "group_toggle":
                return "room_lights_on";
            default:
                return "";
        }
    }

    /// <summary>
    /// Help text listing the actions a Dynamic key can follow, one line per group
    /// ("Discord: Toggle Mute, ..."). Built from <see cref="DeriveSourceFromAction"/> so it stays right.
    /// </summary>
    public static string BuildTrackableActionsHelp(IEnumerable<(string Display, string Value)> actions)
    {
        var lines = actions
            .Where(a => DeriveSourceFromAction(a.Value).Length > 0)
            .Select(a => a.Display.Split(": ", 2))
            .GroupBy(p => p.Length == 2 ? p[0] : "", p => p[^1])
            .Select(g => (g.Key.Length > 0 ? g.Key + ": " : "") + string.Join(", ", g));
        return string.Join("\n", lines);
    }

    /// <summary>True when a light that room effects can reach is on. Unlike <see cref="AreRoomLightsOn"/> this leaves
    /// out lights kept away from the room effects, and Corsair when there is none.</summary>
    internal static bool IsRoomLit(bool hasCorsair)
    {
        var cfg = App.Config;
        if (cfg == null) return false;
        var govee = cfg.Ambience.GoveeDevices.Where(d => d.SyncWithAmpUp).ToList();
        var ha = SyncedHaLights(cfg).ToList();
        if (govee.Count == 0 && ha.Count == 0 && !hasCorsair) return true; // nothing that could be switched on
        return govee.Any(d => d.PoweredOn) || ha.Any(l => l.PoweredOn)
            || (hasCorsair && cfg.Corsair.Enabled && !string.Equals(cfg.Corsair.LightSyncMode, "off", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Home Assistant lights that take part in room effects.</summary>
    private static IEnumerable<HALightConfig> SyncedHaLights(AppConfig cfg) =>
        cfg.HomeAssistant.Enabled ? (cfg.Ambience.HomeAssistantLights ?? new()).Where(l => l.Enabled && l.SyncWithAmpUp) : Enumerable.Empty<HALightConfig>();

    /// <summary>True when any room light (Govee LAN/Cloud, Home Assistant or Corsair)
    /// is currently in a powered-on state.</summary>
    internal static bool AreRoomLightsOn()
    {
        var app = System.Windows.Application.Current as App;
        if (app == null) return false;
        try
        {
            var cfg = App.Config;
            if (cfg != null)
            {
                // Any Govee device reporting PoweredOn?
                foreach (var dev in cfg.Ambience.GoveeDevices)
                    if (dev.PoweredOn) return true;
                if (SyncedHaLights(cfg).Any(l => l.PoweredOn)) return true;
                // The Turn Up can be the only light the room effects have
                if (cfg.Ambience.SyncRoomToTurnUp && cfg.Ambience.GoveeDevices.Count == 0 && !SyncedHaLights(cfg).Any()) return true;

                // So can a Logitech mouse or keyboard
                if (cfg.Logitech.Enabled && cfg.Ambience.GoveeDevices.Count == 0 && !SyncedHaLights(cfg).Any()
                    && cfg.Logitech.Devices.Any(d => d.SyncWithAmpUp && d.PoweredOn)) return true;

                if (cfg.Fiio.Enabled && cfg.Ambience.GoveeDevices.Count == 0 && !SyncedHaLights(cfg).Any()
                    && cfg.Fiio.SyncWithAmpUp && cfg.Fiio.PoweredOn) return true;

                if (cfg.PcLights.Enabled && cfg.Ambience.GoveeDevices.Count == 0 && !SyncedHaLights(cfg).Any()
                    && (cfg.PcLights.Ram is { SyncWithAmpUp: true, PoweredOn: true } || cfg.PcLights.Board is { SyncWithAmpUp: true, PoweredOn: true })) return true;

                // Enabled Corsair lighting counts as "on" even in static mode
                // (e.g. forced white). Only explicit "off" should read false.
                if (cfg.Corsair.Enabled
                    && !string.Equals(cfg.Corsair.LightSyncMode, "off", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }
}
