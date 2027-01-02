using System;
using System.Collections.Generic;
using AmpUp.Core.Models;

namespace AmpUp.Services;

/// <summary>
/// Catalogue of pre-built N3 Space layouts. Each template is a factory —
/// click "Add to Spaces" in Buttons → Space Templates and the UI calls
/// Build() to materialize a fresh ButtonFolderConfig into the user's
/// config. Templates are data-only, don't ship their own icons beyond
/// what's already in Icons/.
/// </summary>
public static class SpaceTemplates
{
    // Matches StreamControllerDisplayKeyBase + keys-per-page in the UI.
    private const int KeyBase = 100;
    private const int KeysPerPage = 6;

    public record Template(
        string Name,
        string Description,
        string AccentHex,
        string CardIconKind,
        Func<ButtonFolderConfig> Build);

    public static readonly IReadOnlyList<Template> All = new[]
    {
        new Template("Lighting",      "Lighting hub: Screen Sync, VU Fill, Music Reactive and Game Mode toggles with live on/off, lights on/off, and an Effects key.",
            "#448AFF", "fx_alllights", BuildLighting),
        new Template("Room Effects",  "The ten best room effects, plus every light on in cool or warm white.",
            "#69F0AE", "fx_effects", BuildRoomEffects),
        new Template("Room Music",    "Twelve ways to make the room move to music. The one that plays glows.",
            "#FF3C82", "fx_groove", BuildRoomMusic),
        new Template("Fans",          "Corsair fans: knobs for their speed, keys for quiet, balanced and full, and live speed and coolant. Needs an iCUE LINK hub or a Commander CORE XT.",
            "#4DD0E1", "fx_fans", BuildFans),
        new Template("Media",         "Prev / Play-Pause / Next, mute master + mic, screenshot.",
            "#448AFF", "", BuildMedia),
        new Template("Discord Quick", "System mic mute + Discord shortcuts (Mute, Deafen, Quick Switcher).",
            "#7289DA", "", BuildDiscord),
        new Template("System",        "Lock, Sleep, Restart, Screenshot, Task Manager, Explorer.",
            "#FF5252", "neon_lock", BuildSystem),
        new Template("Apps",          "6 common app launchers — Chrome, Spotify, Discord, OBS, Terminal, Explorer.",
            "#FFD740", "neon_folder", BuildApps),
        new Template("Audio Profiles", "Cycle output / input devices, mute master / mic, switch AmpUp profile.",
            "#E040FB", "neon_mixer", BuildAudioProfiles),
        new Template("Spotify",       "Spotify transport + launch / mute / shuffle.",
            "#1DB954", "", BuildSpotify),
        new Template("SignalRGB",     "Installed SignalRGB effects, cycle all, blackout, and restore.",
            "#FF9E55", "", BuildSignalRgb),
    };

    // ── Builders ────────────────────────────────────────────────────────

    /// <summary>Lighting hub. Mode keys are DynamicState keys, bright with a glow while the
    /// mode is on and dimmed while it's off. The Effects key opens the "Room Effects"
    /// template Space, so effects sit one level deeper.</summary>
    private static ButtonFolderConfig BuildLighting()
    {
        (string Title, string Accent, string Icon, string Action, string Source)[] keys =
        {
            ("Screen Sync", "#448AFF", "fx_screensync",  "room_screen_sync",    "room_screen_sync"),
            ("VU Fill",     "#FF4081", "fx_mirroreq",    "room_vu_fill",        "room_vu_fill"),
            ("Music",       "#FFB800", "fx_groove",      "room_music_reactive", "room_music_reactive"),
            ("Game Mode",   "#FF6B35", "fx_gamemode",    "room_game_mode",      "room_game_mode"),
            ("Lights",      "#69F0AE", "fx_alllights",   "room_toggle",         "room_lights_on"),
            ("Effects",     "#E040FB", "fx_effects",     "open_folder",         ""),
        };
        var folder = new ButtonFolderConfig { Name = "Lighting", PageCount = 1, BackKeyEnabled = false };
        for (int i = 0; i < keys.Length; i++)
        {
            var (title, accent, icon, action, source) = keys[i];
            var key = DisplayKey(i, title, accent, icon);
            if (source.Length > 0)
            {
                key.DisplayType = DisplayKeyType.DynamicState;
                key.DynamicStateSource = source;
                key.DynamicStateGlowColor = accent;
            }
            folder.DisplayKeys.Add(key);
            var btn = Btn(KeyBase + i, action, "");
            if (action == "open_folder") btn.FolderName = "Room Effects";
            folder.Buttons.Add(btn);
        }
        // While this Space is open the knobs are effect, brightness and speed
        folder.EncoderContexts.Add(new N3EncoderContextConfig
        {
            Page = -1,
            Knobs = RoomKnobSet(),
        });
        return folder;
    }

