namespace AmpUp.Core.Protocol;

/// <summary>
/// Tells a turned Turn Up knob from a noisy one. A worn knob flickers by a few steps while nobody touches it, so a
/// knob that has been still needs a clearer move to wake up; while it is being turned, small steps count.
/// </summary>
public sealed class KnobFilter
{
    private const int Turning = 5, Resting = 12; // of 1023 steps
    private const long RestAfterMs = 1500;

    private readonly int[] _raw = { -1, -1, -1, -1, -1 }, _value = { -1, -1, -1, -1, -1 };
    private readonly long[] _moved = new long[5];

    /// <summary>The device reported where the knob is, without anyone turning it.</summary>
    public int Set(int idx, int raw)
    {
        _raw[idx] = raw;
        return _value[idx] = Snap(raw, _value[idx]);
    }

    /// <summary>True if this is a turn, with the value (0–1023) to use.</summary>
    public bool Turn(int idx, int raw, long now, out int value)
    {
        value = _value[idx];
        bool toZero = raw == 0 && _raw[idx] > 0; // all the way down always counts, also from just above it
        if (!toZero && _raw[idx] >= 0 && Math.Abs(raw - _raw[idx]) < (now - _moved[idx] > RestAfterMs ? Resting : Turning)) return false;
        _raw[idx] = raw;
        _moved[idx] = now;
        value = Snap(raw, _value[idx]);
        if (value == _value[idx]) return false; // still at the top
        _value[idx] = value;
        return true;
    }

    /// <summary>Knobs may not reach the very end, so near the top counts as the top, until it is clearly left again.</summary>
    private static int Snap(int raw, int last) => raw > (last == 1023 ? 990 : 1000) ? 1023 : raw;
}
