using System.Runtime.InteropServices;
using System.Text;
using AmpUp.Core.Engine;

namespace AmpUp.Services;

/// <summary>
/// The light chips on the memory and the motherboard. It can write to their light registers and nothing else: the
/// memory's own settings sit on the same line. Runs in the helper only.
/// </summary>
internal sealed class PcLightsBus(ILightLine line) : IDisposable
{
    private const int SharedRam = 0x77, FirstRam = 0x70, LastRam = 0x76, AsRockChip = 0x6A;
    private static readonly int[] AsusChips = { 0x40, 0x4E, 0x4F };

    /// <summary>Two families of the same maker, with the same way to talk and different registers.</summary>
    private sealed record Registers(int Slot, int Address, int Direct, int Apply, int Colors);
    private static readonly Registers Xtreem = new(0xE0F8, 0xE0F9, 0xE020, 0xE02F, 0xE100);
    private static readonly Registers First = new(0x80F8, 0x80F9, 0x8020, 0x80A0, 0x8000), Second = First with { Colors = 0x8100 };

    private sealed record Chip(int Half, int Address, Registers Registers, int Lights, PcRamKind Kind)
    {
        public int Place(int along) => Kind == PcRamKind.Xtreem ? PcLightRules.PlaceInChip(along) : along;
    }

    private readonly List<Chip> _sticks = new();
    private Chip? _asus;
    private int[] _boardLights = Array.Empty<int>(); // ASRock: version 2 its zones, version 3 its lights
    private int _version;

    public IReadOnlyList<(PcRamKind Kind, int Lights)> Sticks => _sticks.Select(s => (s.Kind, s.Lights)).ToList();
    public PcBoardKind Board { get; private set; }

    public void Dispose() => line.Dispose();

    private static void Check(string what, int code) { if (code != 0) throw new BusException(what, code); }

    private int Transfer(int address, bool read, int command, LineData kind, ulong[] data, ulong[] answer)
    {
        bool light = address is AsRockChip or >= FirstRam and <= SharedRam || line.BoardMaker == 0x1043 && AsusChips.Contains(address);
        if (!light) throw new InvalidOperationException($"{address:X2} isn't a light chip");
        return line.Transfer(address, read, command, kind, data, answer);
    }

    private static ulong[] Packed(params byte[] bytes)
    {
        var all = new byte[40];
        all[0] = (byte)bytes.Length;
        bytes.CopyTo(all, 1);
        return MemoryMarshal.Cast<byte, ulong>(all).ToArray();
    }

    /// <returns>The value, or -1 when nobody is there.</returns>
    private int Read(int address, int register, LineData kind = LineData.ByteData)
    {
        var answer = new ulong[1];
        int code = Transfer(address, true, register, kind, Array.Empty<ulong>(), answer);
        if (code == 0) return (int)(answer[0] & 255);
        var error = new BusException($"read {address:X2}", code);
        return error.NobodyThere ? -1 : throw error;
    }

    private bool Answers(int address) => Read(address, 0, LineData.Byte) >= 0;

    // ── Memory ───────────────────────────────────────────────────────

    /// <summary>
    /// After power-on all sticks share one address, and two different answers at once hang the line. So they're only asked
    /// for values that are the same on each of them, and then every stick gets an address of its own.
    /// </summary>
    public void FindRam() => line.On(0, () =>
    {
        _sticks.Clear();
        for (int address = FirstRam; address <= LastRam && _sticks.Count < PcLightRules.MaxSticks; address++)
        {
            if (Answers(address)) Recognize(address);
            Thread.Sleep(2);
        }
        for (int slot = 0; slot <= LastRam - FirstRam && _sticks.Count < PcLightRules.MaxSticks; slot++)
        {
            int own = FirstRam + slot;
            if (_sticks.Any(s => s.Address == own)) continue;
            var registers = Read(SharedRam, 0xA0) switch
            {
                0x20 => Xtreem,
                0x00 when Read(SharedRam, 0xA5) == 0x05 && Read(SharedRam, 0xAF) == 0x0F => First,
                _ => null, // nobody left there, or another make
            };
            if (registers == null) return;
            if (Answers(own)) continue; // taken by something else
            Write(SharedRam, registers, registers.Slot, (byte)slot);
            Write(SharedRam, registers, registers.Address, (byte)(own << 1));
            Thread.Sleep(20);
            if (Answers(own)) Recognize(own);
        }
    });

    private void Recognize(int address)
    {
        if (Counts(address, 0x90, 0xA0, 0x80)) _sticks.Add(new Chip(0, address, Xtreem, PcLightRules.LightsPerStick, PcRamKind.Xtreem));
        else if (Counts(address, 0xA0, 0xAF, 0xA0) && Aura(0, address, memory: true) is { } chip) _sticks.Add(chip);
    }

    /// <summary>These chips can be told by a row of registers that just counts up.</summary>
    private bool Counts(int address, int from, int to, int minus)
    {
        for (int register = from; register <= to; register++)
            if (Read(address, register) != register - minus) return false;
        return true;
    }

