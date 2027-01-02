using System.Text.RegularExpressions;
using AmpUp.Views;

namespace AmpUp.Services;

/// <summary>What a key for the room lights or the fans can be set to: the effect, the music style, the VU Fill mode, the white, the fan mode.</summary>
internal static class RoomKeyChoices
{
    public const int CoolWhite = 6500;

    /// <summary>The choices for this action (the tag goes into the key's path), or null when it has none.</summary>
    public static List<(string Name, string Tag)>? For(string? action) => action switch
    {
        "room_effect" => Enum.GetValues<LightEffect>().Select(e => (Spaced(e.ToString()), e.ToString())).ToList(),
        "room_music_reactive" => Any(RoomView.MusicStyles.Select(s => (s.Name, s.Style.ToString()))),
        "room_vu_fill" => Any(RoomView.VuModes.Select(m => (m.Name, m.Mode.ToString()))),
        "room_screen_sound" => RoomView.ScreenSounds.Skip(1).Select(s => (s.Name, s.Mode.ToString())).Prepend(("Next one on each press", "")).ToList(),
        "room_light" => new() { ("Cool white", "6500"), ("Bright white", "4000"), ("Warm white", "2700"), ("Candle light", "1800") },
        "fan_mode" => FanKnobs.Modes.ToList(),
        _ => null,
    };

    public static bool Has(string? action) => action is "room_effect" or "room_music_reactive" or "room_vu_fill" or "room_light" or "room_screen_sound" or "fan_mode";

    /// <summary>A key without a choice uses whatever was picked last on the Room page.</summary>
    private static List<(string, string)> Any(IEnumerable<(string, string)> all) => all.Prepend(("Last used", "")).ToList();

    public static int KelvinOf(string? path) => int.TryParse(path, out int kelvin) ? kelvin : CoolWhite;

    /// <summary>"PositionFill" as "Position Fill".</summary>
    public static string Spaced(string name) => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
}
