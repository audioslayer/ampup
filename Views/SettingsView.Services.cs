using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace AmpUp.Views;

// Integrations tab: status, tests and settings of each service.
public partial class SettingsView
{
    // Reference to AmbienceSync for LAN scanning (set from App.xaml.cs)
    private AmbienceSync? _ambienceSync;

    private void InitServices()
    {
        AddHelp(GoveeLanHead, "Fast control over your own network, for lights that have LAN Control turned on in the Govee Home app.", "On your network");
        AddHelp(GoveeCloudHead, "Uses Govee's Cloud API, for scenes, music mode and lights without LAN Control. Needs an API key: the setup guide shows how to get one.", "Over the internet");
        AddHelp(HaTokenHead, "In Home Assistant, open your profile, then Security, and create a long-lived access token there.", "Access token");
        AddHelp(ObsHead, "In OBS, open Tools, then WebSocket Server Settings, and tick Enable WebSocket server. Show Connect Info gives you the port and password.\n\nIs OBS on another PC? Enter that PC's IP address and allow the port through its firewall.", "Connect to OBS");
        AddHelp(SpotifyIdHead, "The setup guide helps you make a free Spotify app and connects right away. Already have an app? Paste its Client ID here.", "Client ID");
        AddHelp(SignalLayoutHead, "SignalRGB paints its effect on a canvas. This is where on that canvas your 15 lights pick up their colors.", "Shape");
        AddHelp(SignalKnobsHead, "Knobs you turn off here keep their own Amp Up lights.", "Knobs");
        AutoColumns(SignalShapeTiles, 150, 5);
        AutoColumns(SignalEffectTiles, 180, 5);
    }

    // ── Home Assistant ─────────────────────────────────────────────────

    private async void OnHaTest(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        BtnHaTest.IsEnabled = false;
        SetResult(TxtHaStatus, null, "Testing\u2026");
        using var ha = new HAIntegration(_config.HomeAssistant);
        var ok = await ha.TestConnectionAsync();
        SetResult(TxtHaStatus, ok, ok ? "Connected" : "Can't connect");
        BtnHaTest.IsEnabled = true;
        ShowHaStatus(ok);
    }

    private async void OnHaRefresh(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        BtnHaRefresh.IsEnabled = false;
        SetResult(TxtHaStatus, null, "Refreshing\u2026");
        using var ha = new HAIntegration(_config.HomeAssistant);
        var ok = await ha.RefreshEntitiesAsync();
        SetResult(TxtHaStatus, ok, ok ? $"Connected, {ha.CachedEntities.Count} entities" : "Can't connect");
        BtnHaRefresh.IsEnabled = true;
        ShowHaStatus(ok);
    }

    private async Task AutoTestHaAsync()
    {
        if (_config == null) return;
        ShowHaStatus(null);
        using var ha = new HAIntegration(_config.HomeAssistant);
        var ok = await ha.TestConnectionAsync();
        Dispatcher.Invoke(() =>
        {
            ShowHaStatus(ok);
            SetResult(TxtHaStatus, ok, ok ? "Connected" : "Can't connect");
        });
    }

    private void RefreshHaStatus()
    {
        if (ChkHaEnabled.IsChecked == true) SetStatus(IntegrationId.HomeAssistant, IntegrationState.Waiting, "On, not tested yet");
        else SetStatus(IntegrationId.HomeAssistant, IntegrationState.Off, "Off");
    }

    /// <param name="connected">Null while testing.</param>
    private void ShowHaStatus(bool? connected)
    {
        if (ChkHaEnabled.IsChecked != true) RefreshHaStatus(); // turned off while testing
        else if (connected == null) SetStatus(IntegrationId.HomeAssistant, IntegrationState.Waiting, "Connecting\u2026");
        else if (connected == true) SetStatus(IntegrationId.HomeAssistant, IntegrationState.Connected, "Connected");
        else SetStatus(IntegrationId.HomeAssistant, IntegrationState.Problem, "Can't connect. Check the address and token.");
    }

    // ── OBS Studio settings ────────────────────────────────────────

    private async void OnObsTest(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        BtnObsTest.IsEnabled = false;
        SetResult(TxtObsStatus, null, "Testing\u2026");

        // Build config from current UI state
        var testConfig = new ObsConfig
        {
            Enabled = true,
            Host = TxtObsHost.Text.Trim(),
            Port = int.TryParse(TxtObsPort.Text.Trim(), out var p) ? p : 4455,
            Password = TxtObsPassword.Password,
        };

        using var obs = new ObsIntegration(testConfig);
        var ok = await obs.TestConnectionAsync();
        SetResult(TxtObsStatus, ok, ok ? $"Connected, {obs.AudioSources.Count} audio sources" : obs.LastError ?? "Can't connect");
        BtnObsTest.IsEnabled = true;
        ShowObsStatus(ok);
    }

    /// <summary>Live status from the running OBS connection (null = integration disabled).</summary>
    public void UpdateObsStatus(bool? connected, string? error)
    {
        if (connected == null) { RefreshObsStatus(); return; }
        ShowObsStatus(connected == true);
        SetResult(TxtObsStatus, connected, connected == true ? "Connected" : error ?? "Not connected");
    }

    private void RefreshObsStatus()
    {
        if (ChkObsEnabled.IsChecked != true) SetStatus(IntegrationId.Obs, IntegrationState.Off, "Off");
        else if (App.Obs?.IsAvailable == true) ShowObsStatus(true);
        else SetStatus(IntegrationId.Obs, IntegrationState.Waiting, App.Obs?.LastError != null ? "On, but OBS isn't connected" : "On");
    }

    private void ShowObsStatus(bool connected)
    {
        if (ChkObsEnabled.IsChecked != true) RefreshObsStatus();
        else if (connected) SetStatus(IntegrationId.Obs, IntegrationState.Connected, "Connected");
        else SetStatus(IntegrationId.Obs, IntegrationState.Problem, "Not connected. Is OBS open?");
    }

    // ── VoiceMeeter settings ──────────────────────────────────────────

