using Material.Icons;
using Color = System.Windows.Media.Color;

namespace AmpUp.Services;

/// <summary>What a knob can do for the room lights besides their brightness.</summary>
public static class RoomKnobs
{
    public const string Effect = "room_effect_cycle", Speed = "room_speed", White = "room_white";
    public const int Warmest = 1800, Coolest = 6500;

    public sealed record Choice(string Target, string Name, string What, MaterialIconKind Icon, Color Color, string Keywords);

    public static readonly Choice[] All =
    {
        new(Effect, "Room effect", "Twist through your favorite room effects", MaterialIconKind.PaletteOutline, Color.FromRgb(0xE8, 0x6F, 0xFF), "room browse favorites scene lights"),
        new(Speed, "Room effect speed", "How fast the room effect moves", MaterialIconKind.Speedometer, Color.FromRgb(0x4D, 0xD0, 0xE1), "room speed lights animation"),
        new(White, "Room white light", "White light on all room lights, from warm to cool", MaterialIconKind.WeatherSunny, Color.FromRgb(0xFF, 0xC1, 0x6B), "room white temperature kelvin warm cool lights"),
    };

    public static Choice? Find(string? target) => All.FirstOrDefault(c => string.Equals(c.Target, target, StringComparison.OrdinalIgnoreCase));

    /// <summary>These have a level from 0 to 1. Browsing effects only has steps.</summary>
    public static bool HasLevel(string? target) => target is Speed or White;

    public static int KelvinAt(float level) => Warmest + (int)MathF.Round(Math.Clamp(level, 0f, 1f) * (Coolest - Warmest) / 50f) * 50;

    /// <summary>Where the setting is now, or null for other targets.</summary>
    public static float? LevelOf(string? target, AmbienceConfig room) => target switch
    {
        Speed => Math.Clamp(room.RoomEffectSpeed, 1, 100) / 100f,
        White => Math.Clamp((room.RoomTemperatureKelvin - Warmest) / (float)(Coolest - Warmest), 0f, 1f),
        _ => null,
    };

    /// <summary>The effects a knob or key steps through: the favorites, or the painted scenes until there are two.</summary>
    public static List<LightEffect> Pool(AppConfig config)
    {
        var favorites = (config.FavoriteEffects ?? new()).Select(n => Enum.TryParse<LightEffect>(n, true, out var e) ? e : (LightEffect?)null)
            .Where(e => e is not null and not LightEffect.Off).Select(e => e!.Value).Distinct().ToList();
        return favorites.Count >= 2 ? favorites : Enum.GetValues<LightEffect>().Where(AmpUp.Core.Engine.RoomScenes.Has).ToList();
    }

    /// <summary>The effect that many steps from <paramref name="now"/>, round and round. 0 steps = a random other one.</summary>
    public static LightEffect Step(List<LightEffect> pool, LightEffect? now, int steps, Random random)
    {
        int at = now is { } effect ? pool.IndexOf(effect) : -1;
        if (steps == 0)
        {
            var others = pool.Where((_, i) => i != at).ToList();
            return others.Count > 0 ? others[random.Next(others.Count)] : pool[0];
        }
        if (at < 0) at = steps > 0 ? -1 : 0; // something else plays: start at the first or the last
        return pool[((at + steps) % pool.Count + pool.Count) % pool.Count];
    }
}
