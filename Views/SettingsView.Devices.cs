using System.IO.Ports;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Models;
using Material.Icons;
using Microsoft.Win32;

namespace AmpUp.Views;

// Devices tab: which controllers to use, and a card for each with its live drawing and own settings.
public partial class SettingsView
{
    private static readonly (HardwareMode Mode, string Name, string Description, MaterialIconKind Kind)[] Modes =
    {
        (HardwareMode.Auto, "Automatic", "Whatever is plugged in", MaterialIconKind.Autorenew),
        (HardwareMode.TurnUpOnly, "Turn Up only", "The 5-knob mixer", MaterialIconKind.Knob),
        (HardwareMode.StreamControllerOnly, "N3 only", "The stream controller", MaterialIconKind.ViewGridOutline),
        (HardwareMode.DualMode, "Both", "Turn Up and N3 together", MaterialIconKind.LinkVariant),
    };

    private HardwareMode _mode;
    private readonly TurnUpDeviceDrawing _turnUpDrawing = new();
    private readonly N3DeviceDrawing _n3Drawing = new();
    private readonly Rectangle _turnUpGlow = new(), _n3Glow = new();
    private readonly string[] _n3KeysDrawn = new string[6];
    private readonly ImageSource?[] _n3KeyPictures = new ImageSource?[6];
    private readonly DispatcherTimer _n3KnobTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private string? _turnUpPort; // where it's connected now
    private string[] _ports = Array.Empty<string>();
    private readonly Dictionary<string, string?> _portNames = new(StringComparer.OrdinalIgnoreCase);

    private void InitDevicesPage()
    {
        AddHelp(ModeHead, "Automatic uses every controller you plug in. Pick one of the others to make Amp Up leave a controller alone.");
        AddHelp(PortHead, "Your Turn Up shows up in Windows as a COM port. Amp Up normally finds it. If it doesn't, close the official Turn Up app: only one app can use the port.", "USB port");
        AddHelp(SleepHead, "The N3's screens go dark after this long without keyboard or mouse use, and come back when you return.", "Screen sleep");

        BuildStage(StageTurnUp, _turnUpGlow, _turnUpDrawing);
        BuildStage(StageStreamController, _n3Glow, _n3Drawing);
        PaintStageGlows();
        AutoColumns(ModeTiles, 190, 4);
        DeviceCardGrid.SizeChanged += (_, e) => { if (e.WidthChanged) DeviceCardGrid.Columns = e.NewSize.Width < 700 ? 1 : 2; };
        // Bigger drawings in a big window, without pushing the settings off a small one
        SettingsScrollViewer.SizeChanged += (_, e) => StageTurnUp.Height = StageStreamController.Height = Math.Clamp(e.NewSize.Height * 0.29, 150, 380);

        TxtSerialPort.TextChanged += (sender, e) => { BuildPortTiles(); OnValueChanged(sender, e); };
        TxtBaudRate.TextChanged += OnValueChanged;
        BtnRefreshPorts.Click += (_, _) => RefreshPortList();
        BtnAutoDetect.Click += OnAutoDetect;
        BtnAdvanced.Click += (_, _) => AdvancedSection.Visibility = AdvancedSection.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        SldN3IdleSleep.ValueChanged += (_, _) =>
        {
            int secs = N3IdleStops[Math.Clamp((int)Math.Round(SldN3IdleSleep.Value), 0, N3IdleStops.Length - 1)];
            TxtN3IdleSleepLabel.Text = FormatN3IdleDuration(secs);
            if (_loading || _config == null) return;
            _config.N3.IdleSleepSeconds = secs;
            OnValueChanged(null, EventArgs.Empty);
        };
        BtnN3SleepNow.Click += (_, _) => (Application.Current as App)?.ForceN3Sleep();
        // Pointing at the button shows on the drawing what it does
        BtnN3SleepNow.MouseEnter += (_, _) => ShowN3Keys(dark: true);
        BtnN3SleepNow.MouseLeave += (_, _) => ShowN3Keys(dark: false);
        BtnBuyN3.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.amazon.com/dp/B0FM3NP9ZB") { UseShellExecute = true }); }
            catch { }
        };

