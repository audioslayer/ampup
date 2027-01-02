using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>The Devices tab: a card per light with its live colors, and what the Turn Up does in the room.</summary>
public partial class RoomView
{
    private static readonly Color OnlineColor = Color.FromRgb(0x00, 0xDD, 0x77), OfflineColor = Color.FromRgb(0xFF, 0x44, 0x44);
    private static readonly Color GoveeColor = Color.FromRgb(0x26, 0xC6, 0xDA), CorsairColor = Color.FromRgb(0xFF, 0xCA, 0x28), TurnUpColor = Color.FromRgb(0x69, 0xF0, 0xAE);
    private static readonly Color HaLightCardColor = Color.FromRgb(0x82, 0xCF, 0xFF);

    private readonly Dictionary<HALightConfig, CheckBox> _haPowerControls = new();
    private readonly Dictionary<HALightConfig, Ellipse> _haStatusDots = new();
    private readonly Dictionary<string, DateTime> _haManualControlAt = new(StringComparer.OrdinalIgnoreCase);
    private bool _haStateRefreshInProgress;

    private static string GoveeName(GoveeDeviceConfig dev)
        => !string.IsNullOrWhiteSpace(dev.Name) ? dev.Name : !string.IsNullOrWhiteSpace(dev.Ip) ? dev.Ip : dev.DeviceId;

    private static string HaName(HALightConfig light) => string.IsNullOrWhiteSpace(light.Name) ? light.EntityId : light.Name;

    private void BuildDevicesTab(StackPanel stack)
    {
        if (_config == null) return;
        _stageLights = FindStageLights();
        HookLiveColors(stack);

        void Section(string title, string count, FrameworkElement? action, FrameworkElement? content)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            var header = UiKit.SectionHeader(title, count);
            head.Children.Add(header);
            if (action != null)
            {
                action.VerticalAlignment = VerticalAlignment.Center;
                action.Margin = new Thickness(12, 6, 0, 4);
                header.VerticalAlignment = VerticalAlignment.Center;
                header.Margin = new Thickness(header.Margin.Left, 6, header.Margin.Right, 4);
                head.Children.Add(action);
            }
            stack.Children.Add(head);
            if (content != null) stack.Children.Add(content);
        }
        static FlowColumns Cards(IEnumerable<StageLight> lights)
        {
            var flow = new FlowColumns { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var light in lights) flow.Children.Add(light.Settings(light.Picture));
            return flow;
        }
        static string Count(int n, string one) => n == 0 ? "" : n == 1 ? $"1 {one}" : $"{n} {one}s";

        var govee = _stageLights.Where(l => l.Group == LightGroup.Govee).ToList();
        if (_config.Ambience.GoveeEnabled)
            Section("Govee", Count(govee.Count, "light"), null, govee.Count > 0 ? Cards(govee)
                : UiKit.EmptyState(MaterialIconKind.LightbulbGroupOutline, "No Govee lights yet", "Scan for them in Settings > Integrations > Govee.",
                    UiKit.LinkRow(MaterialIconKind.CogOutline, "Open Govee settings", true, () => OpenIntegrations("govee"))));

        if (_config.Corsair.Enabled)
        {
            var corsair = _stageLights.Where(l => l.Group == LightGroup.Corsair).ToList();
            bool ready = _corsairSync?.IsAvailable == true;
            Section("Corsair iCUE", Count(corsair.Count, "device"), null, corsair.Count > 0 ? new FlowColumns { MaxColumnWidth = double.PositiveInfinity, MaxColumns = 1, Margin = new Thickness(0, 0, 0, 6), Children = { BuildCorsairCard(corsair) } }
                : UiKit.EmptyState(MaterialIconKind.Keyboard, ready ? "No Corsair devices found" : "Waiting for iCUE",
                    ready ? "Check that iCUE sees them, then come back to this tab." : "Make sure iCUE is running, then come back to this tab."));
        }

