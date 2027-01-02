using System.Text.Json;
using HidSharp;

namespace AmpUp.Core.Services;

/// <summary>
/// Fan speeds of Corsair's iCUE LINK hub and Commander CORE XT, next to iCUE (its SDK has no fan control).
/// Does nothing until something uses it. Every call returns at once; the hubs follow within about a second.
/// </summary>
public sealed class CorsairFans : IDisposable
{
    public const int Quiet = 30, Balanced = 55, Full = 100;

    private readonly string _notePath;
    private readonly Func<double?> _gpuTemperature;
    private readonly object _lock = new();
    private List<CorsairFanHub>? _hubs;
    private Timer? _timer;
    private volatile FanHeat _heat;
    private volatile int _lowest = CorsairFanRules.SlowestUnwatched;
    private string _note = "";
    private bool _disposed;

    /// <summary>The mode changed, or the heat took over.</summary>
    public event Action? Changed;

    /// <summary>A hub takes colors again; the last one has to be sent once more.</summary>
    public event Action? LightsMended;

    /// <param name="folder">Where to note the speeds to put back, in case Amp Up is closed by force.</param>
    /// <param name="gpuTemperature">Only asked while a knob has the fans.</param>
    public CorsairFans(string folder, Func<double?> gpuTemperature)
    {
        _notePath = Path.Combine(folder, "corsair-fans.json");
        _gpuTemperature = gpuTemperature;
    }

    private static (long Tick, bool Link, bool Commander) _found = (long.MinValue / 2, false, false);

    /// <summary>Which hubs are plugged in. Looks at most twice a minute.</summary>
    public static (bool Link, bool Commander) Plugged()
    {
        if (Environment.TickCount64 - _found.Tick > 30_000)
        {
            try
            {
                var ids = DeviceList.Local.GetHidDevices(CorsairFanHub.Vendor).Where(IsHub).Select(d => d.ProductID).ToList();
                _found = (Environment.TickCount64, ids.Contains(CorsairFanHub.LinkSystemHub), ids.Contains(CorsairFanHub.CommanderCoreXt));
            }
            catch { _found.Tick = Environment.TickCount64; }
        }
        return (_found.Link, _found.Commander);
    }

    private static bool IsHub(HidDevice d) => d.ProductID is CorsairFanHub.CommanderCoreXt or CorsairFanHub.LinkSystemHub && d.GetMaxOutputReportLength() > 64;

