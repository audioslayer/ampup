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
///   discord_mic       — Discord self mute (cached from Discord RPC, polled every 2s)
///   discord_deafen / discord_ptt / discord_agc / discord_echo_cancellation / discord_noise_suppression
/// </summary>
internal static class DynamicKeyStateProvider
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
                    if (source.StartsWith(RoomEffectPrefix, StringComparison.Ordinal))
                        return IsRoomEffectPlaying(source.Substring(RoomEffectPrefix.Length));
                    if (source.StartsWith(GoveeOnPrefix, StringComparison.Ordinal))
                        return IsGoveeDeviceOn(source.Substring(GoveeOnPrefix.Length));
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }

    // Sources tied to what the key itself controls: "room_effect:<effect>" and
    // "govee_on:<ip or cloud:deviceId>". They're filled from the bound button at render
    // time (SyncBoundSource), so changing a key's effect or light keeps its glow right.
    public const string RoomEffectPrefix = "room_effect:";
    public const string GoveeOnPrefix = "govee_on:";

    private static bool IsBoundSource(string source) =>
        source.StartsWith(RoomEffectPrefix, StringComparison.Ordinal)
        || source.StartsWith(GoveeOnPrefix, StringComparison.Ordinal);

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
        if (current.Length > 0 && !IsBoundSource(current)) return;
        string derived = DeriveSourceFromAction(button?.Action, button?.Path);
        if (!string.IsNullOrWhiteSpace(derived) && derived != current)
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
        ("mute_master",     "Master Muted"),
        ("mute_mic",        "Mic Muted"),
        ("obs_recording",   "OBS Recording"),
        ("obs_streaming",   "OBS Streaming"),
        ("obs_virtualcam",  "OBS Virtual Camera On"),
        ("obs_replay_buffer", "OBS Replay Buffer On"),
        ("obs_record_paused", "OBS Recording Paused"),
        ("spotify_playing", "Spotify Playing"),
        ("discord_mic",     "Discord Mic Muted"),
        ("discord_deafen",  "Discord Deafened"),
        ("discord_ptt",     "Discord Push to Talk On"),
        ("discord_agc",     "Discord Auto Gain Control On"),
        ("discord_echo_cancellation", "Discord Echo Cancellation On"),
        ("discord_noise_suppression", "Discord Noise Suppression On"),
        ("room_lights_on",  "Room Lights On"),
        ("room_screen_sync", "Screen Sync On"),
        ("room_vu_fill",    "VU Fill On"),
        ("room_music_reactive", "Music Reactive On"),
        ("room_game_mode",  "Game Mode On"),
        ("corsair_on",      "Corsair Lighting On"),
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
            case "spotify_play_pause":
            case "spotify_next":
            case "spotify_prev":
            case "spotify_shuffle":
            case "spotify_like":
                return "spotify_playing";
            case "room_screen_sync":
            case "room_vu_fill":
            case "room_music_reactive":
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

    /// <summary>Human label for a source key, or empty string if unknown.</summary>
    public static string GetSourceLabel(string source)
    {
        foreach (var (s, l) in Sources)
            if (s == source) return l;
        if (source != null && source.StartsWith(RoomEffectPrefix, StringComparison.Ordinal)) return "This Effect Playing";
        if (source != null && source.StartsWith(GoveeOnPrefix, StringComparison.Ordinal)) return "This Light On";
        return "";
    }

    /// <summary>True when any room light (Govee LAN/Cloud or Corsair)
    /// is currently in a powered-on state.</summary>
    private static bool AreRoomLightsOn()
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