        _n3KnobTimer.Tick += (_, _) => ShowN3Knobs();
        StageStreamController.IsVisibleChanged += (_, _) =>
        {
            ShowN3Knobs();
            _n3KnobTimer.IsEnabled = StageStreamController.IsVisible;
        };
    }

    // ── Drawings ───────────────────────────────────────────────────────

    private static void BuildStage(Grid stage, Rectangle glow, FrameworkElement device)
    {
        glow.RadiusX = glow.RadiusY = 14;
        glow.IsHitTestVisible = false;
        stage.Children.Add(glow);
        stage.Children.Add(new Viewbox { Child = device, Stretch = Stretch.Uniform, Margin = new Thickness(26, 20, 26, 16), IsHitTestVisible = false });
    }

    private void PaintStageGlows()
    {
        var a = ThemeManager.Accent;
        _turnUpGlow.Fill = _n3Glow.Fill = new RadialGradientBrush(ThemeManager.WithAlpha(a, 0x30), ThemeManager.WithAlpha(a, 0))
            { Center = new Point(0.5, 0.45), GradientOrigin = new Point(0.5, 0.45), RadiusX = 0.55, RadiusY = 0.55 };
        for (int i = 0; i < 3; i++) _n3Drawing.PaintKnob(i, false, false);
    }

    /// <summary>The level of an N3 knob, as Mixer shows it.</summary>
    public Func<KnobConfig, float>? N3Level { get; set; }

    private void ShowN3Knobs()
    {
        for (int i = 0; i < 3; i++)
            _n3Drawing.SetLevel(i, _config?.N3.Knobs.FirstOrDefault(k => k.Idx == i) is { } knob && N3Level != null ? N3Level(knob) : App.StreamControllerKnobPositions[i]);
    }

    /// <summary>What's on the N3's Home keys and buttons. Only draws the keys that changed.</summary>
    private void RefreshN3Keys()
    {
        if (_config == null) return;
        for (int i = 0; i < 3; i++)
            _n3Drawing.SetButtonIcon(i, ButtonsView.N3ActionIcon(_config.N3.Buttons.FirstOrDefault(b => b.Idx == ButtonsView.StreamControllerSideButtonBase + i)));
        for (int slot = 0; slot < 6; slot++)
        {
            var key = _config.N3.DisplayKeys.FirstOrDefault(k => k.Idx == slot);
            string wanted = key == null ? "" : Newtonsoft.Json.JsonConvert.SerializeObject(key);
            if (_n3KeysDrawn[slot] == wanted) continue;
            _n3KeysDrawn[slot] = wanted;
            try { _n3KeyPictures[slot] = key == null ? null : StreamControllerDisplayRenderer.CreateEditorPreview(key, 160); }
            catch (Exception ex) { Logger.Log($"Settings N3 key {slot}: {ex.Message}"); }
        }
        ShowN3Keys(dark: false);
    }

    private void ShowN3Keys(bool dark)
    {
        for (int slot = 0; slot < 6; slot++) _n3Drawing.SetKey(slot, dark ? null : _n3KeyPictures[slot]);
    }

    // ── Mode ───────────────────────────────────────────────────────────

    private void SetMode(HardwareMode mode)
    {
        if (_config == null || mode == _mode) return;
        _mode = _config.HardwareMode = mode;
        RefreshDevicesPage();
        OnValueChanged(this, EventArgs.Empty);
        OnHardwareModeChangedExternal?.Invoke();
    }

    private static bool UsesTurnUp(HardwareMode mode) => mode != HardwareMode.StreamControllerOnly;
    private static bool UsesN3(HardwareMode mode) => mode != HardwareMode.TurnUpOnly;

    /// <summary>Outline the controllers a mode would use, while pointing at its tile.</summary>
    private void MarkDevices(HardwareMode? mode)
    {
        void Mark(Border card, bool on) => card.SetResourceReference(Border.BorderBrushProperty, on ? "AccentBrush" : "CardBorderBrush");
        Mark(DevCardTurnUp, mode is { } a && UsesTurnUp(a));
        Mark(DevCardStreamController, mode is { } b && UsesN3(b));
    }

    public void RefreshDevicesPage()
    {
        ModeTiles.Children.Clear();
        foreach (var (mode, name, description, kind) in Modes)
        {
            var tile = CatalogPanel.BuildTile(Item(name, description, kind), mode == _mode, false, () => SetMode(mode));
            tile.MouseEnter += (_, _) => MarkDevices(mode);
            tile.MouseLeave += (_, _) => MarkDevices(null);
            ModeTiles.Children.Add(tile);
        }
        MarkDevices(null);

        ShowDevice(StageTurnUp, ConnectionDot, TxtConnectionStatus, UsesTurnUp(_mode), _turnUpConnected,
            _turnUpPort == null ? "Connected" : $"Connected on {_turnUpPort}");
        ShowDevice(StageStreamController, N3ConnectionDot, TxtN3ConnectionStatus, UsesN3(_mode), _streamControllerConnected, "Connected");
        BtnN3SleepNow.IsEnabled = _streamControllerConnected;
        BuildPortTiles();

        // Pill next to the page title, e.g. "Both · all connected"
        int expected = (UsesTurnUp(_mode) ? 1 : 0) + (UsesN3(_mode) ? 1 : 0);
        int connected = (UsesTurnUp(_mode) && _turnUpConnected ? 1 : 0) + (UsesN3(_mode) && _streamControllerConnected ? 1 : 0);
        TxtHwSummary.Text = Modes.First(m => m.Mode == _mode).Name;
        TxtHeroStatus.Text = " \u00B7 " + (connected == 0 ? "nothing connected"
            : connected == expected ? (connected == 1 ? "connected" : "all connected")
            : $"{connected} of {expected} connected");
        HeroStatusDot.SetResourceReference(Shape.FillProperty, connected == 0 ? "DangerRedBrush" : connected == expected ? "SuccessGrnBrush" : "WarnYellowBrush");
    }

    private static void ShowDevice(Grid stage, Ellipse dot, TextBlock text, bool used, bool connected, string whenConnected)
    {
        stage.Opacity = !used ? 0.3 : connected ? 1 : 0.65;
        dot.SetResourceReference(Shape.FillProperty, !used ? "TextDimBrush" : connected ? "SuccessGrnBrush" : "DangerRedBrush");
        text.Text = !used ? "Turned off above" : connected ? whenConnected : "Not connected";
    }

    /// <summary>
    /// Updates the connection status indicator. Called from App.xaml.cs when device connects/disconnects.
    /// </summary>
    public void UpdateConnectionStatus(bool connected, string? portName = null)
    {
        Dispatcher.Invoke(() =>
        {
            _turnUpConnected = connected;
            _turnUpPort = connected ? portName : null;
            RefreshDevicesPage();
        });
    }

    public void UpdateN3ConnectionStatus(bool connected, string? deviceName = null)
    {
        Dispatcher.Invoke(() =>
        {
            _streamControllerConnected = connected;
            TxtN3ConnectionStatus.ToolTip = connected && !string.IsNullOrWhiteSpace(deviceName) ? $"Over USB HID: {deviceName}" : null;
            RefreshDevicesPage();
        });
    }

    // ── USB port ───────────────────────────────────────────────────────

    private void RefreshPortList()
    {
        _ports = SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        BuildPortTiles();

        // Windows' names for the ports are in the registry, which takes a moment to search
        var unknown = _ports.Where(p => !_portNames.ContainsKey(p)).ToArray();
        if (unknown.Length == 0) return;
        Task.Run(() =>
        {
            var names = unknown.Select(p => (Port: p, Name: GetPortDescription(p))).ToList();
            Dispatcher.BeginInvoke(() =>
            {
                foreach (var (port, name) in names) _portNames[port] = name;
                BuildPortTiles();
            });
        });
    }

    private void BuildPortTiles()
    {
        PortChips.Children.Clear();
        string chosen = TxtSerialPort.Text.Trim();
        var ports = _ports.ToList();
        if (chosen.Length > 0 && !ports.Contains(chosen, StringComparer.OrdinalIgnoreCase)) ports.Insert(0, chosen);
        foreach (string port in ports)
        {
            bool here = _turnUpConnected && string.Equals(port, _turnUpPort, StringComparison.OrdinalIgnoreCase);
            string about = here ? "Your Turn Up"
                : !_ports.Contains(port, StringComparer.OrdinalIgnoreCase) ? "Not plugged in"
                : PortLabel(port);
            var tile = CatalogPanel.BuildTile(Item(port, about, here ? MaterialIconKind.Knob : MaterialIconKind.UsbPort),
                string.Equals(port, chosen, StringComparison.OrdinalIgnoreCase), false, () => TxtSerialPort.Text = port);
            tile.Width = 176;
            PortChips.Children.Add(tile);
        }
        if (ports.Count == 0)
        {
            var none = UiKit.MutedText("No USB ports found. Plug in your Turn Up, then refresh.", 12);
            none.Margin = new Thickness(0, 4, 0, 4);
            PortChips.Children.Add(none);
        }
    }

    private string PortLabel(string port)
    {
        string name = _portNames.GetValueOrDefault(port) ?? "";
        name = name[(name.LastIndexOf(';') + 1)..].Replace($"({port})", "").Trim(); // "@oem12.inf,...;USB Serial (COM4)"
        return name.Length > 0 ? name : "Serial port";
    }

    private void OnAutoDetect(object sender, RoutedEventArgs e)
    {
        RefreshPortList();

        // Look for Turn Up by checking port names for known CH34x signatures
        // (friendly names from registry aren't reliably available without WMI on .NET 8)
        string? found = _ports.FirstOrDefault(port => GetPortDescription(port) is { } desc
            && new[] { "CH343", "CH340", "USB-SERIAL", "Turn Up" }.Any(known => desc.Contains(known, StringComparison.OrdinalIgnoreCase)));

        if (found != null)
        {
            TxtSerialPort.Text = found;
            GlassDialog.ShowInfo($"Your Turn Up is on {found}.", owner: Window.GetWindow(this));
        }
        else if (_ports.Length == 1)
        {
            TxtSerialPort.Text = _ports[0];
            GlassDialog.ShowInfo($"There's one port, so Amp Up now uses {_ports[0]}.", owner: Window.GetWindow(this));
        }
        else
            GlassDialog.ShowWarning("Amp Up can't tell which port is your Turn Up.\nPick it from the list.", owner: Window.GetWindow(this));
    }

    /// <summary>
    /// Tries to read a friendly description for a COM port from the Windows registry.
    /// Returns null if not available.
    /// </summary>
    private static string? GetPortDescription(string port)
    {
        try
        {
            // Check HKLM\SYSTEM\CurrentControlSet\Enum for USB serial devices
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);
            string[] searchPaths = ["SYSTEM\\CurrentControlSet\\Enum\\USB", "SYSTEM\\CurrentControlSet\\Enum\\FTDIBUS"];
            foreach (var basePath in searchPaths)
            {
                using var usbKey = baseKey.OpenSubKey(basePath);
                if (usbKey == null) continue;
                foreach (var vidPid in usbKey.GetSubKeyNames())
                {
                    using var vidKey = usbKey.OpenSubKey(vidPid);
                    if (vidKey == null) continue;
                    foreach (var instanceId in vidKey.GetSubKeyNames())
                    {
                        using var instKey = vidKey.OpenSubKey(instanceId);
                        if (instKey == null) continue;
                        using var paramsKey = instKey.OpenSubKey("Device Parameters");
                        if (paramsKey?.GetValue("PortName") is string portName &&
                            string.Equals(portName, port, StringComparison.OrdinalIgnoreCase))
                        {
                            // Found the instance — return friendly name
                            return instKey.GetValue("FriendlyName") as string
                                ?? instKey.GetValue("DeviceDesc") as string;
                        }
                    }
                }
            }
        }
        catch { }
        return null;
    }

    // ── Screen sleep ───────────────────────────────────────────────────

    /// <summary>
    /// Discrete time stops for the idle-sleep slider. The slider's value is
    /// the index into this array — each stop gets equal slider real estate
    /// so short durations aren't cramped against 0 like a linear 0..3600 range.
    /// </summary>
    private static readonly int[] N3IdleStops = { 0, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 };

    private static int NearestN3IdleStopIndex(int seconds)
    {
        int best = 0;
        int bestDist = int.MaxValue;
        for (int i = 0; i < N3IdleStops.Length; i++)
        {
            int d = Math.Abs(seconds - N3IdleStops[i]);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    private static string FormatN3IdleDuration(int seconds) => seconds switch
    {
        <= 0 => "Never",
        < 60 => $"After {seconds} seconds",
        60 => "After 1 minute",
        3600 => "After 1 hour",
        _ => $"After {seconds / 60} minutes",
    };
}