    private static List<KnobConfig> RoomKnobSet() => new()
    {
        new() { Idx = 0, Label = "Room effect", Target = RoomKnobs.Effect },
        new() { Idx = 1, Label = "Room Brightness", Target = "room_lights", Curve = ResponseCurve.Logarithmic },
        new() { Idx = 2, Label = "Effect speed", Target = RoomKnobs.Speed },
    };

    /// <summary>The ten best room effects, and two keys that switch every light on in plain white.</summary>
    internal static ButtonFolderConfig BuildRoomEffects() => RoomSpace("Room Effects", new[]
    {
        ("Synthwave",   "#FF2D95", "room_effect", "Synthwave",  "fx_synthwave"),
        ("Hologram",    "#B16CFF", "room_effect", "Hologram",   "fx_hologram"),
        ("Glow Tide",   "#00E5D0", "room_effect", "GlowTide",   "fx_glowtide"),
        ("Ink Drop",    "#FF3D7A", "room_effect", "InkDrop",    "fx_inkdrop"),
        ("Molten Gold", "#FFB428", "room_effect", "MoltenGold", "fx_moltengold"),
        ("Cool White",  "#96DCFF", "room_light",  "6500",       "fx_coolwhite"),
        ("Storm",       "#5C7CFF", "room_effect", "StormFront", "fx_stormfront"),
        ("Neon City",   "#00DCFF", "room_effect", "NeonCity",   "fx_neoncity"),
        ("Fusion Core", "#2E9BFF", "room_effect", "FusionCore", "fx_fusioncore"),
        ("Aurora",      "#69F0AE", "room_effect", "Aurora",     "fx_aurora"),
        ("Ocean",       "#29B6F6", "room_effect", "Ocean",      "fx_ocean"),
        ("Warm White",  "#FFAA46", "room_light",  "2700",       "fx_warmwhite"),
    });

    /// <summary>One key per way the room can move to music. The one that plays glows; press it again to stop.</summary>
    internal static ButtonFolderConfig BuildRoomMusic() => RoomSpace("Room Music", new[]
    {
        ("Color Drop",  "#FF3C82", "room_music_reactive", "ColorDrop", "fx_colordrop"),
        ("Comets",      "#FF7A3C", "room_music_reactive", "Comets",    "fx_musiccomets"),
        ("Energy",      "#FFB41E", "room_music_reactive", "Energy",    "fx_musicenergy"),
        ("Sound River", "#00C8FF", "room_vu_fill",        "River",     "fx_soundriver"),
        ("Beat Pads",   "#7846FF", "room_vu_fill",        "Pads",      "fx_beatpads"),
        ("Ripples",     "#00E6FF", "room_vu_fill",        "Ripples",   "fx_ripples"),
        ("Ping Pong",   "#00D2FF", "room_music_reactive", "PingPong",  "fx_musicpingpong"),
        ("Bass Flash",  "#FF2878", "room_music_reactive", "BassFlash", "fx_bassflash"),
        ("Groove",      "#B43CFF", "room_music_reactive", "Groove",    "fx_groove"),
        ("Head-On",     "#FF1E50", "room_vu_fill",        "HeadOn",    "fx_headon"),
        ("Beat Rain",   "#5082FF", "room_vu_fill",        "Rainfall",  "fx_beatrain"),
        ("Mirror EQ",   "#8C46FF", "room_vu_fill",        "Split",     "fx_mirroreq"),
    });