        if (_config.Logitech.Enabled)
        {
            var logitech = _stageLights.Where(l => l.Group == LightGroup.Logitech).ToList();
            Section("Logitech", Count(logitech.Count, "device"), null, logitech.Count > 0 ? Cards(logitech)
                : UiKit.EmptyState(MaterialIconKind.Mouse, "No Logitech lights found yet", "Move or switch on the device to wake it. It shows up here within a few seconds.",
                    UiKit.LinkRow(MaterialIconKind.CogOutline, "Open Logitech settings", true, () => OpenIntegrations("logitech"))));
        }

        if (_config.Fiio.Enabled)
        {
            var fiio = _stageLights.Where(l => l.Group == LightGroup.Fiio).ToList();
            Section("FiiO", Count(fiio.Count, "device"), null, fiio.Count > 0 ? Cards(fiio)
                : UiKit.EmptyState(MaterialIconKind.Amplifier, "Looking for your K13 R2R", "Switch it on, and turn on Bluetooth on this PC.",
                    UiKit.LinkRow(MaterialIconKind.CogOutline, "Open FiiO settings", true, () => OpenIntegrations("fiio"))));
        }

        if (_config.PcLights.Enabled)
        {
            var pc = _stageLights.Where(l => l.Group == LightGroup.PcLights).ToList();
            bool looking = App.PcLights?.State == Services.PcLightsState.Starting;
            Section("RAM and motherboard", Count(pc.Count, "device"), null, pc.Count > 0 ? Cards(pc)
                : UiKit.EmptyState(MaterialIconKind.Memory, looking ? "Looking for lights" : "No lights here right now", looking ? "This takes a few seconds." : "See in Settings what's missing.",
                    UiKit.LinkRow(MaterialIconKind.CogOutline, "Open the settings", true, () => OpenIntegrations("pclights"))));
        }

        // The slot below the header also says when Home Assistant isn't connected
        var haNote = new StackPanel();
        var add = ButtonsView.BuildV2BarButton(MaterialIconKind.Plus, "Add lights", filled: false, () => OpenHaLightPicker(haNote), out _);
        add.ToolTip = "Pick lights from Home Assistant to use in room effects";
        var ha = _stageLights.Where(l => l.Group == LightGroup.HomeAssistant).ToList();
        if (ha.Count == 0)
            haNote.Children.Add(UiKit.EmptyState(MaterialIconKind.HomeAssistant, "No Home Assistant lights yet", "Any color light in Home Assistant can join your room effects."));
        Section("Home Assistant", Count(ha.Count, "light"), add, ha.Count > 0 ? Cards(ha) : null);
        stack.Children.Add(haNote);

