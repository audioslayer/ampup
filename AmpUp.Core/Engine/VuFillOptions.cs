using AmpUp.Core.Models;

namespace AmpUp.Core.Engine;

/// <summary>One plain-language VU Fill setting: a few named choices, each standing for one or more config values.</summary>
public sealed record VuFillOption(string Title, string Help, (string Name, int[] Values)[] Choices,
    Func<AmbienceConfig, int[]> Get, Action<AmbienceConfig, int[]> Set)
{
    /// <summary>Index of the choice matching the saved values, or -1 when they were tuned by hand.</summary>
    public int IndexOf(AmbienceConfig cfg)
    {
        var current = Get(cfg);
        return Array.FindIndex(Choices, c => c.Values.SequenceEqual(current));
    }
}

/// <summary>The settings each VU Fill mode shows on the Room page.</summary>
public static class VuFillOptions
{
    private static readonly VuFillOption ReactsTo = new("REACTS TO",
        "Which part of the music sets off the lights.\nSub bass: only the deepest rumble.\nKick drum: the main beat. Best for most music.\nBass + drums: everything low.\nSnare: the sharper hits between the kicks.",
        new[] { ("Sub bass", new[] { 45, 40 }), ("Kick drum", new[] { 110, 140 }), ("Bass + drums", new[] { 200, 360 }), ("Snare", new[] { 350, 300 }) },
        c => new[] { c.VuBeatFrequencyHz, c.VuBeatWidthHz },
        (c, v) => (c.VuBeatFrequencyHz, c.VuBeatWidthHz) = (v[0], v[1]));

    private static readonly VuFillOption Movement = new("MOVEMENT",
        "How the lights rise and fade.\nSnappy: sharp flashes that cut off quickly.\nSlow: soft swells that linger.",
        new[] { ("Snappy", new[] { 5, 90 }), ("Balanced", new[] { 20, 180 }), ("Smooth", new[] { 60, 350 }), ("Slow", new[] { 120, 700 }) },
        c => new[] { c.VuAttackMs, c.VuReleaseMs },
        (c, v) => (c.VuAttackMs, c.VuReleaseMs) = (v[0], v[1]));

    private static readonly VuFillOption QuietSounds = new("QUIET SOUNDS",
        "How loud something must be before the lights react. Pick a higher one if the room never goes dark.",
        new[] { ("Show all", new[] { 0 }), ("Skip faint", new[] { 12 }), ("Skip quiet", new[] { 25 }), ("Loud only", new[] { 45 }) },
        c => new[] { c.VuBeatGate },
        (c, v) => c.VuBeatGate = v[0]);

    private static readonly VuFillOption Raindrops = new("RAINDROPS",
        "How many drops a strong beat launches.",
        new[] { ("Few", new[] { 1 }), ("Normal", new[] { 3 }), ("Many", new[] { 5 }) },
        c => new[] { c.VuDropDensity },
        (c, v) => c.VuDropDensity = v[0]);

    private static readonly VuFillOption Trails = new("TRAILS",
        "How long each drop keeps glowing behind it as it falls.",
        new[] { ("Short", new[] { 25 }), ("Medium", new[] { 65 }), ("Long", new[] { 100 }) },
        c => new[] { c.VuTrailLength },
        (c, v) => c.VuTrailLength = v[0]);

    private static readonly VuFillOption PeakDot = new("PEAK DOT",
        "What the dot at the top does after a loud moment: drop straight back, or float down slowly.",
        new[] { ("Drops fast", new[] { 5, 20 }), ("Normal", new[] { 3, 65 }), ("Floats", new[] { 1, 100 }) },
        c => new[] { c.VuDropDensity, c.VuTrailLength },
        (c, v) => (c.VuDropDensity, c.VuTrailLength) = (v[0], v[1]));

    private static VuFillOption Strength(string title, string help, bool canTurnOff) => new(title, help,
        (canTurnOff ? new[] { ("Off", new[] { 0 }) } : Array.Empty<(string, int[])>())
            .Concat(new[] { ("Soft", new[] { 35 }), ("Normal", new[] { 70 }), ("Strong", new[] { 100 }) }).ToArray(),
        c => new[] { c.VuBeatFlash },
        (c, v) => c.VuBeatFlash = v[0]);

    private static readonly VuFillOption RoomFlash = Strength("ROOM FLASH", "Lights up the whole room a little on every beat, on top of the rain.", true);
    private static readonly VuFillOption Sparkle = Strength("SPARKLE", "Adds a white glint to the peak dot on every beat.", true);
    private static readonly VuFillOption Bloom = Strength("BLOOM", "How bright the wave is that spreads out from the middle on every beat.", false);

    private static readonly VuFillOption Flow = new("TAIL",
        "How much of the last moments stays on the light: a short burst, or a long river.",
        new[] { ("Short", new[] { 25 }), ("Medium", new[] { 65 }), ("Long", new[] { 100 }) },
        c => new[] { c.VuTrailLength },
        (c, v) => c.VuTrailLength = v[0]);

    private static readonly VuFillOption Blocks = new("BLOCKS",
        "How many blocks light up on a strong beat.",
        new[] { ("One", new[] { 1 }), ("Some", new[] { 3 }), ("Most", new[] { 5 }) },
        c => new[] { c.VuDropDensity },
        (c, v) => c.VuDropDensity = v[0]);

    private static readonly VuFillOption Water = new("WATER",
        "How long the ripples keep running before the water is still again.",
        new[] { ("Calms fast", new[] { 25 }), ("Normal", new[] { 65 }), ("Restless", new[] { 100 }) },
        c => new[] { c.VuTrailLength },
        (c, v) => c.VuTrailLength = v[0]);

    private static readonly VuFillOption Sparks = Strength("SPARKS", "How bright it flashes where bass and high notes meet.", true);

    /// <summary>Modes that run along every light by themselves, instead of once through the room.</summary>
    public static bool RepeatsOnEachLight(VuFillMode mode) =>
        mode is VuFillMode.Rainfall or VuFillMode.Drip or VuFillMode.River or VuFillMode.HeadOn or VuFillMode.Ripples;

    public static IReadOnlyList<VuFillOption> For(VuFillMode mode) => mode switch
    {
        // No QUIET SOUNDS for the two beat-launched modes: Sensitivity decides which beats count, the gate barely shows
        VuFillMode.Rainfall => new[] { ReactsTo, Movement, Raindrops, Trails, RoomFlash },
        VuFillMode.Pulse => new[] { ReactsTo, Movement, Bloom },
        VuFillMode.Drip => new[] { ReactsTo, Movement, QuietSounds, PeakDot, Sparkle },
        VuFillMode.River => new[] { Flow },
        VuFillMode.HeadOn => new[] { Movement, QuietSounds, Sparks },
        VuFillMode.Pads => new[] { ReactsTo, Movement, Blocks },
        VuFillMode.Ripples => new[] { ReactsTo, Water },
        _ => new[] { Movement, QuietSounds },
    };
}
