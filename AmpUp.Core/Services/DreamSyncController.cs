using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using AmpUp.Core;
using AmpUp.Core.Models;
using AmpUp.Core.Interfaces;
using AmpUp.Core.Engine;

namespace AmpUp.Core.Services;

/// <summary>
/// DreamView / Screen Sync orchestrator.
/// Captures screen zones via an injected IScreenCapture, averages colors per zone, and pushes them
/// to configured Govee LAN devices via UDP. Capture runs at user-selected fps
/// (15/30/60) for smooth color averaging, but UDP sends are capped at 30fps
/// (Govee LED hardware can't transition faster — sending more causes flicker).
///
/// Architecture:
///   - One background task captures frames; a bounded worker owns UDP sends
///   - IScreenCapture handles platform-specific screen capture + zone sampling
///   - A persistent UdpClient per device avoids per-frame socket allocation
///   - Delta threshold suppresses sends when color hasn't changed enough
/// </summary>
public sealed partial class DreamSyncController : IDisposable
{
    private ScreenSyncConfig _config;
    private AmbienceConfig _ambience;
    private readonly IScreenCapture _capture;
    private readonly object _lock = new();
    private bool _disposed;
    private ScreenSpatialMapper? _spatialMapper;

    /// <summary>
    /// Maps the saved monitor identity to the current monitor index. Set by the Windows app;
    /// when null the saved MonitorIndex is used as-is.
    /// </summary>
    public static Func<ScreenSyncConfig, int>? MonitorIndexResolver { get; set; }

    /// <summary>
    /// True when a browser or video player is fullscreen on the given monitor (Screen.AllScreens
    /// index). Set by the Windows app; drives the Auto crop mode.
    /// </summary>
    public static Func<int, bool>? VideoFillsMonitor { get; set; }

    // Auto mode's own bounds, so detection never overwrites the user's manual crop lines
    private readonly ContentBounds _autoCrop = new() { AutoDetect = true, FlatBars = true };
    private bool _videoOnMonitor;
    private long _videoCheckTick = long.MinValue;

    /// <summary>The crop to capture with this frame, or null for the full screen.</summary>
    private ContentBounds? ResolveCrop(ScreenSyncConfig cfg)
    {
        switch (cfg.EffectiveCropMode)
        {
            case ScreenSyncCropMode.Always:
                return cfg.ContentBounds;
            case ScreenSyncCropMode.Auto:
                long now = Environment.TickCount64;
                if (now - _videoCheckTick >= 500)
                {
                    _videoCheckTick = now;
                    bool video;
                    try { video = VideoFillsMonitor?.Invoke(ResolveMonitorIndex(cfg)) == true; }
                    catch { video = false; }
                    if (video != _videoOnMonitor)
                        Logger.Log($"Screen Sync: Auto crop {(video ? "on (video fullscreen)" : "off")}");
                    _videoOnMonitor = video;
                }
                return _videoOnMonitor ? _autoCrop : null;
            default:
                return null;
        }
    }

    private int _resolvedMonitorIndex;
    private long _resolvedMonitorTick = long.MinValue;

    // Resolving queries Windows display config, so reuse the answer for a couple of seconds.
    private int ResolveMonitorIndex(ScreenSyncConfig cfg)
    {
        var resolver = MonitorIndexResolver;
        if (resolver == null) return cfg.MonitorIndex;

        long now = Environment.TickCount64;
        if (now - _resolvedMonitorTick > 2000)
        {
            try { _resolvedMonitorIndex = resolver(cfg); }
            catch { _resolvedMonitorIndex = cfg.MonitorIndex; }
            _resolvedMonitorTick = now;
        }
        return _resolvedMonitorIndex;
    }

    // Running state
    private CancellationTokenSource? _cts;
    private Thread? _loopThread;
    private volatile bool _resetSendStateRequested; // set by SetSuspended/Stop, consumed by capture thread

    // Grid rows sampled per frame. 6 gives vertical bars / spatial side regions real vertical
    // resolution (3 rows meant a 10-segment side bar showed only 3 distinct colors). Top/Bottom
    // edges use the outer third (EdgeRows) to match the old 3-row behaviour.
    // 12 rows: enough vertical resolution for tall wall lights (e.g. 12 segments per side).
    private const int GridRows = 12;
    private const int EdgeRows = 2; // top/bottom bars read the outer ~17% of the screen

    // UI grid preview is throttled — the RoomView handler allocates a brush per cell on the
    // dispatcher, which is wasted work at 60 fps while a game is running.
    private const int PreviewIntervalMs = 66;
    private long _lastGridPreviewTick;

    // Latest-wins color frame per device. The channel only carries a small flush token for
    // these, so at most ONE color frame per device is ever pending — a slow network drops stale
    // frames instead of replaying a backlog. Control packets (enable/brightness) stay in order
    // in the channel.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, UdpSendRequest> _latestColorFrame = new();
    private volatile bool _running;
    private volatile bool _suspended;

    // Per-device persistent UDP sockets (avoids allocation per frame)
    private readonly Dictionary<string, UdpClient> _udpClients = new();
    private readonly Channel<UdpSendRequest> _udpSendQueue = Channel.CreateBounded<UdpSendRequest>(
        new BoundedChannelOptions(256)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
    private readonly CancellationTokenSource _udpSendCts = new();
    private readonly Task _udpSendTask;
    private readonly Dictionary<string, long> _udpErrorLogTick = new();
    private long _udpSendGeneration;
    private const int LanControlPort = 4003;
    private const long UdpErrorLogIntervalMs = 30_000;

    // Per-device last-sent color for delta suppression (single-color fallback)
    private readonly Dictionary<string, (byte R, byte G, byte B)> _lastSent = new();

    // Per-segment protocol state
    private readonly HashSet<string> _segmentEnabled = new();        // devices with segment mode active
    private readonly Dictionary<string, long> _segmentEnableTick = new(); // keepalive timer
    private readonly Dictionary<string, long> _segmentBrightnessResetTick = new();
    private readonly Dictionary<string, (byte R, byte G, byte B)[]> _lastSegmentColors = new();
    private const long SegmentKeepaliveMs = 30_000; // re-send enable every 30s (device times out ~60s)
    private const long SegmentBrightnessResetMs = 30_000;

    // Cap UDP send rate at 30fps (hardware can't transition faster — sending more causes flicker)
    private const int MaxSendFps = 30;
    private const double SendPeriodMs = 1000.0 / MaxSendFps;
    private readonly System.Diagnostics.Stopwatch _sendThrottle = System.Diagnostics.Stopwatch.StartNew();
    private double _sendGapMs = SendPeriodMs; // since the previous send, for smoothing

    // Bulbs without segments take plain color commands, which they handle slower
    private const int SingleColorGapMs = 45;
    // A change too small to send right away still goes out once the light has been quiet this long
    private const int SettleMs = 250;
    private readonly Dictionary<string, long> _lastSendTick = new();

    // Cached IP → device lookup for the send loop. Avoids a FirstOrDefault closure
    // allocation per mapping per frame. Rebuilt when the device list instance or
    // its count changes (only the capture-loop thread touches these fields).
    private Dictionary<string, GoveeDeviceConfig>? _devicesByIp;
    private List<GoveeDeviceConfig>? _devicesByIpSource;
    private int _devicesByIpCount;

    private Dictionary<string, GoveeDeviceConfig> GetDevicesByIp(List<GoveeDeviceConfig> devices)
    {
        if (_devicesByIp == null
            || !ReferenceEquals(_devicesByIpSource, devices)
            || _devicesByIpCount != devices.Count)
        {
            var map = new Dictionary<string, GoveeDeviceConfig>(devices.Count);
            foreach (var d in devices)
            {
                // TryAdd keeps the FIRST device per IP — matches FirstOrDefault semantics.
                if (!string.IsNullOrEmpty(d.Ip))
                    map.TryAdd(d.Ip, d);
            }
            _devicesByIp = map;
            _devicesByIpSource = devices;
            _devicesByIpCount = devices.Count;
        }
        return _devicesByIp;
    }

    // Raised each frame with current zone colors — used by the live preview in RoomView
    public event Action<(byte R, byte G, byte B)[]>? OnZoneColors;

    // Raised each frame with the 2D zone grid — used by ScreenEdgeControl for spatial preview
    public event Action<(byte R, byte G, byte B)[,], int, int>? OnZoneGrid;

    /// <summary>A plain color instead of the screen, for matching lights to it.</summary>
    /// <param name="Target">Govee IP or <see cref="CorsairTarget"/>; the others go dark. Null = all.</param>
    public sealed record TestColor((byte R, byte G, byte B) Color, string? Target, float Saturation = 1f)
    {
        /// <summary>One color per section of the target light, sent as it is ("Test sections").</summary>
        public (byte R, byte G, byte B)[]? Sections { get; init; }
        public bool Lights(string target) => Target == null || Target == target;
    }
    public const string CorsairTarget = "corsair";

    private volatile TestColor? _test;
    /// <summary>Set to show a test color while Screen Sync runs; null goes back to the screen.</summary>
    public TestColor? Test { get => _test; set => _test = value; }

    private static (byte R, byte G, byte B)[,] FillGrid((byte R, byte G, byte B) color, int cols, int rows)
    {
        var grid = new (byte R, byte G, byte B)[rows, cols];
        for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++) grid[row, col] = color;
        return grid;
    }

