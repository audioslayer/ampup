using AmpUp.Core.Engine;
using AmpUp.Core.Models;

namespace AmpUp.Services;

/// <summary>
/// Drives Govee lights that have no LAN API over Bluetooth LE instead of the rate-limited cloud.
///
/// A light qualifies when it has no IP, its SKU has a <see cref="GoveeBleProtocol.Profile"/>, and
/// its device id carries a Bluetooth address. For each one:
///   • Screen Sync on  → the light is switched to its own camera mode (it syncs itself, per segment), or gets
///                       the colors of the screen if its card on Screen Sync says so.
///   • otherwise       → room effects / Music Reactive / VU Fill frames become pictures, dot by dot, or zone
///                       colors on a light that doesn't take pictures.
///   • power and the Room Lights knob go over Bluetooth too.
/// </summary>
internal sealed class GoveeBleController : IDisposable
{
    private sealed class Entry
    {
        public required GoveeDeviceConfig Device;
        public required GoveeBleLink Link;
        public required GoveeBleProtocol.Profile Profile;
        public GoveeBleProtocol.Zone[]? Parts; // the zones that were sent last
        public bool InCamera;
        public (byte R, byte G, byte B)?[] LastSent = Array.Empty<(byte, byte, byte)?>();
        public long[] LastSentTick = Array.Empty<long>();
        public (byte R, byte G, byte B)[]? LastPicture;
    }

    // A zone is resent when any channel moved this much, or after this long anyway.
    private const int ChangeThreshold = 6;
    private const int RefreshMs = 1500;
    // A picture that stays is stored by the light, so the same one isn't sent twice.
    private const int PictureThreshold = 3;

    private readonly Func<AppConfig?> _config;
    private readonly Action _stateChanged;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly Timer _reconcile;

