using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Models;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// "App group" in the list of what a knob controls: tick the apps the knob should turn up and down
/// together. The group behind it is made on the first tick and is shared with the Groups page.
/// </summary>
public partial class MixerView
{
    private sealed record AppRow(string App, string Section);

    private const string SectionPlaying = "Playing audio now", SectionOpen = "Other open apps", SectionClosed = "Not running";
    private static readonly Color AppGroupColor = Color.FromRgb(0x26, 0xC6, 0xDA);

    // Listed once when the list opens, so nothing moves while ticking
    private List<AppRow> _appRows = new();

    /// <summary>Raised by "Groups page": (isStreamController, knob idx).</summary>
    public Action<bool, int>? OnOpenAppGroup { get; set; }

    private (GridPicker Picker, KnobConfig? Knob, KnobUi Ui, bool N3) GroupKnob(bool n3, int idx) => n3
        ? (_scTargetPickers[idx], ScKnob(idx), _scKnobs[idx], true)
        : (_targetPickers[idx], _config?.Knobs.FirstOrDefault(k => k.Idx == idx), _tuKnobs[idx], false);

    private void RegisterAppGroupList(GridPicker picker, bool n3)
    {
        int Idx() => Array.IndexOf(n3 ? _scTargetPickers : _targetPickers, picker);
        picker.RegisterList("apps", new GridPicker.CustomList(
            Title: () => $"Which apps should {GroupKnob(n3, Idx()).Ui.Name.Text} control?",
            Now: () => AppGroupText(KnobApps("apps", GroupKnob(n3, Idx()).Knob)!),
            Opening: () => ListAppRows(n3, Idx()),
            Choices: () => AppChoices(n3, Idx()),
            Typed: text => TypedApp(n3, Idx(), text),
            Header: () => BuildGroupRow(n3, Idx()),
            HeaderState: () => GroupRowState(n3, Idx())));
    }

    private static string AppGroupText(List<string> apps) =>
        apps.Count == 0 ? "No apps yet. Click to add some" : string.Join(", ", apps.Select(AppPathPicker.NameFor));

    // ── What's ticked ─────────────────────────────────────────────────

    /// <summary>The apps the knob controls now. A knob on a single app starts its group with that app.</summary>
    private List<string> GroupedApps(bool n3, int idx)
    {
        var (picker, knob, _, _) = GroupKnob(n3, idx);
        string target = GetSelectedTarget(picker);
        if (target == "apps") return KnobApps(target, knob)!.ToList();
        return IsConvertibleAppTarget(target) && !App.IsDiscordVolumeTarget(target) ? new List<string> { target.ToLowerInvariant() } : new List<string>();
    }

