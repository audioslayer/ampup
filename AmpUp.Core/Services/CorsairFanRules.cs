namespace AmpUp.Core.Services;

/// <summary>Which fans a knob turns.</summary>
public enum FanGroup { All, LinkHub, Commander, Pump }

/// <summary>How much the PC needs cooling, whatever the knobs say.</summary>
public enum FanHeat { Normal, Warm, Hot }

/// <summary>What Amp Up may do to fan and pump speeds. Nothing in here talks to hardware.</summary>
public static class CorsairFanRules
{
    /// <summary>iCUE's own lowest fan speed. Slower, and some fans stop.</summary>
    public const int SlowestFan = 20;
    /// <summary>A liquid cooler with a slow pump can report a failure.</summary>
    public const int SlowestPump = 50;

    private const double WarmCoolant = 45, HotCoolant = 52, WarmGpu = 84, HotGpu = 90, Back = 3;

    public static int Allowed(int percent, bool pump) => Math.Clamp(percent, pump ? SlowestPump : SlowestFan, 100);

    /// <summary>What a fan gets: the knob's speed, unless it's warm and iCUE wants more.</summary>
    public static int Effective(int wanted, int icue, bool pump, FanHeat heat) => heat switch
    {
        FanHeat.Hot => 100,
        FanHeat.Warm => Math.Max(Allowed(wanted, pump), Math.Max(icue, pump ? 80 : 60)),
        _ => Allowed(wanted, pump),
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
