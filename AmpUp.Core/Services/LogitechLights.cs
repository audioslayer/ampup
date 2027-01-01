using AmpUp.Core.Models;
using HidSharp;

namespace AmpUp.Core.Services;

/// <param name="Location">Logitech's number for where it is: 2 = logo, 1 = the main light.</param>
public sealed record LogitechZone(byte Index, int Location, byte PlainEffect);

/// <summary>A Logitech device with lights. Its state changes on the worker of the port it's on.</summary>
public sealed class LogitechDevice
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required LogitechKind Kind { get; init; }
    public required LogitechZone[] Zones { get; init; }
    /// <summary>Behind a receiver, so it has a battery to spare.</summary>
    public required bool Wireless { get; init; }

    /// <summary>0-100, or -1 when it doesn't tell.</summary>
    public volatile int Battery = -1;
    public volatile bool Charging;
    /// <summary>Doesn't answer: asleep, switched off or out of reach.</summary>
    public volatile bool Away;
    /// <summary>Dark to save its battery.</summary>
    public volatile bool Resting;

    internal byte Slot, Feature, BatteryFeature;
    internal ushort BatteryKind;
    internal bool Rgb, Held;
    internal (byte R, byte G, byte B)?[] Sent = Array.Empty<(byte, byte, byte)?>();
    internal long SentAt, CheckedAt, BatteryAt, RetryAt;
    internal int Missed;
}

/// <summary>
/// Colors for Logitech mice, keyboards, headsets and speakers, straight to the device. One worker per receiver or cable
/// does all the talking, so a device that answers slowly holds nobody up. Frames come from any thread; only the newest
/// counts. Without frames for a moment the device gets its own lighting back.
/// </summary>
public sealed class LogitechLights : IDisposable
{
    private const int FrameMs = 33;          // a G502 Lightspeed took 30 a second without a miss
    private const int FrameLifeMs = 3000;
    private const int AnswerMs = 250;
    private const int ControlCheckMs = 5000; // after it was switched off and on it has its own lighting again
    private const int BatteryMs = 5 * 60_000;
    private const int RestAfterMs = 3 * 60_000;
    private const int LowBattery = 10;
    private const int MissesUntilAway = 3;

    private sealed record Frame((byte R, byte G, byte B)[] Colors, long Until);

    private readonly Func<uint> _idleMs;
    private readonly object _gate = new();
    private readonly Dictionary<string, Port> _ports = new();
    private readonly Dictionary<string, Frame> _frames = new();
    private volatile LogitechConfig _config = new();
    private volatile bool _running;
    private Timer? _scan;
    private bool _disposed;

    /// <summary>A device came, left or changed its state. On a worker thread.</summary>
    public event Action? Changed;

    /// <param name="idleMs">How long the PC has had no mouse or keyboard input.</param>
    public LogitechLights(Func<uint> idleMs) => _idleMs = idleMs;

    /// <summary>Every device once, also when it's on its cable and its receiver at the same time.</summary>
    public IReadOnlyList<LogitechDevice> Devices
    {
        get
        {
            lock (_gate)
                return _ports.Values.SelectMany(p => p.Devices).GroupBy(d => d.Id).Select(g => g.FirstOrDefault(d => !d.Away) ?? g.First()).OrderBy(d => d.Kind).ThenBy(d => d.Name).ToArray();
        }
    }

    public LogitechDeviceConfig SettingsOf(string id) => _config.Devices.FirstOrDefault(d => d.Id == id) ?? new LogitechDeviceConfig { Id = id };

    public void Sync(LogitechConfig config)
    {
        _config = config;
        if (config.Enabled == _running || _disposed) return;
        if (config.Enabled)
        {
            _running = true;
            DeviceList.Local.Changed += OnHidChanged;
            _scan = new Timer(_ => Scan(), null, 0, 15_000); // a port that failed is tried again too
        }
        else Stop();
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        DeviceList.Local.Changed -= OnHidChanged;
        _scan?.Dispose();
        _scan = null;
        Port[] ports;
        lock (_gate)
        {
            ports = _ports.Values.ToArray();
            _ports.Clear();
            _frames.Clear();
        }
        // Each gives its devices their own lighting back. Only closing the app waits for that.
        foreach (var port in ports) port.Stop();
        if (_disposed) foreach (var port in ports) port.Join(1500);
        Changed?.Invoke();
    }

    private void OnHidChanged(object? sender, DeviceListChangedEventArgs e)
    {
        try { _scan?.Change(1000, 15_000); } catch (ObjectDisposedException) { }
    }