    /// <summary>Which chip of the large family, by the name in it. Unknown ones are left alone.</summary>
    private Chip? Aura(int half, int address, bool memory)
    {
        string Text(int register, int length)
        {
            var name = new StringBuilder();
            for (int i = 0; i < length; i++) name.Append((char)ReadAt(address, First, register + i));
            return name.ToString().TrimEnd('\0', ' ', '\uFFFF');
        }
        if (memory && Text(0x1030, 6) == "Micron") return null;
        string model = Text(0x1000, 15);
        var registers = (memory, model) switch
        {
            (true, "DIMM_LED-0102" or "DIMM_LED-0103") or (false, "LED-0116" or "AUMA0-E8K4-0101") => First,
            (true, "AUDA0-E6K5-0101") or (false, "AUMA0-E6K5-0104" or "AUMA0-E6K5-0105" or "AUMA0-E6K5-0106") => Second,
            _ => null,
        };
        if (registers == null) return null;
        int lights = Math.Min(ReadAt(address, First, 0x1C02), registers == First ? 5 : PcLightRules.MostLights);
        return lights > 0 ? new Chip(half, address, registers, lights, PcRamKind.Aura) : null;
    }

    private void Point(int address, int register)
        => Check($"chip {address:X2}", Transfer(address, false, 0x00, LineData.WordData, new[] { (ulong)((register << 8 & 0xFF00) | register >> 8) }, new ulong[1]));

    private int ReadAt(int address, Registers _, int register)
    {
        if (address == SharedRam) throw new InvalidOperationException("several sticks would answer");
        Point(address, register);
        return Read(address, 0x81);
    }

    private void Write(int address, Registers r, int register, byte value)
    {
        bool allowed = address == SharedRam ? register == r.Slot || register == r.Address : (register == r.Direct || register == r.Apply) && value <= 1; // never "save"
        if (!allowed) throw new InvalidOperationException($"{register:X4} isn't a light register");
        Point(address, register);
        Check($"chip {address:X2}", Transfer(address, false, 0x01, LineData.ByteData, new ulong[] { value }, new ulong[1]));
    }

    private void Paint(Chip chip, int light, (byte R, byte G, byte B) c)
    {
        Point(chip.Address, chip.Registers.Colors + chip.Place(light) * 3);
        Check("color", Transfer(chip.Address, false, 0x03, LineData.Block, Packed(c.R, c.B, c.G), new ulong[1]));
    }

    private void Direct(Chip chip, bool on)
    {
        Write(chip.Address, chip.Registers, chip.Registers.Direct, (byte)(on ? 1 : 0));
        Write(chip.Address, chip.Registers, chip.Registers.Apply, 1);
    }

    /// <param name="lights">The lights to change, counted along the stick.</param>
    public void ShowRam(IReadOnlyList<(int Stick, int Along, (byte R, byte G, byte B) Color)> lights, bool takeOver) => line.On(0, () =>
    {
        foreach (var (stick, along, c) in lights) Paint(_sticks[stick], along, c);
        if (takeOver) foreach (var stick in _sticks) Direct(stick, true);
    });

    public void FreeRam() => line.On(0, () => { foreach (var stick in _sticks) Direct(stick, false); });

    // ── Motherboard ──────────────────────────────────────────────────

    /// <returns>What it shows by itself, for <see cref="FreeBoard"/>. The first byte is its mode.</returns>
    public byte[] FindBoard()
    {
        // Just after Amp Up starts the chip may not answer for a moment. Others can use the line between the tries.
        foreach (int pause in new[] { 50, 100, 200, 400, 800, 1200 })
        {
            try { return LookForBoard(); }
            catch (BusException ex) when (!ex.Stuck) { Retries++; Thread.Sleep(pause); }
        }
        return LookForBoard();
    }

    /// <summary>How often the motherboard had to be asked again.</summary>
    public int Retries { get; private set; }

    private byte[] LookForBoard()
    {
        byte[] own = Array.Empty<byte>();
        Board = PcBoardKind.None;
        _asus = null;
        for (int half = line.Halves - 1; half >= 0 && Board == PcBoardKind.None; half--)
        {
            int at = half;
            line.On(at, () =>
            {
                if (line.BoardMaker == 0x1849 && Answers(AsRockChip)) own = FindAsRock(at);
                else if (line.BoardMaker == 0x1043)
                    foreach (int address in AsusChips)
                        if (_asus == null && Answers(address) && Counts(address, 0xA0, 0xAF, 0xA0)) _asus = Aura(at, address, memory: false);
            });
            if (_asus != null) Board = PcBoardKind.Asus;
        }
        return own;
    }

    private int _half;

