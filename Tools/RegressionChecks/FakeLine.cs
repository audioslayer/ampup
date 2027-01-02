using System.Runtime.InteropServices;
using AmpUp.Services;

/// <summary>A light chip that isn't there. Answers like the real ones, as far as they are documented.</summary>
internal abstract class FakeChip(int half, int address)
{
    public int Half = half, Address = address;
    /// <summary>Answers it still skips.</summary>
    public int Skips;
    public abstract byte[]? Read(int command, LineData kind);
    public abstract void Write(int command, byte[] data);
}

/// <summary>A memory stick (or an Aura board): registers behind a pointer, and a slot that tells it from the others.</summary>
internal sealed class FakeAura(int address, int slot, bool xtreem, string name, int lights, int half = 0) : FakeChip(half, address)
{
    public readonly byte[] Memory = Init(name, lights);
    private int _at;
    private int Base => xtreem ? 0xE000 : 0x8000;

    private static byte[] Init(string name, int lights)
    {
        var memory = new byte[65536];
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(memory, 0x1000);
        memory[0x1C02] = (byte)lights;
        return memory;
    }

    public override byte[]? Read(int command, LineData kind)
    {
        if (kind == LineData.Byte) return new byte[] { 0xFF };
        int first = xtreem ? 0x90 : 0xA0, last = xtreem ? 0xA0 : 0xAF;
        if (command >= first && command <= last) return new[] { (byte)(command - (xtreem ? 0x80 : 0xA0)) };
        return new[] { command == 0x81 ? Memory[_at] : (byte)(0x40 + slot) }; // anything else differs from stick to stick
    }

    public override void Write(int command, byte[] data)
    {
        if (command == 0x00) { _at = data[0] << 8 | data[1]; return; }
        foreach (byte b in data) Memory[_at++] = b;
        if (_at - 1 == Base + 0xF9 && Memory[Base + 0xF8] == slot) Address = Memory[Base + 0xF9] >> 1;
    }
}

/// <summary>ASRock Polychrome, version 2 (a mode for each zone) or 3 (one for all).</summary>
internal sealed class FakeAsRock(int half, byte version, byte[] zones) : FakeChip(half, 0x6A)
{
    public readonly Dictionary<int, byte> Modes = Enumerable.Range(0, 6).ToDictionary(z => z, _ => (byte)0x1E);
    public readonly Dictionary<(int Zone, int Mode), byte[]> Looks = new();
    public readonly Dictionary<int, byte[]> Colors = new();
    private byte[] _color = { 1, 2, 3 };
    private int _light;

    public override byte[]? Read(int command, LineData kind) => kind == LineData.Byte ? new byte[] { 0 } : command switch
    {
        0x00 => new byte[] { version, 4 },
        0x30 => new[] { Modes[version == 2 ? _light : 0] },
        0x31 => new[] { (byte)_light },
        0x33 => zones,
        0x34 => _color,
        _ => Looks.GetValueOrDefault((version == 2 ? _light : 0, command), new byte[] { 9, 8, 7, 6 }),
    };

    public override void Write(int command, byte[] data)
    {
        if (command == 0x31) _light = data[0];
        else if (command == 0x30) Modes[version == 2 ? _light : 0] = data[0];
        else if (command == 0x34) Colors[_light] = _color = data;
        else if (command is > 0x10 and <= 0x20) Looks[(version == 2 ? _light : 0, command)] = data;
    }
}

internal sealed class FakeLine(int maker, int halves, params FakeChip[] chips) : ILightLine
{
    /// <summary>Two chips gave different answers at once. On a real PC only cutting the power helps then.</summary>
    public bool Stuck { get; private set; }
    public readonly List<int> Asked = new();
    private int _half = -1;

    public int BoardMaker => maker;
    public int Halves => halves;
    public void Dispose() { }
    public void On(int half, Action work) { _half = halves == 1 ? 0 : half; try { work(); } finally { _half = -1; } }

    public int Transfer(int address, bool read, int command, LineData kind, ulong[] data, ulong[] answer)
    {
        if (_half < 0) throw new InvalidOperationException("the line isn't ours");
        Asked.Add(address);
        if (Stuck) return unchecked((int)0x800700AA);
        var there = chips.Where(c => c.Half == _half && c.Address == address).ToList();
        if (there.Count == 0) return unchecked((int)0x800701B1);
        if (!read)
        {
            var bytes = MemoryMarshal.AsBytes(data.AsSpan());
            var sent = (kind switch { LineData.Block => bytes.Slice(1, bytes[0]), LineData.WordData => bytes[..2], _ => bytes[..1] }).ToArray();
            foreach (var chip in there) chip.Write(command, sent);
            return 0;
        }
        if (kind == LineData.Block && there[0].Skips-- > 0) return unchecked((int)0x8007045D);
        var said = there.Select(c => c.Read(command, kind)!).ToList();
        if (said.Any(s => !s.SequenceEqual(said[0]))) { Stuck = true; return unchecked((int)0x8007045D); }
        var into = MemoryMarshal.AsBytes(answer.AsSpan());
        if (kind == LineData.Block) { into[0] = (byte)said[0].Length; said[0].CopyTo(into[1..]); }
        else said[0].CopyTo(into);
        return 0;
    }
}
