using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>Device groups: the cards, and the list of lights, fans and speakers to tick.</summary>
public partial class GroupsView
{
    /// <param name="Ids">A Govee light can be in a group by its IP or its cloud id. The first is used to add it.</param>
    private sealed record Device(string Type, string[] Ids, string Name, string Description);

    private static readonly string[] HaDomains = { "light", "group", "switch", "scene", "script", "input_boolean", "media_player" };

    // Listed once when the list opens, so nothing moves while ticking
    private List<Device> _devices = new();
    private readonly List<GroupDevice> _unticked = new(); // ticking one again brings back its settings
    private string? _haNote;

    private Border BuildDeviceGroupCard(DeviceGroup group)
    {
        int n = group.Devices.Count;
        string subtitle = n == 0 ? "No devices yet"
            : $"{n} device{(n == 1 ? "" : "s")} \u00B7 {string.Join(", ", group.Devices.Select(d => TypeName(d.Type)).Distinct())}";
        return BuildCard(group, MaterialIconKind.LightbulbGroup, group.Name, name => RenameGroup(group, name), subtitle, () => new List<GlassMenuItem>
        {
            new("Add or remove devices", MaterialIconKind.CheckboxMultipleMarkedOutline, () => Edit(group)),
            new("Rename", MaterialIconKind.PencilOutline, () =>
            {
                var name = GroupNameDialog.Prompt(Window.GetWindow(this), "Rename group",
                    "The knobs and buttons that use it keep working.", group.Name,
                    _config?.Groups.Select(x => x.Name) ?? Enumerable.Empty<string>(), "Save");
                if (!string.IsNullOrWhiteSpace(name)) RenameGroup(group, name.Trim());
            }),
            new("Color", MaterialIconKind.PaletteOutline, null, GroupColors.Select(c => new GlassMenuItem(c.Name, MaterialIconKind.Circle,
                () => SetColor(group, c.Hex), IsChecked: c.Hex.Equals(group.Color, StringComparison.OrdinalIgnoreCase))).ToList()),
            GlassMenuItem.Sep,
            new("Delete group", MaterialIconKind.DeleteOutline, () => DeleteGroup(group), IsDanger: true),
        }, group.Devices.Select(d => BuildMember(UiKit.Icon(TypeIcon(d.Type), 16, "TextSecBrush"), NameOf(d),
                d.Type == "ha" ? $"Home Assistant \u00B7 {HaActionLabel(d.Action)}" : TypeName(d.Type), there: true)),
            n == 0 ? "Choose devices" : "Add or remove devices", UsersOf(group), "Not on a knob or button yet. Choose it in the Mixer or on the Buttons page.");
    }

    private static string NameOf(GroupDevice device) => string.IsNullOrWhiteSpace(device.Name) ? device.DeviceId : device.Name;

    private void NewDeviceGroup()
    {
        if (_config == null) return;
        var name = GroupNameDialog.Prompt(Window.GetWindow(this), "New device group",
            "Dim or switch lights, fans and speakers together.", "",
            _config.Groups.Select(x => x.Name), "Create",
            new[] { "Room lights", "Desk", "Fans", "Speakers" }, MaterialIconKind.Plus);
        if (string.IsNullOrWhiteSpace(name)) return;
        var group = new DeviceGroup { Name = name.Trim(), Color = GroupColors[_config.Groups.Count % GroupColors.Length].Hex };
        _config.Groups.Add(group);
        SaveDeviceGroups();
        Edit(group);
    }

    private void DeleteGroup(DeviceGroup group)
    {
        int refs = UsersOf(group).Count;
        string msg = $"Delete \"{group.Name}\"? This can't be undone.";
        if (refs > 0)
            msg += $"\n\n{refs} knob{(refs == 1 ? " or button uses" : "s or buttons use")} this group and will stop working.";
        if (!GlassDialog.Confirm(msg, "Delete group", dangerYes: true, Window.GetWindow(this))) return;
        _config?.Groups.Remove(group);
        SaveDeviceGroups();
    }

