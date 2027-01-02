namespace AmpUp.Core.Services;

/// <summary>Which fans a knob turns. Pumps are only read, never set: iCUE runs them.</summary>
public enum FanGroup { All, LinkHub, Commander, Pump }

/// <summary>How much the PC needs cooling, whatever the knobs say.</summary>
public enum FanHeat { Normal, Warm, Hot }

/// <summary>What Amp Up may do to fan speeds. Nothing in here talks to hardware.</summary>
public static class CorsairFanRules
{
    /// <summary>The lowest speed when nothing tells how warm it gets, because some fans stop below it.</summary>
    public const int SlowestUnwatched = 20;

    private const double WarmCoolant = 45, HotCoolant = 52, WarmGpu = 84, HotGpu = 90, Back = 3;

    /// <summary>All the way down is fine as long as the coolant can bring the fans back.</summary>
    public static int Lowest(double? coolant) => coolant is null ? SlowestUnwatched : 0;

    /// <summary>What a fan gets: the knob's speed, unless it's warm and iCUE wants more.</summary>
    public static int Effective(int wanted, int icue, int lowest, FanHeat heat) => heat switch
    {
        FanHeat.Hot => 100,
        FanHeat.Warm => Math.Max(wanted, Math.Max(icue, 60)),
        _ => Math.Clamp(wanted, lowest, 100),
    };

    /// <summary>Steps down only after it has cooled a little, so fans don't go up and down all the time.</summary>
    public static FanHeat Heat(FanHeat now, double? coolant, double? gpu)
    {
        bool Over(double c, double g, FanHeat level)
        {
            double slack = now >= level ? Back : 0;
            return coolant >= c - slack || gpu >= g - slack;
        }
        return Over(HotCoolant, HotGpu, FanHeat.Hot) ? FanHeat.Hot : Over(WarmCoolant, WarmGpu, FanHeat.Warm) ? FanHeat.Warm : FanHeat.Normal;
    }

    /// <summary>What an iCUE LINK device is, from its type number: a fan, a pump, or null for anything Amp Up leaves alone.</summary>
    public static bool? IsLinkPump(byte type, byte variant) => type switch
    {
        0x01 or 0x02 or 0x03 or 0x04 or 0x0f or 0x13 => false,
        0x07 or 0x0c or 0x11 or 0x19 => true,
        0x1a => variant == 0x01,
        _ => null, // power supplies, graphics card blocks, memory and VRM coolers
    };

    public static bool InGroup(FanGroup group, bool link, bool pump) => group switch
    {
        FanGroup.Pump => pump,
        FanGroup.LinkHub => link && !pump,
        FanGroup.Commander => !link && !pump,
        _ => !pump,
    };
}