    /// <summary>Starts listening to the hubs.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_disposed || _hubs is { Count: > 0 }) return;
            try
            {
                var before = ReadNote();
                _hubs = DeviceList.Local.GetHidDevices(CorsairFanHub.Vendor).Where(IsHub)
                    .Select(d => new CorsairFanHub(d, () => _heat, () => _lowest, before.GetValueOrDefault(d.ProductID == CorsairFanHub.LinkSystemHub ? "link" : "commander"))).ToList();
                foreach (var hub in _hubs)
                {
                    hub.Written += WriteNote;
                    hub.LightsMended += () => LightsMended?.Invoke();
                }
            }
            catch (Exception ex) { Logger.Log($"Corsair fans: {ex.Message}"); _hubs = new(); }
            if (_hubs.Count > 0) _timer ??= new Timer(_ => Check(), null, 4000, 4000);
        }
    }

    private CorsairFanHub[] Hubs { get { lock (_lock) return _hubs?.ToArray() ?? Array.Empty<CorsairFanHub>(); } }
    private List<(bool Pump, int Rpm, int Percent, bool Ours)> Of(FanGroup group) => Hubs.SelectMany(h => h.Fans(group)).ToList();

    public bool Available => Hubs.Any(h => h.Alive);
    public bool Has(FanGroup group) => Of(group).Count > 0;
    public FanHeat Heat => _heat;
    /// <summary>How slow a knob may set the fans now, in percent.</summary>
    public int Lowest => _lowest = CorsairFanRules.Lowest(Coolant);

    public void Set(FanGroup group, int percent)
    {
        Start();
        _ = Lowest;
        foreach (var hub in Hubs) hub.Want(group, percent);
        Changed?.Invoke();
    }

    /// <summary>"auto" gives everything back to iCUE; the others set all fans.</summary>
    public void SetMode(string? mode)
    {
        Start();
        switch (mode?.Trim().ToLowerInvariant())
        {
            case "quiet": Set(FanGroup.All, Quiet); break;
            case "balanced": Set(FanGroup.All, Balanced); break;
            case "full": Set(FanGroup.All, Full); break;
            default:
                foreach (var hub in Hubs) hub.LetGo();
                Changed?.Invoke();
                break;
        }
    }

    /// <summary>"auto", "quiet", "balanced", "full", or "" for a speed of its own.</summary>
    public string Mode
    {
        get
        {
            var fans = Of(FanGroup.All);
            if (fans.Count == 0) return "";
            if (fans.All(f => !f.Ours)) return "auto";
            bool All(int percent) => fans.All(f => f.Ours && f.Percent == percent);
            return All(Quiet) ? "quiet" : All(Balanced) ? "balanced" : All(Full) ? "full" : "";
        }
    }

    /// <summary>The speed these fans are set to, or null when that isn't known.</summary>
    public int? Percent(FanGroup group) => Of(group) is { Count: > 0 } fans && fans.All(f => f.Percent >= 0) ? (int)Math.Round(fans.Average(f => f.Percent)) : null;
    public int? Rpm(FanGroup group) => Of(group) is { Count: > 0 } fans ? (int)Math.Round(fans.Average(f => f.Rpm) / 10) * 10 : null;
    public double? Coolant => Hubs.Select(h => h.Coolant).Max();

    private void Check()
    {
        try
        {
            bool ours = Hubs.Any(h => h.Fans(FanGroup.All).Any(f => f.Ours));
            if (!ours) { _heat = FanHeat.Normal; return; }
            int before = _lowest;
            if (Lowest != before) foreach (var hub in Hubs) hub.LookAgain();
            double? gpu = _gpuTemperature();
            var heat = CorsairFanRules.Heat(_heat, Coolant, gpu);
            if (heat == _heat) return;
            Logger.Log($"Corsair fans: {heat} (coolant {Coolant:0.#}, graphics card {gpu:0.#})");
            _heat = heat;
            foreach (var hub in Hubs) hub.LookAgain();
            Changed?.Invoke();
        }
        catch (Exception ex) { Logger.Log($"Corsair fans: {ex.Message}"); }
    }

    // ── What to put back after a crash ────────────────────────────────

    private void WriteNote()
    {
        lock (_lock)
        {
            if (_hubs == null) return;
            try
            {
                var all = _hubs.Select(h => (Key: h.Link ? "link" : "commander", Fans: h.ToPutBack())).Where(h => h.Fans.Count > 0)
                    .ToDictionary(h => h.Key, h => h.Fans.ToDictionary(f => f.Key.ToString(), f => new[] { f.Value.Icue, f.Value.Ours }));
                string note = all.Count == 0 ? "" : JsonSerializer.Serialize(all);
                if (note == _note) return;
                _note = note;
                if (note.Length == 0) File.Delete(_notePath); else File.WriteAllText(_notePath, note);
            }
            catch (Exception ex) { Logger.Log($"Corsair fans: {ex.Message}"); }
        }
    }

    private Dictionary<string, Dictionary<int, (int, int)>> ReadNote()
    {
        try
        {
            if (!File.Exists(_notePath)) return new();
            _note = File.ReadAllText(_notePath);
            return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int[]>>>(_note)!
                .ToDictionary(h => h.Key, h => h.Value.ToDictionary(f => int.Parse(f.Key), f => (Math.Clamp(f.Value[0], 0, 100), f.Value[1])));
        }
        catch { return new(); }
    }

    public void Dispose()
    {
        List<CorsairFanHub>? hubs;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            hubs = _hubs;
        }
        _timer?.Dispose();
        if (hubs == null) return;
        Task.WaitAll(hubs.Select(h => Task.Run(h.Dispose)).ToArray(), 4500);
        WriteNote();
    }
}