    private int _scanning;
    private void Scan()
    {
        if (Interlocked.Exchange(ref _scanning, 1) == 1) return;
        try
        {
            foreach (var hid in DeviceList.Local.GetHidDevices(LogitechProtocol.VendorId))
            {
                lock (_gate) if (!_running || _ports.ContainsKey(hid.DevicePath)) continue;
                if (!SpeaksHidpp(hid)) continue;
                lock (_gate)
                {
                    if (!_running || _ports.ContainsKey(hid.DevicePath)) continue;
                    _ports[hid.DevicePath] = new Port(this, hid);
                }
            }
        }
        catch (Exception ex) { Logger.Log($"Logitech: looking for devices failed: {ex.Message}"); }
        finally { Volatile.Write(ref _scanning, 0); }
    }

    /// <summary>The vendor channel with the 20-byte packets. Webcams, wheels and plain mice don't have it.</summary>
    private static bool SpeaksHidpp(HidDevice hid)
    {
        try { return hid.GetMaxOutputReportLength() == 20 && hid.GetReportDescriptor().OutputReports.Any(r => r.ReportID == 0x11); }
        catch { return false; }
    }

    /// <summary>The colors a device shows now, one per zone. Good for three seconds.</summary>
    public void Show(string id, (byte R, byte G, byte B)[] colors)
    {
        lock (_gate) _frames[id] = new Frame(colors, Environment.TickCount64 + FrameLifeMs);
    }

    /// <summary>One color on everything until the next frame.</summary>
    public void Hold(byte r, byte g, byte b)
    {
        foreach (var d in Devices)
            lock (_gate) _frames[d.Id] = new Frame(Enumerable.Repeat((r, g, b), d.Zones.Length).ToArray(), long.MaxValue);
    }

    /// <summary>What the device should show: null = its own lighting.</summary>
    private (byte R, byte G, byte B)[]? Wanted(LogitechDevice d, long now)
    {
        var settings = SettingsOf(d.Id);
        d.Resting = d.Wireless && settings.PoweredOn && settings.SyncWithAmpUp && !d.Charging
            && (settings.RestWhenIdle && _idleMs() > RestAfterMs || d.Battery is >= 0 and <= LowBattery);
        if (!settings.SyncWithAmpUp) return null;
        Frame? frame;
        lock (_gate) _frames.TryGetValue(d.Id, out frame);
        if (!settings.PoweredOn) return new (byte, byte, byte)[d.Zones.Length];
        if (frame == null || frame.Until < now || frame.Colors.Length < d.Zones.Length) return null;
        if (d.Resting) return new (byte, byte, byte)[d.Zones.Length];
        float bright = Math.Clamp(settings.Brightness, 0, 100) / 100f;
        return frame.Colors.Select(c => ((byte)(c.R * bright + 0.5f), (byte)(c.G * bright + 0.5f), (byte)(c.B * bright + 0.5f))).ToArray();
    }

