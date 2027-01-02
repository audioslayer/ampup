using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace AmpUp.Core.Models;

public class AppConfig
{
    public SerialConfig Serial { get; set; } = new();
    public List<KnobConfig> Knobs { get; set; } = new();
    public List<ButtonConfig> Buttons { get; set; } = new();
    public N3Config N3 { get; set; } = new();
    [JsonConverter(typeof(StringEnumConverter))]
    public HardwareMode HardwareMode { get; set; } = HardwareMode.Auto;
    public HardwareTabSelection TabSelection { get; set; } = new();
    public List<LightConfig> Lights { get; set; } = new();
    public bool StartWithWindows { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public int LedBrightness { get; set; } = 100;
    public int MuteBrightness { get; set; } = 15; // 0-100, dim level for muted LEDs (Issue #9)
    public double GammaR { get; set; } = 1.0;
    public double GammaG { get; set; } = 1.0;
    public double GammaB { get; set; } = 1.0;
    public string AccentColor { get; set; } = "#00E676";
    public string CardTheme { get; set; } = "Midnight";
    public string ActiveProfile { get; set; } = "Default";
    public List<string> Profiles { get; set; } = new() { "Default" };
    public Dictionary<string, string> ProfileEmojis { get; set; } = new();
    public Dictionary<string, ProfileIconConfig> ProfileIcons { get; set; } = new()
    {
        { "Default", new ProfileIconConfig() }
    };
    public OsdConfig Osd { get; set; } = new();
    public GlobalLightConfig GlobalLight { get; set; } = new();
    [JsonConverter(typeof(StringEnumConverter))]
    public ProfileTransition ProfileTransition { get; set; } = ProfileTransition.Cascade;
    public HomeAssistantConfig HomeAssistant { get; set; } = new();
    public AmbienceConfig Ambience { get; set; } = new();
    public DuckingConfig Ducking { get; set; } = new();
    public AutoSwitchConfig AutoSwitch { get; set; } = new();
    public ObsConfig Obs { get; set; } = new();
    public VoiceMeeterConfig VoiceMeeter { get; set; } = new();
    public SignalRgbConfig SignalRgb { get; set; } = new();
    public DiscordRpcConfig DiscordRpc { get; set; } = new();
    public bool HasCompletedSetup { get; set; } = false;
    public bool AutoSuggestLayout { get; set; } = false;
    public string LastWelcomeVersion { get; set; } = "";
    public List<string> HiddenTrayApps { get; set; } = new();
    public List<string> PinnedTrayApps { get; set; } = new();
    public Dictionary<string, List<string>> CycleDeviceSubset { get; set; } = new();
    public bool AutoCheckUpdates { get; set; } = true;
    public bool HasShownAudioGuide { get; set; } = false;
    public CorsairConfig Corsair { get; set; } = new();
    public LogitechConfig Logitech { get; set; } = new();
    public FiioConfig Fiio { get; set; } = new();
    public PcLightsConfig PcLights { get; set; } = new();
    public SpotifyConfig Spotify { get; set; } = new();
    public List<DeviceGroup> Groups { get; set; } = new();
    /// <summary>Named app groups shared by any knob / encoder whose Target is "apps".</summary>
    public List<AppGroupDef> AppGroups { get; set; } = new();
    public RoomLayout RoomLayout { get; set; } = new();
    public List<ColorPalette> CustomPalettes { get; set; } = new();
    /// <summary>LightEffect enum names saved as favorites — shown in the Favorites tab of the effect picker.</summary>
    public List<string> FavoriteEffects { get; set; } = new();
}

public class AppGroupDef
{
    public string Name { get; set; } = "";
    public List<string> Apps { get; set; } = new();
}

public class DeviceGroup
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#69F0AE"; // accent color for the group
    public List<GroupDevice> Devices { get; set; } = new();
}

public class GroupDevice
{
    public string Type { get; set; } = ""; // "govee" | "corsair" | "ha" | "audio_output"
    public string DeviceId { get; set; } = ""; // IP for govee, device ID for corsair, entity_id for HA
    public string Name { get; set; } = ""; // friendly name
    public string Action { get; set; } = "toggle"; // "toggle" | "on" | "off" — for HA entities
}

public class CorsairConfig : AmpUp.Core.Engine.ILightColorMatch
{
    public bool Enabled { get; set; } = false;
    public bool FanEnabled { get; set; } = false;
    public string FanSyncMode { get; set; } = "manual"; // "manual" | "audio_reactive"
    public int PumpFanSpeed { get; set; } = 50;    // 0-100%
    public int CaseFanSpeed { get; set; } = 50;    // 0-100%
    public int FanMinPercent { get; set; } = 20;   // audio-reactive floor
    public int FanMaxPercent { get; set; } = 100;  // audio-reactive ceiling
    public string LightSyncMode { get; set; } = "off"; // "off" | "static" | "dreamview" | "vu_reactive"
    public int LightBrightness { get; set; } = 100; // 0-200%, boost for screen sync colors
    public string StaticColor { get; set; } = "#00E676";
    public string SelectedMural { get; set; } = "";
    public bool SyncToGlobal { get; set; } = true; // Corsair follows Global tab effects
    // Screen Sync color matching (Room > Screen Sync > Match colors)
    public int WhiteBalanceR { get; set; } = 100;
    public int WhiteBalanceG { get; set; } = 100;
    public int WhiteBalanceB { get; set; } = 100;
    public float ColorDepth { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDepth;
    public float DimCurve { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDim;
}

/// <summary>How often the lights of the DAC change color with the music.</summary>
public enum FiioPace { Beat, Medium, Calm }

/// <summary>The two lights of a FiiO K13 R2R, over Bluetooth.</summary>
public class FiioConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Bluetooth address, empty until it's found.</summary>
    public string Address { get; set; } = "";
    public string Name { get; set; } = "";
    public bool PoweredOn { get; set; } = true;
    /// <summary>When false, it keeps its own lighting.</summary>
    public bool SyncWithAmpUp { get; set; } = true;
    public FiioPace Pace { get; set; } = FiioPace.Beat;
    /// <summary>What its lights showed before Amp Up took them. Null once it has them back.</summary>
    public string? OwnLights { get; set; }
}

/// <summary>The lights on the memory and the motherboard, through PawnIO.</summary>
public class PcLightsConfig
{
    public bool Enabled { get; set; } = false;
    public PcLightConfig Ram { get; set; } = new();
    public PcLightConfig Board { get; set; } = new();
    /// <summary>Keeps the memory's colors while a game is in front, to save processor time.</summary>
    public bool StillInGames { get; set; } = true;
    /// <summary>What the motherboard showed before Amp Up: mode, speed and color.</summary>
    public string? OwnBoard { get; set; }
}

public class PcLightConfig
{
    public bool PoweredOn { get; set; } = true;
    /// <summary>When false, it keeps its own lighting.</summary>
    public bool SyncWithAmpUp { get; set; } = true;
    public int Brightness { get; set; } = 100;
}

/// <summary>Logitech mice, keyboards, headsets and speakers, without G HUB.</summary>
public class LogitechConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Replaced as a whole when a device is added, since the workers read it.</summary>
    public List<LogitechDeviceConfig> Devices { get; set; } = new();
}

