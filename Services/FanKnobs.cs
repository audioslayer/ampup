using AmpUp.Core.Services;
using Material.Icons;
using Color = System.Windows.Media.Color;

namespace AmpUp.Services;

/// <summary>What knobs and keys can do for Corsair fans. The speeds themselves are in <see cref="CorsairFans"/>.</summary>
public static class FanKnobs
{
    public sealed record Choice(string Target, FanGroup Group, string Name, string What, MaterialIconKind Icon, Color Color, string Keywords);

    public static readonly Choice[] All =
    {
        new("corsair_case_fan", FanGroup.All, "All fans", "Speed of every Corsair fan", MaterialIconKind.Fan, Color.FromRgb(0x4D, 0xD0, 0xE1), "corsair case fan speed cooling icue"),
        new("corsair_link_fans", FanGroup.LinkHub, "iCUE LINK fans", "Speed of the fans on the iCUE LINK hub", MaterialIconKind.Fan, Color.FromRgb(0x29, 0xB6, 0xF6), "corsair link hub fan speed cooling"),
        new("corsair_commander_fans", FanGroup.Commander, "Commander fans", "Speed of the fans on the Commander CORE XT", MaterialIconKind.Fan, Color.FromRgb(0x69, 0xF0, 0xAE), "corsair commander core xt fan speed cooling"),
    };

    /// <summary>What makes sense with the hubs in this PC, and whatever a knob already has.</summary>
    public static List<Choice> Offered(AppConfig? config)
    {
        var (link, commander) = CorsairFans.Plugged();
        bool InUse(string target) => config != null && config.Knobs.Concat(config.N3.Knobs).Any(k => k.Target == target);
        return All.Where(c => InUse(c.Target) || c.Group switch { FanGroup.All => link || commander, _ => link && commander }).ToList();
    }

    /// <summary>The choices of an N3 or Turn Up key, as (name, path).</summary>
    public static readonly (string Name, string Tag)[] Modes =
    {
        ("Auto (iCUE decides)", "auto"), ("Quiet (30%)", "quiet"), ("Balanced (55%)", "balanced"), ("Full speed", "full"),
    };

    public const string Coolant = "corsair_coolant", FanRpm = "corsair_fan_rpm", PumpRpm = "corsair_pump_rpm", LinkRpm = "corsair_link_rpm", CommanderRpm = "corsair_commander_rpm";

    public static Choice? Find(string? target) => All.FirstOrDefault(c => string.Equals(c.Target, target, StringComparison.OrdinalIgnoreCase));

    public static string ModeOf(string? path) => Modes.Any(m => m.Tag == path?.Trim()) ? path!.Trim() : "auto";

    /// <summary>The speed these fans are set to now, 0 to 1, or null for other targets and when it isn't known.</summary>
    public static float? LevelOf(string? target, CorsairFans? fans) => Find(target) is { } choice && fans?.Percent(choice.Group) is { } percent ? percent / 100f : null;

    /// <summary>Whether anything in here needs the hubs, so they can be left alone otherwise.</summary>
    public static bool UsedIn(AppConfig config)
    {
        var n3 = config.N3;
        var knobs = config.Knobs.Concat(n3.Knobs).Concat(n3.EncoderContexts.Concat(n3.Folders.SelectMany(f => f.EncoderContexts)).SelectMany(c => c.Knobs));
        var buttons = config.Buttons.Concat(n3.Buttons).Concat(n3.Folders.SelectMany(f => f.Buttons));
        var keys = n3.DisplayKeys.Concat(n3.Folders.SelectMany(f => f.DisplayKeys));
        return knobs.Any(k => Find(k.Target) != null)
            || buttons.Any(b => b.Action == "fan_mode" || b.HoldAction == "fan_mode" || b.DoublePressAction == "fan_mode" || b.ToggleActionA == "fan_mode" || b.ToggleActionB == "fan_mode"
                || b.ActionSequence?.Any(s => s.Action == "fan_mode") == true)
            || keys.Any(k => k.DisplayType == DisplayKeyType.HardwareMonitor && (IsReading(k.HardwareMetricSource) || IsReading(k.HardwareSecondSource)));
    }

    public static bool IsReading(string? source) => source is Coolant || IsSpeed(source);
    public static bool IsSpeed(string? source) => source is FanRpm or PumpRpm or LinkRpm or CommanderRpm;

    public static string LabelOf(string source) => source switch { Coolant => "Coolant", PumpRpm => "Pump", LinkRpm => "LINK", CommanderRpm => "Cmdr", _ => "Fans" };

    /// <summary>A reading for a key: its name, its text and how full a gauge is.</summary>
    public static (string Label, string Text, float Gauge)? Read(string source, CorsairFans? fans, float gaugeMax = 0f)
    {
        var (value, text, from, to) = source switch
        {
            Coolant => (fans?.Coolant, "\u00B0", 20.0, 60.0),
            PumpRpm => ((double?)fans?.Rpm(FanGroup.Pump), " RPM", 0.0, 3200.0),
            _ => ((double?)fans?.Rpm(source switch { LinkRpm => FanGroup.LinkHub, CommanderRpm => FanGroup.Commander, _ => FanGroup.All }), " RPM", 0.0, 2400.0),
        };
        if (value is not { } now) return null;
        if (gaugeMax > 0f) (from, to) = (0, gaugeMax);
        return (LabelOf(source), $"{now:0}{text}", (float)Math.Clamp((now - from) / (to - from), 0, 1));
    }
}
