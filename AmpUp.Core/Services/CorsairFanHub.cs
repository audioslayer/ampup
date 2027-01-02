using System.Diagnostics;
using HidSharp;

namespace AmpUp.Core.Services;

/// <summary>
/// One Corsair fan hub, shared with iCUE. iCUE reads speeds and temperatures in short rounds, a bit more than once a second,
/// and only writes a speed when its own curve changes. This listens to the answers iCUE gets, and sends something only in
/// the pause after such a round, and never in the middle of a frame for the lights. Without iCUE there are no rounds, so nothing is ever sent.
/// </summary>
internal sealed class CorsairFanHub : IDisposable
{
    public const int Vendor = 0x1b1c, CommanderCoreXt = 0x0c2a, LinkSystemHub = 0x0c3f;
    private const byte Open = 0x0d, Close = 0x05, Read = 0x08, Write = 0x06, WriteMore = 0x07;
    private const byte FanPorts = 0x1a, SetSpeeds = 0x18, LinkDevices = 0x36, Lights = 0x22;
    private const int QuietMs = 40, AnswerMs = 250;

    private sealed class Fan
    {
        public bool Pump;
        public int Rpm, Icue = -1, Wanted = -1, Written = -1;
        public int Tried = -1; // sent, but not yet seen on the hub
    }

    private readonly HidDevice _device;
    private readonly Thread _thread;
    private readonly object _lock = new();
    private readonly SortedDictionary<int, Fan> _fans = new();
    private readonly Func<FanHeat> _heat;
    private readonly Func<int> _lowest;
    private readonly Dictionary<int, (int Icue, int Ours)> _before;
    private readonly ManualResetEventSlim _released = new();
    private volatile bool _stop, _changed, _releasing;
    private double? _coolant;
    private long _lastRound = -1;
    private int _rounds, _misses, _nextLook;
    private bool _toldFans, _looked;
    private int _frameParts, _part; // a frame for the lights comes in this many more parts after the first
    private bool _stuck, _afterWrite;
    private int _lone, _lastLook, _mended;
    private long _nextMend;
    private HidStream? _stream;
    private byte[] _in = Array.Empty<byte>();

    public bool Link { get; }
    public string Name => Link ? "iCUE LINK hub" : "Commander CORE XT";
    public event Action? Written;
    /// <summary>The hub takes colors again after it had refused them. iCUE only sends a color that is new, so the last one is missing.</summary>
    public event Action? LightsMended;

    public CorsairFanHub(HidDevice device, Func<FanHeat> heat, Func<int> lowest, Dictionary<int, (int Icue, int Ours)>? before)
    {
        _device = device;
        _heat = heat;
        _lowest = lowest;
        _before = before ?? new();
        Link = device.ProductID == LinkSystemHub;
        _thread = new Thread(Run) { IsBackground = true, Name = "AmpUp " + Name };
        _thread.Start();
    }

    /// <summary>False when iCUE isn't running, or the hub is asleep.</summary>
    public bool Alive => _lastRound >= 0 && Environment.TickCount64 - _lastRound < 5000;
    public double? Coolant { get { lock (_lock) return Alive ? _coolant : null; } }

    /// <summary>Pumps are left to iCUE, whatever the group.</summary>
    public void Want(FanGroup group, int percent)
    {
        lock (_lock)
            foreach (var fan in _fans.Values.Where(f => !f.Pump && CorsairFanRules.InGroup(group, Link, f.Pump)))
                fan.Wanted = Math.Clamp(percent, _lowest(), 100);
        _changed = true;
    }

    /// <summary>iCUE decides again.</summary>
    public void LetGo()
    {
        lock (_lock) foreach (var fan in _fans.Values) fan.Wanted = -1;
        _changed = true;
    }

    private static bool Ours(Fan f) => f.Written >= 0 || f.Tried >= 0;
    public void LookAgain() => _changed = true;