    private byte[] FindAsRock(int half)
    {
        if (ReadBoard(0x00) is not [(2 or 3) and var version, _]) return Array.Empty<byte>();
        if (ReadBoard(0x33) is not { Length: 6 } zones) return Array.Empty<byte>();
        (_half, _version, Board) = (half, version, PcBoardKind.AsRock);
        if (version == 3)
        {
            _boardLights = Enumerable.Range(0, Math.Min(zones.Take(5).Sum(z => z), 0x19)).ToArray();
            if (zones[5] > 0) _boardLights = _boardLights.Append(0x19).ToArray(); // the connector for strips
            byte mode = ReadBoard(0x30)[0];
            byte speed = mode is >= 0x12 and <= 0x1E ? ReadBoard(mode)[0] : (byte)0;
            return ReadBoard(0x34) is [var r, var g, var b, ..] ? new[] { mode, speed, r, g, b } : new byte[] { mode, speed, 0, 0, 0 };
        }
        // Version 2 has a mode for each zone, and the colors and speed are kept with the mode
        _boardLights = Enumerable.Range(0, 6).Where(z => zones[z] > 0).ToArray();
        var own = new List<byte> { 0 };
        foreach (int zone in _boardLights)
        {
            WriteBoard(0x31, (byte)zone);
            byte mode = ReadBoard(0x30)[0];
            var look = mode is > 0x10 and <= 0x20 ? ReadBoard(mode).Take(4).ToArray() : Array.Empty<byte>();
            if (own.Count == 1) own[0] = mode;
            own.AddRange(new[] { (byte)zone, mode, (byte)look.Length });
            own.AddRange(look.Concat(new byte[4 - look.Length]));
        }
        return own.ToArray();
    }

    private byte[] ReadBoard(int register)
    {
        var answer = new ulong[5];
        int code = 0;
        for (int i = 0; i < 4; i++) // the chip skips an answer now and then, mostly the first
        {
            if (i > 0) Thread.Sleep(15);
            code = Transfer(AsRockChip, true, register, LineData.Block, Array.Empty<ulong>(), answer);
            if (code == 0 || code == unchecked((int)0x800700AA)) break; // right, or hopeless
        }
        Check("board", code);
        Thread.Sleep(2);
        var bytes = MemoryMarshal.AsBytes(answer.AsSpan());
        return bytes.Slice(1, Math.Min((int)bytes[0], 32)).ToArray();
    }

    private void WriteBoard(int register, params byte[] value)
    {
        bool allowed = register is 0x30 or 0x31 || _version == 3 && register is 0x34 or >= 0x12 and <= 0x1E
            || _version == 2 && (register is >= 0x11 and <= 0x20 || register == 0x32 && value is [0]);
        if (!allowed) throw new InvalidOperationException($"{register:X2} isn't a light register");
        Check("board", Transfer(AsRockChip, false, register, LineData.Block, Packed(value), new ulong[1]));
        Thread.Sleep(2);
    }

    /// <summary>One color everywhere. A light at a time, so the memory isn't kept waiting between the steps.</summary>
    public IEnumerable<bool> ShowBoard((byte R, byte G, byte B) c)
    {
        if (_asus is { } asus)
        {
            for (int i = 0; i < asus.Lights; i++) { int light = i; line.On(asus.Half, () => Paint(asus, light, c)); yield return true; }
            line.On(asus.Half, () => Direct(asus, true));
            yield break;
        }
        if (_version == 3) { line.On(_half, () => WriteBoard(0x30, 0x11)); yield return true; }
        foreach (int light in _boardLights)
        {
            line.On(_half, () =>
            {
                if (_version == 2) WriteBoard(0x32, 0);
                WriteBoard(0x31, (byte)light);
                if (_version == 2) WriteBoard(0x30, 0x11);
                WriteBoard(_version == 2 ? 0x11 : 0x34, c.R, c.G, c.B);
            });
            yield return true;
        }
    }

    public void FreeBoard(byte[] own)
    {
        if (_asus is { } asus) { line.On(asus.Half, () => Direct(asus, false)); return; }
        if (Board != PcBoardKind.AsRock) return;
        if (_version == 3)
        {
            if (own is not [>= 0x10 and <= 0x1E, _, _, _, _]) return;
            if (own[0] == 0x11) { foreach (var _ in ShowBoard((own[2], own[3], own[4]))) { } return; }
            line.On(_half, () =>
            {
                WriteBoard(0x30, own[0]);
                if (own[0] != 0x10) WriteBoard(own[0], own[1]);
            });
            return;
        }
        if (own.Length % 7 != 1) return;
        line.On(_half, () =>
        {
            for (int i = 1; i < own.Length; i += 7)
            {
                var (zone, mode, length) = (own[i], own[i + 1], own[i + 2]);
                if (!_boardLights.Contains(zone) || mode is < 0x10 or > 0x20 || length > 4) continue;
                WriteBoard(0x31, zone);
                WriteBoard(0x30, mode);
                if (length > 0 && mode != 0x10) WriteBoard(mode, own.AsSpan(i + 3, length).ToArray());
            }
        });
    }
}