    private void SetColor(DeviceGroup group, string hex)
    {
        group.Color = hex;
        SaveDeviceGroups();
        _list.Refresh();
    }

    // ── The list ─────────────────────────────────────────────────────

    private void ShowDeviceList(DeviceGroup group)
    {
        _unticked.Clear();
        ListDevices(group);
        _list.Show(new TileList.Source(
            Title: () => $"What is in {group.Name}?",
            Tiles: () => DeviceTiles(group),
            Header: () => BuildDeviceOptions(group),
            SearchHint: "Search devices"));
        if (_config!.HomeAssistant.Enabled && _ha != null && _ha.CachedEntities.Count == 0) _ = LoadHaEntities(group);
    }

    private async Task LoadHaEntities(DeviceGroup group)
    {
        _haNote = "Loading Home Assistant\u2026";
        _list.Refresh();
        var found = await _ha!.GetEntitiesAsync();
        if (_editing != group) return;
        ListDevices(group, found);
        _list.Refresh();
    }

    /// <summary>Everything that can be in a group, with what's in this one first.</summary>
    private void ListDevices(DeviceGroup group, List<HAEntity>? entities = null)
    {
        var config = _config!;
        var all = new List<Device>();

        if (config.Ambience.GoveeEnabled)
            foreach (var light in config.Ambience.GoveeDevices)
            {
                bool lan = !string.IsNullOrWhiteSpace(light.Ip);
                if (!lan && (string.IsNullOrWhiteSpace(light.DeviceId) || string.IsNullOrWhiteSpace(light.Sku))) continue;
                var ids = new[] { light.Ip, light.DeviceId }.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
                all.Add(new Device("govee", ids, string.IsNullOrWhiteSpace(light.Name) ? ids[0] : light.Name, lan ? light.Ip : "Through the Govee cloud"));
            }

        if (config.Corsair.Enabled && _corsairSync?.IsAvailable == true)
            all.AddRange(_corsairSync.Devices.Select(d => new Device("corsair", new[] { d.Id }, d.Name, d.Type)));

        try
        {
            using var audio = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach (var output in audio.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active))
                using (output) all.Add(new Device("audio_output", new[] { output.ID }, output.FriendlyName, "Speaker or headset"));
        }
        catch { } // no audio service

        _haNote = null;
        if (config.HomeAssistant.Enabled)
        {
            entities ??= _ha?.CachedEntities ?? new List<HAEntity>();
            all.AddRange(entities.OrderBy(e => Array.IndexOf(HaDomains, e.Domain) is var i && i >= 0 ? i : 99).ThenBy(e => e.FriendlyName)
                .Select(e => new Device("ha", new[] { e.EntityId }, e.FriendlyName, HaKind(e.Domain))));
            if (entities.Count == 0) _haNote = "Nothing found in Home Assistant. Check the connection in Settings.";
        }

        // Still in the group, but switched off or not connected now
        all.AddRange(group.Devices.Where(d => !all.Any(a => Is(d, a))).Select(d => new Device(d.Type, new[] { d.DeviceId }, NameOf(d), "Not found right now")));

