using System.Runtime.InteropServices;
using System.Text;

namespace AmpUp.Core.Services;

/// <summary>
/// Whether Windows Firewall already lets this app hear other devices. Listening without that
/// makes Windows ask the user, so anything that runs by itself checks here first.
/// </summary>
public static class FirewallAccess
{
    private const int Inbound = 1, Allow = 1, Udp = 17, AnyProtocol = 256;
    private static readonly object _lock = new();
    private static bool _allowed;
    private static long _checkedAt = -1;

    /// <summary>Can take 100 ms the first time; the answer is kept for 30 seconds.</summary>
    public static bool AllowsUdp(int port)
    {
        lock (_lock)
        {
            if (_checkedAt >= 0 && Environment.TickCount64 - _checkedAt < 30_000) return _allowed;
            try { _allowed = Check(port); }
            catch (Exception ex)
            {
                _allowed = false;
                Logger.Log($"Windows Firewall check failed: {ex.Message}");
            }
            _checkedAt = Environment.TickCount64;
            return _allowed;
        }
    }

    private static bool Check(int port)
    {
        if (!OperatingSystem.IsWindows()) return true;
        if (Environment.ProcessPath is not { } exe || Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type) return false;
        string share = NetworkPath(exe); // rules of an app on a network drive use the full network path
        dynamic policy = Activator.CreateInstance(type)!;
        int active = policy.CurrentProfileTypes, open = 0;
        foreach (int profile in new[] { 1, 2, 4 })
            if ((active & profile) != 0 && !(bool)policy.FirewallEnabled[profile]) open |= profile;
        foreach (dynamic rule in policy.Rules)
        {
            string? app = rule.ApplicationName;
            if (string.IsNullOrEmpty(app)) continue;
            app = Environment.ExpandEnvironmentVariables(app);
            if (!app.Equals(exe, StringComparison.OrdinalIgnoreCase) && !app.Equals(share, StringComparison.OrdinalIgnoreCase)) continue;
            if (!(bool)rule.Enabled || (int)rule.Direction != Inbound || (int)rule.Protocol is not (Udp or AnyProtocol)) continue;
            string ports = (string?)rule.LocalPorts ?? "*";
            if (ports != "*" && !ports.Split(',').Contains(port.ToString())) continue;
            if ((int)rule.Action != Allow) return false; // a block always wins
            open |= (int)rule.Profiles;
        }
        return (open & active) == active;
    }

    private static string NetworkPath(string path)
    {
        var share = new StringBuilder(1024);
        int size = share.Capacity;
        return path.Length > 2 && path[1] == ':' && WNetGetConnection(path[..2], share, ref size) == 0 ? share + path[2..] : path;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);
}