    public List<(bool Pump, int Rpm, int Percent, bool Ours)> Fans(FanGroup group)
    {
        lock (_lock)
            return !Alive ? new() : _fans.Values.Where(f => CorsairFanRules.InGroup(group, Link, f.Pump))
                .Select(f => (f.Pump, f.Rpm, f.Wanted >= 0 ? f.Wanted : f.Icue, f.Wanted >= 0)).ToList();
    }

    /// <summary>What to put back if Amp Up is closed by force: iCUE's speed and ours, per channel.</summary>
    public Dictionary<int, (int Icue, int Ours)> ToPutBack()
    {
        lock (_lock) return _fans.Where(f => Ours(f.Value) && f.Value.Icue >= 0).ToDictionary(f => f.Key, f => (f.Value.Icue, f.Value.Tried >= 0 ? f.Value.Tried : f.Value.Written));
    }

    private void Run()
    {
        bool told = false;
        while (!_stop)
        {
            try
            {
                var options = new OpenConfiguration();
                options.SetOption(OpenOption.Exclusive, false);
                using (_stream = _device.Open(options))
                {
                    _in = new byte[_device.GetMaxInputReportLength()];
                    Logger.Log($"Corsair fans: listening to the {Name}");
                    told = false;
                    Listen();
                }
            }
            catch (Exception ex)
            {
                if (!told && !_stop) Logger.Log($"Corsair fans: {Name}: {ex.Message}");
                told = true;
                for (int i = 0; i < 50 && !_stop; i++) Thread.Sleep(100);
            }
        }
        _released.Set();
    }

    private int At => Link ? 3 : 2; // where an answer says which command it belongs to

    private void Listen()
    {
        bool temps = false;
        long roundEnd = -1;
        while (!_stop)
        {
            bool got = Next(roundEnd >= 0 ? 15 : 300);
            long now = Environment.TickCount64;
            if (got)
            {
                byte command = _in[At];
                if (_afterWrite && command != WriteMore) _lone++; // most likely iCUE changed a fan speed
                _afterWrite = command == Write;
                if (command is Write or WriteMore) FramePart(command);
                else
                {
                    if (roundEnd >= 0) roundEnd = now; // not finished after all
                    if (command == Read) temps = Hear(_in) || temps;
                    else if (command == Close && temps) { temps = false; roundEnd = _lastRound = now; }
                }
            }
            if (roundEnd >= 0 && now - roundEnd >= QuietMs)
            {
                roundEnd = -1;
                try { InPause(); }
                catch (Exception ex) when (ex is TimeoutException or InvalidDataException)
                {
                    _changed = true; // the next round will do
                    if (++_misses % 25 == 1) Logger.Log($"Corsair fans: {Name}: {ex.Message}, trying again ({_misses} so far)");
                }
            }
        }
    }

    private void FramePart(byte command)
    {
        if (command == WriteMore) { _part++; return; }
        if (_in[At + 1] == 3) { _stuck = true; return; }
        if (_part > 0) _frameParts = _part; // a fan speed is a single part and says nothing about the lights
        _part = 0;
    }

    /// <summary>Waits until a frame for the lights has just been sent, or there are none. A command fits in before the next one.</summary>
    private void AfterFrame()
    {
        bool inFrame = false;
        while (Next(inFrame ? 8 : 50))
        {
            if (_in[At] is not (Write or WriteMore)) throw new TimeoutException("iCUE was first");
            inFrame = true;
            FramePart(_in[At]);
            if (_frameParts > 0 && _part == _frameParts) return;
        }
    }

    private bool Next(int timeout)
    {
        _stream!.ReadTimeout = timeout;
        try { return _stream.Read(_in, 0, _in.Length) > At + 2; }
        catch (TimeoutException) { return false; }
    }