        Section("Turn Up", "", null, BuildTurnUpTiles(3));
    }

    // ── Cards ─────────────────────────────────────────────────────────

    /// <summary>
    /// Card for one light: its picture (or an icon in the panel, where the stage shows the picture),
    /// name, details and power on top, the rest below.
    /// </summary>
    private static Border BuildLightCard(FrameworkElement lead, string name, string details, FrameworkElement? controls, params UIElement[] body)
    {
        var title = new TextBlock { Text = name, ToolTip = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var detail = new TextBlock { Text = details, ToolTip = details, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        text.Children.Add(title);
        text.Children.Add(detail);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(lead, Dock.Left);
        head.Children.Add(lead);
        if (controls != null)
        {
            controls.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(controls, Dock.Right);
            head.Children.Add(controls);
        }
        head.Children.Add(text);
        var stack = new StackPanel();
        stack.Children.Add(head);
        foreach (var part in body) stack.Children.Add(part);
        var card = MakeCard(stack, 12);
        card.CornerRadius = new CornerRadius(14);
        return card;
    }

    private static FrameworkElement CardLead(RoomDevicePicture? picture, Color color, MaterialIconKind icon)
    {
        if (picture == null) return UiKit.IconTile(color, icon);
        picture.Width = 92;
        picture.Height = 69;
        return picture;
    }

    private static Ellipse StatusDot(string tooltip)
    {
        var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = tooltip };
        dot.SetResourceReference(Shape.FillProperty, "TextDimBrush");
        return dot;
    }

    /// <summary>Switch for a (never shown) CheckBox, which is what knob updates and power polling write to.</summary>
    private static Border ModelSwitch(CheckBox model, string tooltip)
    {
        var sw = UiKit.Switch(model.IsChecked == true, on => model.IsChecked = on, out var show, tooltip);
        model.Checked += (_, _) => show(true);
        model.Unchecked += (_, _) => show(false);
        return sw;
    }

    private static FrameworkElement SettingLine(string name, string? help, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), MinHeight = 24 };
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var label = new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(label);
        if (help != null) left.Children.Add(UiKit.HelpTip(help, name));
        row.Children.Add(left);
        return row;
    }

    private static DockPanel SliderLine(string name, StyledSlider slider, TextBlock value, Color? color = null)
    {
        var label = new TextBlock { Text = name, FontSize = 12, Width = 72, VerticalAlignment = VerticalAlignment.Center };
        if (color is { } c) label.Foreground = new SolidColorBrush(c);
        else label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var row = new DockPanel();
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(label);
        row.Children.Add(value);
        row.Children.Add(slider);
        return row;
    }

    private Border BuildGoveeCard(GoveeDeviceConfig dev, RoomDevicePicture? picture)
    {
        bool hasLan = !string.IsNullOrWhiteSpace(dev.Ip);
        string name = GoveeName(dev);
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(dev.Sku))
        {
            var product = AmbienceSync.GetProductName(dev.Sku);
            if (!string.IsNullOrWhiteSpace(product) && product != dev.Sku && product != name) details.Add(product);
        }
        int segments = AmbienceSync.GetSegmentCount(dev);
        if (segments > 1) details.Add($"{segments} sections");
        // Last, as a narrow card cuts it off; the status dot tells about the network
        if (!string.IsNullOrWhiteSpace(dev.Sku)) details.Add(dev.Sku);
        if (details.Count == 0) details.Add(hasLan ? dev.Ip : "Cloud only");

        var power = new CheckBox { IsChecked = dev.PoweredOn };
        async void SetPower(bool on)
        {
            if (_loading || _config == null) return;
            await SetGoveePowerAsync(dev, on);
        }
        power.Checked += (_, _) => SetPower(true);
        power.Unchecked += (_, _) => SetPower(false);
        _goveePowerControls[dev] = power;

        var dot = StatusDot(hasLan ? $"Checking {dev.Ip}…" : "Controlled through the Govee cloud, so its status isn't checked");
        if (hasLan) _ = ProbeGoveeAsync(dev.Ip, dot);
        else dot.Fill = new SolidColorBrush(Color.FromRgb(0x42, 0xA5, 0xF5));

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(dot);
        controls.Children.Add(ModelSwitch(power, "Turn the light on or off"));

        var body = new List<UIElement>();
        if (hasLan) // brightness over the cloud API isn't viable (100 requests a minute for everything)
        {
            var slider = MakeSlider(0, 100, dev.BrightnessScale);
            var value = MakeValueText($"{(int)slider.Value}%");
            slider.ValueChanged += (_, _) =>
            {
                int pct = (int)slider.Value;
                value.Text = $"{pct}%";
                if (_loading) return;
                MarkGoveeManualControl(dev);
                dev.BrightnessScale = pct;
                RefreshStageLights();
                QueueSave();
                if (AmbienceSync.GetSegmentCount(dev) > 0 && dev.UseSegmentProtocol && dev.SyncWithAmpUp) AmbienceSync.ResumeSync(dev.Ip);
                else
                {
                    AmbienceSync.PauseSync(dev.Ip, 2);
                    _ = AmbienceSync.SendBrightnessAsync(dev.Ip, pct);
                }
            };
            _goveeBrightnessControls[dev] = (slider, value);
            _deviceControls[dev.Ip] = (power, slider);
            body.Add(SliderLine("Brightness", slider, value));
        }
        body.Add(SettingLine("Sync with Amp Up", "When off, room effects and Screen Sync leave this light alone.", UiKit.Switch(dev.SyncWithAmpUp, on =>
        {
            if (_loading || _config == null) return;
            dev.SyncWithAmpUp = on;
            RefreshStageLights();
            QueueSave();
        }, out _)));
        body.Add(BuildWhiteBalance(dev.WhiteBalanceR, dev.WhiteBalanceG, dev.WhiteBalanceB, v => dev.WhiteBalanceR = v, v => dev.WhiteBalanceG = v, v => dev.WhiteBalanceB = v,
            () => ConfirmRemove(name, () => RemoveGoveeDevice(dev))));

        return BuildLightCard(CardLead(picture, GoveeColor, segments > 1 ? MaterialIconKind.LedStripVariant : MaterialIconKind.LightbulbOutline),
            name, string.Join("  ·  ", details), controls, body.ToArray());
    }

    /// <summary>Asks the light whether it's there. Only looks, changes nothing.</summary>
    private static async Task ProbeGoveeAsync(string ip, Ellipse dot)
    {
        bool online, allowed = true;
        try
        {
            online = await Task.Run(async () => await AmbienceSync.GetDeviceStatusAsync(ip)) != null;
            if (!online) allowed = await Task.Run(() => AmbienceSync.CanHearLights);
        }
        catch { online = false; }
        _ = dot.Dispatcher.BeginInvoke(() =>
        {
            if (!allowed) // stays grey
            {
                dot.ToolTip = "Status unknown: Windows Firewall doesn't let Amp Up hear your lights. They still work.";
                return;
            }
            dot.Fill = new SolidColorBrush(online ? OnlineColor : OfflineColor);
            dot.ToolTip = online ? $"Online at {ip}" : $"Not responding at {ip}";
        });
    }

    private async Task SetGoveePowerAsync(GoveeDeviceConfig dev, bool on)
    {
        dev.PoweredOn = on;
        // The switch on its card, when the power button on the stage was used
        if (_goveePowerControls.TryGetValue(dev, out var power) && power.IsChecked != on)
        {
            bool wasLoading = _loading;
            _loading = true;
            power.IsChecked = on;
            _loading = wasLoading;
        }
        RefreshStageLights();
        await SendGoveePowerCommandAsync(dev, on);
        if (on) await Task.Delay(150);
        QueueSave();
    }

    /// <summary>
    /// Hides a Govee light and remembers its ID in HiddenGoveeDeviceIds, so later scans in
    /// Settings don't add it again.
    /// </summary>
    private void RemoveGoveeDevice(GoveeDeviceConfig dev)
    {
        if (_config == null) return;
        // Both ids, so it can't come back by either. No blanks: they would hide everything without an id.
        var hidden = _config.Ambience.HiddenGoveeDeviceIds;
        foreach (var id in new[] { dev.DeviceId, dev.Ip })
            if (!string.IsNullOrWhiteSpace(id) && !hidden.Contains(id)) hidden.Add(id);
        _config.Ambience.GoveeDevices.Remove(dev);
        QueueSave();
        _stage?.Close();
        RebuildRoomTabContent();
    }

    /// <summary>All Corsair devices; iCUE has one brightness for them.</summary>
    private Border BuildCorsairCard(IReadOnlyList<StageLight>? lights)
    {
        var slider = MakeSlider(1, 100, _config!.Corsair.LightBrightness);
        var value = MakeValueText($"{(int)slider.Value}%");
        slider.ValueChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            _config.Corsair.LightBrightness = (int)slider.Value;
            value.Text = $"{(int)slider.Value}%";
            RefreshStageLights();
            QueueSave();
        };

        var body = new List<UIElement>();
        if (lights != null)
        {
            var devices = _corsairSync!.Devices;
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            for (int i = 0; i < lights.Count; i++)
            {
                lights[i].Picture.Width = 112;
                lights[i].Picture.Height = 84;
                var name = new TextBlock { Text = lights[i].Name, ToolTip = lights[i].Name, FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                var leds = UiKit.MutedText(i < devices.Count ? $"{devices[i].LedCount} LEDs" : "");
                leds.Margin = new Thickness(0);
                leds.HorizontalAlignment = HorizontalAlignment.Center;
                var cell = new StackPanel { Width = 138, Margin = new Thickness(0, 4, 0, 0) };
                cell.Children.Add(lights[i].Picture);
                cell.Children.Add(name);
                cell.Children.Add(leds);
                row.Children.Add(cell);
            }
            body.Add(row);
        }
        var brightness = SliderLine("Brightness", slider, value);
        brightness.MaxWidth = 620;
        var line = new Grid(); // MaxWidth centers a stretched row; keep it at the left
        line.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 620 });
        line.Children.Add(brightness);
        body.Add(line);
        return BuildLightCard(UiKit.IconTile(CorsairColor, MaterialIconKind.Keyboard), "Corsair iCUE", "Brightness is shared by all Corsair devices", null, body.ToArray());
    }

    // ── Turn Up ───────────────────────────────────────────────────────

    /// <summary>What the knob lights pick up from the room.</summary>
    private FrameworkElement BuildTurnUpTiles(int columns)
    {
        var ambience = _config!.Ambience;
        var tiles = new FlowColumns { MinColumnWidth = 300, MaxColumnWidth = 560, MaxColumns = columns, Gap = 8 };
        tiles.Children.Add(BuildSwitchTile(MaterialIconKind.MonitorShimmer, Color.FromRgb(0x44, 0x8A, 0xFF), "Sync Screen to Knobs",
            "Knob lights show screen colors while Screen Sync is on", ambience.ScreenSync.SyncToTurnUp, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.ScreenSync.SyncToTurnUp = on;
                QueueSave();
            }, out _, wrap: true));

        // Mirroring replaces the knob effects and pulsing keeps them, so only one can be on
        Action<bool>? showMirror = null, showPulse = null;
        tiles.Children.Add(BuildSwitchTile(MaterialIconKind.Mirror, TurnUpColor, "Mirror Room to Knobs",
            "Knob lights follow the room effect and VU Fill", ambience.SyncRoomToTurnUp, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.SyncRoomToTurnUp = on;
                if (on)
                {
                    _config.Ambience.PulseTurnUpToMusic = false;
                    showPulse?.Invoke(false);
                }
                else App.Rgb?.SetScreenSyncColors(null);
                RefreshStageLights();
                QueueSave();
            }, out showMirror, wrap: true));
        tiles.Children.Add(BuildSwitchTile(MaterialIconKind.Pulse, MusicColor, "Pulse Knobs to Music",
            "Knobs keep their effects and pulse with Music Reactive and VU Fill", ambience.PulseTurnUpToMusic, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.PulseTurnUpToMusic = on;
                if (on && _config.Ambience.SyncRoomToTurnUp)
                {
                    _config.Ambience.SyncRoomToTurnUp = false;
                    App.Rgb?.SetScreenSyncColors(null);
                    showMirror?.Invoke(false);
                }
                RefreshStageLights();
                QueueSave();
            }, out showPulse, wrap: true));
        return tiles;
    }

    // ── Home Assistant lights ─────────────────────────────────────────

    /// <summary>True when the entity is a Room > Devices HA light (so the legacy layout path skips it).</summary>
    private static bool IsRoomDevicesHaLight(AppConfig config, string entityId)
    {
        var lights = config.Ambience.HomeAssistantLights;
        if (lights == null) return false;
        foreach (var light in lights)
            if (light.Enabled && string.Equals(light.EntityId, entityId, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private void OpenHaLightPicker(StackPanel note)
    {
        if (_config == null) return;
        var ha = _ha;
        if (!_config.HomeAssistant.Enabled || ha == null)
        {
            note.Children.Clear();
            note.Children.Add(UiKit.EmptyState(MaterialIconKind.HomeAssistant, "Home Assistant isn't connected",
                "Connect it in Settings > Integrations > Home Assistant, then come back here to add lights.",
                UiKit.LinkRow(MaterialIconKind.CogOutline, "Open Home Assistant settings", true, () => OpenIntegrations("homeassistant"))));
            return;
        }

        var existing = (_config.Ambience.HomeAssistantLights ?? new List<HALightConfig>()).Select(l => l.EntityId);
        var picked = HALightPickerDialog.Prompt(Window.GetWindow(this), ha, existing);
        if (picked == null || picked.Count == 0) return;
        AddHaLights(picked.Select(l => new HAEntity { EntityId = l.EntityId, FriendlyName = l.FriendlyName }).ToList());
    }

    private void AddHaLights(List<HAEntity> picked)
    {
        if (_config == null) return;
        // Copy-on-write: the room frame / Screen Sync threads enumerate this list.
        var updated = new List<HALightConfig>(_config.Ambience.HomeAssistantLights ?? new List<HALightConfig>());
        foreach (var entity in picked)
        {
            if (updated.Any(l => string.Equals(l.EntityId, entity.EntityId, StringComparison.OrdinalIgnoreCase)))
                continue;
            updated.Add(new HALightConfig
            {
                EntityId = entity.EntityId,
                Name = string.IsNullOrWhiteSpace(entity.FriendlyName) ? entity.EntityId : entity.FriendlyName,
            });
        }
        _config.Ambience.HomeAssistantLights = updated;
        QueueSave();
        RebuildRoomTabContent();
        _ = RefreshHaLightStatesAsync();
    }

    private void RemoveHaLight(HALightConfig light)
    {
        if (_config == null) return;
        var updated = new List<HALightConfig>(_config.Ambience.HomeAssistantLights ?? new List<HALightConfig>());
        updated.Remove(light);
        _config.Ambience.HomeAssistantLights = updated;
        App.HaLights?.Invalidate(light.EntityId);
        QueueSave();
        RebuildRoomTabContent();
    }

    private Border BuildHaLightCard(HALightConfig light, RoomDevicePicture? picture)
    {
        var power = new CheckBox { IsChecked = light.PoweredOn };
        async void SetPower(bool on)
        {
            if (_loading || _config == null) return;
            await SetHaLightPowerAsync(light, on);
        }
        power.Checked += (_, _) => SetPower(true);
        power.Unchecked += (_, _) => SetPower(false);
        _haPowerControls[light] = power;
        var dot = _haStatusDots[light] = StatusDot("Checking Home Assistant…");

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(dot);
        controls.Children.Add(ModelSwitch(power, "Turn the light on or off"));

        // Scales the colors AmpUp sends. With no room effect running it also sets the light's
        // brightness in Home Assistant (debounced).
        var slider = MakeSlider(1, 100, light.BrightnessScale);
        var value = MakeValueText($"{(int)slider.Value}%");
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            var ha = _ha;
            if (ha == null || _config?.HomeAssistant.Enabled != true || !light.PoweredOn) return;
            if (_roomRgb != null && light.SyncWithAmpUp) return; // the effect applies the new scale itself
            MarkHaManualControl(light.EntityId);
            _ = ha.SetLightBrightnessAsync(light.EntityId, light.BrightnessScale / 100f);
        };
        slider.ValueChanged += (_, _) =>
        {
            int pct = (int)slider.Value;
            value.Text = $"{pct}%";
            if (_loading) return;
            light.BrightnessScale = pct;
            RefreshStageLights();
            QueueSave();
            debounce.Stop();
            debounce.Start();
        };

        var sync = UiKit.Switch(light.SyncWithAmpUp, on =>
        {
            if (_loading || _config == null) return;
            light.SyncWithAmpUp = on;
            if (on) App.HaLights?.Invalidate(light.EntityId);
            RefreshStageLights();
            QueueSave();
        }, out _);
        var screen = UiKit.Switch(light.ScreenSync, on =>
        {
            if (_loading || _config == null) return;
            light.ScreenSync = on;
            if (on) App.HaLights?.Invalidate(light.EntityId);
            QueueSave();
        }, out _);

        return BuildLightCard(CardLead(picture, HaLightCardColor, MaterialIconKind.HomeAssistant), HaName(light), light.EntityId, controls,
            SliderLine("Brightness", slider, value),
            SettingLine("Sync with Amp Up", "Room effects, Music Reactive and VU Fill drive this light. Home Assistant updates a few times per second, "
                + "so still colors and slow effects look best. Fast effects look smoother on Govee.", sync),
            SettingLine("Follow Screen Sync", "Home Assistant only updates a few times per second, so expect some lag behind the screen. Off by default.", screen),
            BuildWhiteBalance(light.WhiteBalanceR, light.WhiteBalanceG, light.WhiteBalanceB, v => light.WhiteBalanceR = v, v => light.WhiteBalanceG = v, v => light.WhiteBalanceB = v,
                () => ConfirmRemove(HaName(light), () => RemoveHaLight(light))));
    }

    private void MarkHaManualControl(string entityId) => _haManualControlAt[entityId] = DateTime.UtcNow;

    private async Task SetHaLightPowerAsync(HALightConfig light, bool on)
    {
        light.PoweredOn = on;
        MarkHaManualControl(light.EntityId);
        App.HaLights?.Invalidate(light.EntityId); // resend the effect color right after turning on
        if (_haPowerControls.TryGetValue(light, out var power) && power.IsChecked != on)
        {
            bool wasLoading = _loading;
            _loading = true;
            power.IsChecked = on;
            _loading = wasLoading;
        }
        RefreshStageLights();
        QueueSave();
        var ha = _ha;
        if (ha == null || _config?.HomeAssistant.Enabled != true) return;
        try { await ha.SetLightPowerAsync(light.EntityId, on); }
        catch (Exception ex) { Logger.Log($"[Room] HA light power failed: {ex.Message}"); }
    }

    /// <summary>
    /// Poll HA for on/off of the Room > Devices lights (same 15s cadence as Govee). Only power
    /// is reflected: brightness while an effect runs is AmpUp's own output, so mirroring it
    /// back into the scale slider would fight the effect. Lights toggled here in the last few
    /// seconds are skipped so a slow HA state can't flip the switch back.
    /// </summary>
    private async Task RefreshHaLightStatesAsync()
    {
        var config = _config;
        var ha = _ha;
        if (_haStateRefreshInProgress || config == null || ha == null || !config.HomeAssistant.Enabled)
            return;
        var lights = (config.Ambience.HomeAssistantLights ?? new List<HALightConfig>()).ToArray();
        if (lights.Length == 0) return;

        _haStateRefreshInProgress = true;
        try
        {
            var requestedAt = DateTime.UtcNow;
            var states = await ha.GetLightStatesAsync(lights.Select(l => l.EntityId));
            if (!ReferenceEquals(_config, config)) return;

            bool changed = false;
            _loading = true;
            try
            {
                foreach (var light in lights)
                {
                    bool found = states != null && states.ContainsKey(light.EntityId);
                    if (_haStatusDots.TryGetValue(light, out var dot))
                    {
                        dot.Fill = found
                            ? new SolidColorBrush(OnlineColor)
                            : new SolidColorBrush(OfflineColor);
                        dot.ToolTip = states == null ? "Home Assistant not reachable"
                            : found ? "Online (Home Assistant)" : "Entity not found in Home Assistant";
                    }
                    if (!found) continue;

                    if (_haManualControlAt.TryGetValue(light.EntityId, out var manualAt)
                        && (manualAt > requestedAt.AddSeconds(-10)))
                        continue;

                    bool on = states![light.EntityId].On;
                    if (light.PoweredOn == on) continue;
                    light.PoweredOn = on;
                    changed = true;
                    if (on) App.HaLights?.Invalidate(light.EntityId);
                    if (_haPowerControls.TryGetValue(light, out var power))
                        power.IsChecked = on;
                }
            }
            finally
            {
                _loading = false;
            }

            if (changed) _onSave?.Invoke(config);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] HA light state refresh failed: {ex.Message}");
        }
        finally
        {
            _haStateRefreshInProgress = false;
        }
    }

    // ── Nothing set up yet ────────────────────────────────────────────

    private FrameworkElement BuildSetup()
    {
        var title = new TextBlock { Text = "Bring your room to life", FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var what = new TextBlock { Text = "Connect your lights, then play effects, music and your screen on them.", FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 18) };
        what.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var pictures = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        var a = ThemeManager.Accent;
        foreach (var shape in new[] { RoomDeviceShape.Strip, RoomDeviceShape.Bulb, RoomDeviceShape.Keyboard })
        {
            var picture = new RoomDevicePicture(shape) { Width = 130, Height = 96, Margin = new Thickness(8, 0, 8, 0) };
            picture.Show(new[] { a, ThemeManager.Mix(a, Colors.White, 0.35), a });
            pictures.Children.Add(picture);
        }
        var tiles = new FlowColumns { MinColumnWidth = 220, MaxColumnWidth = 280, MaxColumns = 3, Gap = 8 };
        foreach (var (name, detail, kind, color, key) in new[]
        {
            ("Govee", "Strips, bulbs and light bars", MaterialIconKind.LedStripVariant, GoveeColor, "govee"),
            ("Corsair iCUE", "Keyboards, fans and memory", MaterialIconKind.Keyboard, CorsairColor, "corsair"),
            ("Logitech", "Mouse, keyboard and headset", MaterialIconKind.Mouse, LogitechColor, "logitech"),
            ("FiiO", "Lights of the K13 R2R", MaterialIconKind.Amplifier, FiioColor, "fiio"),
            ("RAM and motherboard", "RGB memory, ASRock and ASUS", MaterialIconKind.Memory, PcLightsColor, "pclights"),
            ("Home Assistant", "Any color light it knows", MaterialIconKind.HomeAssistant, HaLightCardColor, "homeassistant"),
        })
            tiles.Children.Add(CatalogPanel.BuildTile(new CatalogItem("", name, detail, kind, color, ""), false, false, () => OpenIntegrations(key), MaterialIconKind.ChevronRight));
        var stack = new StackPanel { MaxWidth = 860, Margin = new Thickness(24, 36, 24, 36) };
        stack.Children.Add(pictures);
        stack.Children.Add(title);
        stack.Children.Add(what);
        stack.Children.Add(tiles);
        return ButtonsView.NewBlueprintCard(stack);
    }

    // ── White balance ─────────────────────────────────────────────────

    /// <summary>Folded away: only needed when whites look tinted during Screen Sync.</summary>
    private void ConfirmRemove(string name, Action remove)
    {
        if (GlassDialog.Confirm($"Remove \"{name}\" from Amp Up?", "Remove light", dangerYes: true, owner: Window.GetWindow(this))) remove();
    }

    /// <summary>The last row of a light's card: white balance, and a bin to remove the light.</summary>
    private StackPanel BuildWhiteBalance(int red, int green, int blue, Action<int> setRed, Action<int> setGreen, Action<int> setBlue, Action remove)
    {
        var chevron = UiKit.Icon(MaterialIconKind.ChevronRight, 14);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        var turn = new RotateTransform(0);
        chevron.RenderTransform = turn;
        chevron.Margin = new Thickness(-3, 0, 4, 0);
        var label = new TextBlock { Text = "White balance", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var head = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        head.Children.Add(chevron);
        head.Children.Add(label);
        head.Children.Add(UiKit.HelpTip("Used by Screen Sync. Lower a color if whites look tinted on this light.", "White balance"));
        if (red < 100 || green < 100 || blue < 100)
        {
            var adjusted = UiKit.MutedText("Adjusted");
            adjusted.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(adjusted);
        }

        var sliders = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        void Add(string name, Color color, int value, Action<int> set)
        {
            var slider = MakeSlider(AmpUp.Core.Engine.LightColorMatch.MinWhite, 100, value);
            slider.AccentColor = color;
            var number = MakeValueText($"{(int)slider.Value}%");
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            debounce.Tick += (_, _) =>
            {
                debounce.Stop();
                set((int)slider.Value);
                _onSave?.Invoke(_config!);
            };
            slider.ValueChanged += (_, _) =>
            {
                number.Text = $"{(int)slider.Value}%";
                if (_loading) return;
                debounce.Stop();
                debounce.Start();
            };
            sliders.Children.Add(SliderLine(name, slider, number, color));
        }
        Add("Red", Color.FromRgb(0xFF, 0x52, 0x52), red, setRed);
        Add("Green", Color.FromRgb(0x00, 0xE6, 0x76), green, setGreen);
        Add("Blue", Color.FromRgb(0x44, 0x8A, 0xFF), blue, setBlue);
        head.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool open = sliders.Visibility != Visibility.Visible;
            sliders.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            turn.Angle = open ? 90 : 0;
        };
        var bin = UiKit.IconButton(MaterialIconKind.DeleteOutline, "Remove light", _ => remove());
        bin.Margin = new Thickness(8, -4, -4, -4);
        DockPanel.SetDock(bin, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(bin);
        row.Children.Add(head);
        var all = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        all.Children.Add(row);
        all.Children.Add(sliders);
        return all;
    }
}
