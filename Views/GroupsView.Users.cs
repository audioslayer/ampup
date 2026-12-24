using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Models;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>Which knobs and buttons use a group.</summary>
public partial class GroupsView
{
    // How App.xaml.cs numbers the N3's parts
    private const int N3KeyBase = 100, N3SideBase = 10000, N3PressBase = 10003;

    /// <param name="Open">Shows it on its own page, or null.</param>
    private sealed record GroupUser(string Label, bool IsKnob, Action? Open);

    /// <summary>All knobs with where they are, e.g. "in Gaming" for an N3 knob that changes per Space.</summary>
    private IEnumerable<(KnobConfig Knob, bool N3, string Where)> AllKnobs()
    {
        if (_config == null) yield break;
        foreach (var k in _config.Knobs) yield return (k, false, "");
        foreach (var k in _config.N3.Knobs) yield return (k, true, "");
        foreach (var c in _config.N3.EncoderContexts) foreach (var k in c.Knobs) yield return (k, true, $" in Home{Page(c)}");
        foreach (var f in _config.N3.Folders) foreach (var c in f.EncoderContexts) foreach (var k in c.Knobs) yield return (k, true, $" in {f.Name}{Page(c)}");
        static string Page(N3EncoderContextConfig c) => c.Page < 0 ? "" : $", page {c.Page + 1}";
    }

    private IEnumerable<(ButtonConfig Button, bool N3, ButtonFolderConfig? Space)> AllButtons()
    {
        if (_config == null) yield break;
        foreach (var b in _config.Buttons) yield return (b, false, null);
        foreach (var b in _config.N3.Buttons) yield return (b, true, null);
        foreach (var f in _config.N3.Folders) foreach (var b in f.Buttons) yield return (b, true, f);
    }

    private List<GroupUser> UsersOf(DeviceGroup group)
    {
        string target = $"group:{group.Name}";
        return AllKnobs().Where(k => k.Knob.Target == target).Select(KnobUser)
            .Concat(ButtonUsers((action, path, _) => action == "group_toggle" && path == group.Name)).DistinctBy(u => u.Label).ToList();
    }

    private List<GroupUser> UsersOf(AppGroupDef group)
    {
        bool Uses(KnobConfig k) => k.Target == "apps" && k.AppGroup.Equals(group.Name, StringComparison.OrdinalIgnoreCase);
        // These buttons work on the app group of a Turn Up knob
        var linked = _config!.Knobs.Where(Uses).Select(k => k.Idx).ToHashSet();
        return AllKnobs().Where(k => Uses(k.Knob)).OrderBy(k => k.N3).Select(KnobUser)
            .Concat(ButtonUsers((action, _, knob) => action is "mute_app_group" or "add_active_app_to_group" && linked.Contains(knob))).DistinctBy(u => u.Label).ToList();
    }

    private GroupUser KnobUser((KnobConfig Knob, bool N3, string Where) k)
    {
        string name = (k.N3 ? "N3 knob " : "Knob ") + (k.Knob.Idx + 1) + k.Where;
        if (!string.IsNullOrWhiteSpace(k.Knob.Label)) name += $" \u00B7 {k.Knob.Label}";
        return new GroupUser(name, true, () => OnOpenInMixer?.Invoke(k.N3, k.Knob.Idx));
    }

    /// <param name="uses">Action, path and linked knob of a gesture.</param>
    private IEnumerable<GroupUser> ButtonUsers(Func<string, string, int, bool> uses)
    {
        foreach (var (b, n3, space) in AllButtons())
        {
            var gestures = new List<string>();
            if (uses(b.Action, b.Path, b.LinkedKnobIdx)) gestures.Add("");
            if (uses(b.DoublePressAction, b.DoublePressPath, b.DoublePressLinkedKnobIdx)) gestures.Add("double press");
            if (uses(b.HoldAction, b.HoldPath, b.HoldLinkedKnobIdx)) gestures.Add("hold");
            foreach (string gesture in gestures)
                yield return new GroupUser(ButtonName(b, n3, space) + (gesture.Length > 0 ? $" ({gesture})" : ""), false,
                    space == null && OnOpenButton != null ? () => OnOpenButton(n3, b.Idx) : null);
        }
    }

    private string ButtonName(ButtonConfig b, bool n3, ButtonFolderConfig? space)
    {
        string name;
        if (!n3) name = $"Button {b.Idx + 1}";
        else if (b.Idx >= N3PressBase) name = $"N3 knob {b.Idx - N3PressBase + 1} press";
        else if (b.Idx >= N3SideBase) name = $"N3 side button {b.Idx - N3SideBase + 1}";
        else
        {
            int page = (b.Idx - N3KeyBase) / 6;
            name = $"N3 key {(b.Idx - N3KeyBase) % 6 + 1}";
            if (space != null) name += $" in {space.Name}";
            if (page > 0) name += $", page {page + 1}";
        }
        string? label = n3 && b.Idx < N3SideBase
            ? (space?.DisplayKeys ?? _config!.N3.DisplayKeys).FirstOrDefault(k => k.Idx == b.Idx)?.Title : b.Label;
        return string.IsNullOrWhiteSpace(label) ? name : $"{name} \u00B7 {label.Trim()}";
    }

    private static Border BuildUserPill(GroupUser user)
    {
        var icon = UiKit.Icon(user.IsKnob ? MaterialIconKind.Knob : MaterialIconKind.GestureTapButton, 13, "TextSecBrush");
        icon.Margin = new Thickness(0, 0, 5, 0);
        var text = new TextBlock { Text = user.Label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        var pill = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8, 2, 9, 3), Margin = new Thickness(0, 0, 6, 4), Child = row };
        pill.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        if (user.Open == null) return pill;

        pill.Cursor = Cursors.Hand;
        pill.Background = Brushes.Transparent;
        pill.ToolTip = user.IsKnob ? "Open in the Mixer" : "Open on the Buttons page";
        pill.MouseEnter += (_, _) =>
        {
            pill.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xCC));
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        };
        pill.MouseLeave += (_, _) =>
        {
            pill.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        };
        pill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            user.Open();
        };
        return pill;
    }

    /// <summary>
    /// Renames a group and rewrites every reference to it (knob targets "group:&lt;name&gt;" and
    /// group_toggle button paths) so existing bindings keep working.
    /// </summary>
    private void RenameGroup(DeviceGroup group, string newName)
    {
        if (_config == null || newName == group.Name) return;
        var oldName = group.Name;
        if (_config.Groups.Any(g => g != group && g.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)))
        {
            GlassDialog.ShowWarning($"A group named \"{newName}\" already exists.", "Rename group", Window.GetWindow(this));
            RebuildGroupPanel();
            return;
        }
        group.Name = newName;

        string oldTarget = $"group:{oldName}", newTarget = $"group:{newName}";
        foreach (var (k, _, _) in AllKnobs())
            if (k.Target == oldTarget) k.Target = newTarget;
        foreach (var (b, _, _) in AllButtons())
        {
            if (b.Action == "group_toggle" && b.Path == oldName) b.Path = newName;
            if (b.DoublePressAction == "group_toggle" && b.DoublePressPath == oldName) b.DoublePressPath = newName;
            if (b.HoldAction == "group_toggle" && b.HoldPath == oldName) b.HoldPath = newName;
        }
        SaveDeviceGroups();
        _list.Refresh();
    }
}
