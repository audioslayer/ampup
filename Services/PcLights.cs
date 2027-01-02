using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using AmpUp.Core.Engine;
using AmpUp.Core.Models;

namespace AmpUp.Services;

internal enum PcLightsState { Off, NotInstalled, Starting, Ready, Nothing, Stuck, Failed }

/// <summary>
/// The lights on the memory sticks and the motherboard. The helper does the work; this starts it, sends it colors a few
/// times a second, and tells it to let go when nothing plays any more.
/// </summary>
internal sealed class PcLights : IDisposable
{
    private const int FrameMs = 120; // the line is slow, and every color costs processor time
    private const int FrameLifeMs = 3000;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _worker;
    private volatile PcLightsConfig _config = new();
    private volatile PcLightsState _state;
    private volatile IReadOnlyList<(PcRamKind Kind, int Lights)> _sticks = Array.Empty<(PcRamKind, int)>();
    private volatile PcBoardKind _board;
    private volatile bool _again, _retry;
    private bool _wanted;
    private long _due, _lookAt = -FrameLifeMs * 10;
    private byte[] _ram = Array.Empty<byte>();
    private (byte R, byte G, byte B)? _boardColor;
    private string _choice = "";

    public event Action? Changed;
    public PcLightsState State => _state;
    public IReadOnlyList<(PcRamKind Kind, int Lights)> Sticks => _sticks;
    public PcBoardKind Board => _board;

    public string RamName => _sticks.Any(s => s.Kind == PcRamKind.Aura) ? "RGB memory" : "T-Force Xtreem RAM";
    public string BoardName => _board == PcBoardKind.Asus ? "ASUS motherboard" : "ASRock motherboard";
    public string RamDetail(string between) => $"{(_sticks.Count == 1 ? "1 stick" : $"{_sticks.Count} sticks")}{between}{_sticks.Sum(s => s.Lights)} lights";

    public PcLights() => _worker = Task.Run(WorkAsync);

    public void Sync(PcLightsConfig config)
    {
        _config = config;
        if (config.Enabled == _wanted) return; // not compared with the old config: that is usually the same object
        _wanted = config.Enabled;
        Retry();
    }

    /// <summary>After an install, or to try once more after a failure.</summary>
    public void Retry() { _retry = true; Wake(); }

    /// <summary>After sleep the sticks may have forgotten their addresses.</summary>
    public void LookAgain() { _again = true; Wake(); }

    private void Wake() { if (_wake.CurrentCount == 0) _wake.Release(); }

