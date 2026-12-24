using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using AmpUp.Views;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// The apps on this PC as tiles for a <see cref="TileList"/>: playing, open, then not running. The same
/// sections and words as the app list of a knob in the Mixer.
/// </summary>
internal sealed class AppTiles
{
    public const string Playing = "Playing audio now", Open = "Other open apps", Closed = "Not running";
    public static readonly Color Color = Color.FromRgb(0x26, 0xC6, 0xDA);

    // Listed once, so nothing moves while ticking
    private readonly List<(string App, string Section)> _rows;

    /// <param name="mine">Chosen already; these come first in their section.</param>
    /// <param name="known">Other apps to offer, even when they're not running.</param>
    public AppTiles(AudioMixer? mixer, IReadOnlyCollection<string> mine, IEnumerable<string> known)
    {
        var rows = new List<(string App, string Section)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(IEnumerable<string> apps, string section, bool any = false)
        {
            foreach (string app in apps)
                if (!string.IsNullOrWhiteSpace(app) && (any || !AppPathPicker.SystemHosts.Contains(app)) && seen.Add(app))
                    rows.Add((app.ToLowerInvariant(), section));
        }
        Add(PlayingApps(mixer), Playing);
        Add(OpenApps(), Open);
        Add(mine, Closed, any: true);
        Add(known, Closed);
        Add(AppPickerDialog.InstalledSoundApps(), Closed);

        string[] order = { Playing, Open, Closed };
        _rows = rows.OrderBy(r => Array.IndexOf(order, r.Section))
            .ThenBy(r => mine.Contains(r.App, StringComparer.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(r => AppPathPicker.NameFor(r.App), StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> PlayingApps(AudioMixer? mixer)
    {
        try { return mixer?.GetRunningAudioApps() ?? new List<string>(); }
        catch { return new List<string>(); }
    }

    private static List<string> OpenApps()
    {
        var apps = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(process.MainWindowTitle)) apps.Add(process.ProcessName);
            }
            catch { } // it just closed
            finally { process.Dispose(); }
        }
        return apps;
    }

    /// <param name="mine">What's chosen now.</param>
    /// <param name="note">Replaces the description of an app, e.g. where it's used already.</param>
    public List<GridPicker.Choice> Tiles(IReadOnlyCollection<string> mine, bool ticks, Action<string> pick, Func<string, string?>? note = null)
    {
        // An app typed in by name wasn't there when the list opened
        var rows = _rows.Concat(mine.Where(a => a.Length > 0 && !_rows.Any(r => r.App.Equals(a, StringComparison.OrdinalIgnoreCase))).Select(a => (App: a, Section: Closed)));
        return rows.Select(r => Tile(r.App, r.Section, note?.Invoke(r.App) ?? r.Section switch
        {
            Playing => "Playing audio now",
            Open => "Open",
            _ => "Works when it's opened",
        }, mine.Contains(r.App, StringComparer.OrdinalIgnoreCase), ticks, pick)).ToList();
    }

    public static GridPicker.Choice Tile(string app, string section, string description, bool on, bool ticks, Action<string> pick) =>
        new(AppPathPicker.NameFor(app), description, app, section, MaterialIconKind.Application, null, Icon(app), Color, on, () => pick(app), IsCheckbox: ticks);

    // An app without an icon would be looked up again on every tick
    private static readonly Dictionary<string, (ImageSource? Icon, DateTime Read)> s_icons = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Icon(string app)
    {
        if (!s_icons.TryGetValue(app, out var known) || known.Icon == null && DateTime.UtcNow - known.Read > TimeSpan.FromSeconds(20))
            s_icons[app] = known = (MixerView.GetAppIcon(app), DateTime.UtcNow);
        return known.Icon;
    }

    /// <summary>"Another app…", which looks through everything installed.</summary>
    public static GridPicker.Choice Other(Func<Window?> owner, Func<IEnumerable<string>> hide, Action<string> pick) =>
        new("Another app\u2026", "Find one on this PC", "browse other add", Closed, MaterialIconKind.Plus, null, null, Color, false, () =>
        {
            if (AppPickerDialog.PickProcessName(owner(), hide()) is { } app) pick(app);
        });

    /// <summary>Text that isn't one of the tiles can be used as a name.</summary>
    public static GridPicker.Choice? Typed(string text, IEnumerable<GridPicker.Choice> tiles, Action<string> pick)
    {
        string app = text.Trim().ToLowerInvariant();
        if (app.EndsWith(".exe")) app = app[..^4];
        if (app.Length < 2 || tiles.Any(t => t.Keywords == app || t.Title.Equals(app, StringComparison.OrdinalIgnoreCase))) return null;
        return new GridPicker.Choice($"Use \u201C{app}\u201D", "Any app with this in its name", app, Closed, MaterialIconKind.Plus, null, null, Color, false, () => pick(app));
    }
}