        string[] order = { "govee", "corsair", "audio_output", "ha" };
        _devices = all.OrderBy(d => Array.IndexOf(order, d.Type)).ThenBy(d => group.Devices.Any(m => Is(m, d)) ? 0 : 1).ToList();
    }

    private static bool Is(GroupDevice member, Device device) => member.Type == device.Type && device.Ids.Contains(member.DeviceId);

    private List<GridPicker.Choice> DeviceTiles(DeviceGroup group) => _devices.Select(d => new GridPicker.Choice(d.Name, d.Description, string.Join(" ", d.Ids),
        TypeName(d.Type), TypeIcon(d.Type), null, null, TypeColor(d.Type), group.Devices.Any(m => Is(m, d)), () => ToggleDevice(group, d), IsCheckbox: true)).ToList();

    private void ToggleDevice(DeviceGroup group, Device device)
    {
        if (group.Devices.Any(m => Is(m, device)))
        {
            _unticked.AddRange(group.Devices.Where(m => Is(m, device)));
            group.Devices.RemoveAll(m => Is(m, device));
        }
        else group.Devices.Add(_unticked.LastOrDefault(m => Is(m, device)) ?? new GroupDevice { Type = device.Type, DeviceId = device.Ids[0], Name = device.Name });
        SaveDeviceGroups();
    }

    /// <summary>Above the tiles: the group's color, and what a button does to Home Assistant devices.</summary>
    private FrameworkElement BuildDeviceOptions(DeviceGroup group)
    {
        var rows = new StackPanel { Margin = new Thickness(4, 0, 0, 6) };
        var colors = new WrapPanel();
        colors.Children.Add(OptionLabel("Color"));
        foreach (var (name, hex) in GroupColors)
        {
            bool on = hex.Equals(group.Color, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 7, 2), Cursor = Cursors.Hand, ToolTip = name,
                Background = new SolidColorBrush(ParseColor(hex)), BorderThickness = new Thickness(on ? 2.5 : 0),
            };
            dot.SetResourceReference(Border.BorderBrushProperty, "TextPrimaryBrush");
            dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                SetColor(group, hex);
            };
            colors.Children.Add(dot);
        }
        rows.Children.Add(colors);

        foreach (var device in group.Devices.Where(d => d.Type == "ha"))
        {
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), ToolTip = "When a button switches this group" };
            row.Children.Add(OptionLabel($"A button press on {NameOf(device)}"));
            foreach (string action in new[] { "toggle", "on", "off" })
                row.Children.Add(TargetGallery.BuildChip(HaActionLabel(action), (device.Action ?? "toggle") == action, () =>
                {
                    device.Action = action;
                    SaveDeviceGroups();
                    _list.Refresh();
                }));
            rows.Children.Add(row);
        }

        string? note = _haNote ?? (_devices.All(d => d.Type == "audio_output")
            ? "Only speakers so far. Set up Govee, Corsair or Home Assistant in Settings to add lights and fans." : null);
        if (note != null)
        {
            var text = UiKit.MutedText(note, 12);
            text.Margin = new Thickness(0, 6, 0, 0);
            text.TextWrapping = TextWrapping.Wrap;
            rows.Children.Add(text);
        }
        return rows;
    }

    private static TextBlock OptionLabel(string text)
    {
        var label = UiKit.MutedText(text, 12);
        label.Margin = new Thickness(0, 0, 10, 0);
        return label;
    }

    // ── Names ────────────────────────────────────────────────────────

    private static string HaActionLabel(string? action) => action switch
    {
        "on" => "Turn on",
        "off" => "Turn off",
        _ => "Toggle",
    };

    private static string HaKind(string domain) => domain switch
    {
        "input_boolean" => "Helper switch",
        "media_player" => "Speaker or TV",
        "" => "Home Assistant",
        _ => char.ToUpperInvariant(domain[0]) + domain[1..].Replace('_', ' '),
    };

    private static string TypeName(string type) => type switch
    {
        "govee" => "Govee",
        "corsair" => "Corsair iCUE",
        "ha" => "Home Assistant",
        "audio_output" => "Audio outputs",
        _ => type,
    };

    private static MaterialIconKind TypeIcon(string type) => type switch
    {
        "govee" => MaterialIconKind.LightbulbOutline,
        "corsair" => MaterialIconKind.Fan,
        "ha" => MaterialIconKind.HomeAssistant,
        "audio_output" => MaterialIconKind.Speaker,
        _ => MaterialIconKind.Devices,
    };

    // The same colors as these things have in the Mixer
    private static Color TypeColor(string type) => type switch
    {
        "govee" => Color.FromRgb(0xFF, 0x70, 0x43),
        "corsair" => Color.FromRgb(0xFF, 0xD7, 0x40),
        "ha" => Color.FromRgb(0x26, 0xC6, 0xDA),
        _ => Color.FromRgb(0xAB, 0x47, 0xBC),
    };
}
