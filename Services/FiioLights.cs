using System.Collections.Concurrent;
using AmpUp.Core.Engine;
using AmpUp.Core.Models;
using HidSharp;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace AmpUp.Services;

internal enum FiioState { Off, Searching, Choose, Unreachable, Ready }

/// <summary>
/// The two lights of a FiiO K13 R2R. Everything goes over Bluetooth, one command at a time, and only when a light has
/// to change; the sound takes the USB cable. Its own lights are read first, kept in the settings, and put back when
/// nothing plays on them any more. Without an answer it's left alone for a while.
/// </summary>
internal sealed class FiioLights : IDisposable
{
    private const int FrameLifeMs = 3000;
    private const int WriteGapMs = 120;      // between any two commands
    private const int AnswerMs = 900;
    private const int LetGoAfterMs = 15_000; // other apps want to reach it too
    private const int RestAfterMs = 10 * 60_000;
    private const int MissesUntilPause = 3;
    private const int PauseMs = 30_000;

    private sealed record Look(byte Top, byte Knob, long Until);

    private readonly Func<uint> _idleMs;
    private readonly CancellationTokenSource _cts = new();
    private readonly DacLightShow _show = new();
    private readonly object _gate = new();
    private readonly Task _worker;
    private volatile FiioConfig _config = new();
    private volatile Look? _look;
    private volatile FiioState _state;
    private volatile IReadOnlyList<(ulong Address, string Name)> _found = Array.Empty<(ulong, string)>();

    private BluetoothLEDevice? _device;
    private GattDeviceService? _service;
    private GattCharacteristic? _write, _notify;
    private volatile byte[]? _asked;
    private volatile TaskCompletionSource<byte[]>? _answer;
    private bool _held;
    private FiioLight _top, _knob; // what it shows now
    private int _misses, _changes, _failures;
    private long _sentAt, _usedAt;

    /// <summary>Found, lost, or its own lights were saved. On a worker thread.</summary>
    public event Action? Changed;

    public FiioLights(Func<uint> idleMs)
    {
        _idleMs = idleMs;
        _worker = Task.Run(() => RunAsync(_cts.Token));
    }

    public FiioState State => _state;
    /// <summary>More than one in range: the user picks.</summary>
    public IReadOnlyList<(ulong Address, string Name)> Found => _found;

    /// <summary>What Amp Up shows on it, top and knob, or null while it has its own lights.</summary>
    public ((byte R, byte G, byte B) Top, (byte R, byte G, byte B) Knob)? Showing =>
        _look is { } look && look.Until > Environment.TickCount64 ? (DacLightShow.ColorOf(look.Top), DacLightShow.ColorOf(look.Knob)) : null;

    public void Sync(FiioConfig config)
    {
        // A settings file from somewhere else doesn't know what has to be put back
        if (!ReferenceEquals(config, _config)) config.OwnLights ??= _config.OwnLights;
        _config = config;
    }

    /// <summary>The colors of the room now, and the beat if it plays along. Good for three seconds.</summary>
    public void Show(Func<float, (byte R, byte G, byte B)> colorAt, BeatSnapshot? beat)
    {
        var config = _config;
        if (!config.Enabled || !config.PoweredOn || !config.SyncWithAmpUp) return;
        long now = Environment.TickCount64;
        lock (_gate)
        {
            // Nobody there and nothing playing: the color stays
            if (beat is not { Playing: true } && _idleMs() > RestAfterMs && _look is { } rest) { _look = rest with { Until = now + FrameLifeMs }; return; }
            _show.Step(colorAt, beat, config.Pace, now);
            if (_show.Top != 0 && _show.Knob != 0) _look = new Look(_show.Top, _show.Knob, now + FrameLifeMs);
        }
    }

    /// <summary>White until the next frame.</summary>
    public void HoldWhite() => _look = new Look(6, 6, long.MaxValue);

