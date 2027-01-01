namespace AmpUp.Core.Services;

public enum LogitechKind { Other, Mouse, Keyboard, Headset, Speakers, MousePad }

/// <summary>
/// Logitech's own device language (HID++ 2.0), as far as lights need it. Works without G HUB. Pure functions: no HID here.
///
/// Packets are 20 bytes: 11, the device (1-7 behind a receiver, FF on a cable), the feature's index, function and our
/// tag in one byte, then up to 16 parameters. Two features set colors, and a device has one of them:
///   8070 (older): 1 zone info, 2 effect info, 3 set effect, 7 / 8 read / set who controls the lights
///   8071 (newer): 0 info about everything, 1 set effect, 5 who controls the lights
/// Checked on a G502 Lightspeed (8070). 8071 follows what Solaar and OpenRGB document.
/// </summary>
public static class LogitechProtocol
{
    public const int VendorId = 0x046D;
    public const byte Tag = 0x0A; // marks our questions, so answers to other programs aren't mistaken for ours
    public const ushort FeatureDevice = 0x0003, FeatureName = 0x0005, FeatureBatteryLevel = 0x1000, FeatureBatteryVoltage = 0x1001,
        FeatureBattery = 0x1004, FeatureColorLeds = 0x8070, FeatureRgb = 0x8071;
    public const int PlainColor = 1; // the effect that is just one color

    public static byte[] Packet(byte device, byte feature, int function, params byte[] data)
    {
        var p = new byte[20];
        (p[0], p[1], p[2], p[3]) = (0x11, device, feature, (byte)(function << 4 | Tag));
        Array.Copy(data, 0, p, 4, Math.Min(data.Length, 16));
        return p;
    }

    public static bool IsAnswer(byte[] got, byte[] asked) =>
        got.Length >= 7 && got[1] == asked[1] && got[2] == asked[2] && got[3] == asked[3];

    /// <summary>FF in the place of the feature (8F from older receivers), then what was asked.</summary>
    public static bool IsRefusal(byte[] got, byte[] asked) =>
        got.Length >= 6 && got[1] == asked[1] && got[2] is 0xFF or 0x8F && got[3] == asked[2] && got[4] == asked[3];

    /// <summary>One plain color for a zone. It isn't stored, so the device's own lighting comes back after a restart.</summary>
    public static byte[] Color(byte device, byte feature, bool rgb, byte zone, byte effect, byte r, byte g, byte b)
    {
        var data = new byte[13];
        (data[0], data[1], data[2], data[3], data[4]) = (zone, effect, r, g, b);
        if (rgb) data[12] = 1;  // in memory only; 0 means something else here
        else data[5] = 2;       // at once, no fading
        return Packet(device, feature, rgb ? 1 : 3, data);
    }

    /// <summary>Takes the lights over from the device, or gives them back.</summary>
    public static byte[] Control(byte device, byte feature, bool rgb, bool take) => rgb
        ? Packet(device, feature, 5, 1, (byte)(take ? 3 : 0), (byte)(take ? 5 : 0))
        : Packet(device, feature, 8, (byte)(take ? 1 : 0), (byte)(take ? 1 : 0));

    public static byte[] AskControl(byte device, byte feature, bool rgb) => Packet(device, feature, rgb ? 5 : 7);

    public static bool HasControl(byte[] answer, bool rgb) => rgb ? answer[5] != 0 : answer[4] != 0;

    public static LogitechKind KindOf(int type, string name)
    {
        if (name.Contains("powerplay", StringComparison.OrdinalIgnoreCase)) return LogitechKind.MousePad;
        return type switch { 0 or 2 => LogitechKind.Keyboard, 3 or 5 => LogitechKind.Mouse, 8 => LogitechKind.Headset, 14 => LogitechKind.Speakers, _ => LogitechKind.Other };
    }

    public static string ZoneName(int location) => location switch
    {
        1 or 6 => "Main light", 2 => "Logo", 3 => "Left side", 4 => "Right side", 5 => "All lights", >= 7 and <= 11 => $"Light {location - 5}", _ => "Light",
    };

    private static readonly (int Millivolt, int Percent)[] Voltages =
        { (4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50), (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0) };

    /// <summary>How full a battery is that only tells its voltage.</summary>
    public static int PercentOf(int millivolt)
    {
        if (millivolt >= Voltages[0].Millivolt) return 100;
        for (int i = 1; i < Voltages.Length; i++)
            if (millivolt >= Voltages[i].Millivolt)
            {
                var (low, high) = (Voltages[i], Voltages[i - 1]);
                return low.Percent + (high.Percent - low.Percent) * (millivolt - low.Millivolt) / (high.Millivolt - low.Millivolt);
            }
        return 0;
    }
}