    /// <summary>Keys for the room lights: neon pictures that glow while what they do is on.</summary>
    private static ButtonFolderConfig RoomSpace(string name, (string Title, string Accent, string Action, string Path, string Icon)[] keys)
    {
        var folder = new ButtonFolderConfig { Name = name, PageCount = (int)Math.Ceiling(keys.Length / (double)KeysPerPage), BackKeyEnabled = false };
        for (int i = 0; i < keys.Length; i++)
        {
            var (title, accent, action, path, icon) = keys[i];
            var key = DisplayKey(i, title, accent, icon);
            var button = Btn(KeyBase + i, action, path);
            key.DisplayType = DisplayKeyType.DynamicState;
            key.DynamicStateSource = DynamicKeyStateProvider.DeriveSource(button);
            key.DynamicStateInactiveBrightness = 100;
            key.DynamicStateGlowColor = accent;
            folder.DisplayKeys.Add(key);
            folder.Buttons.Add(button);
        }
        // While this Space is open the knobs are effect, brightness and speed
        folder.EncoderContexts.Add(new N3EncoderContextConfig
        {
            Page = -1,
            Knobs = RoomKnobSet(),
        });
        return folder;
    }

    private static ButtonFolderConfig BuildFans()
    {
        var (link, commander) = AmpUp.Core.Services.CorsairFans.Plugged();
        return BuildFans(link, commander);
    }

    /// <summary>Four fan modes, the one in use glows, and two live lines. The knobs set the speeds.</summary>
    internal static ButtonFolderConfig BuildFans(bool link, bool commander)
    {
        (string Title, string Accent, string Mode, string Icon)[] modes =
        {
            ("Auto", "#69F0AE", "auto", "fx_fanauto"), ("Quiet", "#5C9CFF", "quiet", "fx_fanquiet"), ("Balanced", "#4DD0E1", "balanced", "fx_fanbalanced"), ("Full", "#FF5A3C", "full", "fx_fanfull"),
        };
        var folder = new ButtonFolderConfig { Name = "Fans", PageCount = 1, BackKeyEnabled = false };
        for (int i = 0; i < 6; i++)
        {
            StreamControllerDisplayKeyConfig key;
            var button = Btn(KeyBase + i, "none", "");
            if (i < modes.Length)
            {
                var (title, accent, mode, icon) = modes[i];
                button = Btn(KeyBase + i, "fan_mode", mode);
                key = DisplayKey(i, title, accent, icon);
                key.DisplayType = DisplayKeyType.DynamicState;
                key.DynamicStateSource = DynamicKeyStateProvider.DeriveSource(button);
                key.DynamicStateInactiveBrightness = 100;
                key.DynamicStateGlowColor = accent;
            }
            else
            {
                string accent = i == 4 ? "#4DD0E1" : "#FF9F43";
                key = DisplayKey(i, "", accent, "");
                key.DisplayType = DisplayKeyType.HardwareMonitor;
                key.HardwareMetricSource = i == 5 && link ? FanKnobs.Coolant : i == 5 ? "gpu_temp" : FanKnobs.FanRpm;
                key.HardwareMetricLayout = HardwareMetricLayout.Graph;
                key.HardwareMetricLabelSize = 9;
                key.TextColor = accent;
                if (i == 4 && link)
                {
                    key.HardwareSecondSource = FanKnobs.PumpRpm;
                    key.HardwareView = 1; // fans on their own; a press shows the pump, another one both
                    button.Action = "hardware_view";
                }
            }
            folder.DisplayKeys.Add(key);
            folder.Buttons.Add(button);
        }
        string[] targets = link && commander ? new[] { "corsair_link_fans", "corsair_commander_fans", "corsair_pump_fan" }
            : link ? new[] { "corsair_case_fan", "corsair_pump_fan" } : new[] { "corsair_case_fan" };
        folder.EncoderContexts.Add(new N3EncoderContextConfig
        {
            Page = -1,
            Knobs = targets.Select((t, i) => new KnobConfig { Idx = i, Label = FanKnobs.Find(t)!.Name, Target = t }).ToList(),
        });
        return folder;
    }

    private static ButtonFolderConfig BuildMedia()
    {
        return SinglePage("Media", new[]
        {
            ("Prev",        "#448AFF", "",        "media_prev",       ""),
            ("Play/Pause",  "#448AFF", "",   "media_play_pause", ""),
            ("Next",        "#448AFF", "",        "media_next",       ""),
            ("Mute",        "#FF5252", "neon_volume_mute",     "mute_master",      ""),
            ("Mic Mute",    "#FFD740", "",    "mute_mic",         ""),
            ("Screenshot",  "#69F0AE", "neon_screenshot",      "screenshot",       ""),
        });
    }