    /// <summary>The lights it should have, or null for its own.</summary>
    private (FiioLight Top, FiioLight Knob)? Wanted()
    {
        var config = _config;
        if (!config.Enabled || !config.SyncWithAmpUp) return null;
        if (!config.PoweredOn) return (_top with { On = false }, _knob with { On = false });
        return _look is { } look && look.Until > Environment.TickCount64 ? (new(true, 0, look.Top), new(true, 0, look.Knob)) : null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var config = _config;
                if (!config.Enabled && config.OwnLights == null)
                {
                    LetGo();
                    SetState(FiioState.Off);
                    await Task.Delay(500, ct);
                    continue;
                }
                if (!ulong.TryParse(config.Address, System.Globalization.NumberStyles.HexNumber, null, out ulong address))
                {
                    await SearchAsync(config, ct);
                    continue;
                }
                var wanted = Wanted();
                bool giveBack = wanted == null && config.OwnLights != null;
                if (wanted == null && !giveBack)
                {
                    _held = false;
                    if (_write != null && Environment.TickCount64 - _usedAt > LetGoAfterMs) LetGo();
                    if (_write == null && _state != FiioState.Ready) await ConnectAsync(address, ct); // says whether it's there
                    await Task.Delay(100, ct);
                    continue;
                }
                if (_write == null) await ConnectAsync(address, ct);
                _usedAt = Environment.TickCount64;
                if (!_held) await TakeAsync(config, ct);
                if (giveBack)
                {
                    await GiveBackAsync(config, ct);
                    continue;
                }
                if (Wanted() is { } now) await SetAsync(now.Top, now.Knob, ct);
                await Task.Delay(20, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                if (_state != FiioState.Unreachable) Logger.Log($"FiiO: no answer, trying again later ({ex.Message})");
                LetGo();
                SetState(FiioState.Unreachable);
                try { await Task.Delay(_failures++ == 0 ? 3000 : PauseMs, ct); } catch (OperationCanceledException) { break; }
            }
        }
        // Closing: put its own lights back if it's still there
        try
        {
            if (_held && _write != null && _config.OwnLights != null) await GiveBackAsync(_config, CancellationToken.None);
        }
        catch (Exception ex) { Logger.Log($"FiiO: its own lights come back at the next start ({ex.Message})"); }
        LetGo();
    }

    /// <summary>Reads the DAC's own lights, unless they're still saved from a time Amp Up didn't get to put them back.</summary>
    private async Task TakeAsync(FiioConfig config, CancellationToken ct)
    {
        _top = await ReadAsync(FiioProtocol.Top, ct);
        _knob = await ReadAsync(FiioProtocol.Knob, ct);
        if (FiioProtocol.Unpack(config.OwnLights) == null)
        {
            config.OwnLights = FiioProtocol.Pack(_top, _knob);
            Changed?.Invoke(); // saved before the first change
        }
        _held = true;
        _changes = 0;
    }

    private async Task GiveBackAsync(FiioConfig config, CancellationToken ct)
    {
        if (FiioProtocol.Unpack(config.OwnLights) is { } own)
        {
            while (!await SetAsync(own.Top, own.Knob, ct)) { }
            Logger.Log($"FiiO: has its own lights back after {_changes} changes");
        }
        config.OwnLights = null;
        _held = false;
        Changed?.Invoke();
    }

    /// <summary>Sends at most one change. True when there was nothing to change.</summary>
    private async Task<bool> SetAsync(FiioLight top, FiioLight knob, CancellationToken ct)
    {
        // The knob first: it has the beat
        foreach (var (light, want, has) in new[] { (FiioProtocol.Knob, knob, _knob), (FiioProtocol.Top, top, _top) })
        {
            FiioLight next = has;
            byte what, value;
            if (want.Color != has.Color && (want.On || has.On)) (what, value, next) = (FiioProtocol.Color, want.Color, has with { Color = want.Color });
            else if (want.Mode != has.Mode && (want.On || has.On)) (what, value, next) = (FiioProtocol.Mode, want.Mode, has with { Mode = want.Mode });
            else if (want.On != has.On) (what, value, next) = (FiioProtocol.Switch, (byte)(want.On ? 1 : 0), has with { On = want.On });
            else continue;
            if (await AskAsync(FiioProtocol.Set(what, light, value), ct) == null)
            {
                if (++_misses >= MissesUntilPause) throw new TimeoutException("it stopped answering");
                // Another app may have switched the answers off when it closed its connection
                if (_notify != null) await _notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
                return false;
            }
            _misses = _failures = 0;
            _changes++;
            if (light == FiioProtocol.Knob) _knob = next; else _top = next;
            return false;
        }
        return true;
    }

    private async Task<FiioLight> ReadAsync(byte light, CancellationToken ct)
    {
        async Task<byte> Read(byte what)
        {
            for (int attempt = 0; attempt < 2; attempt++)
                if (await AskAsync(FiioProtocol.Get(what, light), ct) is { Length: >= 9 } got) return got[7];
            throw new TimeoutException("it didn't say what its lights show");
        }
        return new FiioLight(await Read(FiioProtocol.Switch) != 0, await Read(FiioProtocol.Mode), await Read(FiioProtocol.Color));
    }

    private async Task<byte[]?> AskAsync(byte[] packet, CancellationToken ct)
    {
        int wait = (int)(WriteGapMs - (Environment.TickCount64 - _sentAt));
        if (wait > 0) await Task.Delay(wait, ct);
        var answer = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        (_asked, _answer) = (packet, answer);
        try
        {
            var writer = new DataWriter();
            writer.WriteBytes(packet);
            var write = _write ?? throw new InvalidOperationException("not connected");
            if (await write.WriteValueAsync(writer.DetachBuffer(), GattWriteOption.WriteWithResponse) != GattCommunicationStatus.Success)
                throw new InvalidOperationException("out of reach");
            return await answer.Task.WaitAsync(TimeSpan.FromMilliseconds(AnswerMs), ct);
        }
        catch (TimeoutException) { return null; }
        finally
        {
            _answer = null;
            _sentAt = Environment.TickCount64;
        }
    }

    private void OnAnswer(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        var got = new byte[args.CharacteristicValue.Length];
        DataReader.FromBuffer(args.CharacteristicValue).ReadBytes(got);
        if (_answer is { } waiting && _asked is { } asked && FiioProtocol.IsAnswer(got, asked)) waiting.TrySetResult(got);
    }

    /// <summary>
    /// Takes the only K13 in range, and only if one is on this PC's USB: it could be a neighbor's. Otherwise the user picks.
    /// </summary>
    private async Task SearchAsync(FiioConfig config, CancellationToken ct)
    {
        if (_state is not (FiioState.Choose or FiioState.Searching)) SetState(FiioState.Searching);
        var seen = new ConcurrentDictionary<ulong, string>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, args) =>
        {
            if (FiioProtocol.IsOurs(args.Advertisement.LocalName)) seen[args.BluetoothAddress] = args.Advertisement.LocalName;
        };
        watcher.Start();
        try { await Task.Delay(8000, ct); }
        finally { watcher.Stop(); }
        if (!_config.Enabled || config.Address.Length > 0) return;

        if (seen.Count == 1 && OnUsb())
        {
            var (address, name) = seen.First();
            Logger.Log($"FiiO: found {name}");
            (config.Name, config.Address) = (name, address.ToString("X12"));
            _found = Array.Empty<(ulong, string)>();
            Changed?.Invoke();
            return;
        }
        _found = seen.Select(s => (s.Key, s.Value)).OrderBy(s => s.Key).ToArray();
        SetState(seen.IsEmpty ? FiioState.Searching : FiioState.Choose, always: true);
        for (int i = 0; i < 40 && _config.Enabled && _config.Address.Length == 0; i++) await Task.Delay(500, ct);
    }

    private static bool OnUsb()
    {
        try { return DeviceList.Local.GetHidDevices(0x2972).Any(); }
        catch { return false; }
    }

    private async Task ConnectAsync(ulong address, CancellationToken ct)
    {
        LetGo();
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            _device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
            if (_device != null)
            {
                _service = (await _device.GetGattServicesForUuidAsync(FiioProtocol.ServiceId, attempt == 0 ? BluetoothCacheMode.Cached : BluetoothCacheMode.Uncached)).Services.FirstOrDefault();
                if (_service != null)
                {
                    // Otherwise Windows keeps every other app out, such as Wolf EQ
                    var open = await _service.OpenAsync(GattSharingMode.SharedReadAndWrite);
                    if (open is not (GattOpenStatus.Success or GattOpenStatus.AlreadyOpened)) throw new InvalidOperationException($"in use by another app, {open}");
                    _write = (await _service.GetCharacteristicsForUuidAsync(FiioProtocol.WriteId)).Characteristics.FirstOrDefault();
                    _notify = (await _service.GetCharacteristicsForUuidAsync(FiioProtocol.NotifyId)).Characteristics.FirstOrDefault();
                }
            }
            if (_write != null && _notify != null) break;
            LetGo();
            if (attempt == 2) throw new InvalidOperationException("out of reach, or Bluetooth is off");
            await Task.Delay(1000, ct);
        }
        _notify.ValueChanged += OnAnswer;
        if (await _notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify) != GattCommunicationStatus.Success)
            throw new InvalidOperationException("out of reach");
        _usedAt = Environment.TickCount64;
        _misses = 0;
        if (_state != FiioState.Ready) Logger.Log($"FiiO: connected to {_config.Name}");
        SetState(FiioState.Ready);
    }

    private void LetGo()
    {
        _held = false;
        try { if (_notify != null) _notify.ValueChanged -= OnAnswer; } catch { }
        try { _service?.Dispose(); } catch { }
        try { _device?.Dispose(); } catch { }
        (_service, _device, _write, _notify) = (null, null, null, null);
    }

    private void SetState(FiioState state, bool always = false)
    {
        if (_state == state && !always) return;
        _state = state;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _worker.Wait(2500); } catch { }
    }
}