    private void OnVmBrowse(object sender, RoutedEventArgs e)
    {
        if (_loading || _config == null) return;
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the VoiceMeeter install folder",
            Multiselect = false,
        };
        if (Directory.Exists(TxtVmInstallFolder.Text))
            dialog.InitialDirectory = TxtVmInstallFolder.Text;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        if (!File.Exists(Path.Combine(dialog.FolderName, "VoicemeeterRemote64.dll")))
        {
            GlassDialog.ShowWarning(
                "This folder does not contain the VoiceMeeter Remote API. Choose the folder containing VoiceMeeter itself, usually C:\\Program Files (x86)\\VB\\Voicemeeter.",
                owner: Window.GetWindow(this));
            return;
        }
        TxtVmInstallFolder.Text = dialog.FolderName;
        CollectAndSave();
    }

    private void RefreshVmStatus()
    {
        if (ChkVmEnabled.IsChecked == true) SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Waiting, "On");
        else SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Off, "Off");
    }

    public void UpdateVmStatus(bool? connected, bool available = true, bool requiresRestart = false)
    {
        TxtVmInstallHint.Text = requiresRestart
            ? "Folder saved. Restart Amp Up to use it."
            : string.IsNullOrWhiteSpace(TxtVmInstallFolder.Text)
                ? "Choose the folder yourself if Amp Up can't find it."
                : "Using the folder you chose.";
        if (ChkVmEnabled.IsChecked != true) RefreshVmStatus();
        else if (connected == null) SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Waiting, "Connecting\u2026");
        else if (connected == true) SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Connected, "Connected");
        else if (available) SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Waiting, "On, waiting for VoiceMeeter to open");
        else SetStatus(IntegrationId.VoiceMeeter, IntegrationState.Problem, "Can't find VoiceMeeter on this PC");
    }

    // ── Corsair iCUE settings ──────────────────────────────────────────

    private void OnCorsairEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RefreshCorsairStatus();
        RefreshIntegrationBody();
        CollectAndSave();
    }

    private void RefreshCorsairStatus()
    {
        if (ChkCorsairEnabled.IsChecked != true) SetStatus(IntegrationId.Corsair, IntegrationState.Off, "Off");
        else if (IsICueRunning()) SetStatus(IntegrationId.Corsair, IntegrationState.Connected, "Connected to iCUE");
        else SetStatus(IntegrationId.Corsair, IntegrationState.Waiting, "On, waiting for iCUE to open");
        PopulateCorsairDeviceList();
    }

    // ── Logitech settings ──────────────────────────────────────────────

    private void OnLogitechEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CollectAndSave(); // starts looking
        RefreshLogitechStatus();
        RefreshIntegrationBody();
    }

    public void RefreshLogitechStatus()
    {
        bool on = ChkLogitechEnabled.IsChecked == true;
        var devices = on ? App.Logitech?.Devices ?? Array.Empty<LogitechDevice>() : Array.Empty<LogitechDevice>();
        bool hub = on && IsGHubRunning();
        if (!on) SetStatus(IntegrationId.Logitech, IntegrationState.Off, "Off");
        else if (devices.Count == 0) SetStatus(IntegrationId.Logitech, IntegrationState.Waiting, "Looking for devices\u2026");
        else if (hub) SetStatus(IntegrationId.Logitech, IntegrationState.Waiting, "G HUB is open too, close it if the lights flicker");
        else SetStatus(IntegrationId.Logitech, IntegrationState.Connected, devices.Count == 1 ? "1 device" : $"{devices.Count} devices");

        LogitechDeviceList.Children.Clear();
        var color = Integration(IntegrationId.Logitech).Color;
        foreach (var dev in devices)
        {
            string about = dev.Zones.Length == 1 ? "1 light" : $"{dev.Zones.Length} lights";
            if (dev.Away) about += ", asleep or off";
            else if (dev.Battery >= 0) about += dev.Charging ? $", charging at {dev.Battery}%" : $", battery {dev.Battery}%";
            LogitechDeviceList.Children.Add(BuildDeviceRow(RoomView.IconFor(dev.Kind), color, dev.Name, about, null));
        }
        TxtLogitechDevices.Text = "No lights found yet. Move the mouse or press a key to wake the device.";
        TxtLogitechDevices.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── FiiO settings ──────────────────────────────────────────────────

    private void OnFiioEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CollectAndSave(); // starts looking
        RefreshFiioStatus();
        RefreshIntegrationBody();
    }

    public void RefreshFiioStatus()
    {
        if (_config == null) return;
        bool on = ChkFiioEnabled.IsChecked == true, known = _config.Fiio.Address.Length > 0;
        var fiio = App.Fiio;
        bool away = fiio?.State == FiioState.Unreachable, choose = !known && fiio?.State == FiioState.Choose;
        if (!on) SetStatus(IntegrationId.Fiio, IntegrationState.Off, "Off");
        else if (choose) SetStatus(IntegrationId.Fiio, IntegrationState.Waiting, "Choose your K13 R2R below");
        else if (!known) SetStatus(IntegrationId.Fiio, IntegrationState.Waiting, "Looking for your K13 R2R\u2026");
        else if (away) SetStatus(IntegrationId.Fiio, IntegrationState.Waiting, "Out of reach or switched off");
        else SetStatus(IntegrationId.Fiio, IntegrationState.Connected, RoomView.FiioName(_config.Fiio));

        FiioDeviceList.Children.Clear();
        var color = Integration(IntegrationId.Fiio).Color;
        void Pick(string address, string name)
        {
            (_config!.Fiio.Address, _config.Fiio.Name) = (address, name);
            CollectAndSave();
            RefreshFiioStatus();
        }
        if (on && known)
            FiioDeviceList.Children.Add(BuildDeviceRow(MaterialIconKind.Amplifier, color, RoomView.FiioName(_config.Fiio), away ? "Out of reach or off" : "2 lights, over Bluetooth", null));
        else if (on && choose)
            foreach (var (address, name) in fiio!.Found)
                FiioDeviceList.Children.Add(BuildDeviceRow(MaterialIconKind.Amplifier, color, name.Replace("FIIO", "FiiO"), $"Ends in {address & 0xFFFF:X4}",
                    UiKit.LinkRow(MaterialIconKind.Check, "This one", true, () => Pick(address.ToString("X12"), name))));
        TxtFiioDevices.Text = choose ? "Is this yours? A neighbor's would show up here too." : "Not found yet. Switch it on, and turn on Bluetooth on this PC.";
        TxtFiioDevices.Visibility = on && known ? Visibility.Collapsed : Visibility.Visible;
    }

    // ── Memory and motherboard settings ────────────────────────────────

    private void OnPcLightsEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ChkPcLightsEnabled.IsChecked == true && !PcLightsSetup.IsReady)
        {
            // Off until PawnIO is there; the guide switches it on
            _loading = true;
            ChkPcLightsEnabled.IsChecked = false;
            _loading = false;
            Dispatcher.BeginInvoke(() => OnPcLightsSetupGuide());
            return;
        }
        CollectAndSave(); // starts the helper
        RefreshPcLightsStatus();
        RefreshIntegrationBody();
    }

    public void RefreshPcLightsStatus()
    {
        bool on = ChkPcLightsEnabled.IsChecked == true, installed = PcLightsSetup.HasPawnIo;
        var lights = App.PcLights;
        var state = lights?.State ?? PcLightsState.Off;
        bool ready = on && state == PcLightsState.Ready;
        if (!on) SetStatus(IntegrationId.PcLights, IntegrationState.Off, "Off");
        else if (!installed || state == PcLightsState.NotInstalled) SetStatus(IntegrationId.PcLights, IntegrationState.Problem, "Open the setup guide to finish");
        else if (ready) SetStatus(IntegrationId.PcLights, IntegrationState.Connected, "Connected");
        else if (state == PcLightsState.Nothing) SetStatus(IntegrationId.PcLights, IntegrationState.Problem, "No supported lights found");
        else if (state == PcLightsState.Stuck) SetStatus(IntegrationId.PcLights, IntegrationState.Problem, "The lights don't answer");
        else if (state == PcLightsState.Failed) SetStatus(IntegrationId.PcLights, IntegrationState.Problem, "Couldn't reach the lights");
        else SetStatus(IntegrationId.PcLights, IntegrationState.Waiting, "Looking for lights\u2026");

        PcLightsDeviceList.Children.Clear();
        var color = Integration(IntegrationId.PcLights).Color;
        if (ready && lights!.Sticks.Count > 0)
            PcLightsDeviceList.Children.Add(BuildDeviceRow(MaterialIconKind.Memory, color, lights.RamName, lights.RamDetail(", "), null));
        if (ready && lights!.Board != PcBoardKind.None)
            PcLightsDeviceList.Children.Add(BuildDeviceRow(MaterialIconKind.DeveloperBoard, color, lights.BoardName, "One color", null));
        TxtPcLightsDevices.Text = !on ? installed ? "Turn it on to see what your PC has." : "These lights need PawnIO, a separate free driver. Turn this on and the setup guide explains it before anything is installed."
            : !installed || state == PcLightsState.NotInstalled ? "These lights need PawnIO, a separate free driver. The setup guide explains it and installs it for you."
            : state == PcLightsState.Stuck ? "Shut down the PC, switch off its power supply for 30 seconds, and start it again."
            : state == PcLightsState.Nothing ? "Your memory or motherboard isn't supported, or it has no lights. The setup guide lists what works."
            : state == PcLightsState.Failed ? "Close other programs that set these lights, then turn this off and on again."
            : "This takes a few seconds.";
        TxtPcLightsDevices.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        PcLightsDriverCard.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRemovePawnIo(object sender, RoutedEventArgs e)
    {
        if (!GlassDialog.Confirm("The RAM and motherboard lights stop working in Amp Up. Other programs that use PawnIO, such as FanControl, need it too.", "Remove PawnIO",
                dangerYes: true, owner: Window.GetWindow(this))) return;
        ChkPcLightsEnabled.IsChecked = false; // saves, and the lights get their own look back
        BtnRemovePawnIo.IsEnabled = false;
        await Task.Delay(2500); // the helper lets go of it first
        bool gone = await PcLightsSetup.RemoveAsync();
        BtnRemovePawnIo.IsEnabled = true;
        RefreshPcLightsStatus();
        if (!gone) GlassDialog.ShowInfo("PawnIO couldn't be removed. You can also uninstall it in Windows Settings > Apps.", "Remove PawnIO", Window.GetWindow(this));
    }

    private static bool IsGHubRunning()
    {
        try
        {
            var found = System.Diagnostics.Process.GetProcessesByName("lghub_agent");
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
        catch { return false; }
    }

    /// <summary>True when the Corsair iCUE app is running (the SDK needs it).</summary>
    private static bool IsICueRunning()
    {
        try
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("iCUE"))
            {
                p.Dispose();
                return true;
            }
        }
        catch
        {
            // Process list unavailable: report not running.
        }
        return false;
    }

    public void SetCorsairSync(CorsairSync corsairSync)
    {
        _corsairSyncRef = corsairSync;
        if (IsLoaded)
            PopulateCorsairDeviceList();
        else
            Loaded += (_, _) => PopulateCorsairDeviceList();
    }

    private void PopulateCorsairDeviceList()
    {
        if (ChkCorsairEnabled.IsChecked != true || _corsairSyncRef == null)
        {
            ShowCorsairDevices(Array.Empty<CorsairDevice>(), "Shown here once iCUE is open.");
            return;
        }
        if (_corsairSyncRef.IsAvailable && _corsairSyncRef.Devices.Count > 0)
        {
            ShowCorsairDevices(_corsairSyncRef.Devices, "");
            return;
        }
        ShowCorsairDevices(Array.Empty<CorsairDevice>(), _corsairSyncRef.IsAvailable ? "Looking for devices\u2026" : "Connecting to iCUE\u2026");
        _ = RefreshSettingsCorsairDevicesAsync();
    }

    private void ShowCorsairDevices(IEnumerable<CorsairDevice> devices, string status)
    {
        CorsairDeviceList.Children.Clear();
        var color = Integration(IntegrationId.Corsair).Color;
        foreach (var dev in devices)
        {
            var kind = dev.Type.ToLowerInvariant() switch
            {
                var t when t.Contains("fan") => MaterialIconKind.Fan,
                var t when t.Contains("cooler") => MaterialIconKind.WaterPump,
                var t when t.Contains("keyboard") => MaterialIconKind.Keyboard,
                var t when t.Contains("mouse") => MaterialIconKind.Mouse,
                var t when t.Contains("head") => MaterialIconKind.Headset,
                var t when t.Contains("memory") => MaterialIconKind.Memory,
                _ => MaterialIconKind.LedStripVariant,
            };
            string lights = dev.LedCount == 1 ? "1 light" : $"{dev.LedCount} lights";
            CorsairDeviceList.Children.Add(BuildDeviceRow(kind, color, dev.Name, $"{dev.Type.Replace("_", " ")}, {lights}", null));
        }
        TxtCorsairDevices.Text = status;
        TxtCorsairDevices.Visibility = status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A light or device: icon, name, one line about it, and maybe a button at the end.</summary>
    private static Border BuildDeviceRow(MaterialIconKind kind, Color color, string name, string about, FrameworkElement? action)
    {
        var title = new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var sub = UiKit.MutedText(about);
        sub.Margin = new Thickness(0, 1, 0, 0);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        text.Children.Add(title);
        text.Children.Add(sub);
        var row = new DockPanel();
        row.Children.Add(UiKit.IconTile(color, kind, 32));
        if (action != null)
        {
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }
        row.Children.Add(text);
        var tile = new Border { Margin = new Thickness(3), Padding = new Thickness(7, 6, 6, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = row, ToolTip = $"{name}: {about}" };
        tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return tile;
    }

    private async Task RefreshSettingsCorsairDevicesAsync()
    {
        if (_corsairSyncRef == null) return;
        await Task.Delay(800);
        var devices = await _corsairSyncRef.GetDevicesAsync();
        _ = Dispatcher.BeginInvoke(() => ShowCorsairDevices(devices, devices.Count > 0 ? ""
            : _corsairSyncRef.IsAvailable ? "No devices found. Check that iCUE shows them."
            : "Can't reach iCUE. Open it, and allow other apps to control it in its settings."));
    }

    // ── SignalRGB ──────────────────────────────────────────────────────

    private void OnSignalRgbEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RefreshSignalRgbStatus();
        RefreshIntegrationBody();
        CollectAndSave();
    }

    private void RefreshSignalRgbStatus()
    {
        if (ChkSignalRgbEnabled.IsChecked != true) SetStatus(IntegrationId.SignalRgb, IntegrationState.Off, "Off");
        else if (_signalRgbBridgeRef?.HasActiveFrame == true) SetStatus(IntegrationId.SignalRgb, IntegrationState.Connected, "Connected, SignalRGB is sending colors");
        else if (_signalRgbBridgeRef?.IsRunning == true) SetStatus(IntegrationId.SignalRgb, IntegrationState.Waiting, "On, waiting for SignalRGB");
        else SetStatus(IntegrationId.SignalRgb, IntegrationState.Problem, "Not listening for SignalRGB");

        TxtSignalRgbPluginStatus.Text = File.Exists(SignalRgbBridgeService.UserPluginPath) ? "Installed in SignalRGB" : "SignalRGB needs this to talk to Amp Up";
    }

    /// <summary>Shapes, knobs and profiles: everything here that's drawn in the accent color.</summary>
    private void PaintSignalRgb()
    {
        var accent = ThemeManager.Accent;
        SignalShapeTiles.Children.Clear();
        foreach (string shape in SignalRgbCanvasShapes)
        {
            bool on = shape == _signalShape;
            var name = new TextBlock { Text = shape, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            name.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextPrimaryBrush");
            var stack = new StackPanel();
            stack.Children.Add(new Viewbox { Child = DrawSignalShape(shape), Height = 46, Stretch = Stretch.Uniform });
            stack.Children.Add(name);
            var tile = new Border { Margin = new Thickness(3), Padding = new Thickness(6, 6, 6, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = stack };
            tile.SetResourceReference(Border.BackgroundProperty, on ? "AccentBg30Brush" : "InputBgBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, on ? "AccentBrush" : "CardBorderBrush");
            tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BorderBrushProperty, on ? "AccentBrush" : "CardBorderBrush");
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _signalShape = shape;
                PaintSignalRgb();
                OnValueChanged(tile, e);
            };
            SignalShapeTiles.Children.Add(tile);
        }

        SignalKnobs.Children.Clear();
        for (int i = 0; i < 5; i++)
        {
            int knob = i;
            bool follows = !_signalIgnoredKnobs[knob];
            var ring = new Ellipse { Width = 30, Height = 30, StrokeThickness = 3.5, Stroke = follows ? RainbowBrush : null };
            if (!follows) ring.SetResourceReference(Shape.StrokeProperty, "InputBorderBrush");
            var number = new TextBlock { Text = $"{knob + 1}", FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            number.SetResourceReference(TextBlock.ForegroundProperty, follows ? "TextPrimaryBrush" : "TextDimBrush");
            var picture = new Grid();
            picture.Children.Add(ring);
            picture.Children.Add(number);
            var tile = new Border { Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = picture,
                ToolTip = follows ? $"Knob {knob + 1} follows SignalRGB. Click to keep its own light." : $"Knob {knob + 1} keeps its own light. Click to follow SignalRGB." };
            tile.SetResourceReference(Border.BackgroundProperty, follows ? "AccentBg30Brush" : "InputBgBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, follows ? "AccentBrush" : "CardBorderBrush");
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _signalIgnoredKnobs[knob] = follows;
                PaintSignalRgb();
                OnValueChanged(tile, e);
            };
            SignalKnobs.Children.Add(tile);
        }

        SignalProfileChips.Children.Clear();
        foreach (string profile in _config?.Profiles ?? new List<string>())
            SignalProfileChips.Children.Add(TargetGallery.BuildChip(profile, profile == _signalProfile, () =>
            {
                _signalProfile = profile;
                _loadingSignalRgbProfileMapping = true;
                LoadSelectedSignalRgbProfileMapping();
                _loadingSignalRgbProfileMapping = false;
                PaintSignalRgb();
            }, "Set the effect for this profile"));
        if (SignalEffectScroll.Visibility == Visibility.Visible) ShowSignalEffects(true);
    }

    private static readonly Brush RainbowBrush = new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(0xFF, 0x4D, 0x6D), 0), new(Color.FromRgb(0xFF, 0xC2, 0x3D), 0.25), new(Color.FromRgb(0x3D, 0xE0, 0x8A), 0.5),
        new(Color.FromRgb(0x3D, 0xA5, 0xFF), 0.75), new(Color.FromRgb(0xB5, 0x6B, 0xFF), 1),
    }, 0);

    /// <summary>The effect canvas with the 15 lights where the plugin puts them (AmpUp_TurnUp_Bridge.js, 29 x 9).</summary>
    private static Canvas DrawSignalShape(string shape)
    {
        const double cell = 4;
        var canvas = new Canvas { Width = 31 * cell, Height = 11 * cell };
        canvas.Children.Add(new Rectangle { Width = canvas.Width, Height = canvas.Height, RadiusX = 5, RadiusY = 5, Fill = RainbowBrush, Opacity = 0.28 });
        for (int led = 0; led < 15; led++)
        {
            int knob = led / 3, part = led % 3;
            (int x, int y) = shape switch
            {
                "Knob Grid" => (knob * 6 + part + 1, part == 1 ? 3 : 5),
                "Arc" => (knob * 6 + part + 1, new[] { 6, 4, 3, 4, 6 }[knob] - (part == 1 ? 2 : 0)),
                "Matrix" => (knob * 6 + 2, part * 3 + 1),
                "Wide Strip" => (led * 2, 4),
                _ => (led, 0),
            };
            var dot = new Ellipse { Width = cell + 1, Height = cell + 1, Fill = Brushes.White };
            Canvas.SetLeft(dot, (x + 1) * cell - 0.5);
            Canvas.SetTop(dot, (y + 1) * cell - 0.5);
            canvas.Children.Add(dot);
        }
        return canvas;
    }

    /// <summary>The effects installed in SignalRGB as tiles, to fill in the name for the chosen profile.</summary>
    private void ShowSignalEffects(bool show)
    {
        SignalEffectTiles.Children.Clear();
        SignalEffectScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var effects = SignalRgbEffectCatalog.GetInstalledEffects();
        foreach (var effect in effects)
            SignalEffectTiles.Children.Add(CatalogPanel.BuildTile(Item(effect.Name, null, MaterialIconKind.PaletteOutline),
                string.Equals(effect.Name, TxtSignalRgbProfileEffect.Text.Trim(), StringComparison.OrdinalIgnoreCase), false, () =>
                {
                    TxtSignalRgbProfileEffect.Text = effect.Name;
                    ShowSignalEffects(false);
                }));
    }

    private void LoadSignalRgbProfileMappings(AppConfig config)
    {
        _loadingSignalRgbProfileMapping = true;
        _signalProfile = config.Profiles.FirstOrDefault(p => string.Equals(p, config.ActiveProfile, StringComparison.OrdinalIgnoreCase))
            ?? config.Profiles.FirstOrDefault() ?? "";
        LoadSelectedSignalRgbProfileMapping();
        RefreshSignalRgbProfileSyncHint();
        _loadingSignalRgbProfileMapping = false;
    }

    private void LoadSelectedSignalRgbProfileMapping()
    {
        if (_config == null) return;

        string profileName = _signalProfile;
        if (string.IsNullOrWhiteSpace(profileName))
        {
            TxtSignalRgbProfileEffect.Text = "";
            TxtSignalRgbProfileLayout.Text = "";
            return;
        }

        TxtSignalRgbProfileEffect.Text = _config.SignalRgb.ProfileEffects.TryGetValue(profileName, out var effect)
            ? effect
            : "";
        TxtSignalRgbProfileLayout.Text = _config.SignalRgb.ProfileLayouts.TryGetValue(profileName, out var layout)
            ? layout
            : "";
    }

    private void OnSignalRgbProfileMappingChanged(object? sender, EventArgs e)
    {
        if (_loading || _loadingSignalRgbProfileMapping) return;

        SaveCurrentSignalRgbProfileMapping();
        OnValueChanged(sender, e);
    }

    private void SaveCurrentSignalRgbProfileMapping()
    {
        if (_config == null) return;

        string profileName = _signalProfile;
        if (string.IsNullOrWhiteSpace(profileName)) return;

        string effect = TxtSignalRgbProfileEffect.Text.Trim();
        string layout = TxtSignalRgbProfileLayout.Text.Trim();

        if (string.IsNullOrWhiteSpace(effect))
            _config.SignalRgb.ProfileEffects.Remove(profileName);
        else
            _config.SignalRgb.ProfileEffects[profileName] = effect;

        if (string.IsNullOrWhiteSpace(layout))
            _config.SignalRgb.ProfileLayouts.Remove(profileName);
        else
            _config.SignalRgb.ProfileLayouts[profileName] = layout;
    }

    private void OnSignalRgbApplyProfileSync(object sender, RoutedEventArgs e)
    {
        SaveCurrentSignalRgbProfileMapping();

        string effect = TxtSignalRgbProfileEffect.Text.Trim();
        string layout = TxtSignalRgbProfileLayout.Text.Trim();

        if (!string.IsNullOrWhiteSpace(effect))
            SignalRgbEffectCatalog.ApplyEffect(effect);
        if (!string.IsNullOrWhiteSpace(layout))
            SignalRgbEffectCatalog.ApplyLayout(layout);
    }

    private void RefreshSignalRgbProfileSyncHint()
    {
        int effectCount = SignalRgbEffectCatalog.GetInstalledEffects().Count;
        int layoutCount = SignalRgbEffectCatalog.GetInstalledLayouts().Count;

        BtnSignalRgbPickEffect.IsEnabled = effectCount > 0;
        TxtSignalRgbProfileSyncHint.Text = effectCount == 0 ? "No installed effects found, so type the name"
            : layoutCount > 0
            ? $"{effectCount} effects, {layoutCount} layouts found"
            : $"{effectCount} effects found";
    }

    private void OnSignalRgbInstallPlugin(object sender, RoutedEventArgs e)
    {
        try
        {
            CollectAndSave();
            string path = SignalRgbBridgeService.InstallUserPlugin(_config?.SignalRgb);
            RefreshSignalRgbStatus();
            GlassDialog.ShowInfo($"SignalRGB plugin updated:\n{path}\n\nRestart SignalRGB or reload devices to pick it up.", owner: Window.GetWindow(this));
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"SignalRGB plugin install failed:\n{ex.Message}", owner: Window.GetWindow(this));
        }
    }

    private static string NormalizeSignalRgbCanvasShape(string? canvasShape) => canvasShape switch
    {
        "Knob Grid" => "Knob Grid",
        "Arc" => "Arc",
        "Matrix" => "Matrix",
        "Wide Strip" => "Wide Strip",
        _ => "Classic Strip",
    };

    private static readonly string[] SignalRgbCanvasShapes = { "Classic Strip", "Knob Grid", "Arc", "Matrix", "Wide Strip" };

    private string _signalShape = "Classic Strip";
    private string _signalProfile = ""; // whose effect is being edited
    private readonly bool[] _signalIgnoredKnobs = new bool[5];

    private void LoadSignalRgbIgnoredKnobs(List<int>? ignoredLedIndexes)
    {
        var ignored = ignoredLedIndexes == null
            ? new HashSet<int>()
            : new HashSet<int>(ignoredLedIndexes.Where(i => i is >= 0 and < 15));

        for (int knob = 0; knob < _signalIgnoredKnobs.Length; knob++)
            _signalIgnoredKnobs[knob] = Enumerable.Range(knob * 3, 3).All(ignored.Contains);
    }

    private List<int> GetSignalRgbIgnoredLedIndexes()
    {
        var indexes = new List<int>();
        for (int knob = 0; knob < _signalIgnoredKnobs.Length; knob++)
        {
            if (!_signalIgnoredKnobs[knob]) continue;

            int baseIndex = knob * 3;
            indexes.Add(baseIndex);
            indexes.Add(baseIndex + 1);
            indexes.Add(baseIndex + 2);
        }

        return indexes;
    }

    private void OnSignalRgbOpenPluginFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SignalRgbBridgeService.UserPluginDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SignalRgbBridgeService.UserPluginDirectory)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Could not open plugin folder:\n{ex.Message}", owner: Window.GetWindow(this));
        }
    }

    // ── Discord ────────────────────────────────────────────────────────

    private async void OnDiscordConnect(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        if (!DiscordRpcIntegration.VoiceControlAvailable)
        {
            GlassDialog.ShowInfo(DiscordRpcIntegration.VoiceControlUnavailableReason,
                owner: Window.GetWindow(this));
            return;
        }

        var discord = App.DiscordRpc;
        if (discord == null)
        {
            GlassDialog.ShowInfo("Discord service is not available.", owner: Window.GetWindow(this));
            return;
        }

        SetStatus(IntegrationId.Discord, IntegrationState.Waiting, "Waiting for Discord\u2026");
        BtnDiscordConnect.IsEnabled = false;
        try
        {
            await discord.ConnectAsync();
            RefreshDiscordStatus();
            GlassDialog.ShowInfo("Discord connected. Discord button actions are ready.", owner: Window.GetWindow(this));
        }
        catch (Exception ex) when (DiscordRpcIntegration.IsTesterAccessError(ex))
        {
            Logger.Log($"Discord connect rejected (not a tester): {ex.Message}");
            ShowDiscordTesterAccessDialog();
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Discord connect failed:\n{ex.Message}", owner: Window.GetWindow(this));
        }
        finally
        {
            BtnDiscordConnect.IsEnabled = true;
            RefreshDiscordStatus();
        }
    }

    private void OnDiscordDisconnect(object sender, RoutedEventArgs e)
    {
        App.DiscordRpc?.Disconnect();
        RefreshDiscordStatus();
    }

    private void ShowDiscordTesterAccessDialog()
    {
        GlassDialog.ShowInfo(DiscordRpcIntegration.TesterAccessMessage, owner: Window.GetWindow(this));
        OpenDiscordCommunity();
    }

    private static void OpenDiscordCommunity()
    {
        var url = DiscordRpcIntegration.CommunityInviteUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Log($"Could not open Discord invite: {ex.Message}"); }
    }

    private void RefreshDiscordStatus()
    {
        if (_config == null) return;

        if (!DiscordRpcIntegration.VoiceControlAvailable)
        {
            SetStatus(IntegrationId.Discord, IntegrationState.Off, "Not available");
            BtnDiscordConnect.IsEnabled = false;
            // Allow users to clear a token saved by an older AmpUp build even
            // though starting a new partner-only OAuth flow is disabled.
            BtnDiscordDisconnect.IsEnabled = !string.IsNullOrWhiteSpace(_config.DiscordRpc.AccessToken)
                                               || !string.IsNullOrWhiteSpace(_config.DiscordRpc.RefreshToken);
            return;
        }

        bool connected = !string.IsNullOrWhiteSpace(_config.DiscordRpc.AccessToken);
        if (connected)
            SetStatus(IntegrationId.Discord, IntegrationState.Connected, string.IsNullOrEmpty(_config.DiscordRpc.ConnectedUser)
                ? "Connected"
                : $"Connected as {_config.DiscordRpc.ConnectedUser}");
        else SetStatus(IntegrationId.Discord, IntegrationState.NotSetUp, "Not connected yet");
        BtnDiscordConnect.Content = connected ? "Reconnect" : "Connect";
        BtnDiscordDisconnect.IsEnabled = connected;
    }

    private void OnDiscordSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.DiscordSetupGuide
        {
            Owner = Window.GetWindow(this),
        };
        var ok = guide.ShowDialog();
        if (ok != true || !guide.WasSuccessful) return;

        // Finish means the tester invite was accepted: go straight to Connect.
        OnDiscordConnect(this, e);
    }

    // ── Spotify ────────────────────────────────────────────────────────

    private void OnSpotifySetupGuide(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        var guide = new AmpUp.Controls.SpotifySetupGuide
        {
            Owner = Window.GetWindow(this),
        };
        var ok = guide.ShowDialog();
        if (ok != true || !guide.WasSuccessful) return;

        // Push the pasted Client ID into the field + config, then kick
        // straight into Connect so the user doesn't have to press another
        // button. Most of the time the guide is the Connect flow.
        TxtSpotifyClientId.Text = guide.ClientId;
        _config.Spotify.ClientId = guide.ClientId;
        _onSave?.Invoke(_config);
        OnSpotifyConnect(this, e);
    }

    private async void OnSpotifyConnect(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        _config.Spotify.ClientId = TxtSpotifyClientId.Text.Trim();
        _onSave?.Invoke(_config);

        var sp = App.Spotify;
        if (sp == null)
        {
            GlassDialog.ShowInfo("Spotify service is not available.", owner: Window.GetWindow(this));
            return;
        }
        SetStatus(IntegrationId.Spotify, IntegrationState.Waiting, "Waiting for you in the browser\u2026");
        BtnSpotifyConnect.IsEnabled = false;
        try
        {
            await sp.ConnectAsync();
            RefreshSpotifyStatus();
            GlassDialog.ShowInfo($"Connected to Spotify as {_config.Spotify.ConnectedUser}.", owner: Window.GetWindow(this));
        }
        catch (Exception ex)
        {
            GlassDialog.ShowWarning($"Spotify connect failed:\n{ex.Message}", owner: Window.GetWindow(this));
            // A cancelled/failed manual reconnect shouldn't strand a still-valid saved login.
            sp.StartAutoRestore();
        }
        finally
        {
            BtnSpotifyConnect.IsEnabled = true;
            RefreshSpotifyStatus();
        }
    }

    private void OnSpotifyDisconnect(object sender, RoutedEventArgs e)
    {
        var sp = App.Spotify;
        sp?.Disconnect();
        RefreshSpotifyStatus();
    }

    private bool _spotifyStatusHooked;

    private void RefreshSpotifyStatus()
    {
        if (_config == null) return;

        // Follow live connection changes (background restore succeeding, token revoked, etc.).
        var sp = App.Spotify;
        if (sp != null && !_spotifyStatusHooked)
        {
            _spotifyStatusHooked = true;
            sp.ConnectionChanged += () => Dispatcher.BeginInvoke(new Action(RefreshSpotifyStatus));
        }

        bool saved = !string.IsNullOrWhiteSpace(_config.Spotify.RefreshToken);
        bool live = sp?.IsConnected == true;
        string user = string.IsNullOrEmpty(_config.Spotify.ConnectedUser) ? "" : $" as {_config.Spotify.ConnectedUser}";

        if (saved && live)
        {
            SetStatus(IntegrationId.Spotify, IntegrationState.Connected, $"Connected{user}");
            BtnSpotifyConnect.Content = "Reconnect";
            BtnSpotifyDisconnect.IsEnabled = true;
        }
        else if (saved)
        {
            // Saved login exists but the session isn't live yet (still restoring, or Spotify unreachable).
            SetStatus(IntegrationId.Spotify, IntegrationState.Waiting, sp?.IsRestoring == true
                ? $"Reconnecting{user}…"
                : $"Signed in{user}, but can't reach Spotify");
            BtnSpotifyConnect.Content = "Reconnect";
            BtnSpotifyDisconnect.IsEnabled = true;
        }
        else
        {
            SetStatus(IntegrationId.Spotify, IntegrationState.NotSetUp, "Not connected yet");
            BtnSpotifyConnect.Content = "Connect";
            BtnSpotifyDisconnect.IsEnabled = false;
        }
    }

    // ── Govee settings ──────────────────────────────────────────────

    private void OnGoveeEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        GoveeLanSection.Visibility = ChkGoveeEnabled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RefreshGoveeStatus();
        RefreshGoveeAmbienceHint();
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnGoveeCloudEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        GoveeCloudSection.Visibility = ChkGoveeCloudEnabled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RefreshGoveeCloudStatus();
        RefreshGoveeAmbienceHint();
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    /// <summary>Status of both ways to reach Govee lights together.</summary>
    private void RefreshGoveeAmbienceHint()
    {
        bool lan = ChkGoveeEnabled.IsChecked == true, cloud = ChkGoveeCloudEnabled.IsChecked == true;
        bool ready = lan && (_config?.Ambience.GoveeDevices.Count ?? 0) > 0 || cloud && !string.IsNullOrEmpty(TxtGoveeApiKey.Password);
        if (!lan && !cloud) SetStatus(IntegrationId.Govee, IntegrationState.Off, "Off. Turn on one of the two ways below.");
        else if (ready) SetStatus(IntegrationId.Govee, IntegrationState.Connected, "Connected. Your lights are on the Room page.");
        else SetStatus(IntegrationId.Govee, IntegrationState.Waiting, lan ? "On, no lights found yet" : "On, needs an API key");
    }

    private async void OnGoveeScan(object sender, RoutedEventArgs e)
    {
        if (_ambienceSync == null || _config == null) return;

        BtnGoveeScan.IsEnabled = false;
        SetResult(TxtGoveeScanStatus, null, "Looking for lights\u2026");

        try
        {
            var found = await _ambienceSync.ScanDevicesAsync();
            int hiddenCloudCount = 0;

            // Drop anything the user has explicitly removed — otherwise deleted
            // devices (e.g. a "Test" one still registered in the Govee account)
            // silently reappear on every rescan.
            var hidden = _config.Ambience.HiddenGoveeDeviceIds ??= new List<string>();
            var hiddenKeys = new HashSet<string>(
                hidden.Where(key => !string.IsNullOrWhiteSpace(key)),
                StringComparer.OrdinalIgnoreCase);

            bool IsHidden(GoveeDeviceConfig d) =>
                (!string.IsNullOrEmpty(d.Ip) && hiddenKeys.Contains(d.Ip)) ||
                (!string.IsNullOrEmpty(d.DeviceId) && hiddenKeys.Contains(d.DeviceId));

            int hiddenLanCount = found.Count(IsHidden);
            found.RemoveAll(d => IsHidden(d));

            // If Cloud API is available, enrich names AND merge devices not found via LAN
            if (!string.IsNullOrEmpty(_config.Ambience.GoveeApiKey))
            {
                try
                {
                    using var api = new GoveeCloudApi(_config.Ambience.GoveeApiKey);
                    var cloudDevices = await api.GetDevicesAsync();
                    GoveeCloudApi.EnrichLanDevicesWithCloudNames(found, cloudDevices);

                    // Add cloud-only devices that didn't respond to LAN scan
                    // Default PoweredOn=false so they don't interfere with room effects
                    foreach (var cloud in cloudDevices)
                    {
                        if (string.IsNullOrEmpty(cloud.Device)) continue;
                        if (hiddenKeys.Contains(cloud.Device))
                        {
                            hiddenCloudCount++;
                            continue;
                        }
                        bool alreadyFound = found.Any(f =>
                            !string.IsNullOrEmpty(f.DeviceId) && f.DeviceId == cloud.Device);
                        if (!alreadyFound)
                        {
                            var name = !string.IsNullOrWhiteSpace(cloud.DeviceName) ? cloud.DeviceName
                                : AmbienceSync.GetProductName(cloud.Sku);
                            found.Add(new GoveeDeviceConfig
                            {
                                Ip = "",  // No LAN IP — cloud-only device
                                Name = name,
                                Sku = cloud.Sku,
                                DeviceId = cloud.Device,
                                SyncMode = "off",
                                PoweredOn = false,
                            });
                            Logger.Log($"Govee scan: added cloud-only device: {name} ({cloud.Sku}, {cloud.Device})");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log($"Govee cloud enrichment failed: {ex.Message}");
                }
            }

            // Check if LAN scan actually found any devices with IPs
            bool lanScanWorked = found.Any(f => !string.IsNullOrWhiteSpace(f.Ip));
            bool hadExistingLan = _config.Ambience.GoveeDevices.Any(g => !string.IsNullOrWhiteSpace(g.Ip));
            int hiddenSkippedCount = hiddenLanCount + hiddenCloudCount;

            if (found.Count == 0 || (!lanScanWorked && hadExistingLan))
            {
                // LAN scan failed or found nothing — keep existing devices, don't wipe IPs
                TxtGoveeScanStatus.Text = hiddenSkippedCount > 0 && found.Count == 0
                    ? "Only lights you removed. Click Bring back removed to use them again."
                    : found.Count == 0
                        ? "No lights found"
                        : "No answer on your network. Your lights are kept.";
            }
            else
            {
                // Preserve sync modes from previously saved devices
                var existing = _config.Ambience.GoveeDevices;
                foreach (var dev in found)
                {
                    var prev = existing.FirstOrDefault(e =>
                        (!string.IsNullOrEmpty(e.Ip) && e.Ip == dev.Ip) ||
                        (!string.IsNullOrEmpty(e.DeviceId) && e.DeviceId == dev.DeviceId));
                    if (prev != null)
                    {
                        if (prev.SyncMode != "off")
                            dev.SyncMode = prev.SyncMode;
                        dev.SyncWithAmpUp = prev.SyncWithAmpUp;
                    }
                }

                // Keep saved LAN devices this scan didn't hear from (a light that's off or
                // slow to answer). Replacing the list dropped their IPs, and every LAN
                // command to them then failed silently.
                foreach (var prev in existing.Where(p => !string.IsNullOrWhiteSpace(p.Ip)))
                {
                    bool seen = found.Any(f =>
                        string.Equals(f.Ip, prev.Ip, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(prev.DeviceId) && string.Equals(f.DeviceId, prev.DeviceId, StringComparison.OrdinalIgnoreCase)));
                    if (!seen) found.Add(prev);
                }

                _config.Ambience.GoveeDevices = found;
                TxtGoveeScanStatus.Text = found.Count == 1 ? "1 light found" : $"{found.Count} lights found";
                RefreshGoveeDeviceList();
                RefreshGoveeStatus();
                RefreshGoveeAmbienceHint();
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
            RefreshGoveeHiddenDevicesUi();
        }
        catch (Exception ex)
        {
            Logger.Log($"Govee scan error: {ex.Message}");
            SetResult(TxtGoveeScanStatus, false, "Something went wrong. Try again.");
        }

        BtnGoveeScan.IsEnabled = true;
    }

    private void OnGoveeRestoreRemoved(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;

        _config.Ambience.HiddenGoveeDeviceIds.Clear();
        TxtGoveeScanStatus.Text = "Now click Find lights";
        RefreshGoveeHiddenDevicesUi();

        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnGoveeSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new Controls.GoveeSetupGuide();
        guide.ValidateKeyAsync = async (key) =>
        {
            using var api = new GoveeCloudApi(key);
            var devices = await api.GetDevicesAsync();
            return devices != null && devices.Count > 0;
        };
        guide.Owner = Window.GetWindow(this);
        if (guide.ShowDialog() == true && !string.IsNullOrEmpty(guide.ApiKey))
        {
            TxtGoveeApiKey.Password = guide.ApiKey;
            RefreshGoveeCloudStatus();
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }
    }

    private void RefreshGoveeStatus()
    {
        if (_config == null) return;
        int devices = _config.Ambience.GoveeDevices.Count;
        if (ChkGoveeEnabled.IsChecked != true) ShowGoveePart(GoveeStatusDot, TxtGoveeStatus, IntegrationState.Off, "Off");
        else if (devices > 0) ShowGoveePart(GoveeStatusDot, TxtGoveeStatus, IntegrationState.Connected, devices == 1 ? "1 light" : $"{devices} lights");
        else ShowGoveePart(GoveeStatusDot, TxtGoveeStatus, IntegrationState.Waiting, "No lights yet");
    }

    private static void ShowGoveePart(Ellipse dot, TextBlock text, IntegrationState state, string status)
    {
        dot.SetResourceReference(Shape.FillProperty, StateBrush(state));
        text.Text = status;
    }

    private void RefreshGoveeCloudStatus()
    {
        if (_config == null) return;
        bool hasKey = !string.IsNullOrEmpty(TxtGoveeApiKey.Password);
        if (ChkGoveeCloudEnabled.IsChecked != true) ShowGoveePart(GoveeCloudStatusDot, TxtGoveeCloudStatus, IntegrationState.Off, "Off");
        else if (hasKey) ShowGoveePart(GoveeCloudStatusDot, TxtGoveeCloudStatus, IntegrationState.Connected, "API key saved");
        else ShowGoveePart(GoveeCloudStatusDot, TxtGoveeCloudStatus, IntegrationState.Waiting, "Needs an API key");
        RefreshGoveeAmbienceHint();
    }

    private void RefreshGoveeDeviceList()
    {
        GoveeDeviceList.Children.Clear();
        if (_config == null) return;

        var color = Integration(IntegrationId.Govee).Color;
        foreach (var dev in _config.Ambience.GoveeDevices)
        {
            string name = dev.Name;
            if (string.IsNullOrWhiteSpace(name) || name == dev.Ip || System.Net.IPAddress.TryParse(name, out _))
                name = !string.IsNullOrEmpty(dev.Sku) ? AmbienceSync.GetProductName(dev.Sku) : "";

            bool hasLan = !string.IsNullOrWhiteSpace(dev.Ip);
            if (string.IsNullOrWhiteSpace(name)) name = hasLan ? dev.Ip : dev.DeviceId;
            var remove = UiKit.IconButton(MaterialIconKind.Close, "Remove this light. It stays away until you bring it back.", _ =>
            {
                if (_config == null) return;
                var hidden = _config.Ambience.HiddenGoveeDeviceIds;
                foreach (string id in new[] { dev.DeviceId, dev.Ip })
                    if (!string.IsNullOrWhiteSpace(id) && !hidden.Contains(id)) hidden.Add(id);
                _config.Ambience.GoveeDevices.Remove(dev);
                SetResult(TxtGoveeScanStatus, null, "Removed. Click Bring back removed to find it again.");
                RefreshGoveeDeviceList();
                RefreshGoveeStatus();
                RefreshGoveeAmbienceHint();
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }, danger: true, size: 24);
            GoveeDeviceList.Children.Add(BuildDeviceRow(hasLan ? MaterialIconKind.LightbulbOutline : MaterialIconKind.CloudOutline, color,
                name, hasLan ? dev.Ip : "Over the internet only", remove));
        }

        RefreshGoveeHiddenDevicesUi();
    }

    private void RefreshGoveeHiddenDevicesUi()
    {
        if (_config == null)
        {
            BtnGoveeRestoreRemoved.Visibility = Visibility.Collapsed;
            return;
        }

        bool hasHidden = _config.Ambience.HiddenGoveeDeviceIds
            .Any(key => !string.IsNullOrWhiteSpace(key));
        BtnGoveeRestoreRemoved.Visibility = hasHidden ? Visibility.Visible : Visibility.Collapsed;
    }
}