    /// <summary>Takes speeds and temperatures out of what iCUE just read. True for temperatures, which end its round.</summary>
    private bool Hear(byte[] answer)
    {
        byte kind = answer[At + 2];
        if (kind == (Link ? 0x25 : 0x06))
        {
            lock (_lock)
                foreach (var (channel, fan) in _fans)
                {
                    int p = At + 5 + channel * (Link ? 3 : 2);
                    if (channel >= answer[At + 4] || p + 2 >= answer.Length) continue;
                    fan.Rpm = Link ? answer[p] == 0 ? answer[p + 1] | answer[p + 2] << 8 : 0 : answer[p] | answer[p + 1] << 8;
                    // A Commander can't tell what is plugged in, but no case fan is this fast
                    if (!Link && fan.Rpm > 2700 && !fan.Pump) (fan.Pump, fan.Wanted, _changed) = (true, -1, true);
                }
            return false;
        }
        if (kind != 0x10) return false;
        lock (_lock)
        {
            _coolant = null;
            foreach (var (channel, fan) in _fans)
            {
                int p = At + 5 + channel * 3;
                if (Link && fan.Pump && channel < answer[At + 4] && p + 2 < answer.Length && answer[p] == 0)
                    _coolant = Math.Max(_coolant ?? 0, (answer[p + 1] | answer[p + 2] << 8) / 10.0);
            }
        }
        return true;
    }

    /// <summary>iCUE is done for now: find the fans, see what iCUE wants, and set what the knobs want.</summary>
    private void InPause()
    {
        _rounds++;
        if (_stuck && Environment.TickCount64 >= _nextMend) Mend();
        int lone = _lone;
        _lone = 0;
        if (!_looked || _rounds % (_fans.Count == 0 ? 20 : 120) == 0) FindFans();
        if (_fans.Count == 0) return;
        bool ours;
        lock (_lock) ours = _fans.Values.Any(f => Ours(f) || f.Wanted >= 0);
        // Many of them are small frames for the lights, not fan speeds
        bool icueChanged = lone is 1 or 2 && _rounds >= _lastLook + (ours ? 1 : 20);
        if (!_changed && !_releasing && !icueChanged && _rounds < _nextLook) return;
        _lastLook = _rounds;
        _changed = false;

        var set = Ask(SetSpeeds);
        if (set[At + 2] != 0x07) throw new InvalidDataException("speeds");
        var send = new SortedDictionary<int, int>();
        lock (_lock)
        {
            int count = set[At + 4];
            for (int i = 0, p = At + 5; i < count && p + 3 < set.Length; i++, p += 4)
            {
                if (!_fans.TryGetValue(set[p], out var fan) || set[p + 1] != 0) continue;
                int now = set[p + 2];
                if (_before.Remove(set[p], out var before) && before.Ours == now && before.Icue != now) send[set[p]] = now = before.Icue;
                if (now == fan.Tried) fan.Written = now;
                else if (now != fan.Written) (fan.Icue, fan.Written) = (now, -1); // iCUE has set it
                fan.Tried = -1;
                int goal = fan.Wanted < 0 || _releasing ? fan.Icue : CorsairFanRules.Effective(fan.Wanted, fan.Icue, _lowest(), _heat());
                if (goal != now) send[set[p]] = goal;
                if (goal != now) fan.Tried = goal; // if it gets lost, the hub still has the last one, and that is ours too
                else if (goal == fan.Icue) fan.Written = -1;
            }
            // Every look can get in the way of a frame for the lights, so don't look without a reason
            _nextLook = _rounds + (ours ? 30 : 240);
        }
        if (send.Count > 0)
        {
            try { Send(send.Select(s => (s.Key, s.Value)).ToList()); }
            catch { _changed = true; throw; }
            _nextLook = _rounds + 1; // see whether it arrived
            Written?.Invoke();
        }
        else if (_releasing) { _stop = true; _released.Set(); } // seen on the hub: iCUE's speeds are back
    }

    /// <summary>
    /// A frame for the lights comes in parts. If one gets lost, the hub refuses every later frame, and iCUE never notices: the lights
    /// stay as they are until it restarts. Opening them again is all it takes.
    /// </summary>
    private void Mend()
    {
        _nextMend = Environment.TickCount64 + (_mended < 5 ? 2000 : 15_000);
        AfterFrame();
        Tell(new byte[] { Close, 1, 0 });
        bool open = Tell(new byte[] { Open, 0, Lights })[At + 1] == 0;
        if (_mended++ % 20 == 0) Logger.Log($"Corsair fans: {Name} refused new colors, its lights are {(open ? "open again" : "still closed")} ({_mended} so far)");
        if (!open) return;
        (_stuck, _part) = (false, 0);
        LightsMended?.Invoke();
    }

