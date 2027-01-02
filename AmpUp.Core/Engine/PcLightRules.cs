namespace AmpUp.Core.Engine;

/// <summary>The chip on a memory stick: T-Force Xtreem, or the one most other makes use.</summary>
public enum PcRamKind : byte { Xtreem = 1, Aura = 2 }

public enum PcBoardKind : byte { None, AsRock, Asus }

/// <summary>What the lights on the memory and the motherboard need, without touching them.</summary>
public static class PcLightRules
{
    public const int LightsPerStick = 15;
    public const int MaxSticks = 4, MostLights = 20; // four times twenty colors fit in one message

    /// <summary>The strip in a stick is folded in half: where a light, counted along the stick, sits in the chip.</summary>
    public static int PlaceInChip(int along) => along % 2 == 0 ? along / 2 : LightsPerStick - 1 - along / 2;

    /// <summary>Worth sending? Every light takes a moment on a slow line, so steps nobody sees are left out.</summary>
    public static bool Differs((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        if (a == b) return false;
        bool dark = b is { R: 0, G: 0, B: 0 } || a is { R: 0, G: 0, B: 0 };
        return dark || Math.Abs(a.R - b.R) >= 6 || Math.Abs(a.G - b.G) >= 6 || Math.Abs(a.B - b.B) >= 6;
    }

    /// <summary>What the helper found: a kind and a number of lights for each stick, the board, and what the board shows by itself.</summary>
    public static byte[] PackFound(IReadOnlyList<(PcRamKind Kind, int Lights)> sticks, PcBoardKind board, byte[] own)
        => new[] { (byte)sticks.Count }.Concat(sticks.SelectMany(s => new[] { (byte)s.Kind, (byte)s.Lights })).Append((byte)board).Concat(own).ToArray();

    public static (List<(PcRamKind Kind, int Lights)> Sticks, PcBoardKind Board, byte[] Own)? ReadFound(byte[] body)
    {
        if (body.Length < 2 || body[0] > MaxSticks || body.Length < 2 + body[0] * 2) return null;
        var sticks = Enumerable.Range(0, body[0]).Select(i => ((PcRamKind)body[1 + i * 2], (int)body[2 + i * 2])).ToList();
        int board = 1 + body[0] * 2;
        return (sticks, (PcBoardKind)body[board], body[(board + 1)..]);
    }

    public static (byte R, byte G, byte B) Dim((byte R, byte G, byte B) c, int percent)
    {
        int p = Math.Clamp(percent, 0, 100);
        return ((byte)(c.R * p / 100), (byte)(c.G * p / 100), (byte)(c.B * p / 100));
    }

    /// <summary>The same color at full strength, or null for one too dark to tell.</summary>
    public static (byte R, byte G, byte B)? Full((byte R, byte G, byte B) c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        return max < 40 ? null : ((byte)(c.R * 255 / max), (byte)(c.G * 255 / max), (byte)(c.B * 255 / max));
    }
}

/// <summary>
/// The motherboard shows one color and may store each one for good, so it follows what the user
/// picks right away, and what an effect does by itself at most about once a minute.
/// </summary>
public sealed class BoardPace
{
    public const int Spare = 5;
    public const int RefillMs = 60_000;
    private const int SteadyMs = 1500, PatienceMs = 10_000, ChoiceMs = 1200; // a choice: after the fade, and once while dragging a slider

    private double _left = Spare;
    private long _last, _since, _waiting = -1, _choice = -1;
    private (byte R, byte G, byte B)? _shown;
    private (byte R, byte G, byte B) _near;

    /// <returns>The color to show now, or null to leave it.</returns>
    public (byte R, byte G, byte B)? Step((byte R, byte G, byte B) room, long now)
    {
        if (_last != 0) _left = Math.Min(Spare, _left + (now - _last) / (double)RefillMs);
        _last = now;
        if (Distance(room, _near) > 40) (_near, _since) = (room, now);
        if (_choice >= 0 || _shown == null)
        {
            if (now < _choice) return null;
            _choice = _waiting = -1;
            if (_shown == room) return null;
            _shown = room;
            return room;
        }
        if (_shown is { } shown && Distance(room, shown) < 60)
        {
            if (now - _since >= SteadyMs) _waiting = -1; // passing by the old color doesn't count
            return null;
        }
        if (_waiting < 0) _waiting = now;
        bool settled = now - _since >= SteadyMs || now - _waiting >= PatienceMs;
        if (!settled || _left < 1) return null;
        _left--;
        _waiting = -1;
        _shown = room;
        return room;
    }

    /// <summary>The user picked something: the color it has in a moment goes out, however often it changed before.</summary>
    public void Choose(long now) => _choice = now + ChoiceMs;

    /// <summary>It shows something else now, so the next color counts as new.</summary>
    public void Forget() => _shown = null;

    private static int Distance((byte R, byte G, byte B) a, (byte R, byte G, byte B) b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
}

/// <summary>What Amp Up and its helper say to each other: a letter, a length, and up to 255 bytes.</summary>
public static class PcLightWire
{
    public const string Pipe = "AmpUp.PcLights";
    /// <summary>To the helper: colors for all sticks, the board's color, memory or board back to their own lights, look again,
    /// what the board showed before Amp Up ever touched it.</summary>
    public const byte Ram = (byte)'R', Board = (byte)'B', FreeRam = (byte)'r', FreeBoard = (byte)'b', Again = (byte)'A', Own = (byte)'O';
    /// <summary>From the helper: what it found, and why it can't go on.</summary>
    public const byte Found = (byte)'F', Trouble = (byte)'T';

    public static byte[] Pack(byte kind, ReadOnlySpan<byte> body)
    {
        if (body.Length > 255) throw new ArgumentException("too long", nameof(body));
        var message = new byte[2 + body.Length];
        message[0] = kind;
        message[1] = (byte)body.Length;
        body.CopyTo(message.AsSpan(2));
        return message;
    }

    /// <returns>Null when the other side is gone.</returns>
    public static async Task<(byte Kind, byte[] Body)?> ReadAsync(Stream from, CancellationToken ct)
    {
        var head = new byte[2];
        if (await from.ReadAtLeastAsync(head, 2, false, ct).ConfigureAwait(false) < 2) return null;
        var body = new byte[head[1]];
        if (body.Length > 0 && await from.ReadAtLeastAsync(body, body.Length, false, ct).ConfigureAwait(false) < body.Length) return null;
        return (head[0], body);
    }
}