public class LogitechDeviceConfig : AmpUp.Core.Engine.ILightColorMatch
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool PoweredOn { get; set; } = true;
    /// <summary>When false, it keeps its own lighting.</summary>
    public bool SyncWithAmpUp { get; set; } = true;
    public int Brightness { get; set; } = 100;
    /// <summary>Goes dark after a few minutes without input, to save the battery.</summary>
    public bool RestWhenIdle { get; set; } = true;
    public int WhiteBalanceR { get; set; } = 100;
    public int WhiteBalanceG { get; set; } = 100;
    public int WhiteBalanceB { get; set; } = 100;
    public float ColorDepth { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDepth;
    public float DimCurve { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDim;
}

public class SignalRgbConfig
{
    public bool Enabled { get; set; } = false;
    public int BridgePort { get; set; } = 45333;
    public string CanvasShape { get; set; } = "Classic Strip";
    public List<int> IgnoredLedIndexes { get; set; } = new();
    public bool ProfileSyncEnabled { get; set; } = false;
    public Dictionary<string, string> ProfileEffects { get; set; } = new();
    public Dictionary<string, string> ProfileLayouts { get; set; } = new();
}

public class DiscordRpcConfig
{
    public bool Enabled { get; set; } = true;
    public string ClientId { get; set; } = "1512624085283246110";
    public string ClientSecret { get; set; } = "";
    public string RedirectUri { get; set; } = "http://127.0.0.1";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTime TokenExpiresAtUtc { get; set; } = DateTime.MinValue;
    public string ConnectedUser { get; set; } = "";
}

public class SpotifyConfig
{
    /// <summary>User's Spotify app Client ID from developer.spotify.com.
    /// Each user needs their own until AmpUp gets extended quota mode.</summary>
    public string ClientId { get; set; } = "";
    /// <summary>Live cache of the last refresh token. Access tokens are
    /// refreshed every ~60 min and kept in memory only.</summary>
    public string RefreshToken { get; set; } = "";
    /// <summary>Display name of the connected Spotify account (shown in
    /// Settings so the user knows who's logged in).</summary>
    public string ConnectedUser { get; set; } = "";
    /// <summary>Local loopback port the PKCE callback listens on. Must
    /// match the Redirect URI registered in the Spotify dashboard.</summary>
    public int CallbackPort { get; set; } = 5543;
}

public class SerialConfig
{
    public string Port { get; set; } = "COM3";
    public int Baud { get; set; } = 115200;
}

public class KnobConfig
{
    public int Idx { get; set; }
    public string Label { get; set; } = "";
    public string Target { get; set; } = "none";
    public string DeviceId { get; set; } = "";
    public int MinVolume { get; set; } = 0;
    public int MaxVolume { get; set; } = 100;
    [JsonConverter(typeof(StringEnumConverter))]
    public ResponseCurve Curve { get; set; } = ResponseCurve.Linear;
    public List<string> Apps { get; set; } = new();
    /// <summary>
    /// Name of the shared <see cref="AppGroupDef"/> this knob uses (Target "apps").
    /// Empty = no group yet. <see cref="Apps"/> is kept as a mirror of the group's
    /// list by AppGroupSync so the audio / LED / button code can keep reading it.
    /// </summary>
    public string AppGroup { get; set; } = "";
    public int LastRawValue { get; set; } = -1; // -1 = never saved, skip startup restore
    // Per-encoder step for digital infinite encoders (N3). Raw value change per detent
    // out of 1023. Defaults to 32 (~3% per click) to match the legacy global default.
    // Ignored for analog Turn Up knobs which always sweep the full ADC range.
    public int EncoderStep { get; set; } = 32;
}

public enum ResponseCurve
{
    Linear,
    Logarithmic,
    Exponential,
    Exponential2
}

public enum CycleDeviceType
{
    Both,
    Media,
    Communications
}

public class ButtonConfig
{
    public int Idx { get; set; }
    public string Label { get; set; } = "";
    public string Action { get; set; } = "none";
    public string Path { get; set; } = "";
    public string HoldAction { get; set; } = "none";
    public string HoldPath { get; set; } = "";
    public string DoublePressAction { get; set; } = "none";
    public string DoublePressPath { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public List<string> DeviceIds { get; set; } = new();
    public string MacroKeys { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public List<string> ProfileNames { get; set; } = new(); // for cycle_profile subset
    public string PowerAction { get; set; } = "";
    public int LinkedKnobIdx { get; set; } = -1;
    public List<string> SignalRgbEffectNames { get; set; } = new();
    [JsonConverter(typeof(StringEnumConverter))]
    public CycleDeviceType CycleDeviceType { get; set; } = CycleDeviceType.Both;
    public string HoldDeviceId { get; set; } = "";
    public List<string> HoldDeviceIds { get; set; } = new();
    public string HoldMacroKeys { get; set; } = "";
    public string HoldProfileName { get; set; } = "";
    public List<string> HoldProfileNames { get; set; } = new();
    public string HoldPowerAction { get; set; } = "";
    public int HoldLinkedKnobIdx { get; set; } = -1;
    public List<string> HoldSignalRgbEffectNames { get; set; } = new();
    [JsonConverter(typeof(StringEnumConverter))]
    public CycleDeviceType HoldCycleDeviceType { get; set; } = CycleDeviceType.Both;
    public string DoublePressDeviceId { get; set; } = "";
    public List<string> DoublePressDeviceIds { get; set; } = new();
    public string DoublePressMacroKeys { get; set; } = "";
    public string DoublePressProfileName { get; set; } = "";
    public List<string> DoublePressProfileNames { get; set; } = new();
    public string DoublePressPowerAction { get; set; } = "";
    public int DoublePressLinkedKnobIdx { get; set; } = -1;
    public List<string> DoublePressSignalRgbEffectNames { get; set; } = new();
    [JsonConverter(typeof(StringEnumConverter))]
    public CycleDeviceType DoublePressCycleDeviceType { get; set; } = CycleDeviceType.Both;

    // ── Stream Controller extended action features ──────────────────
    /// <summary>Ordered list of steps for `multi_action`.</summary>
    public List<MultiActionStep> ActionSequence { get; set; } = new();
    /// <summary>Free text typed by `type_text` action (may include newlines).</summary>
    public string TextSnippet { get; set; } = "";
    /// <summary>For `toggle_action`: action string run on state A (first press).</summary>
    public string ToggleActionA { get; set; } = "none";
    public string TogglePathA { get; set; } = "";
    public string ToggleActionB { get; set; } = "none";
    public string TogglePathB { get; set; } = "";
    /// <summary>False = next press runs A; true = next press runs B. Flipped each press.</summary>
    public bool ToggleStateIsB { get; set; } = false;
    /// <summary>For `open_folder`: folder name to navigate into on press.</summary>
    public string FolderName { get; set; } = "";
    /// <summary>For `open_folder` on double-press / hold — lets the same
    /// button route to different Spaces for different gestures.</summary>
    public string DoublePressFolderName { get; set; } = "";
    public string HoldFolderName { get; set; } = "";
}

public class MultiActionStep
{
    public string Action { get; set; } = "none";
    public string Path { get; set; } = "";
    /// <summary>Delay in milliseconds to wait BEFORE running this step (0 = fire immediately).</summary>
    public int DelayMs { get; set; } = 0;
    public string MacroKeys { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string PowerAction { get; set; } = "";
}

public class ButtonFolderConfig
{
    /// <summary>Unique name, referenced by button `FolderName`. Root folder uses empty string.</summary>
    public string Name { get; set; } = "";
    /// <summary>Display keys (LCD buttons) inside this folder. Same shape as N3Config.DisplayKeys.</summary>
    public List<StreamControllerDisplayKeyConfig> DisplayKeys { get; set; } = new();
    /// <summary>Button configs (actions) inside this folder.</summary>
    public List<ButtonConfig> Buttons { get; set; } = new();
    /// <summary>Pages inside this folder (0-based, default 1 page).</summary>
    public int PageCount { get; set; } = 1;
    /// <summary>
    /// When true (default), page 0 reserves slot 0 for an auto-generated
    /// Back key — pressing it returns to Home. When false, no Back key is
    /// rendered and all 6 slots show the user's own keys; the user can
    /// wire any key's action to "sc_page_home" or similar for their own
    /// back behavior.
    /// </summary>
    public bool BackKeyEnabled { get; set; } = true;
    /// <summary>
    /// Optional encoder overrides scoped to this Space. Page -1 applies to
    /// every page in the Space; page-specific entries take precedence.
    /// Missing encoder indexes inherit from the global N3 knob assignment.
    /// </summary>
    public List<N3EncoderContextConfig> EncoderContexts { get; set; } = new();
}

/// <summary>
/// Contextual N3 encoder assignments for one Space or one page within it.
/// Page -1 is the Space-wide layer; page 0+ is a page-specific layer.
/// </summary>
public class N3EncoderContextConfig
{
    public int Page { get; set; } = -1;
    public List<KnobConfig> Knobs { get; set; } = new();
}

public class DeviceColorEntry
{
    public string DeviceId { get; set; } = "";
    public int R { get; set; } = 0;
    public int G { get; set; } = 150;
    public int B { get; set; } = 255;
}

public class LightConfig
{
    public int Idx { get; set; }
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect Effect { get; set; } = LightEffect.SingleColor;
    public int R2 { get; set; }
    public int G2 { get; set; }
    public int B2 { get; set; }
    // Extra status colors used by ProgramStatus:
    // R/G/B and R2/G2/B2 are the unmuted blend endpoints,
    // R3/G3/B3 is muted, and R4/G4/B4 is not running.
    public int R3 { get; set; } = 255;
    public int G3 { get; set; } = 64;
    public int B3 { get; set; } = 64;
    public int R4 { get; set; } = 72;
    public int G4 { get; set; } = 72;
    public int B4 { get; set; } = 72;
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect ProgramStatusUnmutedEffect { get; set; } = LightEffect.PositionBlend;
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect ProgramStatusMutedEffect { get; set; } = LightEffect.SingleColor;
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect ProgramStatusNotRunningEffect { get; set; } = LightEffect.SingleColor;
    // Per-state effects for the two-state mute reactives (MicStatus, DeviceMute,
    // ProgramMute, AppGroupMute). null = classic solid state color.
    // Unmuted state renders with R/G/B (secondary R3), muted with R2/G2/B2 (secondary R4).
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect? StatusUnmutedEffect { get; set; }
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect? StatusMutedEffect { get; set; }
    // Temporary effect played on this knob's LEDs while the knob is being turned
    // or its button is pressed. null = disabled.
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect? ActivityEffect { get; set; }
    public float ActivityDurationSec { get; set; } = 1.0f;
    public int EffectSpeed { get; set; } = 50;
    public int Brightness { get; set; } = 100; // per-knob brightness 0-100
    [JsonConverter(typeof(StringEnumConverter))]
    public ReactiveMode ReactiveMode { get; set; } = ReactiveMode.SpectrumBands;
    public string ProgramName { get; set; } = "";
    public List<DeviceColorEntry> DeviceColors { get; set; } = new();
    public string PaletteName { get; set; } = "";
}

public class GlobalLightConfig
{
    public bool Enabled { get; set; } = false;
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect Effect { get; set; } = LightEffect.RainbowWave;
    public int R { get; set; } = 0;
    public int G { get; set; } = 230;
    public int B { get; set; } = 118;
    public int R2 { get; set; } = 255;
    public int G2 { get; set; } = 255;
    public int B2 { get; set; } = 255;
    public int R3 { get; set; } = 255;
    public int G3 { get; set; } = 64;
    public int B3 { get; set; } = 64;
    public int R4 { get; set; } = 72;
    public int G4 { get; set; } = 72;
    public int B4 { get; set; } = 72;
    public int EffectSpeed { get; set; } = 50;
    [JsonConverter(typeof(StringEnumConverter))]
    public ReactiveMode ReactiveMode { get; set; } = ReactiveMode.SpectrumBands;
    public List<string> GradientColors { get; set; } = new();
    public List<int> DisabledKnobs { get; set; } = new();
    public string PaletteName { get; set; } = "";
    /// <summary>The palette itself, for one that has no saved name. Wins over <see cref="PaletteName"/>.</summary>
    [JsonIgnore]
    public ColorPalette? Palette { get; set; }
    /// <summary>Idle effect for AudioPositionBlend — plays when no music detected.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public LightEffect IdleEffect { get; set; } = LightEffect.PositionBlend;
}

public enum LightEffect
{
    Off, SingleColor, ColorBlend, PositionFill, Blink, Pulse,
    RainbowWave, RainbowCycle, MicStatus, DeviceMute, AudioReactive,
    Breathing, Fire, Comet, Sparkle, GradientFill,
    PositionBlend, PositionBlendMute, ColorBlendMute,
    PingPong, Stack, Wave, Candle, Wheel, RainbowWheel,
    ProgramMute, ProgramStatus, AppGroupMute, DeviceSelect, DevicePositionFill,
    Scanner, MeteorRain, ColorWave, Segments, TheaterChase,
    RainbowScanner, SparkleRain, BreathingSync, FireWall,
    DualRacer, Lightning, Fillup, Ocean, Collision, DNA, Rainfall, PoliceLights,
    CycleFill, RainbowFill,
    Heartbeat, Plasma, Drip,
    Aurora, Matrix, Starfield,
    AudioPositionBlend,
    Equalizer, Waterfall, Lava, VuWave,
    NebulaDrift,
    Vortex, Shockwave, Tidal, Prism, EmberDrift, Glitch,
    OpalWave, Bloom, ColorTwinkle,
    AuroraVeil, SolarStorm, StarlightCanopy, PlasmaBloom, RippleRoom,
    PrismDrift, NebulaRain, ReactiveAurora, LiquidGlass, ChromaLayerStack,
    ColorMelt, GradientFlow, Kaleidoscope, NeonFlux, PastelDrift,
    DuetChase, CloudShift, SunsetGlow, CometTrail, SpectrumPulse,
    Heatwave, Mirage, CandyStripe, Riptide, Moonbeam,
    ColorClouds, FireflyGarden, Sparkler, DancingShadows, NovaBurst, ChromaticSpring,
    RgbOverdrive, LaserGrid, Hyperdrive, PrismPulse, ColorJuggle, SpectrumSurge,
    BlackHole, LavaLamp, Bubbles, FractalMotion, NoiseMap,
    MovingPanes, Sunrise, Shimmer, SpotsFade, StreamDual,
    ObsLive,
    /// <summary>Official Turn Up "Position Blend": all 3 LEDs lit, Left color sweeps across as the knob rises.</summary>
    BlendSweep,
    // Room scenes (Engine/RoomScenes.cs); keep Synthwave first and Toxic last
    Synthwave, NeonCity, StormFront, GlowTide, FusionCore, Hologram, InkDrop, MoltenGold,
    NeonRain, CrystalCave, Sakura, Circuit, Clash, MidnightDrive, Jellyfish, Toxic,
}

public class N3Config
{
    public bool Enabled { get; set; } = true;
    public bool MirrorFirstThreeKnobs { get; set; } = true;
    public int EncoderStep { get; set; } = 32;
    public List<KnobConfig> Knobs { get; set; } = new();
    public List<ButtonConfig> Buttons { get; set; } = new();
    public List<StreamControllerDisplayKeyConfig> DisplayKeys { get; set; } = new();
    /// <summary>
    /// Encoder overrides for the Home Space. Named Spaces keep their own
    /// contexts on <see cref="ButtonFolderConfig.EncoderContexts"/>.
    /// </summary>
    public List<N3EncoderContextConfig> EncoderContexts { get; set; } = new();
    public int DisplayBrightness { get; set; } = 100;
    /// <summary>
    /// Legacy field (kept for backwards-compat migration). Older builds saved
    /// the idle-sleep timeout in minutes. New code reads <see cref="IdleSleepSeconds"/>.
    /// ConfigManager copies this × 60 on load when IdleSleepSeconds is default.
    /// </summary>
    public int IdleSleepMinutes { get; set; } = 0;
    /// <summary>
    /// Blank the N3 LCD screens after this many seconds of no keyboard/mouse
    /// input. 0 = never sleep. Any input wakes the screens back up.
    /// Default 600 = 10 minutes.
    /// </summary>
    public int IdleSleepSeconds { get; set; } = 600;
    public int CurrentPage { get; set; } = 0;
    public int PageCount { get; set; } = 1;
    /// <summary>Named folders for `open_folder` action — each holds its own keys/buttons/pages.</summary>
    public List<ButtonFolderConfig> Folders { get; set; } = new();
    /// <summary>Action string values starred by the user. Shown in a Favorites row in the action picker.</summary>
    public List<string> FavoriteActions { get; set; } = new();
    /// <summary>Most-recently chosen actions, newest first. Capped to 8 entries by the picker.</summary>
    public List<string> RecentActions { get; set; } = new();
}

public class HardwareTabSelection
{
    [JsonConverter(typeof(StringEnumConverter))]
    public DeviceSurface Mixer { get; set; } = DeviceSurface.TurnUp;
    [JsonConverter(typeof(StringEnumConverter))]
    public DeviceSurface Buttons { get; set; } = DeviceSurface.TurnUp;
    [JsonConverter(typeof(StringEnumConverter))]
    public DeviceSurface Lights { get; set; } = DeviceSurface.TurnUp;
    /// <summary>
    /// The user's chosen surface when both devices are available — survives
    /// device-connect events so the auto-detected effective surface can flip
    /// between TurnUp and StreamController at startup without clobbering the
    /// user's preference. Only written by the Active Surface picker.
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public DeviceSurface PreferredSurface { get; set; } = DeviceSurface.TurnUp;
}

public class StreamControllerDisplayKeyConfig
{
    public int Idx { get; set; }
    public string ImagePath { get; set; } = "";
    public string PresetIconKind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string BackgroundColor { get; set; } = "#1C1C1C";
    public string AccentColor { get; set; } = "#00E676";
    [JsonConverter(typeof(StringEnumConverter))]
    public DisplayTextPosition TextPosition { get; set; } = DisplayTextPosition.Bottom;
    public int TextSize { get; set; } = 14;
    public string TextColor { get; set; } = "#FFFFFF";
    /// <summary>Tint applied to preset vector icons. Pictures use ImageColor.</summary>
    public string IconColor { get; set; } = "#F7F7F7";
    /// <summary>Color given to a picture icon (ImagePath or an icon pack). Empty = its own colors.</summary>
    public string ImageColor { get; set; } = "";
    /// <summary>Font family name used for the key's title overlay. Falls back to Segoe UI if unavailable.</summary>
    public string FontFamily { get; set; } = "Segoe UI";
    /// <summary>Per-key brightness 0-100. Applied as a final multiply on the composed bitmap (100 = unchanged, 0 = black).</summary>
    public int Brightness { get; set; } = 100;

    /// <summary>Key render type — Normal shows title+icon, Clock renders live time, DynamicState follows an external state source.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public DisplayKeyType DisplayType { get; set; } = DisplayKeyType.Normal;
    /// <summary>Format string for Clock display (e.g. "HH:mm" or "h:mm tt"). Default = 24h.</summary>
    public string ClockFormat { get; set; } = "HH:mm";
    /// <summary>For DynamicState — what to watch. Known sources: "mute_master", "mute_mic", "obs_recording", "obs_streaming", "spotify_playing", "discord_mic". Empty = inactive.</summary>
    public string DynamicStateSource { get; set; } = "";
    /// <summary>Icon/title override to render when the dynamic state is in its ACTIVE state (muted/recording/playing).</summary>
    /// <summary>Icon while active: an icon name or the path of an image. Empty = the same icon.</summary>
    public string DynamicStateActiveIcon { get; set; } = "";
    public string DynamicStateActiveTitle { get; set; } = "";
    /// <summary>Brightness (0-100) to apply when the dynamic key is in
    /// its "dimmed" state — whichever state DynamicStateDimWhenActive
    /// points at. Default 50 gives a clear "off" look.</summary>
    public int DynamicStateInactiveBrightness { get; set; } = 50;
    /// <summary>When true, dim the key while the state is ACTIVE (e.g.
    /// "Mic Muted" would be dim when muted). Default false, so the
    /// Room-Lights-On source reads naturally — dim when OFF, bright
    /// when ON.</summary>
    public bool DynamicStateDimWhenActive { get; set; } = false;
    /// <summary>Hex color to draw as a soft glow ring behind the icon
    /// when the key is in its "active" (undimmed) state. Empty = no
    /// glow. Visible in the editor preview + on the N3 LCD.</summary>
    public string DynamicStateGlowColor { get; set; } = "";

    /// <summary>Spotify album-art layout for SpotifyNowPlaying keys.
    /// Single = one key, FourLeft/FourRight = 2x2 span, SixFull = 3x2 page span.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public SpotifyAlbumArtLayout SpotifyAlbumArtLayout { get; set; } = SpotifyAlbumArtLayout.Single;

    /// <summary>HardwareMonitor metric key (cpu_temp, gpu_temp, memory_used, etc.).</summary>
    public string HardwareMetricSource { get; set; } = "cpu_temp";
    /// <summary>Optional label override for HardwareMonitor keys. Empty uses the metric's default label.</summary>
    public string HardwareMetricLabel { get; set; } = "";
    /// <summary>HardwareMonitor label font size. TextSize controls the metric value size.</summary>
    public int HardwareMetricLabelSize { get; set; } = 10;
    /// <summary>HardwareMonitor label color. TextColor controls the metric value color.</summary>
    public string HardwareMetricLabelColor { get; set; } = "#FFFFFF";
    [JsonConverter(typeof(StringEnumConverter))]
    public HardwareMetricLayout HardwareMetricLayout { get; set; } = HardwareMetricLayout.ValueAboveLabel;
    /// <summary>Gauge full-scale value in the metric's native unit (°C, %, MHz, W, GB, RPM). 0 = built-in auto range.</summary>
    public float HardwareGaugeMax { get; set; } = 0f;
    /// <summary>Gauge fill color follows fullness: green &lt;50%, yellow 50-80%, red &gt;80%.</summary>
    public bool HardwareGaugeColorByValue { get; set; } = false;
    /// <summary>A second reading for the same key. Empty = none. The hardware_view action switches between them.</summary>
    public string HardwareSecondSource { get; set; } = "";
    /// <summary>What the key shows now: a graph counts both, first, second; other layouts first, second.</summary>
    public int HardwareView { get; set; }
}

public enum DisplayKeyType
{
    Normal,
    Clock,
    DynamicState,
    /// <summary>Flat solid-color fill — renders only BackgroundColor + optional Title, skips icon/glow.</summary>
    Solid,
    /// <summary>Live Spotify now-playing art. Renderer reads the cached
    /// album JPG (AmpUp writes it on every track change) and composites
    /// a dim title/artist strip over the bottom 30% of the LCD.</summary>
    SpotifyNowPlaying,
    /// <summary>Live hardware-monitor metric rendered as a large value.</summary>
    HardwareMonitor,
}

public enum DisplayTextPosition
{
    Top,
    Middle,
    Bottom,
    Hidden,
}

public enum SpotifyAlbumArtLayout
{
    Single,
    FourLeft,
    FourRight,
    SixFull,
}

public enum HardwareMetricLayout
{
    ValueAboveLabel,
    LabelAboveValue,
    ValueOnly,
    LabelOnly,
    SideBySide,
    Gauge,
    /// <summary>The last minute as a line, with the second reading over it.</summary>
    Graph,
}

public enum HardwareMode
{
    Auto,
    TurnUpOnly,
    StreamControllerOnly,
    DualMode,
}

public enum DeviceSurface
{
    TurnUp,
    StreamController,
    Both,
}


public enum ReactiveMode
{
    BeatPulse, SpectrumBands, ColorShift,
    /// <summary>Each knob's LEDs fill with the live OBS meter of the OBS source it controls.</summary>
    ObsMeter,
}

public enum VuFillMode
{
    Classic,      // Voice Glow — vocal-range full-room flashes
    Split,        // Mirror EQ — mirrored 15-band spectrum
    Rainfall,     // Beat Rain — transient-triggered color trails
    Pulse,        // Bass Bloom — center-out bass waves
    Spectrum,     // Prism EQ — one logarithmic frequency band per segment
    Drip,         // Gravimeter — gravity-driven fill with a falling peak dot
    River,        // Sound River — the sound of the last second flowing along each light
    HeadOn,       // Head-On — bass from one end, high notes from the other, sparks where they meet
    Pads,         // Beat Pads — beats light blocks around the room
    Ripples,      // Ripples — beats dropped into water, with real reflections
}

/// <summary>Room lighting that follows the sound.</summary>
public enum RoomAudioMode { None, MusicReactive, VuFill }

public enum MusicReactiveStyle
{
    BassFlash,    // The whole room flashes on each bass hit and ignores everything else
    Groove,       // Kick punches the whole room, snares ripple out, hats sparkle
    Waves,        // Dark room; kicks roll outward and snares roll back in
    ColorDrop,    // Every kick swaps the room to a new color
    PingPong,     // Kicks alternate between the two sides, snares light the middle
    Comets,       // Kicks launch comets from alternating ends
    Energy,       // The room fills and heats up as the song builds, and bursts on the drop
}

public enum ProfileTransition
{
    None, Flash, Cascade, RainbowSweep, Ripple, ColorBurst, Wipe,
}

public class OsdConfig
{
    public bool ShowVolume { get; set; } = true;
    /// <summary>Show the volume overlay for changes AmpUp didn't make: keyboard keys, a headset, Windows.
    /// AmpUp then handles the volume keys, so Windows doesn't show its own popup.</summary>
    public bool ShowVolumeFromKeyboard { get; set; } = false;
    public bool ShowProfileSwitch { get; set; } = true;
    public bool ShowDeviceSwitch { get; set; } = true;
    public double VolumeDuration { get; set; } = 2.0;
    public double ProfileDuration { get; set; } = 3.5;
    public double DeviceDuration { get; set; } = 2.5;
    public double WheelDuration { get; set; } = 0.0;
    [JsonConverter(typeof(StringEnumConverter))]
    public OsdPosition Position { get; set; } = OsdPosition.BottomRight;
    public int MonitorIndex { get; set; } = 0;
    public string MonitorDeviceName { get; set; } = "";
    public string MonitorFriendlyName { get; set; } = "";
    public string MonitorDevicePath { get; set; } = "";
    public bool HideInFullscreen { get; set; } = false;
    /// <summary>Quick Wheel size, percent (100 = original).</summary>
    public int Scale { get; set; } = 100;
    /// <summary>Quick Wheel background opacity, percent (100 = original look).</summary>
    public int BackgroundOpacity { get; set; } = 100;
    /// <summary>Quick Wheel accent as hex. Empty = follow the app's theme accent.</summary>
    public string AccentColor { get; set; } = "";
    /// <summary>Ring options (OSD page -> Customize Wheels). Scale / BackgroundOpacity / AccentColor above are wheel-only too.</summary>
    public QuickWheelLook WheelLook { get; set; } = new();
    // Legacy single wheel — kept for backwards compat on config load
    public QuickWheelConfig? QuickWheel { get; set; }
    public List<QuickWheelConfig> QuickWheels { get; set; } = new();
}

/// <summary>A user-picked icon for one wheel item.</summary>
public class WheelItemIcon
{
    /// <summary>Material icon name or image file path.</summary>
    public string Icon { get; set; } = "";
    /// <summary>Segment color as hex. Empty = the item's default color.</summary>
    public string Color { get; set; } = "";
}

/// <summary>How the Quick Wheel ring is drawn. Defaults = the original Halo look.</summary>
public class QuickWheelLook
{
    /// <summary>"Item" (each item's own color), "Accent" (one color) or "Rainbow".</summary>
    public string SegmentColors { get; set; } = "Item";
    /// <summary>"Thin", "Normal" or "Thick".</summary>
    public string RingThickness { get; set; } = "Normal";
    /// <summary>"None", "Small" or "Wide" space between segments.</summary>
    public string SegmentGap { get; set; } = "Small";
    /// <summary>Glow strength, percent (0 = none, 100 = original, 200 = double).</summary>
    public int Glow { get; set; } = 100;
    /// <summary>"Fill" (solid highlighted segment) or "Outline".</summary>
    public string Highlight { get; set; } = "Fill";
    /// <summary>"Full" (icon, name, type, ACTIVE), "Simple" (icon + name) or "Icon".</summary>
    public string CenterInfo { get; set; } = "Full";
    /// <summary>Opening animation: "Fade", "Pop", "Spin" or "None".</summary>
    public string Animation { get; set; } = "Fade";
}

public class QuickWheelConfig
{
    public bool Enabled { get; set; } = false;

    /// <summary>User-chosen tab name on the OSD page. Empty = "Wheel N".</summary>
    public string Name { get; set; } = "";

    [JsonConverter(typeof(StringEnumConverter))]
    public QuickWheelDevice Device { get; set; } = QuickWheelDevice.TurnUp;

    /// <summary>0-based trigger index within the chosen device (Turn Up 0-4, SC Side 0-2, SC Encoder Press 0-2).</summary>
    public int TriggerButton { get; set; } = 0;
    public string TriggerGesture { get; set; } = "hold";
    public int NavigationKnob { get; set; } = 0;

    [JsonConverter(typeof(StringEnumConverter))]
    public QuickWheelMode Mode { get; set; } = QuickWheelMode.Profile;

    public List<CustomWheelSlot> CustomSlots { get; set; } = new();

    /// <summary>
    /// Icon overrides for Profile / Device / Media / Effect wheels, keyed by item id
    /// (profile name, device id, action id, effect name). Custom slots keep theirs on the slot.
    /// </summary>
    public Dictionary<string, WheelItemIcon> ItemIcons { get; set; } = new();

    // User-picked wheel contents (max 8 each). Empty = show the first 8 available.
    public List<string> OutputDeviceIds { get; set; } = new();
    public List<string> InputDeviceIds { get; set; } = new();
    public List<string> SignalRgbEffects { get; set; } = new();
    /// <summary>OBS scene wheel: picked scenes in wheel order. Empty = the first scenes in OBS.</summary>
    public List<string> ObsScenes { get; set; } = new();
    /// <summary>Media wheel: picked media actions in wheel order. Empty = all of them.</summary>
    public List<string> MediaActions { get; set; } = new();
    /// <summary>Profile wheel: picked profile names in wheel order. Empty = every profile.</summary>
    public List<string> ProfileNames { get; set; } = new();

    /// <summary>
    /// Resolve (Device, TriggerButton) to the virtual button index the
    /// gesture engine sees. Turn Up buttons keep their 0-4 range; N3
    /// inputs map into the non-paged virtual ranges defined by App.
    /// </summary>
    public int GetVirtualButtonIdx() => Device switch
    {
        QuickWheelDevice.ScSideButton    => 10000 + TriggerButton,
        QuickWheelDevice.ScEncoderPress  => 10003 + TriggerButton,
        _                                => TriggerButton,
    };
}

public enum QuickWheelDevice
{
    TurnUp,
    ScSideButton,
    ScEncoderPress,
}

public enum QuickWheelMode
{
    Profile,
    OutputDevice,
    MediaControls,
    Custom,
    InputDevice,
    SignalRgbEffect,
    ObsScene,
}

public class CustomWheelSlot
{
    public string ActionId { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Action parameter: exe path / URL / effect name (ButtonConfig.Path).</summary>
    public string Path { get; set; } = "";
    public string MacroKeys { get; set; } = "";
    public string ProfileName { get; set; } = "";
    /// <summary>Audio endpoint id for the device actions (select / mute an output or input).</summary>
    public string DeviceId { get; set; } = "";
    /// <summary>Icon on the wheel: a Material icon name or an image file path. Empty = automatic
    /// (the app's own icon for launch_exe, else the action's default icon).</summary>
    public string Icon { get; set; } = "";
    /// <summary>Segment color as hex (#RRGGBB). Empty = the action's default color.</summary>
    public string Color { get; set; } = "";

    public ButtonConfig ToButtonConfig() => new()
    {
        Action = ActionId,
        Path = Path,
        MacroKeys = MacroKeys,
        ProfileName = ProfileName,
        DeviceId = DeviceId,
    };
}

public enum OsdPosition
{
    TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight
}

public class ProfileIconConfig
{
    public string Symbol { get; set; } = "AccountCircleOutline";
    public string Color { get; set; } = "#00E676";
}

public class HomeAssistantConfig
{
    public bool Enabled { get; set; } = false;
    public string Url { get; set; } = "http://homeassistant.local:8123";
    public string Token { get; set; } = "";
}

public class AmbienceConfig
{
    public bool GoveeEnabled { get; set; } = false;
    public bool GoveeCloudEnabled { get; set; } = false;
    public List<GoveeDeviceConfig> GoveeDevices { get; set; } = new();
    /// <summary>Device IDs (Cloud) or IPs (LAN) the user removed. Scans will skip them
    /// so deleted devices don't silently reappear.</summary>
    public List<string> HiddenGoveeDeviceIds { get; set; } = new();
    /// <summary>Home Assistant light entities added in Room > Devices. Driven by room effects
    /// through HALightSync (rate limited, not real-time).</summary>
    public List<HALightConfig> HomeAssistantLights { get; set; } = new();
    public bool LinkToLights { get; set; } = false;
    public bool SyncRoomToTurnUp { get; set; } = false;
    /// <summary>Turn Up LEDs keep their own effects and pulse to the beat while Music Reactive or VU Fill is on.</summary>
    public bool PulseTurnUpToMusic { get; set; } = false;
    /// <summary>The audio mode the user left on, started again with the app. Stays set while Game Mode or
    /// all-white pauses it.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public RoomAudioMode AudioMode { get; set; } = RoomAudioMode.None;
    public int MusicSensitivity { get; set; } = 50; // 1-100, controls music reactive intensity
    [JsonConverter(typeof(StringEnumConverter))]
    public MusicReactiveStyle MusicStyle { get; set; } = MusicReactiveStyle.BassFlash;
    /// <summary>Music Reactive paints a moving spread of colors. False = the room effect's own colors.</summary>
    public bool MusicMultiColor { get; set; } = true;
    [JsonConverter(typeof(StringEnumConverter))]
    public VuFillMode VuFillMode { get; set; } = VuFillMode.Classic;
    /// <summary>VU Fill paints a moving spread of colors. False = the room effect's own colors.</summary>
    public bool VuMultiColor { get; set; } = false;
    public int VuBeatFrequencyHz { get; set; } = 110;
    public int VuBeatWidthHz { get; set; } = 140;
    public int VuBeatGate { get; set; } = 12;
    public int VuAttackMs { get; set; } = 20;
    public int VuReleaseMs { get; set; } = 180;
    public int VuDropDensity { get; set; } = 3;
    public int VuTrailLength { get; set; } = 65;
    public int VuBeatFlash { get; set; } = 70;
    public int BrightnessScale { get; set; } = 100;
    public bool WarmToneShift { get; set; } = false;
    public string GoveeApiKey { get; set; } = "";
    public ScreenSyncConfig ScreenSync { get; set; } = new();
    public bool GameModeEnabled { get; set; } = false;
    /// <summary>True while Game Mode (not the user) has switched Screen Sync on. Persisted so a
    /// crash/exit mid-game can't leave Screen Sync permanently enabled — cleared at startup.</summary>
    public bool GameModeOwnsScreenSync { get; set; } = false;
    /// <summary>Fullscreen browsers / video players (YouTube, Netflix, VLC) don't trigger Game Mode.</summary>
    public bool GameModeIgnoreVideo { get; set; } = true;
    public bool GoveeSyncToGlobal { get; set; } = true; // Govee follows Global tab effects
    public bool SpatialSync { get; set; } = true; // Room effects flow across devices by default
    // Persisted room effect state — restored on startup
    public string? RoomEffect { get; set; } = null; // null = not active
    public string RoomColor1 { get; set; } = "#00E676";
    public string RoomColor2 { get; set; } = "#FFFFFF";
    public bool RoomColorsAuto { get; set; } = true; // scenes use their own signature colors instead of the custom palette
    public ColorPalette? RoomPalette { get; set; } // the room's own palette, null = never picked one
    public int RoomTemperatureKelvin { get; set; } = 3500;
    public int RoomEffectSpeed { get; set; } = 50;
    /// <summary>Speed for effects without their own; 0 = not known yet.</summary>
    public int RoomBaseSpeed { get; set; }
    /// <summary>Every effect comes back at the speed and brightness it was last set to.</summary>
    public bool RememberEffectTuning { get; set; } = true;
    /// <summary>Replaced as a whole when it changes, since saving can happen on another thread.</summary>
    public List<RoomEffectTuning> EffectTuning { get; set; } = new();
}

/// <summary>What was set while a room effect played. Null = never touched.</summary>
public class RoomEffectTuning
{
    public string Effect { get; set; } = "";
    public int? Speed { get; set; }
    public int? Brightness { get; set; }
    /// <summary>iCUE has a brightness of its own, so it isn't scaled with the room's.</summary>
    public int? Corsair { get; set; }
}

public class HALightConfig
{
    public string EntityId { get; set; } = ""; // e.g. "light.office_lamp"
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Tracks user's on/off intent. When false, room effects won't send colors (which would turn it on).</summary>
    public bool PoweredOn { get; set; } = true;
    /// <summary>When false, AmpUp leaves this light out of room effect pushes.</summary>
    public bool SyncWithAmpUp { get; set; } = true;
    /// <summary>Opt-in: follow Screen Sync too. Off by default — HA is much slower than Govee LAN.</summary>
    public bool ScreenSync { get; set; } = false;
    /// <summary>Per-light brightness scale for AmpUp-driven room/effect colors.</summary>
    public int BrightnessScale { get; set; } = 100;
    public int WhiteBalanceR { get; set; } = 100;
    public int WhiteBalanceG { get; set; } = 100;
    public int WhiteBalanceB { get; set; } = 100;
}

public class GoveeDeviceConfig : AmpUp.Core.Engine.ILightColorMatch
{
    public string Ip { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sku { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string SyncMode { get; set; } = "off";
    public bool UseSegmentProtocol { get; set; } = true;
    /// <summary>When false, AmpUp leaves this device out of room/effect and screen-sync pushes.</summary>
    public bool SyncWithAmpUp { get; set; } = true;
    /// <summary>Tracks user's on/off intent. When false, color sync won't send frames (which would turn device on).</summary>
    public bool PoweredOn { get; set; } = true;
    /// <summary>Per-device brightness scale for AmpUp-driven room/effect frames.</summary>
    public int BrightnessScale { get; set; } = 100;
    /// <summary>Per-channel white balance for Screen Sync (50-100%). Govee LEDs often run
    /// blue/green on white; trimming a channel makes whites look white and devices match.</summary>
    public int WhiteBalanceR { get; set; } = 100;
    public int WhiteBalanceG { get; set; } = 100;
    public int WhiteBalanceB { get; set; } = 100;
    public float ColorDepth { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDepth;
    public float DimCurve { get; set; } = AmpUp.Core.Engine.LightColorMatch.DefaultDim;
    /// <summary>Optional explicit Screen Sync wiring: which segment ranges follow which screen
    /// edge, in which direction. Overrides side/spatial mapping when set (e.g. a rope bent into
    /// an upside-down U: right leg = right edge, top = top edge, left leg = left edge).</summary>
    public List<SegmentEdgeRange> SegmentMap { get; set; } = new();
    /// <summary>For lights without Govee's LAN API (e.g. DreamView G1S Pro): drive them over
    /// Bluetooth LE from this PC when AmpUp knows the model. Off = cloud only.</summary>
    public bool UseBluetooth { get; set; } = true;
    /// <summary>The light's own camera-mode settings as read over Bluetooth ("00 00 32 06 01 32"),
    /// replayed when Screen Sync switches it to camera mode. Empty = not read yet.</summary>
    public string BleCameraMode { get; set; } = "";
    /// <summary>Screen Sync sends this Bluetooth light the colors of the screen, instead of switching it to its own camera.</summary>
    public bool BleScreenColors { get; set; }
    /// <summary>How many separate colors the light shows, found with "Test sections". 0 = the usual number for the model.</summary>
    public int Sections { get; set; }
    /// <summary>How Screen Sync spreads the screen over the light's sections.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public LightColorVariety ColorVariety { get; set; } = LightColorVariety.Smooth;
}

/// <summary>Smooth: the edge of the screen, blended. Vivid: looks further in, and sections differ more.</summary>
public enum LightColorVariety { Smooth, Vivid }

public enum ZoneSide { Full, Left, Right, Top, Bottom, LeftVertical, RightVertical }

public class SegmentEdgeRange
{
    public int Start { get; set; }          // first segment index (0-based, inclusive)
    public int End { get; set; }            // last segment index (inclusive)
    [JsonConverter(typeof(StringEnumConverter))]
    public ZoneSide Edge { get; set; } = ZoneSide.Top; // Left / Right / Top / Bottom
    /// <summary>false = segments run top→bottom (side edges) or left→right (top/bottom);
    /// true = the opposite direction.</summary>
    public bool Reverse { get; set; }
}

public enum DeviceCropMode { Content, FullScreen, Ambient }

public class ZoneDeviceMapping
{
    public string DeviceIp { get; set; } = "";
    public ZoneSide Side { get; set; } = ZoneSide.Full;
    public bool UseAutoSpatial { get; set; } = false;
    [JsonConverter(typeof(StringEnumConverter))]
    public DeviceCropMode CropMode { get; set; } = DeviceCropMode.Content;
}

/// <summary>Screen Sync crop: Off, Auto (only while a video fills the screen), Always.</summary>
public enum ScreenSyncCropMode { Off, Auto, Always }

/// <summary>What the sound does to the colors of Screen Sync.</summary>
public enum ScreenSoundMode
{
    Off,
    BassFlash, // every light jumps up on a bass hit
    Waves,     // each hit runs through the lights, one after the other
    VuFill,    // every light fills up with the loudness
}

public class ContentBounds
{
    public double LeftPct { get; set; } = 0;    // 0.0-0.5, inset from left edge
    public double RightPct { get; set; } = 0;   // 0.0-0.5, inset from right edge
    public double TopPct { get; set; } = 0;
    public double BottomPct { get; set; } = 0;
    public bool AutoDetect { get; set; } = true;
    /// <summary>Also treat flat grey sides (YouTube's shaded bars) as bars. Set by Auto mode only.</summary>
    [JsonIgnore]
    public bool FlatBars { get; set; }
}

public class ScreenSyncConfig
{
    public bool Enabled { get; set; } = false;
    public int MonitorIndex { get; set; } = 0;
    // Monitor identity, so capture follows the same screen when Windows reorders displays.
    // Empty in older configs, which fall back to MonitorIndex.
    public string MonitorDevicePath { get; set; } = "";
    public string MonitorFriendlyName { get; set; } = "";
    public string MonitorDeviceName { get; set; } = "";
    public int TargetFps { get; set; } = 30;
    public int ZoneCount { get; set; } = 8;
    public float Saturation { get; set; } = 1.5f;
    public int Sensitivity { get; set; } = 5;
    public bool CropBlackBars { get; set; } = true;
    /// <summary>Null in configs from before Auto existed: then CropBlackBars decides (Always / Off).</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public ScreenSyncCropMode? CropMode { get; set; }
    [JsonIgnore]
    public ScreenSyncCropMode EffectiveCropMode =>
        CropMode ?? (CropBlackBars ? ScreenSyncCropMode.Always : ScreenSyncCropMode.Off);
    public bool SyncToTurnUp { get; set; } = false;
    [JsonConverter(typeof(StringEnumConverter))]
    public ScreenSoundMode SoundMode { get; set; } = ScreenSoundMode.Off;
    /// <summary>1–100, from a gentle pulse to a full flash.</summary>
    public int SoundStrength { get; set; } = 60;
    public ContentBounds ContentBounds { get; set; } = new();
    public List<ZoneDeviceMapping> DeviceMappings { get; set; } = new();
}

// Ducking config (from DuckingEngine)
public class DuckingConfig
{
    public bool Enabled { get; set; } = false;
    public List<DuckingRule> Rules { get; set; } = new();
}

public class DuckingRule
{
    public string TriggerApp { get; set; } = "";
    public List<string> TargetApps { get; set; } = new();
    public int DuckPercent { get; set; } = 50;
    public int FadeInMs { get; set; } = 500;
    public int FadeOutMs { get; set; } = 200;
    public float ActivationThreshold { get; set; } = 0.01f;
}

// Auto-switch config (from AutoProfileSwitcher)
public class AutoSwitchConfig
{
    public bool Enabled { get; set; } = false;
    public List<AutoSwitchRule> Rules { get; set; } = new();
    public bool RevertToDefault { get; set; } = true;
    public string DefaultProfile { get; set; } = "Default";
}

public class AutoSwitchRule
{
    public string ProcessName { get; set; } = "";
    public string ProfileName { get; set; } = "";
}

public class ObsConfig
{
    public bool Enabled { get; set; } = false;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 4455;
    public string Password { get; set; } = "";
    /// <summary>Flash the knob lights when OBS saves a replay.</summary>
    public bool FlashOnReplaySave { get; set; } = true;
}

public class VoiceMeeterConfig
{
    public bool Enabled { get; set; } = false;
    public string InstallDirectory { get; set; } = "";
}

// ── Room Layout (3D spatial mapping for room lighting) ──

public class MonitorPlacement
{
    public double X { get; set; } = 6.0;       // center, feet from left wall
    public double Y { get; set; } = 1.0;       // near front wall (desk)
    public double Z { get; set; } = 3.5;       // desk height
    public double Rotation { get; set; } = 0;   // degrees
    public double WidthFt { get; set; } = 2.8;  // physical width (~34" ultrawide)
    public double HeightFt { get; set; } = 1.0;  // physical height
    public int MonitorIndex { get; set; } = 0;   // links to ScreenSyncConfig.MonitorIndex
}

public class RoomLayout
{
    public double WidthFt { get; set; } = 12.0;
    public double DepthFt { get; set; } = 10.0;
    public double HeightFt { get; set; } = 8.0;
    [JsonConverter(typeof(StringEnumConverter))]
    public EffectDirection Direction { get; set; } = EffectDirection.LeftToRight;
    public MonitorPlacement? Monitor { get; set; }
    public List<RoomDevicePlacement> Devices { get; set; } = new();
}

public class RoomDevicePlacement
{
    public string DeviceType { get; set; } = "govee"; // "govee" | "corsair"
    public string DeviceId { get; set; } = "";         // IP for Govee LAN, device ID for Corsair
    public string Name { get; set; } = "";
    public double X { get; set; } = 0;                 // feet from left wall
    public double Y { get; set; } = 0;                 // feet from front wall (depth)
    public double Z { get; set; } = 4.0;               // feet from floor (height)
    public double Rotation { get; set; } = 0;           // degrees, 0 = facing forward
    public double LengthFt { get; set; } = 1.5;        // physical length of the device
    public int SegmentCount { get; set; } = 1;          // cached segment count
    public bool Reversed { get; set; } = false;         // reverse segment order (right-to-left)
    public bool SplitLR { get; set; } = false;          // render as two halves (left + right unit)
    public double SplitGapFt { get; set; } = 2.0;      // gap between left and right halves in feet
}

public enum EffectDirection
{
    LeftToRight,
    FrontToBack,
    BottomToTop,
    Radial,
    Diagonal
}