    private static ButtonFolderConfig BuildDiscord()
    {
        return SinglePage("Discord", new[]
        {
            ("Open",        "#7289DA", "",     "launch_exe",   ""), // user fills path
            ("Discord Mute","#FF5252", "neon_discord_mute",    "macro",        ""), // macroKeys set below
            ("Deafen",      "#FFD740", "","macro",        ""),
            ("Mic Mute",    "#FFD740", "",    "mute_mic",     ""),
            ("Quick Search","#00ACC1", "neon_search",          "macro",        ""),
            ("Close",       "#FF5252", "",     "close_program","discord"),
        }, configure: btns =>
        {
            // Discord in-app shortcuts — users can change Discord's keybind
            // to match. These are Discord's defaults.
            btns[1].MacroKeys = "ctrl+shift+m";  // Toggle mute
            btns[2].MacroKeys = "ctrl+shift+d";  // Toggle deafen
            btns[4].MacroKeys = "ctrl+k";        // Quick switcher
        });
    }

    private static ButtonFolderConfig BuildSystem()
    {
        return SinglePage("System", new[]
        {
            ("Lock",        "#448AFF", "neon_lock",        "power_lock",    ""),
            ("Sleep",       "#7C4DFF", "neon_sleep",       "power_sleep",   ""),
            ("Restart",     "#FF5252", "neon_restart",     "power_restart", ""),
            ("Screenshot",  "#69F0AE", "neon_screenshot",  "screenshot",    ""),
            ("Task Mgr",    "#FFD740", "neon_taskmgr",     "launch_exe",    "taskmgr.exe"),
            ("Explorer",    "#00ACC1", "neon_explorer",    "launch_exe",    "explorer.exe"),
        });
    }

    private static ButtonFolderConfig BuildApps()
    {
        return SinglePage("Apps", new[]
        {
            ("Chrome",   "#448AFF", "neon_chrome",     "launch_exe", "chrome.exe"),
            ("Spotify",  "#1DB954", "","launch_exe", "spotify.exe"),
            ("Discord",  "#7289DA", "","launch_exe", "discord.exe"),
            ("OBS",      "#E040FB", "neon_obs",        "launch_exe", "obs64.exe"),
            ("Terminal", "#69F0AE", "neon_terminal",   "launch_exe", "wt.exe"),
            ("Explorer", "#FFD740", "neon_explorer",   "launch_exe", "explorer.exe"),
        });
    }

    private static ButtonFolderConfig BuildAudioProfiles()
    {
        return SinglePage("Audio Profiles", new[]
        {
            ("Output",       "#448AFF", "neon_headphones",    "cycle_output",   ""),
            ("Input",        "#00ACC1", "",       "cycle_input",    ""),
            ("Mute",         "#FF5252", "neon_volume_mute",   "mute_master",    ""),
            ("Mic Mute",     "#FFD740", "",  "mute_mic",       ""),
            ("Profile Def",  "#69F0AE", "neon_mixer",         "switch_profile", "Default"),
            ("Profile Alt",  "#E040FB", "neon_mixer",         "switch_profile", "Lights"),
        }, configure: btns =>
        {
            // switch_profile reads ProfileName, not Path — populate both.
            btns[4].ProfileName = "Default";
            btns[5].ProfileName = "Lights";
        });
    }