    public GoveeBleController(Func<AppConfig?> config, Action stateChanged)
    {
        _config = config;
        _stateChanged = stateChanged;
        // Arm only while at least one qualifying BLE device is configured.
        _reconcile = new Timer(_ => Reconcile(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public static bool Qualifies(GoveeDeviceConfig dev) =>
        string.IsNullOrWhiteSpace(dev.Ip)
        && dev.UseBluetooth
        && GoveeBleProtocol.GetProfile(dev.Sku) != null
        && GoveeBleProtocol.TryGetBleAddress(dev.DeviceId, out _);

    public bool Handles(GoveeDeviceConfig dev)
    {
        lock (_gate) return _entries.ContainsKey(dev.DeviceId);
    }

    /// <summary>Starts links for qualifying devices and stops links for ones that no longer qualify.</summary>
    public void Sync(AppConfig config)
    {
        lock (_gate)
        {
            var wanted = config.Ambience.GoveeEnabled || config.Ambience.GoveeCloudEnabled
                ? config.Ambience.GoveeDevices.Where(Qualifies).ToList()
                : new List<GoveeDeviceConfig>();

            foreach (var id in _entries.Keys.Where(id => wanted.All(d => !string.Equals(d.DeviceId, id, StringComparison.OrdinalIgnoreCase))).ToList())
            {
                _entries[id].Link.Dispose();
                _entries.Remove(id);
            }

            foreach (var dev in wanted)
            {
                if (_entries.TryGetValue(dev.DeviceId, out var existing))
                {
                    existing.Device = dev; // config objects are replaced on reload
                    continue;
                }
                GoveeBleProtocol.TryGetBleAddress(dev.DeviceId, out ulong addr);
                var profile = GoveeBleProtocol.GetProfile(dev.Sku)!;
                var entry = new Entry
                {
                    Device = dev,
                    Profile = profile,
                    Link = new GoveeBleLink(addr, string.IsNullOrWhiteSpace(dev.Name) ? dev.Sku : dev.Name),
                    LastSent = new (byte, byte, byte)?[Math.Max(profile.Zones.Length, profile.Fine.Length)],
                    LastSentTick = new long[Math.Max(profile.Zones.Length, profile.Fine.Length)],
                };
                entry.Link.Connected += () => OnConnected(entry);
                entry.Link.PictureLost += () => { lock (_gate) entry.LastPicture = null; };
                entry.Link.Notification += bytes => OnNotification(entry, bytes);
                _entries[dev.DeviceId] = entry;
            }

            try
            {
                _reconcile.Change(
                    _entries.Count > 0 ? 500 : Timeout.Infinite,
                    _entries.Count > 0 ? 500 : Timeout.Infinite);
            }
            catch (ObjectDisposedException) { }
        }
    }

    public void SetPower(GoveeDeviceConfig dev, bool on)
    {
        var e = Get(dev);
        if (e == null) return;
        // Under the frame lock: a color sent after "off" switches a Govee light straight back
        // on, so drop queued zone colors first and keep OnRoomFrame from queueing more.
        lock (_gate)
        {
            if (!on)
            {
                e.Link.DropPending(k => k.StartsWith("zone", StringComparison.Ordinal) || k == "mode");
                e.Link.DropPicture();
            }
            e.Link.Send("power", GoveeBleProtocol.Power(on), priority: true);
            if (on)
            {
                // Back on: re-apply camera mode if Screen Sync owns the light, and resend every zone.
                e.InCamera = false;
                ForgetZones(e);
            }
        }
        _stateChanged();
    }

    public void SetBrightness(GoveeDeviceConfig dev, int percent)
    {
        Get(dev)?.Link.Send("brightness", GoveeBleProtocol.Brightness(percent), priority: true);
    }

    /// <summary>
    /// A room effect / Music Reactive / VU Fill frame (15 RGB LEDs, left to right). Ignored while a
    /// light is in camera mode (Screen Sync) or switched off. Only zones that changed are sent.
    /// </summary>
    /// <param name="scene">Room scenes are drawn dot by dot (or zone by zone) instead of from the frame.</param>
    /// <param name="detailed">Only for lights without pictures: calm effects get the small zones; music needs the few big ones, which update faster.</param>
    public void OnRoomFrame(byte[] frame45, AmbienceConfig ambience, AmpUp.Core.Engine.RoomScene? scene = null, bool detailed = false)
    {
        if (ambience.ScreenSync.Enabled) return;
        long now = Environment.TickCount64;
        lock (_gate)
        {
            foreach (var e in _entries.Values)
            {
                if (!e.Device.PoweredOn || !e.Device.SyncWithAmpUp || e.InCamera) continue;
                if (TakesPictures(e))
                {
                    var points = e.Profile.Points;
                    SendPicture(e, scene is { } drawn
                        ? Array.ConvertAll(points, p => drawn.At(p.X, p.Y, drawn.Path?.At(e.Device.DeviceId, p.X)))
                        : GoveeBleProtocol.Sample(Array.ConvertAll(points, p => p.X), frame45));
                    continue;
                }
                var parts = detailed ? e.Profile.Fine : e.Profile.Zones;
                if (e.Parts != parts)
                {
                    e.Parts = parts;
                    e.Link.DropPending(k => k.StartsWith("zone", StringComparison.Ordinal));
                    ForgetZones(e);
                }
                var zones = scene is { } playing ? Array.ConvertAll(parts, p => playing.At(p.X, p.Y, playing.Path?.At(e.Device.DeviceId, p.X))) : GoveeBleProtocol.SampleZones(parts, frame45);
                for (int z = 0; z < zones.Length; z++)
                {
                    var c = zones[z];
                    var last = e.LastSent[z];
                    bool changed = last is not { } l
                        || Math.Abs(l.R - c.R) > ChangeThreshold
                        || Math.Abs(l.G - c.G) > ChangeThreshold
                        || Math.Abs(l.B - c.B) > ChangeThreshold
                        || now - e.LastSentTick[z] > RefreshMs;
                    if (!changed) continue;
                    e.LastSent[z] = c;
                    e.LastSentTick[z] = now;
                    e.Link.Send("zone" + z, GoveeBleProtocol.SegmentColor(c.R, c.G, c.B, parts[z].Mask));
                }
            }
        }
    }

    private static bool TakesPictures(Entry e) => e.Profile.Points.Length > 0 && e.Link.TakesPictures;

    /// <summary>Under the frame lock.</summary>
    private static void SendPicture(Entry e, (byte R, byte G, byte B)[] dots)
    {
        if (!e.Link.IsConnected) return;
        e.Parts = null; // zones would start over
        if (e.LastPicture is { } last && last.Length == dots.Length)
        {
            bool changed = false;
            for (int i = 0; i < dots.Length && !changed; i++)
                changed = Math.Abs(last[i].R - dots[i].R) > PictureThreshold || Math.Abs(last[i].G - dots[i].G) > PictureThreshold || Math.Abs(last[i].B - dots[i].B) > PictureThreshold;
            if (!changed) return;
        }
        e.LastPicture = dots;
        e.Link.SendPicture(GoveeBleProtocol.Picture(dots));
    }

    /// <summary>True if this light can show the colors of the screen, so its card offers the choice.</summary>
    public static bool CanFollowScreen(GoveeDeviceConfig dev) => Qualifies(dev) && GoveeBleProtocol.GetProfile(dev.Sku)!.Points.Length > 0;

    /// <summary>The dots Screen Sync has to color, or null while the light uses its own camera.</summary>
    public LightPoint[]? ScreenPoints(GoveeDeviceConfig dev)
    {
        if (!dev.BleScreenColors) return null;
        lock (_gate) return _entries.TryGetValue(dev.DeviceId, out var e) && TakesPictures(e) ? e.Profile.Points : null;
    }

    /// <summary>The colors of the screen, one per dot.</summary>
    public void OnScreenColors(GoveeDeviceConfig dev, (byte R, byte G, byte B)[] dots)
    {
        lock (_gate)
            if (_entries.TryGetValue(dev.DeviceId, out var e) && e.Device.PoweredOn && e.Device.SyncWithAmpUp && !e.InCamera && TakesPictures(e))
                SendPicture(e, dots);
    }

    // Screen Sync (manual or Game Mode) decides camera mode; checked twice a second.
    // Runs on a timer thread, where an unhandled exception would end the process.
    private void Reconcile()
    {
        try { ReconcileCore(); }
        catch (Exception ex) { Logger.Log($"Govee BLE: reconcile failed: {ex.Message}"); }
    }

    private void ReconcileCore()
    {
        var cfg = _config();
        if (cfg == null) return;
        bool screenSync = cfg.Ambience.ScreenSync.Enabled;
        lock (_gate)
        {
            foreach (var e in _entries.Values)
            {
                bool wantCamera = screenSync && e.Device.PoweredOn && e.Device.SyncWithAmpUp && !(e.Device.BleScreenColors && TakesPictures(e));
                if (wantCamera && !e.InCamera && e.Link.IsConnected)
                {
                    e.Link.DropPending(k => k.StartsWith("zone", StringComparison.Ordinal));
                    e.Link.DropPicture();
                    e.Link.Send("mode", GoveeBleProtocol.CameraMode(GoveeBleProtocol.FromHex(e.Device.BleCameraMode)), priority: true);
                    e.InCamera = true;
                    Logger.Log($"Govee BLE: {e.Link.Name} -> camera mode (Screen Sync)");
                }
                else if (!wantCamera && e.InCamera)
                {
                    // Leaving Screen Sync: room frames take over; resend every zone right away.
                    e.InCamera = false;
                    ForgetZones(e);
                    Logger.Log($"Govee BLE: {e.Link.Name} -> {(screenSync ? "screen colors" : "room effects")}");
                }
            }
        }
    }

    private void OnConnected(Entry e)
    {
        lock (_gate)
        {
            e.InCamera = false; // re-sent by Reconcile if Screen Sync is on
            ForgetZones(e);
        }
        // Learn the user's own camera-mode settings (from the Govee app) before AmpUp changes modes.
        e.Link.Send("query-mode", GoveeBleProtocol.QueryMode(), priority: true);
        _stateChanged();
    }

    private void OnNotification(Entry e, byte[] bytes)
    {
        if (!GoveeBleProtocol.TryParseCameraMode(bytes, out var mode)) return;
        string hex = GoveeBleProtocol.ToHex(mode);
        if (e.Device.BleCameraMode == hex) return;
        e.Device.BleCameraMode = hex;
        Logger.Log($"Govee BLE: {e.Link.Name} camera settings {hex}");
    }

    private static void ForgetZones(Entry e)
    {
        Array.Clear(e.LastSent);
        Array.Clear(e.LastSentTick);
        e.LastPicture = null;
    }

    private Entry? Get(GoveeDeviceConfig dev)
    {
        lock (_gate) return _entries.TryGetValue(dev.DeviceId, out var e) ? e : null;
    }

    public void Dispose()
    {
        _reconcile.Dispose();
        lock (_gate)
        {
            foreach (var e in _entries.Values) e.Link.Dispose();
            _entries.Clear();
        }
    }
}
