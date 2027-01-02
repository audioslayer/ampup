using System.IO;
using System.Runtime.InteropServices;
using AmpUp.Core.Engine;

namespace AmpUp.Services;

internal sealed class BusException(string what, int code) : Exception($"{what}: {code:X8}")
{
    public int Code { get; } = code;
    public bool NobodyThere => Code == unchecked((int)0x800701B1);
    /// <summary>A chip holds the line. Only cutting the power helps.</summary>
    public bool Stuck => Code == unchecked((int)0x800700AA);
}

/// <summary>
/// The slow line on the motherboard that the light chips hang on, through PawnIO. Runs in the helper only. It can write
/// to the light registers of the two kinds of chips below and nothing else: the memory's own settings sit on the same line.
/// </summary>
internal sealed class PcLightsBus : IDisposable
{
    public static readonly string LibraryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "PawnIOLib.dll");

    private const int SharedRam = 0x77, FirstRam = 0x70, LastRam = 0x76, BoardChip = 0x6A;
    private const int RamSlot = 0xE0F8, RamAddress = 0xE0F9, RamDirect = 0xE020, RamApply = 0xE02F, RamColors = 0xE100;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OpenFn(out IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LoadFn(IntPtr handle, byte[] blob, nuint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ExecuteFn(IntPtr handle, [MarshalAs(UnmanagedType.LPStr)] string name, ulong[] input, nuint inputSize, ulong[] output, nuint outputSize, out nuint returned);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CloseFn(IntPtr handle);

    private readonly IntPtr _library;
    private readonly ExecuteFn _execute;
    private readonly CloseFn _close;
    private readonly IntPtr _handle;
    private readonly Mutex _shared = new(false, @"Global\Access_SMBUS.HTP.Method"); // every program that uses this line takes it first
    private readonly List<int> _sticks = new();

    public int Sticks => _sticks.Count;
    public bool HasBoard { get; private set; }

    public PcLightsBus()
    {
        _library = NativeLibrary.Load(LibraryPath);
        T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, name));
        _execute = Get<ExecuteFn>("pawnio_execute");
        _close = Get<CloseFn>("pawnio_close");
        Check("open", Get<OpenFn>("pawnio_open")(out _handle));
        using var module = typeof(PcLightsBus).Assembly.GetManifestResourceStream("SmbusPIIX4.bin") ?? throw new FileNotFoundException("SmbusPIIX4.bin");
        var blob = new byte[module.Length];
        module.ReadExactly(blob);
        int loaded = Get<LoadFn>("pawnio_load")(_handle, blob, (nuint)blob.Length);
        if (loaded != 0)
        {
            _close(_handle);
            throw new BusException("This motherboard isn't supported", loaded);
        }
    }

    public void Dispose()
    {
        _close(_handle);
        _shared.Dispose();
    }

    private static void Check(string what, int code) { if (code != 0) throw new BusException(what, code); }

    /// <summary>Runs something on one of the two halves of the line, with the line to ourselves.</summary>
    private void On(int half, Action work)
    {
        try { if (!_shared.WaitOne(2000)) throw new TimeoutException("another program keeps the line"); }
        catch (AbandonedMutexException) { } // its owner crashed; it's ours now
        try
        {
            var before = new ulong[1];
            Check("half", _execute(_handle, "ioctl_piix4_port_sel", new[] { (ulong)half }, 1, before, 1, out _));
            try { work(); }
            finally { _execute(_handle, "ioctl_piix4_port_sel", new[] { before[0] }, 1, new ulong[1], 1, out _); }
        }
        finally { _shared.ReleaseMutex(); }
    }

    private const int Byte = 1, ByteData = 2, WordData = 3, Block = 5;

    private int Transfer(int address, bool read, int command, int kind, ulong[] data, ulong[] answer)
    {
        if (address is not (BoardChip or >= FirstRam and <= SharedRam)) throw new InvalidOperationException($"{address:X2} isn't a light chip");
        var input = new ulong[4 + data.Length];
        (input[0], input[1], input[2], input[3]) = ((ulong)address, read ? 1ul : 0ul, (ulong)command, (ulong)kind);
        data.CopyTo(input, 4);
        return _execute(_handle, "ioctl_smbus_xfer", input, (nuint)input.Length, answer, (nuint)answer.Length, out _);
    }

    private static ulong[] Packed(params byte[] bytes)
    {
        var all = new byte[40];
        all[0] = (byte)bytes.Length;
        bytes.CopyTo(all, 1);
        return MemoryMarshal.Cast<byte, ulong>(all).ToArray();
    }

    /// <returns>The value, or -1 when nobody is there.</returns>
    private int Read(int address, int register, int kind = ByteData)
    {
        var answer = new ulong[1];
        int code = Transfer(address, true, register, kind, Array.Empty<ulong>(), answer);
        if (code == 0) return (int)(answer[0] & 255);
        var error = new BusException($"read {address:X2}", code);
        return error.NobodyThere ? -1 : throw error;
    }

    // ── Memory: T-Force Xtreem ───────────────────────────────────────

    /// <summary>
    /// After power-on all sticks share one address, and two different answers at once hang the line. So it's asked only for
    /// one value that is the same on each of them, and then every stick gets an address of its own.
    /// </summary>
    public void FindRam() => On(0, () =>
    {
        _sticks.Clear();
        for (int address = FirstRam; address <= LastRam && _sticks.Count < PcLightRules.MaxSticks; address++)
        {
            if (Read(address, 0, Byte) >= 0 && IsXtreem(address)) _sticks.Add(address);
            Thread.Sleep(2);
        }
        for (int slot = 0; slot < 7 && _sticks.Count < PcLightRules.MaxSticks; slot++)
        {
            int own = FirstRam + slot;
            if (_sticks.Contains(own)) continue;
            if (Read(SharedRam, 0xA0) != 0x20) return; // nobody left there, or another make
            if (Read(own, 0, Byte) >= 0) continue;      // taken by something else
            WriteRam(SharedRam, RamSlot, (byte)slot);
            WriteRam(SharedRam, RamAddress, (byte)(own << 1));
            Thread.Sleep(20);
            if (Read(own, 0, Byte) >= 0 && IsXtreem(own)) _sticks.Add(own);
        }
    });

    private bool IsXtreem(int address)
    {
        for (int register = 0x90; register <= 0xA0; register++)
            if (Read(address, register) != register - 0x80) return false;
        return true;
    }

    private void PointRam(int address, int register)
        => Check($"memory {address:X2}", Transfer(address, false, 0x00, WordData, new[] { (ulong)((register << 8 & 0xFF00) | register >> 8) }, new ulong[1]));

    private void WriteRam(int address, int register, byte value)
    {
        bool allowed = address == SharedRam ? register is RamSlot or RamAddress : register is RamDirect or RamApply && value <= 1; // never "save"
        if (!allowed) throw new InvalidOperationException($"{register:X4} isn't a light register");
        PointRam(address, register);
        Check($"memory {address:X2}", Transfer(address, false, 0x01, ByteData, new ulong[] { value }, new ulong[1]));
    }

    /// <param name="lights">The lights to change, counted along the stick.</param>
    public void ShowRam(IReadOnlyList<(int Stick, int Along, (byte R, byte G, byte B) Color)> lights, bool takeOver) => On(0, () =>
    {
        foreach (var (stick, along, c) in lights)
        {
            PointRam(_sticks[stick], RamColors + PcLightRules.PlaceInChip(along) * 3);
            Check("memory color", Transfer(_sticks[stick], false, 0x03, Block, Packed(c.R, c.B, c.G), new ulong[1]));
        }
        if (takeOver) SetDirect(1);
    });

    public void FreeRam() => On(0, () => SetDirect(0));

    private void SetDirect(byte on)
    {
        foreach (int address in _sticks)
        {
            WriteRam(address, RamDirect, on);
            WriteRam(address, RamApply, 1);
        }
    }

    // ── Motherboard: ASRock Polychrome, version 3 ────────────────────

    private byte[] ReadBoard(int register)
    {
        var answer = new ulong[5];
        Check("board", Transfer(BoardChip, true, register, Block, Array.Empty<ulong>(), answer));
        Thread.Sleep(2);
        var bytes = MemoryMarshal.AsBytes(answer.AsSpan());
        return bytes.Slice(1, Math.Min((int)bytes[0], 32)).ToArray();
    }

    private void WriteBoard(int register, params byte[] value)
    {
        if (register is not (0x30 or 0x31 or 0x34 or >= 0x12 and <= 0x1E)) throw new InvalidOperationException($"{register:X2} isn't a light register");
        Check("board", Transfer(BoardChip, false, register, Block, Packed(value), new ulong[1]));
        Thread.Sleep(2);
    }

    /// <returns>What it shows by itself: mode, speed and color. Null without a board we know.</returns>
    public byte[]? FindBoard()
    {
        byte[]? own = null;
        On(1, () =>
        {
            HasBoard = false;
            var id = new ulong[3];
            Check("identity", _execute(_handle, "ioctl_identity", Array.Empty<ulong>(), 0, id, 3, out _));
            if ((id[2] >> 32 & 0xFFFF) != 0x1849 || Read(BoardChip, 0, Byte) < 0) return; // made by ASRock?
            if (ReadBoard(0x00) is not [3, _, ..]) return;
            byte mode = ReadBoard(0x30)[0];
            byte speed = mode is >= 0x12 and <= 0x1E ? ReadBoard(mode)[0] : (byte)0;
            var color = ReadBoard(0x34);
            own = new[] { mode, speed, color[0], color[1], color[2] };
            HasBoard = true;
        });
        return own;
    }

    /// <summary>One color everywhere. A light at a time, so the memory isn't kept waiting between the steps.</summary>
    public IEnumerable<bool> ShowBoard((byte R, byte G, byte B) c)
    {
        On(1, () => WriteBoard(0x30, 0x11));
        yield return true;
        foreach (byte light in Enumerable.Range(0, 20).Select(i => (byte)i).Append((byte)0x19)) // 0x19: the connector for strips
        {
            On(1, () => { WriteBoard(0x31, light); WriteBoard(0x34, c.R, c.G, c.B); });
            yield return true;
        }
    }

    public void FreeBoard(byte[] own)
    {
        if (own is not [>= 0x10 and <= 0x1E, _, _, _, _]) return;
        if (own[0] is 0x11) { foreach (var _ in ShowBoard((own[2], own[3], own[4]))) { } return; }
        On(1, () =>
        {
            WriteBoard(0x30, own[0]);
            if (own[0] != 0x10) WriteBoard(own[0], own[1]);
        });
    }
}