    private static ButtonFolderConfig BuildSpotify()
    {
        // Uses the native Spotify integration actions — they call the Web
        // API directly (requires Connect in Settings). Slot 0 is the live
        // now-playing LCD key with album art + scrolling title / artist.
        var folder = SinglePage("Spotify", new[]
        {
            ("",            "#1DB954", "",             "spotify_play_pause", ""),
            ("Prev",        "#1DB954", "",             "spotify_prev",       ""),
            ("Play/Pause",  "#1DB954", "",             "spotify_play_pause", ""),
            ("Next",        "#1DB954", "",             "spotify_next",       ""),
            ("Shuffle",     "#E040FB", "neon_shuffle", "spotify_shuffle",    ""),
            ("Like",        "#FF4081", "",             "spotify_like",       ""),
        });
        // Slot 0 uses the Spotify now-playing DisplayType so it renders
        // the live album art + track title / artist overlay.
        var np = folder.DisplayKeys.Find(d => d.Idx == 0);
        if (np != null)
        {
            np.DisplayType = DisplayKeyType.SpotifyNowPlaying;
            np.Title = "Spotify";
            np.TextPosition = DisplayTextPosition.Bottom;
            np.TextSize = 10;
        }
        return folder;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static ButtonFolderConfig BuildSignalRgb()
    {
        var effects = SignalRgbEffectCatalog.GetInstalledEffects();
        if (effects.Count == 0)
        {
            return SinglePage("SignalRGB", new[]
            {
                ("Blackout", "#555566", "", "signalrgb_blackout", ""),
                ("Restore",  "#00E676", "", "signalrgb_restore", ""),
                ("Effect",   "#FF9E55", "", "signalrgb_effect", ""),
                ("Cycle",    "#FFC107", "", "signalrgb_effect_cycle", ""),
                ("",         "#1C1C1C", "", "none", ""),
                ("",         "#1C1C1C", "", "none", ""),
            });
        }

        var folder = new ButtonFolderConfig
        {
            Name = "SignalRGB",
            PageCount = Math.Max(1, (int)Math.Ceiling((effects.Count + 1) / (double)KeysPerPage)),
            BackKeyEnabled = false,
        };

        int totalSlots = folder.PageCount * KeysPerPage;
        for (int i = 0; i < totalSlots; i++)
        {
            folder.DisplayKeys.Add(DisplayKey(i, "", "#1C1C1C", ""));
            folder.Buttons.Add(Btn(KeyBase + i, "none", ""));
        }

        for (int i = 0; i < effects.Count && i < totalSlots; i++)
        {
            var effect = effects[i];
            folder.DisplayKeys[i] = DisplayKey(i, effect.Name, "#FF9E55", "PaletteOutline");
            string imagePath = SignalRgbEffectCatalog.GetOrCacheEffectImagePath(effect);
            if (!string.IsNullOrWhiteSpace(imagePath))
            {
                folder.DisplayKeys[i].ImagePath = imagePath;
                folder.DisplayKeys[i].PresetIconKind = "";
            }
            folder.DisplayKeys[i].BackgroundColor = "#181818";
            folder.DisplayKeys[i].TextSize = effect.Name.Length > 14 ? 11 : 13;
            folder.Buttons[i] = Btn(KeyBase + i, "signalrgb_effect", effect.Name);
        }

        var cycleDisplay = folder.DisplayKeys[^1];
        var cycleButton = folder.Buttons[^1];
        cycleDisplay.Title = "Cycle All";
        cycleDisplay.AccentColor = "#FFC107";
        cycleDisplay.IconColor = "#FFC107";
        cycleDisplay.PresetIconKind = "Autorenew";
        cycleButton.Action = "signalrgb_effect_cycle";
        cycleButton.Path = string.Join(Environment.NewLine, effects.Select(e => e.Name));
        cycleButton.SignalRgbEffectNames = effects.Select(e => e.Name).ToList();

        return folder;
    }

    private static ButtonFolderConfig SinglePage(
        string name,
        (string Title, string Accent, string Icon, string Action, string Path)[] keys,
        Action<List<ButtonConfig>>? configure = null)
    {
        var folder = new ButtonFolderConfig { Name = name, PageCount = 1, BackKeyEnabled = false };
        for (int i = 0; i < keys.Length && i < KeysPerPage; i++)
        {
            var (title, accent, icon, action, path) = keys[i];
            folder.DisplayKeys.Add(DisplayKey(i, title, accent, icon));
            folder.Buttons.Add(Btn(KeyBase + i, action, path));
        }
        // Fill any unused slots with inert entries so the folder is always complete.
        for (int i = keys.Length; i < KeysPerPage; i++)
        {
            folder.DisplayKeys.Add(DisplayKey(i, "", "#1C1C1C", ""));
            folder.Buttons.Add(Btn(KeyBase + i, "none", ""));
        }
        configure?.Invoke(folder.Buttons);
        return folder;
    }

    private static StreamControllerDisplayKeyConfig DisplayKey(int idx, string title, string accent, string iconKind) => new()
    {
        Idx = idx,
        ImagePath = "",
        PresetIconKind = iconKind,
        Title = title,
        Subtitle = "",
        BackgroundColor = "#1C1C1C",
        AccentColor = accent,
        TextPosition = DisplayTextPosition.Bottom,
        TextSize = 12,
        TextColor = "#FFFFFF",
        IconColor = accent,
        FontFamily = "Segoe UI",
        Brightness = 100,
        DisplayType = DisplayKeyType.Normal,
        ClockFormat = "HH:mm",
    };

    private static ButtonConfig Btn(int idx, string action, string path) => new()
    {
        Idx = idx,
        Action = action,
        Path = path,
        HoldAction = "none",
        DoublePressAction = "none",
        LinkedKnobIdx = -1,
    };
}