    private void Gone(Port port)
    {
        lock (_gate)
        {
            if (!_ports.TryGetValue(port.Path, out var known) || known != port) return;
            _ports.Remove(port.Path);
        }
        if (port.Devices.Length > 0) Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    /// <summary>A receiver, or a device on its cable.</summary>
    private sealed class Port
    {
        private readonly LogitechLights _owner;
        private readonly HidDevice _hid;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _stop = new();
        private HidStream _stream = null!;
        private volatile LogitechDevice[] _devices = Array.Empty<LogitechDevice>();
        private bool _cable;
        private long _lookAt;
        private int _looks;

        public string Path { get; }
        public LogitechDevice[] Devices => _devices;

        public Port(LogitechLights owner, HidDevice hid)
        {
            (_owner, _hid, Path) = (owner, hid, hid.DevicePath);
            _thread = new Thread(Run) { IsBackground = true, Name = "Logitech lights" };
            _thread.Start();
        }

        public void Stop() => _stop.Set();
        public void Join(int ms) { if (Thread.CurrentThread != _thread) _thread.Join(ms); }

        private void Run()
        {
            try
            {
                using var stream = _stream = _hid.Open();
                stream.ReadTimeout = AnswerMs;
                stream.WriteTimeout = 600;
                while (!_stop.IsSet)
                {
                    long now = Environment.TickCount64;
                    if (now >= _lookAt) Look(now);
                    foreach (var d in _devices)
                    {
                        if (_stop.IsSet) break;
                        Update(d, Environment.TickCount64);
                    }
                    int rest = (int)(FrameMs - (Environment.TickCount64 - now));
                    _stop.Wait(_devices.Length == 0 ? 500 : Math.Max(rest, 5));
                }
                foreach (var d in _devices)
                    if (d.Held && !d.Away) Ask(LogitechProtocol.Control(d.Slot, d.Feature, d.Rgb, false));
            }
            catch (Exception ex)
            {
                if (!_stop.IsSet && _devices.Length > 0) Logger.Log($"Logitech: lost {string.Join(", ", _devices.Select(d => d.Name))} ({ex.Message})");
            }
            _owner.Gone(this);
        }

        /// <summary>The answer, or null when there is none or it's a no.</summary>
        private byte[]? Ask(byte[] packet)
        {
            _stream.Write(packet);
            long until = Environment.TickCount64 + AnswerMs;
            try
            {
                while (Environment.TickCount64 < until)
                {
                    var got = _stream.Read();
                    if (LogitechProtocol.IsAnswer(got, packet)) return got;
                    if (LogitechProtocol.IsRefusal(got, packet)) return null;
                }
            }
            catch (TimeoutException) { }
            return null;
        }

        private byte[]? Ask(byte slot, byte feature, int function, params byte[] data) => Ask(LogitechProtocol.Packet(slot, feature, function, data));

        private byte FindFeature(byte slot, ushort feature) => Ask(slot, 0, 0, (byte)(feature >> 8), (byte)feature)?[4] ?? 0;

        private bool Answers(byte slot) => Ask(slot, 0, 1, 0, 0, 0x5A) is { } pong && pong[6] == 0x5A;

        /// <summary>
        /// Looks for devices. Every empty place of a receiver costs a moment in which nothing else is sent, so once
        /// there is a device it happens rarely, and not while somebody is there to see it.
        /// </summary>
        private void Look(long now)
        {
            if (_devices.Any(d => d.Held) && _owner._idleMs() < 10_000) { _lookAt = now + 15_000; return; }
            bool first = _looks++ == 0;
            if (first) _cable = Answers(0xFF);
            var found = _devices.ToList();
            foreach (byte slot in _cable ? new byte[] { 0xFF } : new byte[] { 1, 2, 3, 4, 5, 6, 7 })
            {
                if (_stop.IsSet) return;
                if (found.Any(d => d.Slot == slot) || !(first && _cable) && !Answers(slot)) continue;
                if (Read(slot) is { } device) found.Add(device);
            }
            bool more = found.Count > _devices.Length;
            _devices = found.ToArray();
            _lookAt = Environment.TickCount64 + (_cable && found.Count == 0 ? 120_000 : found.Count == 0 ? 10_000 : 5 * 60_000);
            if (more) _owner.Changed?.Invoke();
        }

        private LogitechDevice? Read(byte slot)
        {
            bool rgb = false;
            byte feature = FindFeature(slot, LogitechProtocol.FeatureColorLeds);
            if (feature == 0) (feature, rgb) = (FindFeature(slot, LogitechProtocol.FeatureRgb), true);
            if (feature == 0) return null; // no lights, or none we can set

            var info = rgb ? Ask(slot, feature, 0, 0xFF, 0xFF, 0) : Ask(slot, feature, 0);
            int count = Math.Min(info == null ? 0 : rgb ? info[6] : info[4], (byte)16);
            var zones = new List<LogitechZone>();
            for (byte z = 0; z < count; z++)
            {
                var zone = rgb ? Ask(slot, feature, 0, z, 0xFF, 0) : Ask(slot, feature, 1, z);
                if (zone == null) continue;
                int at = rgb ? 6 : 5, effects = Math.Min(zone[at + 2], (byte)24);
                for (byte e = 0; e < effects; e++)
                {
                    var effect = rgb ? Ask(slot, feature, 0, z, e, 0) : Ask(slot, feature, 2, z, e);
                    if (effect == null || (effect[6] << 8 | effect[7]) != LogitechProtocol.PlainColor) continue;
                    zones.Add(new LogitechZone(z, zone[at] << 8 | zone[at + 1], e));
                    break;
                }
            }
            if (zones.Count == 0) return null;

            string name = "";
            int type = -1;
            if (FindFeature(slot, LogitechProtocol.FeatureName) is > 0 and var names)
            {
                int length = Ask(slot, names, 0)?[4] ?? 0;
                while (name.Length < length && Ask(slot, names, 1, (byte)name.Length) is { } part)
                    name += System.Text.Encoding.ASCII.GetString(part, 4, Math.Min(16, length - name.Length));
                type = Ask(slot, names, 2)?[4] ?? -1;
            }
            name = name.Trim('\0', ' ');
            foreach (var tail in new[] { " Wireless Gaming Mouse", " Gaming Mouse", " Mechanical Gaming Keyboard", " Gaming Keyboard", " Gaming Headset", " Gaming Speakers" })
                if (name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) name = name[..^tail.Length];
            if (name.Length == 0) name = "Logitech device";

            string id = $"{name}:{_hid.ProductID:X4}:{slot}";
            if (FindFeature(slot, LogitechProtocol.FeatureDevice) is > 0 and var about && Ask(slot, about, 0) is { } unit && unit[5..9].Any(b => b != 0))
                id = Convert.ToHexString(unit, 5, 4) + Convert.ToHexString(unit, 11, 6);

            var device = new LogitechDevice
            {
                Id = id, Name = name, Kind = LogitechProtocol.KindOf(type, name), Zones = zones.ToArray(), Wireless = !_cable,
                Slot = slot, Feature = feature, Rgb = rgb, Sent = new (byte, byte, byte)?[zones.Count],
            };
            foreach (ushort kind in new[] { LogitechProtocol.FeatureBattery, LogitechProtocol.FeatureBatteryVoltage, LogitechProtocol.FeatureBatteryLevel })
                if (FindFeature(slot, kind) is > 0 and var battery) { (device.BatteryFeature, device.BatteryKind) = (battery, kind); break; }
            ReadBattery(device, Environment.TickCount64);
            Logger.Log($"Logitech: found {name} ({device.Kind}, {zones.Count} light{(zones.Count == 1 ? "" : "s")}, {(rgb ? "8071" : "8070")}, {(_cable ? "cable" : "wireless")}{(device.Battery >= 0 ? $", battery {device.Battery}%" : "")})");
            return device;
        }

        private void ReadBattery(LogitechDevice d, long now)
        {
            d.BatteryAt = now + BatteryMs;
            if (d.BatteryFeature == 0) return;
            if (Ask(d.Slot, d.BatteryFeature, d.BatteryKind == LogitechProtocol.FeatureBattery ? 1 : 0) is not { } a) return;
            int was = d.Battery;
            bool charged = d.Charging;
            (d.Battery, d.Charging) = d.BatteryKind switch
            {
                LogitechProtocol.FeatureBattery => (a[4], a[6] is 1 or 2 or 3),
                LogitechProtocol.FeatureBatteryVoltage => (LogitechProtocol.PercentOf(a[4] << 8 | a[5]), (a[6] & 0x80) != 0),
                _ => (a[4], a[6] is 1 or 2 or 3 or 4),
            };
            if (was >= 0 && (was != d.Battery || charged != d.Charging)) _owner.Changed?.Invoke();
        }

        private void Update(LogitechDevice d, long now)
        {
            if (d.Away)
            {
                if (now < d.RetryAt) return;
                d.RetryAt = now + 2000;
                if (!Answers(d.Slot)) return;
                (d.Away, d.Missed, d.Held) = (false, 0, false);
                _owner.Changed?.Invoke();
            }

            bool rested = d.Resting;
            var wanted = _owner.Wanted(d, now);
            if (rested != d.Resting) _owner.Changed?.Invoke();
            if (wanted == null)
            {
                if (d.Held && Heard(d, Ask(LogitechProtocol.Control(d.Slot, d.Feature, d.Rgb, false)) != null)) d.Held = false;
            }
            else
            {
                if (d.Held && now >= d.CheckedAt && _owner._idleMs() < RestAfterMs) // and let it sleep
                {
                    d.CheckedAt = now + ControlCheckMs;
                    var who = Ask(LogitechProtocol.AskControl(d.Slot, d.Feature, d.Rgb));
                    if (!Heard(d, who != null)) return;
                    if (!LogitechProtocol.HasControl(who!, d.Rgb)) d.Held = false;
                }
                if (!d.Held)
                {
                    if (!Heard(d, Ask(LogitechProtocol.Control(d.Slot, d.Feature, d.Rgb, true)) != null)) return;
                    d.Held = true;
                    d.CheckedAt = now + ControlCheckMs;
                    Array.Clear(d.Sent);
                }
                // Hardly visible changes wait a moment: fewer packets, longer battery
                bool settle = now - d.SentAt > 300;
                for (int z = 0; z < d.Zones.Length; z++)
                {
                    var c = wanted[z];
                    if (d.Sent[z] is { } l && Math.Max(Math.Abs(l.R - c.R), Math.Max(Math.Abs(l.G - c.G), Math.Abs(l.B - c.B))) is var moved && (moved == 0 || moved < 4 && !settle)) continue;
                    if (!Heard(d, Ask(LogitechProtocol.Color(d.Slot, d.Feature, d.Rgb, d.Zones[z].Index, d.Zones[z].PlainEffect, c.R, c.G, c.B)) != null)) return;
                    d.Sent[z] = c;
                    d.SentAt = now;
                }
            }
            if (now >= d.BatteryAt && !d.Resting) ReadBattery(d, now);
        }

        private bool Heard(LogitechDevice d, bool answered)
        {
            if (answered) { d.Missed = 0; return true; }
            if (++d.Missed < MissesUntilAway) return false;
            (d.Away, d.Held, d.RetryAt) = (true, false, Environment.TickCount64 + 2000);
            _owner.Changed?.Invoke();
            return false;
        }
    }
}