    // ── React to sound ───────────────────────────────────────────────────────

    /// <summary>The latest beat reading, from the app's sound analysis.</summary>
    public Func<BeatSnapshot>? Beats { get; set; }

    /// <summary>The way through all lights (null = each light on its own), and which piece of it <see cref="OnZoneColors"/> gets.</summary>
    public Func<(LightPath? Path, string? Zones)>? SoundPath { get; set; }

    /// <summary>True while Screen Sync runs and follows the sound too, so the sound has to be analyzed.</summary>
    public bool WantsSound => _running && _config.SoundMode != ScreenSoundMode.Off;

    public event Action? WantsSoundChanged;
    private bool _wantedSound;

    private void CheckSound()
    {
        if (_wantedSound == WantsSound) return;
        _wantedSound = WantsSound;
        WantsSoundChanged?.Invoke();
    }

    private ScreenSoundPulse? _sound; // capture thread only; null while off
    private LightPath? _soundPath;
    private string? _soundZones;
    private long _soundTick;

    private void AdvanceSound(ScreenSyncConfig cfg, bool testing)
    {
        if (testing || cfg.SoundMode == ScreenSoundMode.Off || Beats is not { } beats)
        {
            _sound = null;
            return;
        }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        float dt = _sound == null ? 0.033f : (float)((now - _soundTick) / (double)System.Diagnostics.Stopwatch.Frequency);
        _soundTick = now;
        _sound ??= new ScreenSoundPulse();
        _sound.Advance(beats(), cfg.SoundMode, cfg.SoundStrength, dt);
        (_soundPath, _soundZones) = cfg.SoundMode == ScreenSoundMode.Waves && SoundPath != null ? SoundPath() : (null, null);
    }

    private void AddSound(GoveeDeviceConfig dev, (byte R, byte G, byte B)[] colors)
    {
        if (_sound == null) return;
        int n = colors.Length, half = n > 1 && AmbienceSync.IsPairedDevice(dev.Sku) ? n / 2 : n;
        var places = _soundPath?.Of(dev.Ip, n) ?? _soundPath?.Of(dev.DeviceId, n);
        for (int i = 0; i < n; i++)
        {
            int count = i < half ? half : n - half;
            float along = count > 1 ? (i < half ? i : i - half) / (count - 1f) : 0.5f;
            colors[i] = _sound.Light(colors[i], places?[i] ?? along, along, soft: n == 1);
        }
    }