    private void ToggleGroupApp(bool n3, int idx, string app)
    {
        var apps = GroupedApps(n3, idx);
        if (apps.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)) == 0) apps.Add(app);
        if (GetSelectedTarget(GroupKnob(n3, idx).Picker) != "apps") SetKnobGroup(n3, idx, null);
        if (GroupKnob(n3, idx).Knob is not { } knob) return;

        knob.Apps = apps;
        if (AppGroupSync.Find(_config!, knob.AppGroup) == null && apps.Count > 0)
            knob.AppGroup = AppGroupSync.Create(_config!, GroupKnob(n3, idx).Ui.Name.Text).Name;
        AppGroupSync.CommitFromKnob(_config!, knob);
        AppGroupsEdited();
    }

    /// <summary>Put the knob on a group, or on a new empty one with null.</summary>
    private void SetKnobGroup(bool n3, int idx, AppGroupDef? group)
    {
        var (picker, knob, _, _) = GroupKnob(n3, idx);
        if (_config == null || knob == null) return;
        AppGroupSync.Assign(_config, knob, group);
        if (GetSelectedTarget(picker) != "apps") picker.Pick("apps"); // also names the knob
        knob.Target = "apps";
        knob.DeviceId = "";
        AppGroupsEdited();
    }

    /// <summary>An app group changed: save and redraw every knob, as others may share it.</summary>
    private void AppGroupsEdited()
    {
        QueueSave();
        RefreshAppGroups();
    }

    /// <summary>Redraw everything that shows app groups. Also called when the Groups page edits one.</summary>
    public void RefreshAppGroups()
    {
        if (_config == null || _mixer == null) return;
        for (int i = 0; i < _appsListPanels.Length; i++)
            if (_appsListPanels[i] != null) RebuildAppToggles(i);
        for (int i = 0; i < _scAppsListPanels.Length; i++)
            if (_scAppsListPanels[i] != null) RebuildScAppToggles(i);
        if (_configLoaded) RefreshKnobStages();
    }

    // ── The list ──────────────────────────────────────────────────────

    private void ListAppRows(bool n3, int idx)
    {
        var rows = new List<AppRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(IEnumerable<string> apps, string section)
        {
            foreach (string app in apps)
                if (!string.IsNullOrWhiteSpace(app) && !AppPathPicker.SystemHosts.Contains(app) && seen.Add(app))
                    rows.Add(new AppRow(app.ToLowerInvariant(), section));
        }
        Add(_mixer?.GetRunningAudioApps() ?? new List<string>(), SectionPlaying);
        Add(OpenApps(), SectionOpen);
        var mine = GroupedApps(n3, idx);
        Add(mine, SectionClosed);
        if (_config != null) Add(_config.AppGroups.SelectMany(g => g.Apps), SectionClosed);
        Add(AppPickerDialog.InstalledSoundApps(), SectionClosed);

        string[] order = { SectionPlaying, SectionOpen, SectionClosed };
        _appRows = rows.OrderBy(r => Array.IndexOf(order, r.Section))
            .ThenBy(r => mine.Contains(r.App, StringComparer.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(r => AppPathPicker.NameFor(r.App), StringComparer.OrdinalIgnoreCase).ToList();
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

    private List<GridPicker.Choice> AppChoices(bool n3, int idx)
    {
        var mine = GroupedApps(n3, idx);
        // An app typed in by name wasn't there when the list opened
        var rows = _appRows.Concat(mine.Where(a => !_appRows.Any(r => r.App.Equals(a, StringComparison.OrdinalIgnoreCase))).Select(a => new AppRow(a, SectionClosed)));
        var list = rows.Select(r => new GridPicker.Choice(AppPathPicker.NameFor(r.App), UsedElsewhere(n3, idx, r.App) ?? r.Section switch
            {
                SectionPlaying => "Playing audio now",
                SectionOpen => "Open",
                _ => "Works when it's opened",
            }, r.App, r.Section, MaterialIconKind.Application, null, GetAppIcon(r.App), AppGroupColor,
            mine.Contains(r.App, StringComparer.OrdinalIgnoreCase), () => ToggleGroupApp(n3, idx, r.App), IsCheckbox: true)).ToList();
        list.Add(new GridPicker.Choice("Another app\u2026", "Find one on this PC", "browse other add", SectionClosed, MaterialIconKind.Plus, null, null, AppGroupColor, false, () =>
        {
            string? app = AppPickerDialog.PickProcessName(Window.GetWindow(this), GroupedApps(n3, idx));
            if (app != null && !GroupedApps(n3, idx).Contains(app, StringComparer.OrdinalIgnoreCase)) ToggleGroupApp(n3, idx, app);
        }, StaysOpen: true));
        return list;
    }

    /// <summary>"Also on Music" when another knob of this device turns the app too.</summary>
    private string? UsedElsewhere(bool n3, int idx, string app)
    {
        for (int i = 0; i < (n3 ? _scTargetPickers : _targetPickers).Length; i++)
        {
            if (i == idx) continue;
            if (GroupedApps(n3, i).Contains(app, StringComparer.OrdinalIgnoreCase)) return $"Also on {GroupKnob(n3, i).Ui.Name.Text}";
        }
        return null;
    }

    private GridPicker.Choice? TypedApp(bool n3, int idx, string text)
    {
        string app = text.Trim().ToLowerInvariant();
        if (app.EndsWith(".exe")) app = app[..^4];
        if (app.Length < 2 || AppChoices(n3, idx).Any(c => c.IsCheckbox && (c.Keywords == app || c.Title.Equals(app, StringComparison.OrdinalIgnoreCase)))) return null;
        return new GridPicker.Choice($"Add \u201C{app}\u201D", "Any app with this in its name", app, SectionClosed, MaterialIconKind.Plus, null, null, AppGroupColor, false,
            () => ToggleGroupApp(n3, idx, app), StaysOpen: true);
    }

    // ── Saved groups ──────────────────────────────────────────────────

    private AppGroupDef? CurrentGroup(bool n3, int idx)
    {
        var (picker, knob, _, _) = GroupKnob(n3, idx);
        return _config == null || GetSelectedTarget(picker) != "apps" ? null : AppGroupSync.Find(_config, knob?.AppGroup);
    }

    private string GroupRowState(bool n3, int idx) => _config == null ? "" :
        string.Join(",", _config.AppGroups.Select(g => $"{g.Name}:{string.Join(";", g.Apps)}")) + $"|{CurrentGroup(n3, idx)?.Name}|{SharedWith(n3, idx)}";

    /// <summary>The other knobs that change along, or null.</summary>
    private string? SharedWith(bool n3, int idx)
    {
        if (CurrentGroup(n3, idx) is not { } group) return null;
        var mine = GroupKnob(n3, idx).Knob;
        var names = AppGroupSync.Users(_config!, group).Where(k => k != mine).Select(k => string.IsNullOrWhiteSpace(k.Label) ? $"knob {k.Idx + 1}" : k.Label).Distinct().ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    /// <summary>The saved groups to switch to. Not there until the first group is made.</summary>
    private FrameworkElement? BuildGroupRow(bool n3, int idx)
    {
        if (_config == null || _config.AppGroups.Count == 0) return null;
        var current = CurrentGroup(n3, idx);
        var row = new WrapPanel { Margin = new Thickness(4, 0, 0, 2) };
        var label = UiKit.MutedText("Saved groups", 12);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(label);
        foreach (var g in _config.AppGroups.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            row.Children.Add(TargetGallery.BuildChip(g.Name, g == current, () => { if (g != current) SetKnobGroup(n3, idx, g); },
                g.Apps.Count == 0 ? "No apps in this group" : AppGroupText(g.Apps)));
        row.Children.Add(TargetGallery.BuildChip("+ New group", current == null, () => { if (current != null) SetKnobGroup(n3, idx, null); }, "Start with no apps. Your other groups stay as they are"));
        if (current != null)
        {
            row.Children.Add(UiKit.IconButton(MaterialIconKind.PencilOutline, $"Rename \u201C{current.Name}\u201D", _ =>
            {
                string? name = GroupNameDialog.Prompt(Window.GetWindow(this), "Rename app group", "The knobs that use it keep working.", current.Name,
                    _config.AppGroups.Where(g => g != current).Select(g => g.Name));
                if (string.IsNullOrWhiteSpace(name)) return;
                AppGroupSync.Rename(_config, current, name.Trim());
                AppGroupsEdited();
            }));
            row.Children.Add(UiKit.IconButton(MaterialIconKind.OpenInNew, "Open on the Groups page", _ => OnOpenAppGroup?.Invoke(n3, idx)));
        }
        if (SharedWith(n3, idx) is { } others)
        {
            var shared = UiKit.MutedText($"Shared with {others}, so changes apply there too", 12);
            shared.VerticalAlignment = VerticalAlignment.Center;
            shared.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(shared);
        }
        return row;
    }

    // ── In the panel ──────────────────────────────────────────────────

    /// <summary>The group's app icons and names, with a button to the list.</summary>
    private void ShowPanelApps(WrapPanel panel, bool n3, int idx, KnobConfig knob)
    {
        panel.Children.Clear();
        if (_config == null || _mixer == null) return;
        var linked = AppGroupSync.Find(_config, knob.AppGroup);
        if (linked != null && knob.Target == "apps") knob.Apps = new List<string>(linked.Apps); // always the group's own list

        var running = _mixer.GetRunningAudioApps();
        var host = new StackPanel();
        if (knob.Apps.Count > 0)
        {
            const int most = 7;
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (string app in knob.Apps.Take(most)) icons.Children.Add(StackIcon(app, running.Contains(app, StringComparer.OrdinalIgnoreCase), icons.Children.Count == 0));
            host.Children.Add(icons);
            var names = UiKit.MutedText(AppGroupText(knob.Apps), 12);
            names.TextWrapping = TextWrapping.Wrap;
            names.Margin = new Thickness(0, 0, 0, 8);
            host.Children.Add(names);
        }
        var choose = TargetGallery.BuildChip(knob.Apps.Count == 0 ? "Choose apps" : "Add or remove apps", true, () =>
        {
            SelectKnob(n3 ? _scStage : _tuStage, idx);
            RefreshTargets();
            Targets.OpenList("apps");
        });
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        host.Children.Add(choose);
        panel.Children.Add(host);
    }
}
