using System.IO;
using System.Runtime.InteropServices;

namespace AmpUp.Services;

internal sealed class BusException(string what, int code) : Exception($"{what}: {code:X8}")
{
    public int Code { get; } = code;
    public bool NobodyThere => Code == unchecked((int)0x800701B1);
    /// <summary>A chip holds the line. Only cutting the power helps.</summary>
    public bool Stuck => Code == unchecked((int)0x800700AA);
}

internal enum LineData { Byte = 1, ByteData = 2, WordData = 3, Block = 5 }

/// <summary>The slow line on the motherboard that the light chips hang on. AMD boards have two halves of it, Intel boards one.</summary>
internal interface ILightLine : IDisposable
{
    /// <summary>Who made the board: 0x1849 ASRock, 0x1043 ASUS.</summary>
    int BoardMaker { get; }
    int Halves { get; }
    /// <summary>Runs something on one half, with the line to ourselves.</summary>
    void On(int half, Action work);
    /// <returns>0, or what went wrong.</returns>
    int Transfer(int address, bool read, int command, LineData kind, ulong[] data, ulong[] answer);
}

/// <summary>The real line, through PawnIO. Runs in the helper only.</summary>
internal sealed class PawnIoLine : ILightLine
{
    public static readonly string LibraryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "PawnIOLib.dll");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OpenFn(out IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LoadFn(IntPtr handle, byte[] blob, nuint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ExecuteFn(IntPtr handle, [MarshalAs(UnmanagedType.LPStr)] string name, ulong[] input, nuint inputSize, ulong[] output, nuint outputSize, out nuint returned);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CloseFn(IntPtr handle);

    private readonly ExecuteFn _execute;
    private readonly CloseFn _close;
    private readonly IntPtr _handle;
    private readonly Mutex _shared = new(false, @"Global\Access_SMBUS.HTP.Method"); // every program that uses this line takes it first

    public int BoardMaker { get; }
    public int Halves { get; }

    public PawnIoLine()
    {
        var library = NativeLibrary.Load(LibraryPath);
        T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
        _execute = Get<ExecuteFn>("pawnio_execute");
        _close = Get<CloseFn>("pawnio_close");
        var (open, load) = (Get<OpenFn>("pawnio_open"), Get<LoadFn>("pawnio_load"));
        int problem = 0;
        foreach (var (module, halves) in new[] { ("SmbusPIIX4.bin", 2), ("SmbusI801.bin", 1) }) // AMD, Intel: each refuses the other's
        {
            problem = open(out _handle);
            if (problem != 0) throw new BusException("open", problem);
            using var file = typeof(PawnIoLine).Assembly.GetManifestResourceStream(module) ?? throw new FileNotFoundException(module);
            var blob = new byte[file.Length];
            file.ReadExactly(blob);
            problem = load(_handle, blob, (nuint)blob.Length);
            if (problem == 0) { Halves = halves; break; }
            _close(_handle);
        }
        if (problem != 0) throw new BusException("This motherboard isn't supported", problem);
        var id = new ulong[3];
        if (_execute(_handle, "ioctl_identity", Array.Empty<ulong>(), 0, id, 3, out _) == 0) BoardMaker = (int)(id[2] >> 32 & 0xFFFF);
    }

    public void Dispose()
    {
        _close(_handle);
        _shared.Dispose();
    }

    public void On(int half, Action work)
    {
        try { if (!_shared.WaitOne(2000)) throw new TimeoutException("another program keeps the line"); }
        catch (AbandonedMutexException) { } // its owner crashed; it's ours now
        try
        {
            if (Halves == 1) { work(); return; }
            var before = new ulong[1];
            int code = _execute(_handle, "ioctl_piix4_port_sel", new[] { (ulong)half }, 1, before, 1, out _);
            if (code != 0) throw new BusException("half", code);
            try { work(); }
            finally { _execute(_handle, "ioctl_piix4_port_sel", new[] { before[0] }, 1, new ulong[1], 1, out _); }
        }
        finally { _shared.ReleaseMutex(); }
    }

    public int Transfer(int address, bool read, int command, LineData kind, ulong[] data, ulong[] answer)
    {
        var input = new ulong[4 + data.Length];
        (input[0], input[1], input[2], input[3]) = ((ulong)address, read ? 1ul : 0ul, (ulong)command, (ulong)kind);
        data.CopyTo(input, 4);
        return _execute(_handle, "ioctl_smbus_xfer", input, (nuint)input.Length, answer, (nuint)answer.Length, out _);
    }
}
