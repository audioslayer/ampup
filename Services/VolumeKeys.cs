using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace AmpUp.Services;

/// <summary>
/// Handles the keyboard's volume keys in place of Windows, so Windows doesn't show its own volume popup
/// next to AmpUp's overlay. The keys are caught on a thread of their own and carried out on another one,
/// so typing never waits for AmpUp.
/// </summary>
internal sealed class VolumeKeys : IDisposable
{
    internal const int Mute = 0xAD, Down = 0xAE, Up = 0xAF;
    private const int StepPercent = 2; // the same as Windows

    private readonly Action<int> _press;
    private readonly BlockingCollection<int> _presses = new();
    private readonly HookProc _proc; // kept, or the garbage collector takes it while Windows still calls it
    private uint _threadId;
    private bool _muteHeld;

    /// <param name="changed">Gets the new volume (0-1) and whether it's muted. Runs on a background thread.</param>
    public VolumeKeys(Action<float, bool> changed) : this(key => Apply(key, changed)) { }

    /// <param name="press">Carries out one press of a volume key.</param>
    internal VolumeKeys(Action<int> press)
    {
        _press = press;
        _proc = OnKey;
        new Thread(Work) { IsBackground = true, Name = "Volume keys" }.Start();
        var ready = new ManualResetEventSlim();
        new Thread(() => Listen(ready)) { IsBackground = true, Name = "Volume key hook", Priority = ThreadPriority.AboveNormal }.Start();
        ready.Wait(2000);
    }

    /// <summary>Windows accepted the hook. If not, the keys keep working the normal way.</summary>
    public bool Active { get; private set; }

    private void Listen(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        IntPtr hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _proc, GetModuleHandle(null), 0);
        Active = hook != IntPtr.Zero;
        Logger.Log(Active ? "Volume keys: handled by AmpUp" : $"Volume keys: left to Windows (error {Marshal.GetLastWin32Error()})");
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // makes the queue Dispose posts to
        ready.Set();
        if (!Active) return;
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref msg);
        UnhookWindowsHookEx(hook);
        Active = false;
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code < 0) return CallNextHookEx(IntPtr.Zero, code, message, data);
        int key = Marshal.ReadInt32(data);
        if (key is not (Mute or Down or Up)) return CallNextHookEx(IntPtr.Zero, code, message, data);
        bool down = message.ToInt32() is 0x0100 or 0x0104; // WM_KEYDOWN, WM_SYSKEYDOWN
        // Up and Down repeat while held, Mute doesn't
        if (down && !(key == Mute && _muteHeld) && !_presses.IsAddingCompleted) _presses.Add(key);
        if (key == Mute) _muteHeld = down;
        return 1; // Windows doesn't get it
    }

    private void Work()
    {
        foreach (int key in _presses.GetConsumingEnumerable())
            try { _press(key); }
            catch (Exception ex) { Logger.Log($"Volume key failed: {ex.Message}"); }
    }

    private static void Apply(int key, Action<float, bool> changed)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var volume = device.AudioEndpointVolume;
        volume.NotificationGuid = AudioMixer.OwnVolumeChange;
        if (key == Mute) volume.Mute = !volume.Mute;
        else
        {
            volume.MasterVolumeLevelScalar = Next(volume.MasterVolumeLevelScalar, key == Up);
            if (key == Up && volume.Mute) volume.Mute = false;
        }
        changed(volume.MasterVolumeLevelScalar, volume.Mute);
    }

    /// <summary>One step from here, landing on even percentages like Windows does.</summary>
    internal static float Next(float volume, bool up)
    {
        double percent = Math.Round(volume * 100, 1);
        double next = up ? (Math.Floor(percent / StepPercent) + 1) * StepPercent : (Math.Ceiling(percent / StepPercent) - 1) * StepPercent;
        return (float)(Math.Clamp(next, 0, 100) / 100);
    }

    public void Dispose()
    {
        if (Active) PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        _presses.CompleteAdding();
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr Window; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg msg, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg msg, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Msg msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