    private void FindFans()
    {
        var found = new SortedDictionary<int, bool>();
        var answer = Ask(Link ? LinkDevices : FanPorts);
        int count = answer[At + 4], p = At + 5;
        if (Link)
        {
            if (answer[At + 2] != 0x21) throw new InvalidDataException("devices");
            for (int channel = 1; channel <= count && p + 7 < answer.Length; channel++)
            {
                if (answer[p + 7] > 0 && CorsairFanRules.IsLinkPump(answer[p + 2], answer[p + 3]) is { } pump) found[channel] = pump;
                p += 8 + answer[p + 7];
            }
        }
        else
        {
            if (answer[At + 2] != 0x09) throw new InvalidDataException("fans");
            for (int channel = 0; channel < count && p + channel < answer.Length; channel++)
                if (answer[p + channel] is 0x07 or 0x02) found[channel] = false;
        }
        _looked = true;
        lock (_lock)
        {
            foreach (int gone in _fans.Keys.Except(found.Keys).ToList()) _fans.Remove(gone);
            foreach (var (channel, pump) in found)
                if (_fans.TryGetValue(channel, out var fan)) { if (Link) fan.Pump = pump; }
                else
                {
                    _fans[channel] = new Fan { Pump = pump };
                    _changed = true;
                }
        }
        if (_toldFans) return;
        _toldFans = true;
        Logger.Log($"Corsair fans: {Name} has {found.Count(f => !f.Value)} fans and {found.Count(f => f.Value)} pumps");
    }

    private byte[] Ask(byte what)
    {
        Begin(what);
        try
        {
            var first = Tell(new byte[] { Read, 1 });
            if (!Link || what != LinkDevices) return first;
            // A long chain of fans needs a second part
            var more = Tell(new byte[] { Read, 1 });
            return first.Concat(more.Skip(At + 2)).ToArray();
        }
        finally { Tell(new byte[] { Close, 1, 1 }); }
    }

    private void Send(List<(int Channel, int Percent)> speeds)
    {
        int length = 3 + speeds.Count * 4;
        var data = new byte[6 + length];
        data[0] = Write;
        data[1] = 1;
        data[2] = (byte)length;
        data[6] = 0x07;
        data[8] = (byte)speeds.Count;
        for (int i = 0; i < speeds.Count; i++)
        {
            data[9 + i * 4] = (byte)speeds[i].Channel;
            data[11 + i * 4] = (byte)speeds[i].Percent;
        }
        Begin(SetSpeeds);
        try { if (Tell(data)[At + 1] != 0) throw new InvalidDataException("speed refused"); }
        finally { Tell(new byte[] { Close, 1, 1 }); }
    }

    private void Begin(byte what)
    {
        AfterFrame();
        Tell(new byte[] { Close, 1, 1 });
        if (Tell(new byte[] { Open, 1, what })[At + 1] == 0) return;
        Tell(new byte[] { Close, 1, 1 });
        throw new InvalidDataException("busy");
    }

    /// <summary>Sends one command and returns its answer.</summary>
    private byte[] Tell(byte[] command)
    {
        var packet = new byte[_device.GetMaxOutputReportLength()];
        if (Link) packet[2] = 1; else packet[1] = 8;
        command.CopyTo(packet, At);
        _stream!.Write(packet);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < AnswerMs)
        {
            if (!Next(50)) continue;
            if (_in[At] == command[0]) return (byte[])_in.Clone();
            if (_in[At] is Write or WriteMore) FramePart(_in[At]);
        }
        throw new TimeoutException($"command {command[0]:X2}");
    }

    /// <summary>Gives the fans back to iCUE, which takes one of its rounds.</summary>
    public void Dispose()
    {
        bool ours;
        lock (_lock) ours = _fans.Values.Any(Ours);
        if (ours && Alive) { _releasing = true; _released.Wait(3500); }
        _stop = true;
        _thread.Join(700);
    }
}