    /// <summary>The same for the zones the Turn Up, Corsair and the pictures get: left to right, filling from the middle.</summary>
    private void AddSound((byte R, byte G, byte B)[] zones)
    {
        if (_sound == null) return;
        for (int i = 0; i < zones.Length; i++)
        {
            float x = zones.Length > 1 ? i / (zones.Length - 1f) : 0.5f;
            float place = _soundZones != null && _soundPath?.At(_soundZones, x) is { } at ? at : x;
            zones[i] = _sound.Light(zones[i], place, Math.Abs(x - 0.5f) * 2f);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte R, byte G, byte B)[]> _shown = new();

    /// <summary>The screen colors a Govee light is showing, left to right, for its picture. Null while it shows none.</summary>
    public (byte R, byte G, byte B)[]? ColorsOf(string ip) => _running && _shown.TryGetValue(ip, out var colors) ? colors : null;

    /// <param name="paired">The first half of the sections is the right-hand light.</param>
    private void RememberColors(string ip, (byte R, byte G, byte B)[] colors, bool paired)
    {
        int half = paired ? colors.Length / 2 : 0;
        _shown[ip] = colors[half..].Concat(colors[..half]).ToArray(); // a copy: the caller goes on changing its own
    }

    // Status text for UI display (e.g. "Syncing at 30fps" / "Stopped")
    public string Status { get; private set; } = "Stopped";

    public bool IsRunning => _running;

    public void SetSuspended(bool suspended)
    {
        if (suspended)
        {
            // The send-state dictionaries belong to the capture thread; clearing them here
            // (UI / power-event thread) raced the loop. Ask the loop to do it instead.
            _resetSendStateRequested = true;
            Interlocked.Increment(ref _udpSendGeneration); // drop anything still queued
            Status = "Suspended";
        }
        _suspended = suspended;
    }

    private void ResetSendState()
    {
        _lastSent.Clear();
        _segmentEnabled.Clear();
        _segmentEnableTick.Clear();
        _segmentBrightnessResetTick.Clear();
        _lastSegmentColors.Clear();
        _shown.Clear();
        _smoothState.Clear();
        _lastSendTick.Clear();
    }

    public DreamSyncController(ScreenSyncConfig config, AmbienceConfig ambience, IScreenCapture capture)
    {
        _config = config;
        _ambience = ambience;
        _capture = capture;
        _udpSendTask = Task.Run(() => RunUdpSendLoopAsync(_udpSendCts.Token));
    }

    public void UpdateConfig(ScreenSyncConfig config, AmbienceConfig ambience)
    {
        lock (_lock)
        {
            _config = config;
            _ambience = ambience;
        }

        // If enabled state changed, start/stop accordingly
        if (config.Enabled && !_running)
            Start();
        else if (!config.Enabled && _running)
            Stop();
        CheckSound();
    }

    public void SetSpatialMapper(ScreenSpatialMapper? mapper)
    {
        lock (_lock) { _spatialMapper = mapper; }
    }

    /// <summary>
    /// One-shot screen capture for preview only — does not send to any devices.
    /// Returns the 2D zone grid, or null if capture fails.
    /// </summary>
    public (byte R, byte G, byte B)[,]? CapturePreviewGrid()
    {
        ScreenSyncConfig cfg;
        lock (_lock) { cfg = _config; }

        ContentBounds? crop = ResolveCrop(cfg);

        int cols = cfg.ZoneCount;
        int rows = GridRows;
        return _capture.CaptureZoneGrid(ResolveMonitorIndex(cfg), cols, rows, crop);
    }

    // ── Start / Stop ─────────────────────────────────────────────────────────

    public void Start()
    {
        if (_disposed || _running) return;
        Interlocked.Increment(ref _udpSendGeneration);
        _running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        // Dedicated BelowNormal thread: the loop is a steady 30-60 Hz wakeup, so keep it off
        // the thread pool and let the game win any CPU contention.
        _loopThread = new Thread(() => RunLoop(token))
        {
            IsBackground = true,
            Name = "AmpUp ScreenSync",
            Priority = ThreadPriority.BelowNormal,
        };
        _loopThread.Start();
        Logger.Log("DreamSync: started");
        CheckSound();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        // Invalidate queued frames from this run. The UDP worker may still be
        // draining while a later Start begins, but stale screen colors must not
        // leak into the stopped/new session.
        Interlocked.Increment(ref _udpSendGeneration);
        _cts?.Cancel();
        bool exited = true;
        try
        {
            if (_loopThread != null && _loopThread != Thread.CurrentThread)
                exited = _loopThread.Join(2000);
        }
        catch { }
        _loopThread = null;
        // Don't dispose the CTS if the loop is still alive — it may still touch WaitHandle.
        if (exited) _cts?.Dispose();
        _cts = null;
        // Clear tracking without sending disable commands — Game Mode cycles start/stop
        // frequently and sending segment-disable kills room effects using segments.
        // Segments auto-timeout on the device after ~60s without keepalive frames.
        if (exited) ResetSendState();
        else _resetSendStateRequested = true;
        Status = "Stopped";
        Logger.Log("DreamSync: stopped");
        CheckSound();
    }

    // ── Capture loop ─────────────────────────────────────────────────────────

    private void RunLoop(CancellationToken ct)
    {
        WaitHandle wake;
        try { wake = ct.WaitHandle; } catch (ObjectDisposedException) { return; }

        using var pacer = new FramePacer(wake);
        while (!ct.IsCancellationRequested)
        {
            if (_resetSendStateRequested)
            {
                _resetSendStateRequested = false;
                ResetSendState();
            }

            if (_suspended)
            {
                Status = "Suspended";
                if (wake.WaitOne(250)) break;
                continue;
            }

            ScreenSyncConfig cfg;
            AmbienceConfig amb;
            lock (_lock) { cfg = _config; amb = _ambience; }

            int fps = cfg.TargetFps switch { 60 => 60, 15 => 15, _ => 30 };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            double waitedMs = 0;

            try
            {
                // Determine content crop bounds
                var test = _test;
                ContentBounds? contentCrop = test != null ? null : ResolveCrop(cfg);
                float saturation = test?.Saturation ?? cfg.Saturation;

                // Try 2D grid capture first (preferred — enables spatial mapping)
                int gridCols = cfg.ZoneCount;
                int gridRows = GridRows;
                var grid = test != null ? FillGrid(test.Color, gridCols, gridRows)
                    : _capture.CaptureZoneGrid(ResolveMonitorIndex(cfg), gridCols, gridRows, contentCrop);
                if (test == null) waitedMs = _capture.LastWaitMs;

                // Flat zone array (for legacy path + UI preview)
                (byte R, byte G, byte B)[]? zones = null;

                if (grid != null)
                {
                    // Flatten 2D grid to 1D for backward compat (average rows per column)
                    zones = FlattenGridToHorizontal(grid, gridCols, gridRows);
                }
                else
                {
                    // Fallback: use legacy 1D capture
                    zones = _capture.CaptureZones(ResolveMonitorIndex(cfg), cfg.ZoneCount, contentCrop != null);
                }

                if (zones != null)
                {
                    // Check if any device needs FullScreen (uncropped) colors. Resolve this
                    // BEFORE the saturation boost: the original FullScreen path sampled raw
                    // (unboosted) colors via a second capture, so when this frame's capture
                    // had no effective crop we can snapshot the pre-boost zones instead of
                    // running a second StretchBlt + LockBits + sampling pass.
                    bool needFullScreen = false;
                    foreach (var mapping in cfg.DeviceMappings)
                    {
                        if (mapping.CropMode == DeviceCropMode.FullScreen && !mapping.UseAutoSpatial)
                        {
                            needFullScreen = true;
                            break;
                        }
                    }
                    (byte R, byte G, byte B)[]? fullScreenZones = null;
                    if (needFullScreen)
                    {
                        // grid path: crop is effective only if contentCrop has meaningful
                        // percentages (auto-detect writes them back during CaptureZoneGrid).
                        // fallback path: CaptureZones cropped only when CropBlackBars is on.
                        bool zonesAreFullScreen = grid != null
                            ? !HasEffectiveCrop(contentCrop)
                            : contentCrop == null;

                        if (zonesAreFullScreen)
                            fullScreenZones = ((byte R, byte G, byte B)[])zones.Clone();
                        else
                            // An actual crop was applied to this frame's sampling — the
                            // IScreenCapture interface has no resample-last-frame API, so a
                            // second (uncropped) capture is still required in this case.
                            fullScreenZones = _capture.CaptureZones(ResolveMonitorIndex(cfg), cfg.ZoneCount, false);
                    }

                    // Boost saturation on flat zones (used for UI preview + legacy path)
                    for (int i = 0; i < zones.Length; i++)
                    {
                        var (r, g, b) = zones[i];
                        zones[i] = BoostSaturation(r, g, b, saturation);
                    }

                    // Also boost saturation on the 2D grid if available
                    if (grid != null)
                    {
                        for (int row = 0; row < gridRows; row++)
                            for (int col = 0; col < gridCols; col++)
                            {
                                var (r, g, b) = grid[row, col];
                                grid[row, col] = BoostSaturation(r, g, b, saturation);
                            }
                    }

                    // Snapshot spatial mapper under lock
                    ScreenSpatialMapper? spatialMapper;
                    lock (_lock) { spatialMapper = _spatialMapper; }

                    AdvanceSound(cfg, test != null);

                    // Push to each configured Govee device (capped at 30fps — hardware limit)
                    // A few ms of slack, or at 60 fps every second frame just misses it and waits for the third
                    double sinceSend = _sendThrottle.Elapsed.TotalMilliseconds;
                    bool sendThisFrame = sinceSend >= SendPeriodMs - 6;
                    if (sendThisFrame)
                    {
                        _sendGapMs = Math.Clamp(sinceSend, 1, 200);
                        _sendThrottle.Restart();
                    }
                    if (sendThisFrame && amb.GoveeEnabled && amb.GoveeDevices.Count > 0)
                    {
                        var devicesByIp = GetDevicesByIp(amb.GoveeDevices);
                        foreach (var mapping in cfg.DeviceMappings)
                        {
                            if (string.IsNullOrWhiteSpace(mapping.DeviceIp)) continue;

                            if (!devicesByIp.TryGetValue(mapping.DeviceIp, out var dev)) continue;
                            if (!dev.PoweredOn || !dev.SyncWithAmpUp) continue;

                            int segCount = AmbienceSync.GetSegmentCount(dev);
                            bool useSegments = segCount > 0 && dev.UseSegmentProtocol;

                            if (useSegments)
                            {
                                // ── Per-segment path ──
                                // Enable segment mode if not yet active or keepalive expired
                                long nowMs = Environment.TickCount64;
                                EnsureSegmentHardwareBrightness(mapping.DeviceIp, nowMs);
                                if (!_segmentEnabled.Contains(mapping.DeviceIp) ||
                                    nowMs - (_segmentEnableTick.GetValueOrDefault(mapping.DeviceIp)) > SegmentKeepaliveMs)
                                {
                                    SendSegmentEnable(mapping.DeviceIp, true);
                                    _segmentEnabled.Add(mapping.DeviceIp);
                                    _segmentEnableTick[mapping.DeviceIp] = nowMs;
                                }

                                // Map screen zones to device segments (side-aware for edge glow)
                                (byte R, byte G, byte B)[] segColors;
                                var vivid = dev.ColorVariety == LightColorVariety.Vivid && grid != null ? VividOf(mapping.DeviceIp) : null;
                                var testSections = test?.Target == mapping.DeviceIp ? test.Sections : null;

                                if (testSections != null)
                                {
                                    segColors = ((byte R, byte G, byte B)[])testSections.Clone();
                                }
                                else if (dev.SegmentMap is { Count: > 0 } && grid != null)
                                {
                                    segColors = MapSegmentRanges(grid, gridCols, gridRows, dev.SegmentMap, segCount, vivid);
                                }
                                else if (mapping.UseAutoSpatial && spatialMapper != null && grid != null)
                                {
                                    // ── Spatial mapping path (2D grid) ──
                                    string deviceKey = dev.Ip ?? mapping.DeviceIp;
                                    var region = spatialMapper.GetRegion(deviceKey);
                                    var splitRight = spatialMapper.GetRegion(deviceKey + ":R");
                                    if (region.HasValue && splitRight.HasValue && segCount >= 2)
                                    {
                                        // SplitLR layout (paired lights): the mapper emits two regions
                                        // but this path used to ignore the ":R" one. Same wiring as the
                                        // non-spatial paired path: first half = right unit (reversed),
                                        // second half = left unit.
                                        int half = segCount / 2;
                                        var rightCols = MapZonesToSegmentsSpatial(grid, gridCols, gridRows, splitRight.Value, half, vivid);
                                        var leftCols = MapZonesToSegmentsSpatial(grid, gridCols, gridRows, region.Value, segCount - half, vivid);
                                        // Verified on H610A hardware: segments 0..half-1 = RIGHT panel,
                                        // half..end = LEFT panel, and BOTH panels count bottom→top.
                                        // MapZonesToSegmentsSpatial returns top→bottom, so reverse both
                                        // (the layout's Reversed flag flips that to top→bottom).
                                        bool bottomUp = !region.Value.Reversed;
                                        segColors = new (byte R, byte G, byte B)[segCount];
                                        for (int si = 0; si < half; si++)
                                            segColors[si] = bottomUp ? rightCols[half - 1 - si] : rightCols[si];
                                        int leftN = segCount - half;
                                        for (int si = 0; si < leftN; si++)
                                            segColors[half + si] = bottomUp ? leftCols[leftN - 1 - si] : leftCols[si];
                                    }
                                    else if (region.HasValue)
                                    {
                                        segColors = MapZonesToSegmentsSpatial(grid, gridCols, gridRows, region.Value, segCount, vivid);
                                        // Honor the layout's "reverse segment order" flag.
                                        if (region.Value.Reversed) Array.Reverse(segColors);
                                    }
                                    else
                                    {
                                        // Fallback if device not in spatial layout
                                        segColors = MapZonesToSegments(vivid != null ? FlattenVivid(grid, gridCols, gridRows, vivid) : zones, segCount, mapping.Side, vivid != null);
                                    }
                                }
                                else if (AmbienceSync.IsPairedDevice(dev.Sku))
                                {
                                    int half = segCount / 2;
                                    if ((mapping.Side == ZoneSide.LeftVertical || mapping.Side == ZoneSide.RightVertical) && grid != null)
                                    {
                                        // Paired vertical: left panel (first half) = left screen edge top→bottom
                                        //                  right panel (second half) = right screen edge top→bottom
                                        var leftPanelColors = MapGridToSegmentsVertical(grid, gridCols, gridRows, half, ZoneSide.LeftVertical, vivid);
                                        var rightPanelColors = MapGridToSegmentsVertical(grid, gridCols, gridRows, segCount - half, ZoneSide.RightVertical, vivid);
                                        segColors = new (byte R, byte G, byte B)[segCount];
                                        Array.Copy(leftPanelColors, 0, segColors, 0, half);
                                        Array.Copy(rightPanelColors, 0, segColors, half, segCount - half);
                                    }
                                    else
                                    {
                                        // Paired horizontal (default): first half = right screen edge, second half = left
                                        // (H610A wiring: segments 0-5 = right panel, 6-11 = left panel)
                                        var effectiveZones = (mapping.CropMode == DeviceCropMode.FullScreen && fullScreenZones != null)
                                            ? fullScreenZones : vivid != null ? FlattenVivid(grid!, gridCols, gridRows, vivid) : zones;
                                        var leftColors = MapZonesToSegments(effectiveZones, half, ZoneSide.Right, vivid != null);
                                        var rightColors = MapZonesToSegments(effectiveZones, segCount - half, ZoneSide.Left, vivid != null);
                                        segColors = new (byte R, byte G, byte B)[segCount];
                                        // Reverse first panel to match physical orientation
                                        for (int si = 0; si < half; si++)
                                            segColors[si] = leftColors[half - 1 - si];
                                        Array.Copy(rightColors, 0, segColors, half, segCount - half);
                                    }
                                }
                                else if ((mapping.Side == ZoneSide.LeftVertical || mapping.Side == ZoneSide.RightVertical) && grid != null)
                                {
                                    // Vertical light bars — sample top-to-bottom from left/right columns of 2D grid
                                    segColors = MapGridToSegmentsVertical(grid, gridCols, gridRows, segCount, mapping.Side, vivid);
                                }
                                else if ((mapping.Side == ZoneSide.Top || mapping.Side == ZoneSide.Bottom) && grid != null)
                                {
                                    // Bar along the top/bottom edge: full width, left→right, sampled from
                                    // the outer third of the screen. (The 1D zone path treated Top/Bottom
                                    // as the left/right QUARTER of the screen.)
                                    segColors = MapZonesToSegmentsSpatial(grid, gridCols, gridRows,
                                        EdgeRegion(mapping.Side, gridRows), segCount, vivid);
                                }
                                else
                                {
                                    var effectiveZones = (mapping.CropMode == DeviceCropMode.FullScreen && fullScreenZones != null)
                                        ? fullScreenZones : vivid != null ? FlattenVivid(grid!, gridCols, gridRows, vivid) : zones;
                                    segColors = MapZonesToSegments(effectiveZones, segCount, mapping.Side, vivid != null);
                                }

                                if (test?.Lights(mapping.DeviceIp) == false) Array.Clear(segColors);
                                if (testSections == null)
                                {
                                    segColors = SmoothColors(mapping.DeviceIp, segColors, cfg.Sensitivity);
                                    AddSound(dev, segColors);
                                    RememberColors(mapping.DeviceIp, segColors, AmbienceSync.IsPairedDevice(dev.Sku));

                                    int brightnessScale = AmbienceSync.FrameBrightness(dev, true);
                                    for (int s = 0; s < segColors.Length; s++)
                                        segColors[s] = ApplyBrightness(LightColorMatch.Apply(segColors[s], dev), brightnessScale);
                                }

                                // Delta check across all segments
                                if (SegmentColorsChanged(mapping.DeviceIp, segColors, test != null ? 0 : Deadband(mapping.DeviceIp, cfg.Sensitivity)))
                                {
                                    _lastSendTick[mapping.DeviceIp] = Environment.TickCount64;
                                    _lastSegmentColors[mapping.DeviceIp] = segColors;
                                    SendSegmentColors(mapping.DeviceIp, segColors);
                                }
                            }
                            else
                            {
                                // ── Single-color fallback (colorwc) ──
                                var effectiveZones = (mapping.CropMode == DeviceCropMode.FullScreen && fullScreenZones != null)
                                    ? fullScreenZones : zones;
                                // "Auto" follows where the light stands in the room, like lights with segments do
                                var spot = mapping.UseAutoSpatial && grid != null ? spatialMapper?.GetRegion(mapping.DeviceIp) : null;
                                var color = spot.HasValue
                                    ? AverageRegion(grid!, gridCols, gridRows, spot.Value)
                                    : (mapping.Side == ZoneSide.Top || mapping.Side == ZoneSide.Bottom) && grid != null
                                    ? AverageRegion(grid, gridCols, gridRows, EdgeRegion(mapping.Side, gridRows))
                                    : SampleColorForSide(effectiveZones, effectiveZones.Length, mapping.Side);
                                if (test?.Lights(mapping.DeviceIp) == false) color = default;
                                var single = SmoothColors(mapping.DeviceIp, new[] { color }, cfg.Sensitivity);
                                AddSound(dev, single);
                                color = single[0];
                                RememberColors(mapping.DeviceIp, new[] { color }, false);
                                color = ApplyBrightness(LightColorMatch.Apply(color, dev), AmbienceSync.FrameBrightness(dev, false));

                                if (Environment.TickCount64 - _lastSendTick.GetValueOrDefault(mapping.DeviceIp) < SingleColorGapMs)
                                    continue; // the next frame brings the newest color
                                int sensitivity = test != null ? 0 : Deadband(mapping.DeviceIp, cfg.Sensitivity);
                                if (_lastSent.TryGetValue(mapping.DeviceIp, out var prev))
                                {
                                    int dr = Math.Abs(color.R - prev.R);
                                    int dg = Math.Abs(color.G - prev.G);
                                    int db = Math.Abs(color.B - prev.B);
                                    if (dr <= sensitivity && dg <= sensitivity && db <= sensitivity)
                                        continue;
                                }

                                _lastSent[mapping.DeviceIp] = color;
                                _lastSendTick[mapping.DeviceIp] = Environment.TickCount64;
                                SendColorFast(mapping.DeviceIp, color.R, color.G, color.B);
                            }
                        }
                    }

                    if (sendThisFrame && grid != null && (amb.GoveeEnabled || amb.GoveeCloudEnabled))
                        SendPoints(grid, gridCols, gridRows, amb, cfg, test);

                    // After the Govee lights: Corsair, Turn Up and the live preview listen here, and
                    // the iCUE calls take a moment
                    AddSound(zones);
                    OnZoneColors?.Invoke(zones);
                    if (grid != null)
                    {
                        long nowTick = Environment.TickCount64;
                        if (nowTick - _lastGridPreviewTick >= PreviewIntervalMs)
                        {
                            _lastGridPreviewTick = nowTick;
                            OnZoneGrid?.Invoke(grid, gridCols, gridRows);
                        }
                    }
                    Status = $"Syncing at {fps}fps (send ≤{MaxSendFps}fps)";
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"DreamSync loop error: {ex.Message}");
            }

            // Sleep for the remainder of the frame interval
            // Cap the loop's duty cycle at ~25% of one core: if a frame took longer than budgeted
            // (big monitors, GDI contention with a game), idle at least 3x the work time so the
            // effective FPS drops instead of the game stuttering. Waiting for the GPU isn't work.
            double busyMs = Math.Max(0, sw.Elapsed.TotalMilliseconds - waitedMs);
            if (pacer.WaitForNext(1000.0 / fps, busyMs * 3)) break;
        }

        Status = "Stopped";
    }

    /// <summary>
    /// True when the content bounds describe a meaningful crop (&gt; 0.5% on any side).
    /// Auto-detect writes detected percentages back into the ContentBounds during
    /// CaptureZoneGrid, so this reflects the crop actually applied this frame.
    /// </summary>
    private static bool HasEffectiveCrop(ContentBounds? crop)
        => crop != null && (crop.LeftPct > 0.005 || crop.RightPct > 0.005
            || crop.TopPct > 0.005 || crop.BottomPct > 0.005);

    // ── Grid helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Flatten a 2D zone grid to a 1D horizontal array by averaging rows per column.
    /// Used for backward compatibility with OnZoneColors event and legacy mapping path.
    /// </summary>
    private static (byte R, byte G, byte B)[] FlattenGridToHorizontal(
        (byte R, byte G, byte B)[,] grid, int cols, int rows)
    {
        var result = new (byte R, byte G, byte B)[cols];
        for (int c = 0; c < cols; c++)
        {
            float r = 0, g = 0, b = 0; // in linear light, or a bright spot next to a dark one comes out muddy
            for (int row = 0; row < rows; row++)
            {
                r += Lin(grid[row, c].R);
                g += Lin(grid[row, c].G);
                b += Lin(grid[row, c].B);
            }
            result[c] = (UnLin(r / rows), UnLin(g / rows), UnLin(b / rows));
        }
        return result;
    }

    /// <summary>
    /// Map a 2D zone grid to device segments using a spatial screen region.
    /// Vertical edge devices (Left/Right): segments map top→bottom across rows.
    /// Horizontal edge devices (Top/Bottom): segments map left→right across cols.
    /// Full: segments spread left→right, averaging all rows in range.
    /// </summary>
    private static (byte R, byte G, byte B)[] MapZonesToSegmentsSpatial(
        (byte R, byte G, byte B)[,] grid, int cols, int rows,
        ScreenSpatialMapper.ScreenRegion region, int segmentCount, VividColor? vivid = null)
    {

        // Convert normalized region bounds to grid indices (clamped)
        // Small epsilon so float round-off (e.g. 2f/6*6 = 2.0000002) doesn't pull in an extra row/col.
        const float eps = 1e-3f;
        int colStart = Math.Clamp((int)(region.XStart * cols + eps), 0, cols - 1);
        int colEnd = Math.Clamp((int)Math.Ceiling(region.XEnd * cols - eps), colStart + 1, cols);
        int rowStart = Math.Clamp((int)(region.YStart * rows + eps), 0, rows - 1);
        int rowEnd = Math.Clamp((int)Math.Ceiling(region.YEnd * rows - eps), rowStart + 1, rows);

        int colRange = Math.Max(colEnd - colStart, 1);
        int rowRange = Math.Max(rowEnd - rowStart, 1);

        bool vertical = region.PrimaryEdge == ZoneSide.Left || region.PrimaryEdge == ZoneSide.Right;

        if (vertical)
        {
            // Side lights follow the outermost screen column only — inner columns would mix in
            // content from further toward the middle of the screen.
            // Vivid does look further in, but the edge counts most.
            int depth = vivid != null ? Math.Max(1, (int)(cols * VividReach + 0.5f)) : 1;
            if (region.PrimaryEdge == ZoneSide.Left) { colStart = 0; colEnd = depth; }
            else { colStart = cols - depth; colEnd = cols; }

            return SmoothProfileToSegments(grid, rowStart, rowEnd, colStart, colEnd, true, segmentCount, vivid, region.PrimaryEdge);
        }
        if (vivid != null && region.PrimaryEdge == ZoneSide.Top) rowEnd = Math.Max(rowEnd, rowStart + (int)(rows * VividReach + 0.5f));
        if (vivid != null && region.PrimaryEdge == ZoneSide.Bottom) rowStart = Math.Min(rowStart, rowEnd - (int)(rows * VividReach + 0.5f));
        rowStart = Math.Max(rowStart, 0);
        rowEnd = Math.Min(rowEnd, rows);

        // Horizontal (Top/Bottom/Full): segments map left→right across cols, averaging rows in range
        return SmoothProfileToSegments(grid, rowStart, rowEnd, colStart, colEnd, false, segmentCount, vivid, region.PrimaryEdge);
    }

    // ── Vivid ─────────────────────────────────────────────────────────────────

    private const float VividReach = 0.35f;    // how much of the screen it looks into, from the edge
    private const float VividContrast = 1.4f;  // how much sections differ from the light's average

    private readonly Dictionary<string, VividColor> _vivid = new(); // capture thread only

    /// <summary>What Vivid remembers about a light.</summary>
    private VividColor VividOf(string light) => _vivid.TryGetValue(light, out var v) ? v : _vivid[light] = new VividColor();

    /// <summary>Moves each section away from the average of all of them, in linear light. One color stays one color.</summary>
    private static void AddContrast(float[] seg)
    {
        int n = seg.Length / 3;
        for (int ch = 0; ch < 3 && n > 1; ch++)
        {
            float mean = 0;
            for (int i = 0; i < n; i++) mean += seg[i * 3 + ch] / n;
            for (int i = 0; i < n; i++)
                seg[i * 3 + ch] = Math.Clamp(mean + (seg[i * 3 + ch] - mean) * VividContrast, 0f, 1f);
        }
    }

    /// <summary>One color per screen column, like <see cref="FlattenGridToHorizontal"/>, where the strongest color wins.</summary>
    private static (byte R, byte G, byte B)[] FlattenVivid((byte R, byte G, byte B)[,] grid, int cols, int rows, VividColor vivid)
    {
        var result = new (byte R, byte G, byte B)[cols];
        for (int col = 0; col < cols; col++)
        {
            vivid.Begin();
            for (int row = 0; row < rows; row++)
                vivid.Add(Lin(grid[row, col].R), Lin(grid[row, col].G), Lin(grid[row, col].B), 1f);
            var (r, g, b) = vivid.Pick((-2, 0, col));
            result[col] = (UnLin(r), UnLin(g), UnLin(b));
        }
        return result;
    }

    /// <summary>
    /// Builds a 1-D colour profile along the light (rows for side lights, columns for top/bottom),
    /// then samples it at each segment's centre with linear interpolation and applies a light
    /// Gaussian blur along the strip — in linear light. Gives a smooth gradient like the screen
    /// instead of blocky steps where neighbouring segments jump between unrelated colours.
    /// </summary>
    private static (byte R, byte G, byte B)[] SmoothProfileToSegments(
        (byte R, byte G, byte B)[,] grid, int rowStart, int rowEnd, int colStart, int colEnd,
        bool vertical, int segmentCount, VividColor? vivid = null, ZoneSide edge = ZoneSide.Full)
    {
        var result = new (byte R, byte G, byte B)[segmentCount];
        if (segmentCount <= 0) return result;

        int len = vertical ? rowEnd - rowStart : colEnd - colStart;
        len = Math.Max(len, 1);
        var prof = new float[len * 3];
        for (int i = 0; i < len; i++)
        {
            float r = 0, g = 0, b = 0, count = 0;
            vivid?.Begin();
            int a0 = vertical ? colStart : rowStart, a1 = vertical ? colEnd : rowEnd;
            for (int j = a0; j < a1; j++)
            {
                var c = vertical ? grid[rowStart + i, j] : grid[j, colStart + i];
                float lr = Lin(c.R), lg = Lin(c.G), lb = Lin(c.B);
                if (vivid != null)
                {
                    float inward = edge is ZoneSide.Left or ZoneSide.Top ? j - a0 : edge is ZoneSide.Right or ZoneSide.Bottom ? a1 - 1 - j : 0;
                    vivid.Add(lr, lg, lb, 1f - 0.7f * inward / (a1 - a0));
                    continue;
                }
                r += lr; g += lg; b += lb; count++;
            }
            if (vivid != null)
            {
                (prof[i * 3], prof[i * 3 + 1], prof[i * 3 + 2]) = vivid.Pick(((int)edge, vertical ? rowStart + i : rowStart, vertical ? colStart : colStart + i));
                continue;
            }
            if (count > 0) { prof[i * 3] = r / count; prof[i * 3 + 1] = g / count; prof[i * 3 + 2] = b / count; }
        }

        // Sample at segment centres with linear interpolation between profile cells.
        var seg = new float[segmentCount * 3];
        for (int sI = 0; sI < segmentCount; sI++)
        {
            float pos = (sI + 0.5f) / segmentCount * len - 0.5f;
            int i0 = Math.Clamp((int)MathF.Floor(pos), 0, len - 1);
            int i1 = Math.Min(i0 + 1, len - 1);
            float t = Math.Clamp(pos - i0, 0f, 1f);
            for (int ch = 0; ch < 3; ch++)
                seg[sI * 3 + ch] = prof[i0 * 3 + ch] + (prof[i1 * 3 + ch] - prof[i0 * 3 + ch]) * t;
        }

        if (vivid != null)
        {
            AddContrast(seg);
            for (int sI = 0; sI < segmentCount; sI++)
                result[sI] = (UnLin(seg[sI * 3]), UnLin(seg[sI * 3 + 1]), UnLin(seg[sI * 3 + 2]));
            return result;
        }

        // Light Gaussian blur along the strip (edges clamp).
        float sigma = Math.Max(0.5f, segmentCount / 20f); // light touch — /10 was too blended
        int rad = (int)MathF.Ceiling(sigma * 2);
        for (int sI = 0; sI < segmentCount; sI++)
        {
            float r = 0, g = 0, b = 0, wsum = 0;
            for (int k = -rad; k <= rad; k++)
            {
                int j = Math.Clamp(sI + k, 0, segmentCount - 1);
                float w = MathF.Exp(-(k * k) / (2 * sigma * sigma));
                r += seg[j * 3] * w; g += seg[j * 3 + 1] * w; b += seg[j * 3 + 2] * w; wsum += w;
            }
            result[sI] = (UnLin(r / wsum), UnLin(g / wsum), UnLin(b / wsum));
        }
        return result;
    }

    private static float Lin(byte v) { float f = v / 255f; return f * f; }
    private static byte UnLin(float v) => (byte)Math.Clamp(MathF.Sqrt(MathF.Max(v, 0f)) * 255f + 0.5f, 0f, 255f);

    /// <summary>Explicit per-range wiring (GoveeDeviceConfig.SegmentMap). Unmapped segments stay off.</summary>
    private static (byte R, byte G, byte B)[] MapSegmentRanges(
        (byte R, byte G, byte B)[,] grid, int cols, int rows, List<SegmentEdgeRange> map, int segCount, VividColor? vivid = null)
    {
        var result = new (byte R, byte G, byte B)[segCount];
        foreach (var r in map)
        {
            int start = Math.Clamp(Math.Min(r.Start, r.End), 0, segCount - 1);
            int end = Math.Clamp(Math.Max(r.Start, r.End), 0, segCount - 1);
            int n = end - start + 1;
            var region = r.Edge switch
            {
                ZoneSide.Left or ZoneSide.LeftVertical => new ScreenSpatialMapper.ScreenRegion
                    { XStart = 0, XEnd = 1f / cols, YStart = 0, YEnd = 1, PrimaryEdge = ZoneSide.Left },
                ZoneSide.Right or ZoneSide.RightVertical => new ScreenSpatialMapper.ScreenRegion
                    { XStart = 1 - 1f / cols, XEnd = 1, YStart = 0, YEnd = 1, PrimaryEdge = ZoneSide.Right },
                ZoneSide.Bottom => EdgeRegion(ZoneSide.Bottom, rows),
                _ => EdgeRegion(ZoneSide.Top, rows),
            };
            var colors = MapZonesToSegmentsSpatial(grid, cols, rows, region, n, vivid);
            if (r.Reverse) Array.Reverse(colors);
            Array.Copy(colors, 0, result, start, n);
        }
        return result;
    }

    private static ScreenSpatialMapper.ScreenRegion EdgeRegion(ZoneSide side, int rows)
    {
        float edge = (float)EdgeRows / rows;
        return new ScreenSpatialMapper.ScreenRegion
        {
            XStart = 0, XEnd = 1,
            YStart = side == ZoneSide.Top ? 0f : 1f - edge,
            YEnd = side == ZoneSide.Top ? edge : 1f,
            PrimaryEdge = side,
        };
    }

    private static (byte R, byte G, byte B) AverageRegion(
        (byte R, byte G, byte B)[,] grid, int cols, int rows, ScreenSpatialMapper.ScreenRegion region)
        => MapZonesToSegmentsSpatial(grid, cols, rows, region, 1)[0];

    // ── Color helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Map a ZoneSide to an averaged color from the zone array.
    /// Left = average of left half of zones, Right = right half, Full = all zones.
    /// </summary>
    private static (byte R, byte G, byte B) SampleColorForSide(
        (byte R, byte G, byte B)[] zones, int zoneCount, ZoneSide side)
    {
        int start = 0, end = zoneCount;
        switch (side)
        {
            case ZoneSide.Left:
                end = zoneCount / 2;
                break;
            case ZoneSide.Right:
                start = zoneCount / 2;
                break;
            case ZoneSide.Top:
                end = zoneCount / 2;
                break;
            case ZoneSide.Bottom:
                start = zoneCount / 2;
                break;
            case ZoneSide.LeftVertical:
                end = Math.Max(zoneCount / 4, 1); // treat as left for single-color fallback
                break;
            case ZoneSide.RightVertical:
                start = zoneCount - Math.Max(zoneCount / 4, 1);
                break;
            // Full: use all zones
        }

        end = Math.Max(end, start + 1); // guard against 0-length
        float r = 0, g = 0, b = 0;
        int count = 0;
        for (int i = start; i < end && i < zones.Length; i++)
        {
            r += Lin(zones[i].R);
            g += Lin(zones[i].G);
            b += Lin(zones[i].B);
            count++;
        }
        if (count == 0) return (0, 0, 0);
        return (UnLin(r / count), UnLin(g / count), UnLin(b / count));
    }

    private static (byte R, byte G, byte B) ApplyBrightness((byte R, byte G, byte B) c, int scale)
    {
        scale = Math.Clamp(scale, 0, 100);
        return (
            (byte)(c.R * scale / 100),
            (byte)(c.G * scale / 100),
            (byte)(c.B * scale / 100)
        );
    }

    /// <summary>
    /// Apply HSV saturation multiplier to an RGB color. Clamps to 0-255.
    /// </summary>
    private static (byte R, byte G, byte B) BoostSaturation(byte r, byte g, byte b, float saturation)
    {
        // Near-black goes dark instead of glowing: dark game scenes carry a faint blue/grey tint.
        // Fades out between 8% and 3%, so a dark scene doesn't flicker around one cut-off.
        float peak = Math.Max(r, Math.Max(g, b)) / 255f;
        if (peak <= 0.03f) return (0, 0, 0);
        if (peak < 0.08f)
        {
            float keep = (peak - 0.03f) / 0.05f;
            return ((byte)(r * keep), (byte)(g * keep), (byte)(b * keep));
        }
        if (Math.Abs(saturation - 1.0f) < 0.01f) return (r, g, b);

        // RGB → HSV
        float rf = r / 255f, gf = g / 255f, bf = b / 255f;
        float max = Math.Max(rf, Math.Max(gf, bf));
        float min = Math.Min(rf, Math.Min(gf, bf));
        float delta = max - min;

        float h = 0, s = 0, v = max;
        if (max > 0) s = delta / max;
        if (delta > 0)
        {
            if (max == rf) h = (gf - bf) / delta % 6;
            else if (max == gf) h = (bf - rf) / delta + 2;
            else h = (rf - gf) / delta + 4;
            h /= 6;
            if (h < 0) h += 1;
        }

        // Fade the boost in with brightness so dim, nearly-neutral colours aren't pushed
        // into a strong hue; full boost from ~35% value up.
        float boostWeight = Math.Clamp((v - 0.05f) / 0.30f, 0f, 1f);
        float effSat = 1f + (saturation - 1f) * boostWeight;
        // Low-chroma pixels (greys) stay grey-ish: scale the boost down when s is tiny.
        if (s < 0.15f) effSat = 1f + (effSat - 1f) * (s / 0.15f);
        s = Math.Clamp(s * effSat, 0f, 1f);

        // HSV → RGB
        float c = v * s;
        float x = c * (1 - Math.Abs(h * 6 % 2 - 1));
        float m = v - c;

        float ro, go, bo;
        int hi = (int)(h * 6);
        switch (hi % 6)
        {
            case 0: ro = c; go = x; bo = 0; break;
            case 1: ro = x; go = c; bo = 0; break;
            case 2: ro = 0; go = c; bo = x; break;
            case 3: ro = 0; go = x; bo = c; break;
            case 4: ro = x; go = 0; bo = c; break;
            default: ro = c; go = 0; bo = x; break;
        }

        return (
            (byte)Math.Clamp((ro + m) * 255, 0, 255),
            (byte)Math.Clamp((go + m) * 255, 0, 255),
            (byte)Math.Clamp((bo + m) * 255, 0, 255)
        );
    }

    // ── UDP send (persistent socket, bounded single-writer loop) ──────────────

    private readonly record struct UdpSendRequest(string Ip, byte[] Data, long Generation, bool IsFlushToken = false);

    /// <summary>Queue a color frame; replaces any not-yet-sent color frame for the same device.</summary>
    private void QueueLatestColorFrame(string ip, byte[] data)
    {
        if (_disposed || !_running || string.IsNullOrWhiteSpace(ip) || data.Length == 0)
            return;

        var req = new UdpSendRequest(ip, data, Volatile.Read(ref _udpSendGeneration));
        if (_latestColorFrame.TryAdd(ip, req))
        {
            // First pending frame for this device — wake the sender with a flush token.
            _udpSendQueue.Writer.TryWrite(new UdpSendRequest(ip, Array.Empty<byte>(), req.Generation, IsFlushToken: true));
        }
        else
        {
            // A flush token is already queued; just replace the payload it will pick up.
            // (If the sender TryRemove'd in between, AddOrUpdate re-adds without a token, so
            // re-check and enqueue one in that case.)
            bool added = false;
            _latestColorFrame.AddOrUpdate(ip, _ => { added = true; return req; }, (_, _) => req);
            if (added)
                _udpSendQueue.Writer.TryWrite(new UdpSendRequest(ip, Array.Empty<byte>(), req.Generation, IsFlushToken: true));
        }
    }

    private void QueueUdpSend(string ip, byte[] data, long? generation = null)
    {
        if (_disposed || !_running || string.IsNullOrWhiteSpace(ip) || data.Length == 0)
            return;

        // Screen sync is latest-state data. A bounded queue prevents a slow or
        // unavailable network from retaining an unbounded number of old frames.
        _udpSendQueue.Writer.TryWrite(new UdpSendRequest(
            ip, data, generation ?? Volatile.Read(ref _udpSendGeneration)));
    }

    private async Task RunUdpSendLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var queued in _udpSendQueue.Reader.ReadAllAsync(ct))
            {
                var request = queued;
                if (request.IsFlushToken && !_latestColorFrame.TryRemove(request.Ip, out request))
                    continue;

                if (request.Generation != Volatile.Read(ref _udpSendGeneration))
                    continue;

                try
                {
                    if (!_udpClients.TryGetValue(request.Ip, out var udp))
                    {
                        udp = new UdpClient();
                        _udpClients[request.Ip] = udp;
                    }

                    await udp.SendAsync(request.Data.AsMemory(), request.Ip, LanControlPort, ct);
                    _udpErrorLogTick.Remove(request.Ip);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    long nowMs = Environment.TickCount64;
                    if (!_udpErrorLogTick.TryGetValue(request.Ip, out long lastLog)
                        || nowMs - lastLog >= UdpErrorLogIntervalMs)
                    {
                        _udpErrorLogTick[request.Ip] = nowMs;
                        Logger.Log($"DreamSync UDP send to {request.Ip} failed: {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private void SendColorFast(string ip, byte r, byte g, byte b)
    {
        // Build JSON payload
        string json = $"{{\"msg\":{{\"cmd\":\"colorwc\",\"data\":{{\"color\":{{\"r\":{r},\"g\":{g},\"b\":{b}}},\"colorTemInKelvin\":0}}}}}}";
        byte[] data = Encoding.UTF8.GetBytes(json);

        QueueLatestColorFrame(ip, data);
    }

    private void SendBrightnessFast(string ip, int brightness, long? generation = null)
    {
        brightness = Math.Clamp(brightness, 0, 100);
        string json = $"{{\"msg\":{{\"cmd\":\"brightness\",\"data\":{{\"value\":{brightness}}}}}}}";
        byte[] data = Encoding.UTF8.GetBytes(json);

        QueueUdpSend(ip, data, generation);
    }

    private void EnsureSegmentHardwareBrightness(string ip, long nowMs)
    {
        if (_segmentBrightnessResetTick.TryGetValue(ip, out long lastReset)
            && nowMs - lastReset < SegmentBrightnessResetMs)
            return;

        _segmentBrightnessResetTick[ip] = nowMs;
        long generation = Volatile.Read(ref _udpSendGeneration);
        SendBrightnessFast(ip, 100, generation);
        _ = QueueSegmentEnableAfterDelayAsync(ip, generation);
    }

    private async Task QueueSegmentEnableAfterDelayAsync(string ip, long generation)
    {
        try
        {
            await Task.Delay(35, _udpSendCts.Token).ConfigureAwait(false);
            SendSegmentEnable(ip, true, generation);
        }
        catch (OperationCanceledException) when (_udpSendCts.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    // ── Per-segment protocol (Govee "razer" command) ─────────────────────────

    private static byte XorChecksum(byte[] data, int length)
    {
        byte xor = 0;
        for (int i = 0; i < length; i++) xor ^= data[i];
        return xor;
    }

    private void SendSegmentEnable(string ip, bool enable, long? generation = null)
    {
        // Binary: BB 00 01 B1 [01=enable/00=disable] [xor]
        var pkt = new byte[] { 0xBB, 0x00, 0x01, 0xB1, (byte)(enable ? 1 : 0), 0 };
        pkt[5] = XorChecksum(pkt, 5);

        string b64 = Convert.ToBase64String(pkt);
        string json = $"{{\"msg\":{{\"cmd\":\"razer\",\"data\":{{\"pt\":\"{b64}\"}}}}}}";
        byte[] data = Encoding.UTF8.GetBytes(json);

        QueueUdpSend(ip, data, generation);
    }

    private void SendSegmentColors(string ip, (byte R, byte G, byte B)[] colors)
    {
        // Binary: BB [len_hi] [len_lo] B0 00 [count] [R G B]... [xor]
        int count = colors.Length;
        int payloadLen = 2 + 1 + count * 3; // B0 00 + count + RGB data
        int totalLen = 3 + payloadLen + 1;   // header(3) + payload + checksum
        var pkt = new byte[totalLen];

        pkt[0] = 0xBB;
        pkt[1] = (byte)(payloadLen >> 8);
        pkt[2] = (byte)(payloadLen & 0xFF);
        pkt[3] = 0xB0;
        pkt[4] = 0x00;
        pkt[5] = (byte)count;

        for (int i = 0; i < count; i++)
        {
            pkt[6 + i * 3] = colors[i].R;
            pkt[7 + i * 3] = colors[i].G;
            pkt[8 + i * 3] = colors[i].B;
        }
        pkt[totalLen - 1] = XorChecksum(pkt, totalLen - 1);

        string b64 = Convert.ToBase64String(pkt);
        string json = $"{{\"msg\":{{\"cmd\":\"razer\",\"data\":{{\"pt\":\"{b64}\"}}}}}}";
        byte[] data = Encoding.UTF8.GetBytes(json);

        QueueLatestColorFrame(ip, data);
    }

    /// <summary>
    /// Map the 2D zone grid vertically to device segments — samples a left or right
    /// column slice from top to bottom. Used for vertical light bars on screen edges.
    /// </summary>
    private static (byte R, byte G, byte B)[] MapGridToSegmentsVertical(
        (byte R, byte G, byte B)[,] grid, int cols, int rows, int segmentCount, ZoneSide side, VividColor? vivid = null)
    {
        var result = new (byte R, byte G, byte B)[segmentCount];
        if (rows == 0 || cols == 0) return result;
        if (vivid != null)
            return MapZonesToSegmentsSpatial(grid, cols, rows, new ScreenSpatialMapper.ScreenRegion
            {
                XStart = 0, XEnd = 1, YStart = 0, YEnd = 1,
                PrimaryEdge = side == ZoneSide.LeftVertical ? ZoneSide.Left : ZoneSide.Right,
            }, segmentCount, vivid);

        // Which columns to sample (leftmost 25% or rightmost 25%)
        int colStart, colEnd;
        if (side == ZoneSide.LeftVertical)
        {
            colStart = 0;
            colEnd = Math.Max(cols / 4, 1);
        }
        else // RightVertical
        {
            colStart = cols - Math.Max(cols / 4, 1);
            colEnd = cols;
        }

        // Map N segments to the rows (top-to-bottom), averaging the selected columns
        for (int seg = 0; seg < segmentCount; seg++)
        {
            float rowStart = (float)seg / segmentCount * rows;
            float rowEnd = (float)(seg + 1) / segmentCount * rows;

            float r = 0, g = 0, b = 0;
            int count = 0;
            for (int row = (int)rowStart; row < (int)Math.Ceiling(rowEnd) && row < rows; row++)
            {
                for (int col = colStart; col < colEnd; col++)
                {
                    r += Lin(grid[row, col].R);
                    g += Lin(grid[row, col].G);
                    b += Lin(grid[row, col].B);
                    count++;
                }
            }
            if (count > 0)
                result[seg] = (UnLin(r / count), UnLin(g / count), UnLin(b / count));
        }
        return result;
    }

    /// <summary>
    /// Map N screen zones to M device segments by proportional grouping.
    /// </summary>
    private static (byte R, byte G, byte B)[] MapZonesToSegments(
        (byte R, byte G, byte B)[] zones, int segmentCount, ZoneSide side = ZoneSide.Full, bool vivid = false)
    {
        var result = new (byte R, byte G, byte B)[segmentCount];
        int zoneCount = zones.Length;

        // Side-aware: only sample from the relevant portion of screen zones
        int zoneStart = 0, zoneEnd = zoneCount;
        switch (side)
        {
            case ZoneSide.Left:
                zoneEnd = Math.Max(zoneCount / 4, 1); // leftmost 25% of screen
                break;
            case ZoneSide.Right:
                zoneStart = zoneCount - Math.Max(zoneCount / 4, 1); // rightmost 25%
                break;
            case ZoneSide.Top:
                zoneEnd = Math.Max(zoneCount / 4, 1);
                break;
            case ZoneSide.Bottom:
                zoneStart = zoneCount - Math.Max(zoneCount / 4, 1);
                break;
        }
        int sideZoneCount = zoneEnd - zoneStart;

        for (int seg = 0; seg < segmentCount; seg++)
        {
            // Proportional mapping within the side's zone range
            float start = zoneStart + (float)seg / segmentCount * sideZoneCount;
            float end = zoneStart + (float)(seg + 1) / segmentCount * sideZoneCount;

            float r = 0, g = 0, b = 0;
            int count = 0;
            for (int z = (int)start; z < (int)Math.Ceiling(end) && z < zoneEnd; z++)
            {
                r += Lin(zones[z].R);
                g += Lin(zones[z].G);
                b += Lin(zones[z].B);
                count++;
            }
            if (count > 0)
                result[seg] = (UnLin(r / count), UnLin(g / count), UnLin(b / count));
        }
        if (vivid)
        {
            var seg = new float[segmentCount * 3];
            for (int i = 0; i < segmentCount; i++) (seg[i * 3], seg[i * 3 + 1], seg[i * 3 + 2]) = (Lin(result[i].R), Lin(result[i].G), Lin(result[i].B));
            AddContrast(seg);
            for (int i = 0; i < segmentCount; i++) result[i] = (UnLin(seg[i * 3]), UnLin(seg[i * 3 + 1]), UnLin(seg[i * 3 + 2]));
        }
        return result;
    }

    /// <summary>Sensitivity slider (1-20, higher = more responsive) → per-channel change needed
    /// before a new colour is sent. It used to be the raw deadband, so a higher "sensitivity"
    /// made the lights react LESS. 20 → 0 (every change), 13 → 1, 1 → 4.</summary>
    private static int ChangeDeadband(int sensitivity)
        => Math.Clamp((20 - Math.Clamp(sensitivity, 1, 20)) / 5, 0, 4);

    /// <summary>The change needed now: none once the light has been quiet, so it ends on the exact color.</summary>
    private int Deadband(string ip, int sensitivity)
        => Environment.TickCount64 - _lastSendTick.GetValueOrDefault(ip) >= SettleMs ? 0 : ChangeDeadband(sensitivity);

    /// <summary>How long small changes take to ease in: 1 → 250 ms, 5 → 127 ms, 14 → 28 ms, 20 → 10 ms.</summary>
    private static float SmoothingMs(int sensitivity)
        => 250f * MathF.Pow(0.04f, (Math.Clamp(sensitivity, 1, 20) - 1) / 19f);

    // Per-device smoothed colour state (linear light, 0-1). Only touched from the capture thread.
    private readonly Dictionary<string, float[]> _smoothState = new();

    /// <summary>
    /// Adaptive temporal smoothing, applied per send. Small frame-to-frame changes
    /// (noise, film grain, slow camera pans) ease in so the room doesn't shimmer; big changes
    /// (scene cuts, explosions, menus) pass almost instantly so the lights still feel live.
    /// Done in linear light so fades don't dip through muddy midtones.
    /// </summary>
    private (byte R, byte G, byte B)[] SmoothColors(string ip, (byte R, byte G, byte B)[] colors, int sensitivity)
    {
        float ease = 1f - MathF.Exp(-(float)_sendGapMs / SmoothingMs(sensitivity));
        int n = colors.Length * 3;
        if (!_smoothState.TryGetValue(ip, out var st) || st.Length != n)
        {
            st = new float[n];
            for (int i = 0; i < colors.Length; i++)
            {
                st[i * 3] = ToLin(colors[i].R); st[i * 3 + 1] = ToLin(colors[i].G); st[i * 3 + 2] = ToLin(colors[i].B);
            }
            _smoothState[ip] = st;
            return colors;
        }

        var result = new (byte R, byte G, byte B)[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            float tr = ToLin(colors[i].R), tg = ToLin(colors[i].G), tb = ToLin(colors[i].B);
            float sr = st[i * 3], sg = st[i * 3 + 1], sb = st[i * 3 + 2];
            // Difference in perceptual (sRGB-ish) space drives how fast we follow.
            float d = MathF.Max(MathF.Abs(MathF.Sqrt(tr) - MathF.Sqrt(sr)),
                      MathF.Max(MathF.Abs(MathF.Sqrt(tg) - MathF.Sqrt(sg)), MathF.Abs(MathF.Sqrt(tb) - MathF.Sqrt(sb))));
            float alpha = Math.Clamp(ease + d * 2.5f, ease, 1f); // d≥0.28 (~70/255) → instant
            sr += (tr - sr) * alpha; sg += (tg - sg) * alpha; sb += (tb - sb) * alpha;
            st[i * 3] = sr; st[i * 3 + 1] = sg; st[i * 3 + 2] = sb;
            result[i] = (FromLin(sr), FromLin(sg), FromLin(sb));
        }
        return result;
    }

    private static float ToLin(byte v) { float f = v / 255f; return f * f; }
    private static byte FromLin(float v) => (byte)Math.Clamp(MathF.Sqrt(MathF.Max(v, 0f)) * 255f + 0.5f, 0f, 255f);

    private bool SegmentColorsChanged(string ip, (byte R, byte G, byte B)[] colors, int sensitivity)
    {
        if (!_lastSegmentColors.TryGetValue(ip, out var prev) || prev.Length != colors.Length)
            return true;
        for (int i = 0; i < colors.Length; i++)
        {
            if (Math.Abs(colors[i].R - prev[i].R) > sensitivity ||
                Math.Abs(colors[i].G - prev[i].G) > sensitivity ||
                Math.Abs(colors[i].B - prev[i].B) > sensitivity)
                return true;
        }
        return false;
    }

    private void DisableAllSegments()
    {
        foreach (var ip in _segmentEnabled)
        {
            try { SendSegmentEnable(ip, false); } catch { }
        }
        _segmentEnabled.Clear();
        _segmentEnableTick.Clear();
        _lastSegmentColors.Clear();
    }

    // ── IDisposable ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _capture.Dispose();
        _udpSendQueue.Writer.TryComplete();
        _udpSendCts.Cancel();
        try { _udpSendTask.Wait(2000); } catch { }
        foreach (var udp in _udpClients.Values)
        {
            try { udp.Dispose(); } catch { }
        }
        _udpClients.Clear();
        _udpSendCts.Dispose();
    }
}
