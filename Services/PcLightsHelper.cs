using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AmpUp.Core.Engine;

namespace AmpUp.Services;

/// <summary>
/// AmpUp.exe --pc-lights: the part that may use PawnIO, which takes administrator rights. It has no window, takes colors
/// from Amp Up and nothing else, and ends with it. The lights get their own look back then.
/// </summary>
internal static class PcLightsHelper
{
    private sealed record Wish(byte[]? Ram, (byte R, byte G, byte B)? Board, bool FreeRam, byte[]? FreeBoard, bool Again, byte[]? Own = null);

    public static int Run()
    {
        using var single = new Mutex(true, @"Global\AmpUp.PcLights.Helper", out bool first);
        if (!first) return 2;
        var access = new PipeSecurity();
        access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        access.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        using var pipe = NamedPipeServerStreamAcl.Create(PcLightWire.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1024, 1024, access);
        using (var patience = new CancellationTokenSource(20_000))
        {
            try { pipe.WaitForConnectionAsync(patience.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { return 3; }
        }
        try { Serve(pipe); return 0; }
        catch (Exception ex)
        {
            Say(pipe, PcLightWire.Trouble, Encoding.UTF8.GetBytes(Short(ex)));
            return 1;
        }
    }

    private static string Short(Exception ex)
    {
        string text = (ex is BusException { Stuck: true } ? "!" : "") + ex.Message;
        return text.Length > 120 ? text[..120] : text;
    }

    private static void Say(Stream pipe, byte kind, byte[] body)
    {
        try { pipe.Write(PcLightWire.Pack(kind, body)); pipe.Flush(); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private static void Serve(NamedPipeServerStream pipe)
    {
        var gate = new object();
        var wish = new Wish(null, null, false, null, false);
        bool gone = false;
        using var wake = new AutoResetEvent(false);
        _ = Task.Run(async () =>
        {
            try
            {
                while (await PcLightWire.ReadAsync(pipe, default) is (var kind, var body))
                {
                    lock (gate)
                        wish = kind switch
                        {
                            PcLightWire.Ram => wish with { Ram = body, FreeRam = false },
                            PcLightWire.Board when body.Length == 3 => wish with { Board = (body[0], body[1], body[2]), FreeBoard = null },
                            PcLightWire.FreeRam => wish with { Ram = null, FreeRam = true },
                            PcLightWire.FreeBoard => wish with { Board = null, FreeBoard = body },
                            PcLightWire.Own => wish with { Own = body },
                            PcLightWire.Again => wish with { Again = true },
                            _ => wish,
                        };
                    wake.Set();
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
            Volatile.Write(ref gone, true);
            try { wake.Set(); } catch (ObjectDisposedException) { }
        });

        using var bus = new PcLightsBus(new PawnIoLine());
        (byte, byte, byte)?[] shown = Array.Empty<(byte, byte, byte)?>();
        bool ramOurs = false, boardOurs = false;
        byte[] own = Array.Empty<byte>();
        var places = new List<(int Stick, int Along)>();
        IEnumerator<bool>? painting = null;
        int trouble = 0;

        void Look()
        {
            bus.FindRam();
            var now = bus.FindBoard();
            if (!boardOurs) own = now;
            places = bus.Sticks.SelectMany((stick, i) => Enumerable.Range(0, stick.Lights).Select(along => (i, along))).ToList();
            shown = new (byte, byte, byte)?[places.Count];
            ramOurs = false;
            Say(pipe, PcLightWire.Found, PcLightRules.PackFound(bus.Sticks, bus.Board, own));
        }
        Look();

        while (!Volatile.Read(ref gone))
        {
            wake.WaitOne(painting != null ? 1 : 1000);
            Wish todo;
            lock (gate)
            {
                todo = wish;
                wish = new Wish(null, null, false, null, false);
            }
            try
            {
                if (todo.Own != null) own = todo.Own;
                if (todo.Again) Look();
                if (todo.FreeRam && ramOurs) { bus.FreeRam(); ramOurs = false; Array.Clear(shown); }
                if (todo.Ram is { } colors && places.Count > 0 && colors.Length == shown.Length * 3)
                {
                    var change = new List<(int, int, (byte, byte, byte))>();
                    var changed = new List<int>();
                    for (int i = 0; i < shown.Length; i++)
                    {
                        var c = (colors[i * 3], colors[i * 3 + 1], colors[i * 3 + 2]);
                        if (shown[i] is { } old && !PcLightRules.Differs(c, old)) continue;
                        change.Add((places[i].Stick, places[i].Along, c));
                        changed.Add(i);
                    }
                    if (change.Count > 0 || !ramOurs) bus.ShowRam(change, !ramOurs);
                    ramOurs = true;
                    for (int i = 0; i < changed.Count; i++) shown[changed[i]] = change[i].Item3;
                }
                if (bus.Board != PcBoardKind.None && todo.Board is { } color) { painting = bus.ShowBoard(color).GetEnumerator(); boardOurs = true; }
                if (bus.Board != PcBoardKind.None && todo.FreeBoard is { } back) { painting = null; bus.FreeBoard(back); boardOurs = false; own = back; }
                if (painting?.MoveNext() == false) painting = null;
                trouble = 0;
            }
            catch (Exception ex) when (ex is BusException { Stuck: false } or TimeoutException)
            {
                // After sleep the sticks may be back at the shared address: look for them again, but don't keep at it
                if (++trouble > 3) throw;
                Thread.Sleep(1000 * trouble);
                painting = null;
                Look();
            }
        }
        if (ramOurs) bus.FreeRam();
        if (boardOurs) bus.FreeBoard(own);
    }
}