    /// <param name="stick">The color on a stick, 0 and up, at a height from 0 to 1.</param>
    /// <param name="board">The color for the motherboard.</param>
    /// <param name="choice">What the user picked. Anything new in it reaches the motherboard right away.</param>
    public void Show(Func<int, float, (byte R, byte G, byte B)> stick, Func<(byte R, byte G, byte B)> board, string choice, bool force = false)
    {
        if (_state != PcLightsState.Ready) return;
        long now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _due) && !force) return;
        Interlocked.Exchange(ref _due, now + FrameMs - 15);
        var sticks = _sticks;
        var colors = new byte[sticks.Sum(s => s.Lights) * 3];
        int at = 0;
        for (int s = 0; s < sticks.Count; s++)
            for (int i = 0; i < sticks[s].Lights; i++, at += 3)
                (colors[at], colors[at + 1], colors[at + 2]) = stick(s, i / Math.Max(1f, sticks[s].Lights - 1f));
        var full = PcLightRules.Full(board());
        lock (_gate)
        {
            _ram = colors;
            _boardColor = full ?? (choice == _choice ? _boardColor : null);
            _choice = choice;
            _lookAt = now;
        }
    }

    /// <summary>Room light on a white button: stays until something else plays.</summary>
    public void HoldWhite()
    {
        Show((_, _) => (255, 255, 255), () => (255, 255, 255), "white", force: true);
        lock (_gate) _lookAt = long.MaxValue / 2;
    }

    private void Set(PcLightsState state)
    {
        if (_state == state) return;
        _state = state;
        Changed?.Invoke();
    }

    private async Task WorkAsync()
    {
        int failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                bool retry = _retry;
                _retry = false;
                if (!_config.Enabled) Set(PcLightsState.Off);
                else if (!PcLightsSetup.IsReady) Set(PcLightsState.NotInstalled);
                else if (retry || _state is PcLightsState.Off or PcLightsState.NotInstalled || _state == PcLightsState.Failed && failures < 3)
                {
                    if (retry) failures = 0;
                    Set(PcLightsState.Starting);
                    var end = await ServeAsync(_cts.Token).ConfigureAwait(false);
                    failures = end == PcLightsState.Failed ? failures + 1 : 0;
                    Set(end);
                    if (end == PcLightsState.Failed && failures < 3) await Task.Delay(5000, _cts.Token).ConfigureAwait(false);
                    if (end == PcLightsState.Off || end == PcLightsState.Failed && failures < 3) continue;
                }
                await _wake.WaitAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Logger.Log($"PC lights: {ex.Message}");
                failures++;
                Set(PcLightsState.Failed);
                try { await Task.Delay(5000, _cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task<PcLightsState> ServeAsync(CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!PcLightsSetup.StartHelper()) { Logger.Log("PC lights: the helper didn't start"); return PcLightsState.Failed; }
        using var pipe = new NamedPipeClientStream(".", PcLightWire.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { await pipe.ConnectAsync(20_000, ct).ConfigureAwait(false); }
        catch (TimeoutException) { Logger.Log("PC lights: the helper didn't answer"); return PcLightsState.Failed; }

        string? trouble = null;
        bool found = false, ended = false, fresh = false;
        var reading = Task.Run(async () =>
        {
            try
            {
                while (await PcLightWire.ReadAsync(pipe, ct).ConfigureAwait(false) is (var kind, var body))
                    if (kind == PcLightWire.Trouble) trouble = Encoding.UTF8.GetString(body);
                    else if (kind == PcLightWire.Found && PcLightRules.ReadFound(body) is (var sticks, var kindOfBoard, var own))
                    {
                        (_sticks, _board) = (sticks, kindOfBoard);
                        // Plain static is most likely what Amp Up left there when it was ended the hard way
                        if (own.Length > 0 && (_config.OwnBoard == null || own[0] != 0x11)) _config.OwnBoard = Convert.ToHexString(own);
                        Logger.Log($"PC lights: {sticks.Count} memory sticks ({string.Join(", ", sticks.Select(s => $"{s.Kind} {s.Lights}"))}), motherboard {kindOfBoard}, after {clock.ElapsedMilliseconds} ms");
                        found = fresh = true;
                        Wake();
                    }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
            ended = true;
            Wake();
        }, CancellationToken.None);

        Task Send(byte kind, params byte[] body) => pipe.WriteAsync(PcLightWire.Pack(kind, body), CancellationToken.None).AsTask();
        var pace = new BoardPace();
        byte[] sent = Array.Empty<byte>();
        (byte, byte, byte)? boardSent = null;
        string chosen = "";
        bool ramOurs = false, boardOurs = false, still = false;
        long gameCheck = 0;
        byte[] Own() => Convert.FromHexString(_config.OwnBoard ?? "");
        try
        {
            while (!ct.IsCancellationRequested && !ended && _config.Enabled)
            {
                await _wake.WaitAsync(found ? FrameMs : 1000, ct).ConfigureAwait(false);
                if (!found) continue;
                if (fresh)
                {
                    fresh = false;
                    (sent, boardSent, ramOurs, boardOurs) = (Array.Empty<byte>(), null, false, false);
                    pace.Forget();
                    if (_sticks.Count == 0 && _board == PcBoardKind.None) return PcLightsState.Nothing;
                    if (_board != PcBoardKind.None) await Send(PcLightWire.Own, Own()).ConfigureAwait(false);
                    Set(PcLightsState.Ready);
                    Changed?.Invoke(); // the settings have the board's own look to keep
                }
                if (_again) { _again = false; await Send(PcLightWire.Again).ConfigureAwait(false); }

                long now = Environment.TickCount64;
                if (now - gameCheck > 2000) { gameCheck = now; still = _config.StillInGames && InFullScreen(); }
                byte[] ram;
                (byte, byte, byte)? board;
                bool playing;
                string choice;
                lock (_gate) (ram, board, playing, choice) = (_ram, _boardColor, now - _lookAt < FrameLifeMs, _choice);

                var config = _config;
                int ramBytes = _sticks.Sum(s => s.Lights) * 3;
                if (ramBytes > 0)
                {
                    if (!config.Ram.PoweredOn) ram = new byte[ramBytes];
                    if (config.Ram.PoweredOn && (!config.Ram.SyncWithAmpUp || !playing))
                    {
                        if (ramOurs) await Send(PcLightWire.FreeRam).ConfigureAwait(false);
                        (ramOurs, sent) = (false, Array.Empty<byte>());
                    }
                    else if (ram.Length == ramBytes && !(still && ramOurs && config.Ram.PoweredOn))
                    {
                        var dimmed = new byte[ram.Length];
                        for (int i = 0; i < ram.Length; i++) dimmed[i] = (byte)(ram[i] * Math.Clamp(config.Ram.Brightness, 1, 100) / 100);
                        if (!dimmed.AsSpan().SequenceEqual(sent))
                        {
                            await Send(PcLightWire.Ram, dimmed).ConfigureAwait(false);
                            (sent, ramOurs) = (dimmed, true);
                        }
                    }
                }
                if (_board != PcBoardKind.None)
                {
                    (byte, byte, byte)? want = null;
                    choice += $" {config.Board.Brightness}";
                    bool picked = choice != chosen;
                    if (picked) pace.Choose(now);
                    chosen = choice;
                    if (!config.Board.PoweredOn) want = (0, 0, 0);
                    else if (!config.Board.SyncWithAmpUp || !playing)
                    {
                        if (boardOurs) await Send(PcLightWire.FreeBoard, Own()).ConfigureAwait(false);
                        (boardOurs, boardSent) = (false, null);
                        pace.Forget();
                    }
                    else if (board is { } room && pace.Step(PcLightRules.Dim(room, Math.Clamp(config.Board.Brightness, 1, 100)), now) is { } next) want = next;
                    else if (boardSent == (0, 0, 0)) pace.Forget(); // it was switched off and comes back
                    if (want is { } c && want != boardSent)
                    {
                        await Send(PcLightWire.Board, c.Item1, c.Item2, c.Item3).ConfigureAwait(false);
                        (boardSent, boardOurs) = (want, true);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        catch (OperationCanceledException) { }
        finally { pipe.Dispose(); } // the helper gives the lights back and ends
        await Task.WhenAny(reading, Task.Delay(1000, CancellationToken.None)).ConfigureAwait(false);
        if (trouble != null) Logger.Log($"PC lights: {trouble}");
        if (trouble?.StartsWith('!') == true) return PcLightsState.Stuck;
        return ended && _config.Enabled ? PcLightsState.Failed : PcLightsState.Off;
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>A full-screen game (or video) is in front.</summary>
    private static bool InFullScreen() => SHQueryUserNotificationState(out int state) == 0 && state is (2 or 3);

    public void Dispose()
    {
        _cts.Cancel();
        try { _worker.Wait(2000); } catch (AggregateException) { }
    }
}
