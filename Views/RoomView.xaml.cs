using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;
using Newtonsoft.Json.Linq;

namespace AmpUp.Views;

[SupportedOSPlatform("windows7.0")]
public partial class RoomView : UserControl
{
    private AppConfig? _config;
    private Action<AppConfig>? _onSave;
    private AmbienceSync? _sync;
    private DreamSyncController? _dreamSync;
    private bool _loading;
    private readonly DispatcherTimer _debounce;

    // Cloud API
    private GoveeCloudApi? _cloudApi;
    private List<GoveeDeviceInfo> _cloudDevices = new();

    // Section header elements (refreshed on accent change)
    private readonly List<(Border bar, TextBlock label)> _sectionHeaders = new();

    // Per-device UI references for live knob updates
    private readonly Dictionary<string, (CheckBox onOff, Controls.StyledSlider brightness)> _deviceControls = new();

    // Live Govee state shown on Room > Devices.  These are keyed by the
    // config object so LAN and cloud-only devices can share the same refresh
    // path even when one of the identifiers is missing.
    private readonly Dictionary<GoveeDeviceConfig, CheckBox> _goveePowerControls = new();
    private readonly Dictionary<GoveeDeviceConfig, (Controls.StyledSlider Slider, TextBlock Label)> _goveeBrightnessControls = new();
    private readonly Dictionary<GoveeDeviceConfig, int> _goveeManualControlRevisions = new();
    private readonly DispatcherTimer _goveeStateRefreshTimer;
    private bool _goveeStateRefreshInProgress;
    private bool _goveeStateRefreshPending;
    private bool _goveeStateRefreshPendingAllowHidden;

    // DreamView live preview swatches
    private readonly List<Border> _dreamZoneSwatches = new();
    private TextBlock? _dreamStatusLabel;
    private DispatcherTimer? _screenSyncStatusTimer;
    private DispatcherTimer? _screenSyncPreviewTimer;
    private Action<(byte R, byte G, byte B)[]>? _screenSyncZoneColorsHandler;
    private Action<(byte R, byte G, byte B)[,], int, int>? _screenSyncZoneGridHandler;

    // _devicesCard and _scenesCard removed — unified into single room card

    // Corsair iCUE
    private CorsairSync? _corsairSync;

    // LG UltraGear monitor
    private LgMonitorSync? _lgMonitor;
    private StackPanel? _corsairDeviceRows;
    private DispatcherTimer? _corsairMusicTimer;

    private DispatcherTimer? _goveeLanMusicTimer;
    private string? _goveeLanMusicIp;

    // VU Fill mode — audio-driven masks layered over the selected room effect
    private bool _vuFillActive;
    private DispatcherTimer? _vuFillTimer;
    private readonly float[] _vuFillSmoothed = new float[5];
    private readonly float[] _vuSpectrum = new float[15];
    private readonly float[] _vuSpectrumPeak = new float[15];
    private readonly float[] _vuPreviousRawSpectrum = new float[15];
    private float _vuSpectrumAutoPeak = 0.04f;
    private readonly float[] _vuRain = new float[15];
    private readonly float[] _vuRainHue = new float[15];
    private volatile float[]? _vuFillMask;
    private volatile float _vuGlobalBeat;
    private volatile float _vuSpectrumDensity;
    private volatile float _vuTransientFlash;
    private int _vuFillTick;
    private int _vuRainCooldown;
    private float _vuRainHueCursor;
    private float _vuBloomRadius = 2f;
    private float _vuGravityLevel;
    private float _vuGravityPeak;
    private float _vuGravityVelocity;
    private float _vuEnergyBaseline;
    private float _vuRawEnergyAverage;
    private float _vuPreviousRawEnergy;
    private float _vuSpectralFluxAverage = 0.01f;
    private int _vuBeatCooldown;
    private float _vuInputPeak = 0.08f;
    private float _vuVoicePeak = 0.08f;

    // Room pattern engine — headless RgbController for rendering effects
    private RgbController? _roomRgb;
    private string? _activePattern;
    private bool _musicOwnsPattern; // Music Reactive started the pattern because none was selected
    private bool _roomPatternCorsairOnly;
    private DateTime _lastCloudRoomSend = DateTime.MinValue;
    private int? _lastSentRoomTemperatureKelvin;
    private const string RoomTemperaturePatternId = "__temperature__";

    // Room layout
    private AmpUp.Core.Engine.SpatialMapper? _spatialMapper;
    private AmpUp.Core.Engine.ScreenSpatialMapper? _screenSpatialMapper;
    private Controls.RoomCanvasControl? _roomCanvas;
    private Controls.ScreenEdgeControl? _screenEdgeControl;

    // Home Assistant integration (for HA light room sync)
    private HAIntegration? _ha;
    private readonly Dictionary<string, DateTime> _haLastSend = new();

    public void SetHAIntegration(HAIntegration? ha) { _ha = ha; }
    private Color _corsairColor1 = Color.FromRgb(0xFF, 0xD3, 0x00);
    private Color _corsairColor2 = Color.FromRgb(0xFF, 0x70, 0x00);

    // Navigation callback (set by MainWindow to navigate to Settings)
    public Action? NavigateToSettings { get; set; }
    /// <summary>Opens Settings > Integrations on a service ("govee", "homeassistant", ...; "" = last selected).</summary>
    public Action<string>? NavigateToIntegration { get; set; }
    private void OpenIntegrations(string key)
    {
        if (NavigateToIntegration != null) NavigateToIntegration(key);
        else NavigateToSettings?.Invoke();
    }
    public bool IsMusicReactiveActive => _corsairMusicTimer?.IsEnabled == true || _vuFillActive
        || (_roomRgb != null && _activePattern == "AudioReactive");

    public RoomView()
    {
        InitializeComponent();

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Save(); };

        // Google Home and the Govee app can change a light behind AmpUp's
        // back. Refresh while the Room page is visible, regardless of which
        // Room tab is selected. LoadConfig also performs one hidden startup
        // refresh so opening Devices is never required for detection.
        _goveeStateRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _goveeStateRefreshTimer.Tick += async (_, _) =>
        {
            _ = RefreshHaLightStatesAsync();
            await RefreshGoveeDeviceStatesAsync();
        };

        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(RefreshAccentColors);
        Loaded += (_, _) =>
        {
            HookOwnerWindow();
            _goveeStateRefreshTimer.Start();
            _ = RefreshGoveeDeviceStatesAsync();
            _ = RefreshHaLightStatesAsync();
        };
        Unloaded += (_, _) =>
        {
            _goveeStateRefreshTimer.Stop();
            UnhookOwnerWindow();
            StopScreenSyncPreviewTimers();
        };
        IsVisibleChanged += (_, e) =>
        {
            // Only keep the 15s Govee status poll alive while the Room page
            // is actually visible (hidden tab / tray => no wakeups at all).
            if (e.NewValue is true)
            {
                if (IsLoaded) _goveeStateRefreshTimer.Start();
                _ = RefreshGoveeDeviceStatesAsync();
                _ = RefreshHaLightStatesAsync();
            }
            else
            {
                _goveeStateRefreshTimer.Stop();
            }
        };

        BuildTopBar();
        RoomHeaderHost.Content = BuildRoomHeader();
    }

    // ── Hidden-window timer quiesce ─────────────────────────────────────
    // Hide-to-tray uses Hide(), which never raises Unloaded — without these
    // window hooks the screen-sync status/preview timers tick forever with
    // nothing visible. Mirrors the _hwPreviewTimer pattern in MainWindow.

    private Window? _ownerWindow;

    private void HookOwnerWindow()
    {
        var window = Window.GetWindow(this);
        if (window == null || ReferenceEquals(window, _ownerWindow)) return;
        UnhookOwnerWindow(); // guard against duplicate handlers when Loaded re-fires
        _ownerWindow = window;
        window.IsVisibleChanged += OwnerWindow_IsVisibleChanged;
        window.StateChanged += OwnerWindow_StateChanged;
    }

    private void UnhookOwnerWindow()
    {
        if (_ownerWindow == null) return;
        _ownerWindow.IsVisibleChanged -= OwnerWindow_IsVisibleChanged;
        _ownerWindow.StateChanged -= OwnerWindow_StateChanged;
        _ownerWindow = null;
    }

    private void OwnerWindow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        => UpdateScreenSyncTimersForWindowState();

    private void OwnerWindow_StateChanged(object? sender, EventArgs e)
        => UpdateScreenSyncTimersForWindowState();

    private bool IsOwnerWindowQuiesced => !IsLoaded || _ownerWindow == null
        || !_ownerWindow.IsVisible || _ownerWindow.WindowState == WindowState.Minimized;

    private void UpdateScreenSyncTimersForWindowState()
    {
        if (IsOwnerWindowQuiesced)
        {
            _screenSyncStatusTimer?.Stop();
            _screenSyncPreviewTimer?.Stop();
        }
        else
        {
            _screenSyncStatusTimer?.Start();
            _screenSyncPreviewTimer?.Start();
        }
    }

    public void SetSync(AmbienceSync sync)
    {
        _sync = sync;
    }

    public void SetDreamSync(DreamSyncController dreamSync)
    {
        if (_dreamSync != null && _screenSyncZoneColorsHandler != null)
            _dreamSync.OnZoneColors -= _screenSyncZoneColorsHandler;
        if (_dreamSync != null && _screenSyncZoneGridHandler != null)
            _dreamSync.OnZoneGrid -= _screenSyncZoneGridHandler;

        _dreamSync = dreamSync;

        // Wire zone color preview updates
        _screenSyncZoneColorsHandler = colors =>
            Dispatcher.BeginInvoke(() => UpdateDreamZonePreview(colors));
        _dreamSync.OnZoneColors += _screenSyncZoneColorsHandler;

        if (_screenSyncZoneGridHandler != null)
            _dreamSync.OnZoneGrid += _screenSyncZoneGridHandler;
    }

    public void SetCorsairSync(CorsairSync corsairSync)
    {
        _corsairSync = corsairSync;
    }

    public void SetLgMonitor(LgMonitorSync? lgMonitor)
    {
        _lgMonitor = lgMonitor;
    }

    public void LoadConfig(AppConfig config, Action<AppConfig> onSave)
    {
        _loading = true;
        // Spatial distribution is now the only room-effect projection mode.
        // ConfigManager migrates persisted configs too; keep this assignment
        // here so directly supplied/profile configs follow the same contract.
        config.Ambience.SpatialSync = true;
        config.Ambience.HomeAssistantLights ??= new List<HALightConfig>();
        _config = config;
        _onSave = onSave;
        _loading = false;

        // Restore persisted room colors and speed
        try
        {
            if (!string.IsNullOrEmpty(config.Ambience.RoomColor1))
                _roomColor1 = (Color)ColorConverter.ConvertFromString(config.Ambience.RoomColor1);
            if (!string.IsNullOrEmpty(config.Ambience.RoomColor2))
                _roomColor2 = (Color)ColorConverter.ConvertFromString(config.Ambience.RoomColor2);
            _roomEffectSpeed = config.Ambience.RoomEffectSpeed > 0 ? config.Ambience.RoomEffectSpeed : 50;
            _roomTemperatureKelvin = Math.Clamp(config.Ambience.RoomTemperatureKelvin, 1500, 9000);
            _roomColorsAuto = config.Ambience.RoomColorsAuto;
        }
        catch { }

        // Restore active room effect on startup (deferred so sync/dreamSync are wired up first).
        // Skip if screen sync is enabled — it has exclusive control of room lights.
        // Refresh actual Govee power state first so stale PoweredOn values do not wake lights.
        if (!string.IsNullOrEmpty(config.Ambience.RoomEffect)
            && HasRoomEffectTarget(config)
            && !config.Ambience.ScreenSync.Enabled)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
                _ = ResumePersistedRoomEffectOnStartupAsync());
        }

        // Initialize cloud API if enabled and key is configured
        if (config.Ambience.GoveeCloudEnabled && !string.IsNullOrEmpty(config.Ambience.GoveeApiKey))
        {
            _cloudApi?.Dispose();
            _cloudApi = new GoveeCloudApi(config.Ambience.GoveeApiKey);
            _ = FetchCloudDevicesAndRebuild();
        }
        else
        {
            _cloudApi?.Dispose();
            _cloudApi = null;
            _cloudDevices.Clear();
            RebuildDevicePanel();
        }

        // Perform one state query after both config and the cloud fallback are
        // ready. This intentionally runs even if the Room page is not visible:
        // external power changes must be detected at app startup, not only
        // after the user visits Room > Devices.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            _ = RefreshGoveeDeviceStatesAsync(allowHidden: true));

        // The editable room layout is retired. Let AmbienceSync distribute
        // room effects automatically across every active device in order;
        // stale/incomplete legacy placements must not exclude a light.
        _spatialMapper = null;
        _sync?.SetSpatialMapper(null);
    }

    // ── Top Bar ──────────────────────────────────────────────────────

    private Border? _topStatusDot;
    private TextBlock? _topStatusLabel;

    private void BuildTopBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        var settingsBtn = new TextBlock
        {
            Text = "⚙ Settings",
            FontSize = 12,
            Foreground = FindBrush("AccentBrush"),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
            ToolTip = "Go to Settings to configure integrations",
        };
        settingsBtn.MouseLeftButtonUp += (_, _) => OpenIntegrations("");
        row.Children.Add(settingsBtn);

        // Status indicator
        _topStatusDot = new Border
        {
            Width = 8, Height = 8,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 6, 0),
        };
        _topStatusLabel = new TextBlock
        {
            FontSize = 12,
            Style = FindStyle("SecondaryText"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        row.Children.Add(_topStatusDot);
        row.Children.Add(_topStatusLabel);

        Loaded += (_, _) => UpdateTopBarStatus();

        TopBar.Children.Add(row);
    }

    private void UpdateTopBarStatus()
    {
        if (_config == null || _topStatusDot == null || _topStatusLabel == null) return;

        var parts = new List<string>();

        // Govee status
        bool lanEnabled = _config.Ambience.GoveeEnabled;
        bool cloudEnabled = _config.Ambience.GoveeCloudEnabled;
        int lanDevices = _config.Ambience.GoveeDevices.Count;
        int cloudDevices = _cloudDevices.Count;

        if (cloudEnabled && cloudDevices > 0)
            parts.Add($"{cloudDevices} Govee");
        else if (lanEnabled && lanDevices > 0)
            parts.Add($"{lanDevices} Govee (LAN)");

        // Corsair status
        if (_config.Corsair.Enabled && _corsairSync?.IsAvailable == true)
            parts.Add($"{_corsairSync.Devices.Count} iCUE");
        else if (_config.Corsair.Enabled)
            parts.Add("iCUE connecting...");

        if (parts.Count > 0)
        {
            _topStatusDot.Background = Brush("#00E676");
            _topStatusLabel.Text = string.Join(" + ", parts) + " device(s)";
        }
        else if (lanEnabled || cloudEnabled || _config.Corsair.Enabled)
        {
            _topStatusDot.Background = Brush("#FFB800");
            _topStatusLabel.Text = "No devices — configure in Settings";
        }
        else
        {
            _topStatusDot.Background = Brush("#555555");
            _topStatusLabel.Text = "No integrations enabled";
        }
    }

    // ── Cloud Device Fetching ─────────────────────────────────────────

    private async Task FetchCloudDevicesAndRebuild()
    {
        if (_cloudApi == null) return;

        try
        {
            var devices = await _cloudApi.GetDevicesAsync();
            if (devices == null) return;

            Dispatcher.Invoke(() =>
            {
                _cloudDevices = devices;

                // Also enrich LAN devices with cloud names
                if (_config != null)
                    GoveeCloudApi.EnrichLanDevicesWithCloudNames(_config.Ambience.GoveeDevices, devices);
                RebuildDevicePanel();
            });

            // Loaded can fire before LoadConfig has created the cloud client.
            // Re-query once device discovery completes; the refresh method
            // coalesces this request if an earlier LAN-only query is active.
            await RefreshGoveeDeviceStatesAsync(allowHidden: true);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Ambience] Cloud fetch error: {ex.Message}");
            Dispatcher.Invoke(() =>
            {
                DevicePanel.Children.Clear();
                DevicePanel.Children.Add(MakeErrorText($"Failed to load devices: {ex.Message}"));
            });
        }
    }

    // ══════════════════════════════════════════════════════════════════
    // ██  MAIN PANEL — 3-CARD LAYOUT
    // ══════════════════════════════════════════════════════════════════

    private void RebuildDevicePanel()
    {
        DevicePanel.Children.Clear();
        _deviceControls.Clear();
        _sectionHeaders.Clear();
        _dreamZoneSwatches.Clear();

        UpdateTopBarStatus();

        if (_config == null) return;

        bool hasGovee = _config.Ambience.GoveeEnabled || _config.Ambience.GoveeCloudEnabled;
        bool hasCorsair = _config.Corsair.Enabled;
        bool hasAnyDevices = _config.Ambience.GoveeDevices.Count > 0 || _cloudDevices.Count > 0
            || (_corsairSync?.Devices.Count > 0);

        if (_roomTabDock != null)
            _roomTabDock.Visibility = (hasGovee || hasCorsair) ? Visibility.Visible : Visibility.Collapsed;

        if (!hasGovee && !hasCorsair)
        {
            DevicePanel.Children.Add(MakeSetupCard(
                "No integrations enabled",
                "Enable Govee or Corsair iCUE in Settings to get started.",
                "Open Settings", () => OpenIntegrations("govee")));
            return;
        }

        // ── Room Lighting (unified — effects, colors, devices, screen sync) ──
        DevicePanel.Children.Add(BuildRoomCard());

    }

    // ══════════════════════════════════════════════════════════════════
    // ██  CARD 1: ROOM LIGHTING (unified)
    // ══════════════════════════════════════════════════════════════════

    private int _roomTabIndex = 0; // 0=Room Effect, 1=Devices, 2=Screen Sync
    private StackPanel? _roomTabContent;

    private StackPanel? _screenSyncSettingsPanel;
    private StackPanel? _toggleRowContainer;

    // Latest SCREEN SYNC tile status updater — the toggle row can be rebuilt
    // independently of the screen-sync settings panel, so the panel's status
    // timer routes through this field instead of capturing a stale delegate.
    private Action<string, bool>? _screenSyncTileStatusUpdater;

    // Live reference to the ROOM EFFECT tab's effect picker so toggle clicks
    // can sync its enabled/selection state without rebuilding the whole tab.
    private Controls.EffectPickerControl? _roomEffectPicker;

    private Border BuildRoomCard()
    {
        var wrapper = new Border { Margin = new Thickness(0) };
        var stack = new StackPanel();
        wrapper.Child = stack;

        // Dynamic toggle row — rebuilt per tab in RebuildRoomTabContent
        _toggleRowContainer = new StackPanel();
        stack.Children.Add(_toggleRowContainer);

        _roomTabContent = new StackPanel();
        stack.Children.Add(_roomTabContent);

        RebuildRoomTabContent();
        return wrapper;
    }

    // ── Page header + tab dock ──────────────────────────────────────

    private static readonly string[] RoomTabNames = { "ROOM EFFECT", "DEVICES", "SCREEN SYNC" };
    private static readonly MaterialIconKind[] RoomTabIcons =
        { MaterialIconKind.PaletteOutline, MaterialIconKind.LightbulbGroupOutline, MaterialIconKind.MonitorShimmer };

    private IconDock? _roomTabDock;

    /// <summary>Compact page header, same pattern as the Lights page: tile + title + subtitle, tabs, help tip.</summary>
    private FrameworkElement BuildRoomHeader()
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dock = BuildRoomTabDock();
        dock.Margin = new Thickness(0, 0, 12, 0);
        actions.Children.Add(dock);
        actions.Children.Add(RoomHeaderButton(MaterialIconKind.CogOutline, "Integrations",
            "Set up Govee, Corsair iCUE and Home Assistant in Settings", () => OpenIntegrations("")));
        var help = UiKit.HelpTip("Room effects, Music Reactive, VU Fill and Screen Sync all drive the same lights, "
            + "so turning one on hands the lights over from the others. Govee, Corsair iCUE and Home Assistant "
            + "lights are managed on the Devices tab.", "Room lighting");
        return UiKit.PageHeader("Room", "Effects, devices and screen sync for your room lights", actions,
            icon: MaterialIconKind.LightbulbGroupOutline, titleHelp: help);
    }

    private static Border RoomHeaderButton(MaterialIconKind kind, string label, string tooltip, Action onClick)
    {
        var icon = new MaterialIcon { Kind = kind, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        icon.SetResourceReference(MaterialIcon.ForegroundProperty, "AccentBrush");
        var tb = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(icon);
        sp.Children.Add(tb);

        var b = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 7, 14, 7),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            VerticalAlignment = VerticalAlignment.Center,
            Child = sp,
        };
        void Paint(bool hover)
        {
            b.SetResourceReference(Border.BackgroundProperty, hover ? "AccentBg30Brush" : "AccentHover1ABrush");
            b.SetResourceReference(Border.BorderBrushProperty, hover ? "AccentScrollAABrush" : "AccentLabel66Brush");
        }
        Paint(false);
        b.MouseEnter += (_, _) => Paint(true);
        b.MouseLeave += (_, _) => Paint(false);
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    private IconDock BuildRoomTabDock()
    {
        var dock = new IconDock();
        for (int i = 0; i < RoomTabNames.Length; i++)
            dock.AddItem(RoomTabNames[i], RoomTabNames[i], RoomTabIcons[i]);
        dock.SelectedIndex = _roomTabIndex;
        dock.SelectionChanged += (_, _) =>
        {
            if (dock.SelectedIndex < 0 || _roomTabIndex == dock.SelectedIndex) return;
            _roomTabIndex = dock.SelectedIndex;
            RebuildRoomTabContent();
        };
        _roomTabDock = dock;
        return dock;
    }

    private void RebuildRoomTabContent()
    {
        if (_roomTabContent == null || _config == null) return;
        _loading = true;
        _roomTabContent.Children.Clear();
        _toggleRowContainer?.Children.Clear();

        // Build tab-specific toggle row (floating, no card wrapper)
        if (_toggleRowContainer != null && _roomTabIndex == 0)
        {
            var toggleRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
            BuildTabToggleRow(toggleRow, _roomTabIndex);
            _toggleRowContainer.Children.Add(toggleRow);
            BuildToggleSettingsRow(_toggleRowContainer);
        }

        // Screen Sync preview/status timers only live while the SCREEN SYNC tab is shown
        if (_roomTabIndex != 2)
        {
            StopScreenSyncPreviewTimers();
            _screenSyncSettingsPanel = null;
            _screenSyncTileStatusUpdater = null;
        }

        switch (_roomTabIndex)
        {
            case 0: BuildRoomEffectTab(_roomTabContent); break;
            case 1: BuildDevicesTab(_roomTabContent); break;
            case 2: BuildScreenSyncTab(_roomTabContent); break;
        }
        _loading = false;

        if (_roomTabIndex == 1)
            _ = RefreshGoveeDeviceStatesAsync();
    }

    /// <summary>
    /// Rebuilds only the toggle tiles + their settings sub-row in place.
    /// The toggle callbacks used to call RebuildRoomTabContent(), which tears
    /// down the entire 6,600-line tab (including the EffectPickerControl and
    /// its dozens of animated preview tiles) on every click. The interlock
    /// side-effects (Screen Sync / Game Mode stopping Music Reactive + VU Fill
    /// etc.) still run inside the toggle callbacks — only the UI refresh is
    /// targeted now.
    /// </summary>
    private void RefreshToggleRow()
    {
        if (_toggleRowContainer == null || _config == null) return;
        if (_roomTabIndex != 0) { RebuildRoomTabContent(); return; }

        _loading = true;
        _toggleRowContainer.Children.Clear();
        var toggleRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
        BuildTabToggleRow(toggleRow, _roomTabIndex);
        _toggleRowContainer.Children.Add(toggleRow);
        BuildToggleSettingsRow(_toggleRowContainer);

        // Keep the (untouched) effect picker in sync with the new toggle state
        if (_roomEffectPicker != null)
        {
            _roomEffectPicker.IsEnabled = true;
            _roomEffectPicker.Opacity = 1.0;
            if (_activePattern == null || _activePattern == "__sync__"
                || _activePattern == RoomTemperaturePatternId)
                _roomEffectPicker.SelectedIndex = -1;
            else if (Enum.TryParse<LightEffect>(_activePattern, true, out var eff))
                _roomEffectPicker.SelectedEffect = eff; // setter doesn't raise SelectionChanged
        }
        _loading = false;
    }

    private void BuildTabToggleRow(WrapPanel row, int tabIndex)
    {
        if (tabIndex != 0 || _config == null) return; // Only Room Effect tab has toggle row

        // Amp Up sync
        bool syncActive = _activePattern == "__sync__";
        row.Children.Add(BuildToggleTile(MaterialIconKind.LinkVariant, "AMP UP", "Mirror knob LEDs to room",
            syncActive, on =>
            {
                if (_config == null) return;
                if (on) { StopScreenSyncForUserMode(); StopVuFill(); ResumeAllGoveeSync(); StopRoomPattern(); _activePattern = "__sync__"; _config.Ambience.LinkToLights = true; _config.Corsair.LightSyncMode = "vu_reactive"; }
                else { _activePattern = null; _config.Ambience.LinkToLights = false; _config.Corsair.LightSyncMode = "static"; }
                QueueSave(); RefreshToggleRow();
            }, Color.FromRgb(0x69, 0xF0, 0xAE)));

        // Music Reactive
        bool globalMusic = _corsairMusicTimer?.IsEnabled == true && !_vuFillActive;
        row.Children.Add(BuildToggleTile(MaterialIconKind.MusicNote, "MUSIC REACTIVE", "Make the selected effect dance to the beat",
            globalMusic, on =>
            {
                if (_loading) return;
                if (on) { StopScreenSyncForUserMode(); StopVuFill(); StartGlobalMusicSync(); }
                else { StopCorsairMusicSync(); if (_musicOwnsPattern) StopRoomPattern(); }
                QueueSave(); RefreshToggleRow();
            }, Color.FromRgb(0xFF, 0xB8, 0x00)));

        // VU Fill — layer audio-driven masks over the selected room effect
        row.Children.Add(BuildToggleTile(MaterialIconKind.Equalizer, "VU FILL", "Layer music energy over the selected effect",
            _vuFillActive, on =>
            {
                if (_loading) return;
                if (on) { StopScreenSyncForUserMode(); StopCorsairMusicSync(); StartVuFill(); }
                else StopVuFill();
                QueueSave(); RefreshToggleRow();
            }, Color.FromRgb(0xFF, 0x40, 0x81)));

        // Game Mode — same setting as the SCREEN SYNC tab's Game Mode card (tabs rebuild on
        // switch, so both always show the current state).
        row.Children.Add(BuildToggleTile(MaterialIconKind.GamepadVariant, "GAME MODE", "Screen Sync while a fullscreen game is focused",
            _config.Ambience.GameModeEnabled, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.GameModeEnabled = on;
                QueueSave(); RefreshToggleRow();
            }, Color.FromRgb(0xFF, 0x6B, 0x35)));
    }

    // ── Lighting modes (shared by the Room tiles and the room_* mode button actions) ──

    public bool IsScreenSyncOn => _config?.Ambience.ScreenSync.Enabled == true;
    public bool IsVuFillOn => _vuFillActive;
    public bool IsMusicReactiveOn => _corsairMusicTimer?.IsEnabled == true && !_vuFillActive;
    public bool IsGameModeOn => _config?.Ambience.GameModeEnabled == true;

    /// <summary>Flips one lighting mode exactly as its Room page toggle does.
    /// <paramref name="mode"/> is the button action id (room_screen_sync, room_vu_fill,
    /// room_music_reactive, room_game_mode). Must run on the UI thread.</summary>
    public void ToggleLightingMode(string mode)
    {
        if (_config == null) return;
        switch (mode)
        {
            case "room_screen_sync":
                SetScreenSyncEnabled(!IsScreenSyncOn);
                break;
            case "room_vu_fill":
                if (_vuFillActive) StopVuFill();
                else { StopScreenSyncForUserMode(); StopCorsairMusicSync(); StartVuFill(); }
                QueueSave();
                break;
            case "room_music_reactive":
                if (IsMusicReactiveOn)
                {
                    StopCorsairMusicSync();
                    if (_musicOwnsPattern) StopRoomPattern();
                }
                else { StopScreenSyncForUserMode(); StopVuFill(); StartGlobalMusicSync(); }
                QueueSave();
                break;
            case "room_game_mode":
                _config.Ambience.GameModeEnabled = !_config.Ambience.GameModeEnabled;
                QueueSave();
                break;
            default:
                return;
        }
        if (_roomTabIndex == 0) RefreshToggleRow();
        else RebuildRoomTabContent();
    }

    /// <summary>
    /// Screen Sync, Music Reactive, VU Fill and the AMP UP mirror all drive the same lights.
    /// Turning Screen Sync on already stops the others; this is the other direction, so
    /// turning an audio mode on hands the lights back from Screen Sync instead of both
    /// sending frames at once (the lights flash white and flicker between them).
    /// </summary>
    private void StopScreenSyncForUserMode()
    {
        if (IsScreenSyncOn) SetScreenSyncEnabled(false);
    }

    private void SetScreenSyncEnabled(bool on)
    {
        if (_config == null) return;
        _config.Ambience.ScreenSync.Enabled = on;
        // A manual toggle is the user's choice — Game Mode must not undo it on game exit.
        _config.Ambience.GameModeOwnsScreenSync = false;
        if (on)
        {
            // Stop everything so screen sync has exclusive control
            StopCorsairMusicSync();
            StopVuFill();
            ResumeAllGoveeSync();
            StopRoomPattern();
            _config.Ambience.LinkToLights = false;
            if (_config.Corsair.Enabled)
                _config.Corsair.LightSyncMode = "dreamview";
        }
        else
        {
            // DreamSync.Stop() disables segments — clear AmbienceSync tracking
            _sync?.ClearAllSegmentTracking();
            if (_config.Corsair.Enabled)
                _config.Corsair.LightSyncMode = "vu_reactive";
            // Restart the room effect if one was selected
            if (_activePattern != null && _activePattern != "__sync__")
                StartRoomPattern(_activePattern);
        }
        _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
        QueueSave();
    }

    // ── ROOM EFFECT TAB (unified: effect + palette + direction + canvas) ──

    /// <summary>
    /// Settings row below toggle tiles — SPEED/BRIGHTNESS sliders, Music Reactive sensitivity, VU Fill mode pills.
    /// </summary>
    private void BuildToggleSettingsRow(StackPanel container)
    {
        if (_config == null) return;
        bool globalMusic = _corsairMusicTimer?.IsEnabled == true && !_vuFillActive;
        bool hasEffect = _activePattern != null && _activePattern != "__sync__";

        // ── Full-width slider row: SENSITIVITY (if music reactive) + SPEED + BRIGHTNESS ──
        if (hasEffect || globalMusic || _vuFillActive)
        {
            var ac = ThemeManager.Accent;
            var dimBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));
            var acBrush = new SolidColorBrush(ac);

            // Helper: build a labeled slider cell (label above, slider + value below)
            UIElement MakeSliderCell(string label, StyledSlider slider, TextBlock valLabel)
            {
                var cell = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
                cell.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = dimBrush, Margin = new Thickness(0, 0, 0, 4) });
                var row = new DockPanel();
                DockPanel.SetDock(valLabel, Dock.Right);
                row.Children.Add(valLabel);
                row.Children.Add(slider);
                cell.Children.Add(row);
                return cell;
            }

            var slidersGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            int col = 0;

            // SENSITIVITY (for either audio-reactive overlay)
            if (globalMusic || _vuFillActive)
            {
                slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var sensSlider = new StyledSlider
                {
                    Minimum = 1, Maximum = 100, Value = _config.Ambience.MusicSensitivity,
                    Height = 28, AccentColor = ac, ShowLabel = false, HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                var sensLabel = new TextBlock { Text = $"{_config.Ambience.MusicSensitivity}%", FontSize = 11,
                    Foreground = acBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                sensSlider.ValueChanged += (_, _) =>
                {
                    if (_loading || _config == null) return;
                    _config.Ambience.MusicSensitivity = (int)sensSlider.Value;
                    sensLabel.Text = $"{(int)sensSlider.Value}%";
                    QueueSave();
                };
                var sensCell = MakeSliderCell("SENSITIVITY", sensSlider, sensLabel);
                Grid.SetColumn(sensCell as FrameworkElement, col);
                slidersGrid.Children.Add(sensCell);
                col++;
            }

            // SPEED
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var speedSlider = new StyledSlider
            {
                Minimum = 1, Maximum = 100, Value = _roomEffectSpeed,
                Height = 28, AccentColor = ac, ShowLabel = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var speedLabel = new TextBlock { Text = $"{_roomEffectSpeed}%", FontSize = 11,
                Foreground = acBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            speedSlider.ValueChanged += (_, _) =>
            {
                if (_loading) return;
                _roomEffectSpeed = (int)speedSlider.Value;
                speedLabel.Text = $"{_roomEffectSpeed}%";
                if (_config != null) _config.Ambience.RoomEffectSpeed = _roomEffectSpeed;
                if (_roomRgb != null && Enum.TryParse<LightEffect>(_activePattern, true, out var eff2))
                {
                    // Same color rules as StartRoomPattern, so moving the slider doesn't recolor the effect
                    bool autoColors = _roomColorsAuto && !_musicOwnsPattern && eff2 != LightEffect.SingleColor;
                    var (c1, c2) = autoColors ? GetEffectDefaultColors(eff2) : (_roomColor1, _roomColor2);
                    _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                    {
                        Enabled = true, Effect = eff2,
                        R = c1.R, G = c1.G, B = c1.B,
                        R2 = c2.R, G2 = c2.G, B2 = c2.B,
                        EffectSpeed = _roomEffectSpeed,
                        PaletteName = autoColors || eff2 == LightEffect.SingleColor ? "" : _roomPalette.Name,
                    });
                }
                QueueSave();
            };
            var speedCell = MakeSliderCell("SPEED", speedSlider, speedLabel);
            Grid.SetColumn(speedCell as FrameworkElement, col);
            slidersGrid.Children.Add(speedCell);
            col++;

            // BRIGHTNESS
            slidersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var brightSlider = new StyledSlider
            {
                Minimum = 1, Maximum = 100, Value = _config.Ambience.BrightnessScale,
                Height = 28, AccentColor = ac, ShowLabel = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var brightLabel = new TextBlock { Text = $"{_config.Ambience.BrightnessScale}%", FontSize = 11,
                Foreground = acBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            brightSlider.ValueChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                int pct = (int)brightSlider.Value;
                _config.Ambience.BrightnessScale = pct;
                brightLabel.Text = $"{pct}%";
                foreach (var dev in _config.Ambience.GoveeDevices)
                {
                    dev.BrightnessScale = pct;
                    if (!string.IsNullOrWhiteSpace(dev.Ip) && dev.PoweredOn)
                    {
                        bool segmentSynced = AmbienceSync.GetSegmentCount(dev) > 0
                            && dev.UseSegmentProtocol
                            && dev.SyncWithAmpUp;
                        if (!segmentSynced)
                            _ = AmbienceSync.SendBrightnessAsync(dev.Ip, pct);
                    }
                }
                QueueSave();
            };
            var brightCell = MakeSliderCell("BRIGHTNESS", brightSlider, brightLabel);
            Grid.SetColumn(brightCell as FrameworkElement, col);
            slidersGrid.Children.Add(brightCell);

            container.Children.Add(slidersGrid);
        }

        if (globalMusic)
        {
            var accent = Color.FromRgb(0xFF, 0xB8, 0x00);
            var styles = new[] {
                (MusicReactiveStyle.BassFlash, "Bass Flash", LightEffect.Pulse, "The whole room flashes on each bass hit, nothing else"),
                (MusicReactiveStyle.Groove, "Groove", LightEffect.RippleRoom, "Kicks punch the room, snares ripple outward, hats sparkle"),
                (MusicReactiveStyle.Waves,  "Waves",  LightEffect.Wave,       "Dark room: kicks roll outward and snares roll back in"),
            };
            var styleWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (style, label, effect, tip) in styles)
            {
                styleWrap.Children.Add(BuildModeTile(label, tip, effect, accent,
                    _config.Ambience.MusicStyle == style, () =>
                    {
                        if (_config == null) return;
                        _config.Ambience.MusicStyle = style;
                        QueueSave(); RefreshToggleRow();
                    }));
            }
            container.Children.Add(MakeSectionCard("MUSIC REACTIVE STYLE", styleWrap));

            var colorWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (multi, label, effect, tip) in new[] {
                (true,  "Multicolor",    LightEffect.RainbowWave,  "A spread of colors that moves along with the beat"),
                (false, "Effect colors", LightEffect.GradientFlow, "Use the colors of the selected room effect"),
            })
            {
                colorWrap.Children.Add(BuildModeTile(label, tip, effect, accent,
                    _config.Ambience.MusicMultiColor == multi, () =>
                    {
                        if (_config == null) return;
                        _config.Ambience.MusicMultiColor = multi;
                        QueueSave(); RefreshToggleRow();
                    }));
            }
            container.Children.Add(MakeSectionCard("MUSIC REACTIVE COLORS", colorWrap));
        }

        if (_vuFillActive)
        {
            var accent = Color.FromRgb(0xFF, 0x40, 0x81);
            var modes = new[] {
                (VuFillMode.Classic,  "Voice Glow", "Vocal flashes ripple through the selected room colors"),
                (VuFillMode.Split,    "Mirror EQ",  "A mirrored full-spectrum equalizer with peak sparkle"),
                (VuFillMode.Rainfall, "Beat Rain",  "Transient-triggered color rain with layered trails"),
                (VuFillMode.Pulse,    "Bass Bloom", "Bass hits bloom outward from the center of the room"),
                (VuFillMode.Spectrum, "Prism EQ",   "Fifteen independent frequency bands paint the room"),
                (VuFillMode.Drip,     "Gravimeter", "A gravity-driven volume column with a falling peak dot"),
            };
            var tileWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (mode, label, tip) in modes)
            {
                var previewEffect = mode switch
                {
                    VuFillMode.Classic  => LightEffect.Equalizer,
                    VuFillMode.Split    => LightEffect.DNA,
                    VuFillMode.Rainfall => LightEffect.Rainfall,
                    VuFillMode.Pulse    => LightEffect.Pulse,
                    VuFillMode.Spectrum => LightEffect.Equalizer,
                    VuFillMode.Drip     => LightEffect.Drip,
                    _ => LightEffect.Equalizer,
                };
                var capturedMode = mode;
                var tile = BuildModeTile(label, tip, previewEffect, accent, _config.Ambience.VuFillMode == mode, () =>
                {
                    if (_config == null) return;
                    _config.Ambience.VuFillMode = capturedMode;
                    ResetVuVisualState();
                    _vuFillMask = null;
                    _vuGlobalBeat = 0.15f;
                    _vuInputPeak = 0.08f;
                    _vuVoicePeak = 0.08f;
                    QueueSave(); RefreshToggleRow(); // re-renders the mode pills' active state
                });
                tileWrap.Children.Add(tile);
            }
            container.Children.Add(MakeSectionCard("VU FILL MODE", tileWrap));
            container.Children.Add(MakeSectionCard("VU VISUALIZER TUNING", BuildVuTuningPanel(accent)));
        }
    }

    /// <summary>Small preview tile for picking a VU Fill mode or Music Reactive style.</summary>
    private Border BuildModeTile(
        string label, string tip, LightEffect previewEffect, Color accent, bool active, Action onClick)
    {
        var tileLabel = new TextBlock
        {
            Text = label, FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Foreground = active ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            Margin = new Thickness(0, 3, 0, 0),
        };
        var preview = new Controls.EffectPreviewControl
        {
            Width = 68, Height = 30,
            EffectKind = previewEffect,
            TileColor = accent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
            Opacity = active ? 1.0 : 0.65,
        };
        var tileContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        tileContent.Children.Add(preview);
        tileContent.Children.Add(tileLabel);
        var tile = new Border
        {
            Width = 82,
            Background = active ? new SolidColorBrush(Color.FromArgb(0x2C, accent.R, accent.G, accent.B))
                : FindBrush("InputBgBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 5, 4, 5),
            Margin = new Thickness(2),
            Cursor = Cursors.Hand,
            Child = tileContent,
            ToolTip = tip,
        };
        tile.MouseLeftButtonUp += (_, _) => onClick();
        var lift = new TranslateTransform(0, 0);
        tile.RenderTransform = lift;
        tile.MouseEnter += (_, _) =>
        {
            lift.Y = -1;
            if (!active) tile.Background = new SolidColorBrush(Color.FromArgb(0x16, accent.R, accent.G, accent.B));
        };
        tile.MouseLeave += (_, _) =>
        {
            lift.Y = 0;
            if (!active) tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        };
        return tile;
    }

    private UIElement BuildVuTuningPanel(Color accent)
    {
        if (_config == null) return new Border();

        var root = new StackPanel();
        var rangeLabel = new TextBlock
        {
            FontSize = 12,
            Foreground = FindBrush("TextSecBrush"),
            Margin = new Thickness(2, 0, 0, 7),
        };
        VuFillMode mode = _config.Ambience.VuFillMode;
        bool classicVoiceMode = mode == VuFillMode.Classic;
        bool fullSpectrumMode = mode is VuFillMode.Split or VuFillMode.Spectrum;
        bool usesBeatBand = mode is VuFillMode.Rainfall or VuFillMode.Pulse or VuFillMode.Drip;
        void UpdateRangeLabel()
        {
            if (_config == null) return;
            if (classicVoiceMode)
            {
                rangeLabel.Text = "Voice Glow follows vocals from 250–6,000 Hz and flashes across the whole room";
                return;
            }
            if (fullSpectrumMode)
            {
                rangeLabel.Text = "Live 15-band spectrum from 40 Hz–16 kHz  •  each frequency moves independently";
                return;
            }
            int half = _config.Ambience.VuBeatWidthHz / 2;
            int low = Math.Max(20, _config.Ambience.VuBeatFrequencyHz - half);
            int high = _config.Ambience.VuBeatFrequencyHz + half;
            rangeLabel.Text = $"Listening for beats from {low:N0}–{high:N0} Hz  •  drag vertically or use the mouse wheel";
        }
        UpdateRangeLabel();
        root.Children.Add(rangeLabel);

        var dials = new WrapPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(dials);

        void AddDial(
            string label, double minimum, double maximum, double value, double step,
            string suffix, string tip, Action<int> changed)
        {
            var dial = new Controls.TuningDialControl
            {
                Minimum = minimum,
                Maximum = maximum,
                Value = Math.Clamp(value, minimum, maximum),
                Step = step,
                Suffix = suffix,
                AccentColor = accent,
                Width = 68,
                Height = 68,
                HorizontalAlignment = HorizontalAlignment.Center,
                ToolTip = tip,
            };
            dial.ValueChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                changed((int)Math.Round(dial.Value));
                UpdateRangeLabel();
                QueueSave();
            };

            var cell = new StackPanel
            {
                Width = 96,
                Margin = new Thickness(2, 0, 4, 7),
                ToolTip = tip,
            };
            cell.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = FindBrush("TextSecBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2),
            });
            cell.Children.Add(dial);
            dials.Children.Add(cell);
        }

        var ambience = _config.Ambience;
        if (usesBeatBand)
        {
            AddDial("BEAT FREQ", 30, 500, ambience.VuBeatFrequencyHz, 5, "Hz",
                "Center frequency that drives transient peaks and bass movement",
                value =>
                {
                    ambience.VuBeatFrequencyHz = value;
                    _vuInputPeak = 0.08f;
                });
            AddDial("BAND WIDTH", 20, 500, ambience.VuBeatWidthHz, 10, "Hz",
                "Width of the frequency window around Beat Freq",
                value =>
                {
                    ambience.VuBeatWidthHz = value;
                    _vuInputPeak = 0.08f;
                });
        }
        AddDial(classicVoiceMode ? "VOICE GATE" : "NOISE GATE", 0, 60, ambience.VuBeatGate, 1, "%",
            classicVoiceMode
                ? "Ignore quiet vocal-range energy below this level"
                : "Ignore background energy below this level",
            value => ambience.VuBeatGate = value);
        AddDial("ATTACK", 0, 200, ambience.VuAttackMs, 5, "ms",
            "How quickly lights jump up when a beat arrives; lower is snappier",
            value => ambience.VuAttackMs = value);
        AddDial("RELEASE", 40, 800, ambience.VuReleaseMs, 10, "ms",
            "How long the room takes to fade after a beat",
            value => ambience.VuReleaseMs = value);
        if (ambience.VuFillMode == VuFillMode.Rainfall)
        {
            AddDial("RAIN DENSITY", 1, 5, ambience.VuDropDensity, 1, "",
                "How many layered droplets strong transients launch",
                value => ambience.VuDropDensity = value);
            AddDial("TRAIL", 10, 100, ambience.VuTrailLength, 1, "%",
                "How long each colored droplet glows while falling",
                value => ambience.VuTrailLength = value);
            AddDial("BEAT FLASH", 0, 100, ambience.VuBeatFlash, 1, "%",
                "Strength of the full-room multicolor flash on each detected beat",
                value => ambience.VuBeatFlash = value);
        }
        else if (ambience.VuFillMode == VuFillMode.Drip)
        {
            AddDial("GRAVITY", 1, 5, ambience.VuDropDensity, 1, "",
                "How quickly the floating peak dot falls after a hit",
                value => ambience.VuDropDensity = value);
            AddDial("PEAK HOLD", 10, 100, ambience.VuTrailLength, 1, "%",
                "How long the peak dot hangs before gravity pulls it down",
                value => ambience.VuTrailLength = value);
            AddDial("SPARK", 0, 100, ambience.VuBeatFlash, 1, "%",
                "White-hot sparkle added to transient peaks",
                value => ambience.VuBeatFlash = value);
        }
        else if (ambience.VuFillMode == VuFillMode.Pulse)
        {
            AddDial("BLOOM", 0, 100, ambience.VuBeatFlash, 1, "%",
                "Strength of the center-out wave launched by each hit",
                value => ambience.VuBeatFlash = value);
        }

        return root;
    }

    // Tab index: 0=Favorites, 1=Static, 2=Animated, 3=Reactive, 4=Scenes, 5=Temperature
    private int _effectCategory = 4; // default to Scenes
    private const int TemperatureCategoryIndex = 5;

    // COLORS auto mode — scenes use their own signature colors instead of the custom palette
    private bool _roomColorsAuto;

    /// <summary>
    /// Map our room-tab index (0=Favorites, 1=Static...4=Global) to the EffectPickerControl's
    /// internal category index (0=Static...3=Global, 4=Favorites).
    /// </summary>
    private static int TabIndexToPickerCategory(int tabIdx)
    {
        if (tabIdx == 0) return Controls.EffectPickerControl.FavoritesCategoryIndex;
        if (tabIdx == TemperatureCategoryIndex) return 0;
        return tabIdx - 1;
    }

    /// <summary>
    /// Effects whose colors are fully hardcoded — the palette has no effect on the output,
    /// so we hide the palette editor + presets for these to reduce UI clutter.
    /// </summary>
    private static readonly HashSet<LightEffect> PaletteIgnoredEffects = new()
    {
        // Global hardcoded
        LightEffect.Aurora,
        LightEffect.Ocean,
        LightEffect.FireWall,
        LightEffect.NebulaDrift,
        LightEffect.Plasma,
        LightEffect.RainbowScanner,
        // Rainbow-based effects (hardcoded rainbow hues)
        LightEffect.RainbowWave,
        LightEffect.RainbowCycle,
        LightEffect.RainbowWheel,
        LightEffect.RainbowFill,
        // HSV-generated room sweep effects
        LightEffect.Vortex,
        LightEffect.Shockwave,
        LightEffect.Tidal,
        LightEffect.Prism,
        LightEffect.EmberDrift,
        LightEffect.Glitch,
    };

    private static bool EffectIgnoresPalette(LightEffect e) => PaletteIgnoredEffects.Contains(e);

    /// <summary>
    /// Signature color pair for an effect — the same colors its preview tile renders with.
    /// Used by the COLORS auto mode so each scene shows its designed look instead of the
    /// user's custom palette.
    /// </summary>
    private static (Color C1, Color C2) GetEffectDefaultColors(LightEffect e)
    {
        var c1 = Controls.EffectPickerControl.EffectColors.TryGetValue(e, out var pc)
            ? pc : ThemeManager.Accent;
        return (c1, Controls.EffectPickerControl.GetCompanionColor(e, c1));
    }

    private void BuildRoomEffectTab(StackPanel stack)
    {
        if (_config == null) return;

        // ════════════════════════════════════════════════════════════
        // EFFECT card — Category tabs + Effect picker
        // ════════════════════════════════════════════════════════════

        // Category tab bar — Material underline style
        var categoryBarContainer = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 0, 8),
        };
        categoryBarContainer.SetResourceReference(Border.BorderBrushProperty, "InputBgBrush");
        var categoryTabBar = new StackPanel { Orientation = Orientation.Horizontal };
        // Tab index → visible-category index in EffectPickerControl:
        //   0 → 4 (favorites), 1 → 0 (static), 2 → 1 (anim), 3 → 2 (react), 4 → 3 (global)
        var categoryNames = new[] { "FAVORITES", "STATIC", "ANIMATED", "REACTIVE", "SCENES", "TEMPERATURE" };
        var categoryTabs = new Border[categoryNames.Length];

        var effectPicker = new Controls.EffectPickerControl(showGlobal: true)
        {
            Margin = new Thickness(0, 0, 0, 0),
            IsEnabled = true,
            Opacity = 1.0,
        };
        _roomEffectPicker = effectPicker; // RefreshToggleRow syncs enabled/selection state in place

        // Load persisted favorites into the picker
        var favList = new List<LightEffect>();
        foreach (var name in _config.FavoriteEffects)
        {
            if (Enum.TryParse<LightEffect>(name, true, out var fe))
                favList.Add(fe);
        }
        effectPicker.SetFavorites(favList);

        // Persist favorite toggles
        effectPicker.FavoritesChanged += (_, favs) =>
        {
            if (_config == null) return;
            _config.FavoriteEffects = favs.Select(f => f.ToString()).ToList();
            QueueSave();
        };

        if (_activePattern != null && _activePattern != "__sync__" && _activePattern != RoomTemperaturePatternId)
            effectPicker.SelectedEffect = Enum.TryParse<LightEffect>(_activePattern, true, out var eff) ? eff : LightEffect.SingleColor;

        // Auto-detect category from selected effect (maps static=0..global=3 → tab index 1..4)
        if (_activePattern == RoomTemperaturePatternId)
        {
            _effectCategory = TemperatureCategoryIndex;
        }
        else if (_activePattern != null && _activePattern != "__sync__" && Enum.TryParse<LightEffect>(_activePattern, true, out var selEff))
        {
            int detectedCat = GetEffectCategory(selEff);
            if (detectedCat >= 0) _effectCategory = detectedCat + 1;
        }

        var temperaturePanel = BuildTemperaturePanel();
        temperaturePanel.Visibility = _effectCategory == TemperatureCategoryIndex ? Visibility.Visible : Visibility.Collapsed;
        effectPicker.Visibility = _effectCategory == TemperatureCategoryIndex ? Visibility.Collapsed : Visibility.Visible;

        // Forward-declared so tab clicks and SelectionChanged can toggle the lower color controls.
        Border? paletteSection = null;
        PaletteEditorControl? paletteEditorRef = null;
        Border? singleColorSwatchRef = null;
        Border? autoPillRef = null;
        Action? refreshAutoPill = null;

        for (int ci = 0; ci < categoryNames.Length; ci++)
        {
            bool active = _effectCategory == ci;
            var accent = ThemeManager.Accent;
            var tab = new Border
            {
                Padding = new Thickness(18, 8, 18, 8),
                Cursor = Cursors.Hand,
                BorderBrush = new SolidColorBrush(active ? accent : Colors.Transparent),
                BorderThickness = new Thickness(0, 0, 0, 2),
                Background = new SolidColorBrush(Colors.Transparent),
            };
            tab.Child = new TextBlock
            {
                Text = categoryNames[ci], FontSize = 10,
                FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = active ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0)),
            };
            categoryTabs[ci] = tab;
            int capturedCat = ci;

            // Hover state for inactive tabs
            tab.MouseEnter += (_, _) =>
            {
                if (_effectCategory != capturedCat && tab.Child is TextBlock t)
                    t.Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8));
            };
            tab.MouseLeave += (_, _) =>
            {
                if (_effectCategory != capturedCat && tab.Child is TextBlock t)
                    t.Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
            };

            tab.MouseLeftButtonUp += (_, _) =>
            {
                _effectCategory = capturedCat;
                bool showTemperature = capturedCat == TemperatureCategoryIndex;
                effectPicker.Visibility = showTemperature ? Visibility.Collapsed : Visibility.Visible;
                temperaturePanel.Visibility = showTemperature ? Visibility.Visible : Visibility.Collapsed;
                if (paletteSection != null)
                    paletteSection.Visibility = showTemperature ? Visibility.Collapsed : Visibility.Visible;
                if (!showTemperature)
                    effectPicker.SetVisibleCategory(TabIndexToPickerCategory(capturedCat));
                else
                    SendRoomTemperature(_roomTemperatureKelvin);
                // Update tab visuals
                var ac = ThemeManager.Accent;
                for (int j = 0; j < categoryTabs.Length; j++)
                {
                    bool isActive = j == capturedCat;
                    categoryTabs[j].BorderBrush = new SolidColorBrush(isActive ? ac : Colors.Transparent);
                    var tb = (TextBlock)categoryTabs[j].Child;
                    tb.FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold;
                    tb.Foreground = isActive ? new SolidColorBrush(ac) : new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
                }
            };
            categoryTabBar.Children.Add(tab);
        }
        categoryBarContainer.Child = categoryTabBar;

        // Set initial visible category
        if (_effectCategory != TemperatureCategoryIndex)
            effectPicker.SetVisibleCategory(TabIndexToPickerCategory(_effectCategory));

        stack.Children.Add(MakeSectionCard("EFFECT", categoryBarContainer, effectPicker, temperaturePanel));

        effectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            var effect = effectPicker.SelectedEffect;
            StopScreenSyncForUserMode(); // picking an effect means "show this", not "fight Screen Sync"
            // Run SingleColor through the pattern loop too — otherwise the Govee
            // device falls out of razer mode after a few seconds (no keepalive frames).
            // For SingleColor we collapse both colors to _roomColor1 so every LED is uniform.
            if (effect == LightEffect.SingleColor)
                StartRoomPattern(effect.ToString(), _roomColor1, _roomColor1);
            else
                StartRoomPattern(effect.ToString());
            if (_config != null)
            {
                _config.Ambience.LinkToLights = false;
                _activePattern = effect.ToString();
            }
            // Hide the palette section for effects whose colors are hardcoded
            if (paletteSection != null)
            {
                paletteSection.Visibility = EffectIgnoresPalette(effect)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
            // Swap between single-color swatch and multi-stop editor based on effect
            bool isSingle = effect == LightEffect.SingleColor;
            if (paletteEditorRef != null)
                paletteEditorRef.Visibility = isSingle ? Visibility.Collapsed : Visibility.Visible;
            if (autoPillRef != null)
                autoPillRef.Visibility = isSingle ? Visibility.Collapsed : Visibility.Visible;
            if (singleColorSwatchRef != null)
            {
                singleColorSwatchRef.Visibility = isSingle ? Visibility.Visible : Visibility.Collapsed;
                if (isSingle)
                    SetPillColor(singleColorSwatchRef, _roomColor1);
            }
        };

        // ════════════════════════════════════════════════════════════
        // COLORS card — palette editor, single-color swatch, preset tiles
        // ════════════════════════════════════════════════════════════

        var paletteEditor = new PaletteEditorControl
        {
            Palette = _roomPalette,
            Margin = new Thickness(0, 4, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        paletteEditor.PaletteChanged += palette =>
        {
            if (_loading) return;
            // Touching the palette (stop edit or preset click) takes over from auto colors
            if (_roomColorsAuto)
            {
                _roomColorsAuto = false;
                if (_config != null) _config.Ambience.RoomColorsAuto = false;
                refreshAutoPill?.Invoke();
            }
            _roomPalette = palette;
            if (palette.Stops.Count >= 2)
            {
                var sorted = palette.Stops.OrderBy(s => s.Position).ToList();
                _roomColor1 = Color.FromRgb(sorted[0].R, sorted[0].G, sorted[0].B);
                _roomColor2 = Color.FromRgb(sorted[^1].R, sorted[^1].G, sorted[^1].B);
            }
            if (_activePattern != null && _activePattern != "__sync__")
                StartRoomPattern(_activePattern);
        };
        paletteEditor.StopClicked += (stopIdx, currentColor) =>
        {
            var dialog = new ColorPickerDialog(currentColor) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => paletteEditor.UpdateSelectedStopColor(c);
            dialog.ShowDialog();
            paletteEditor.ClearSelection();
        };

        // ── Single-color swatch picker (only visible when SingleColor effect is selected) ──
        Border singleColorSwatch = null!;
        singleColorSwatch = MakeColorPill("COLOR", _roomColor1, "Click to pick a solid color", () =>
        {
            var dialog = new ColorPickerDialog(_roomColor1) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c =>
            {
                _roomColor1 = c;
                _roomColor2 = c; // keep in sync so the pattern loop renders uniform
                SetPillColor(singleColorSwatch, c);
                // Restart pattern with new color so continuous frames push it
                if (_activePattern == "SingleColor")
                    StartRoomPattern("SingleColor", c, c);
            };
            dialog.ShowDialog();
        });
        singleColorSwatch.Margin = new Thickness(0, 4, 0, 10);
        singleColorSwatch.HorizontalAlignment = HorizontalAlignment.Left;
        singleColorSwatch.Visibility = Visibility.Collapsed;

        // ── AUTO pill — scenes use their own signature colors, palette stays out of the way ──
        var autoPillText = new TextBlock
        {
            Text = "✦ AUTO — EFFECT'S OWN COLORS",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
        };
        var autoPill = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 5, 12, 5),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 8),
            Child = autoPillText,
            ToolTip = "When on, each scene uses its designed colors (same as its preview tile). Edit the gradient or pick a preset below to use your own colors instead.",
        };
        refreshAutoPill = () =>
        {
            var ac = ThemeManager.Accent;
            if (_roomColorsAuto)
            {
                autoPill.Background = new SolidColorBrush(Color.FromArgb(0x2C, ac.R, ac.G, ac.B));
                autoPillText.Foreground = new SolidColorBrush(ac);
                paletteEditor.Opacity = 0.45;
            }
            else
            {
                autoPill.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                autoPillText.Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
                paletteEditor.Opacity = 1.0;
            }
        };
        refreshAutoPill();
        autoPill.MouseLeftButtonUp += (_, _) =>
        {
            _roomColorsAuto = !_roomColorsAuto;
            if (_config != null)
            {
                _config.Ambience.RoomColorsAuto = _roomColorsAuto;
                QueueSave();
            }
            refreshAutoPill?.Invoke();
            if (_activePattern != null && _activePattern != "__sync__" && _activePattern != RoomTemperaturePatternId)
                StartRoomPattern(_activePattern);
        };

        // Publish refs so SelectionChanged can toggle them
        paletteEditorRef = paletteEditor;
        singleColorSwatchRef = singleColorSwatch;
        autoPillRef = autoPill;

        // Set initial visibility based on currently-selected effect
        bool startSingle = _activePattern == null ||
            string.Equals(_activePattern, "SingleColor", StringComparison.OrdinalIgnoreCase);
        paletteEditor.Visibility = startSingle ? Visibility.Collapsed : Visibility.Visible;
        singleColorSwatch.Visibility = startSingle ? Visibility.Visible : Visibility.Collapsed;
        autoPill.Visibility = startSingle ? Visibility.Collapsed : Visibility.Visible;

        paletteSection = MakeSectionCard("COLORS", autoPill, paletteEditor, singleColorSwatch);
        stack.Children.Add(paletteSection);

        // Hide palette section if the currently-selected effect ignores palette colors
        if (_effectCategory == TemperatureCategoryIndex)
        {
            paletteSection.Visibility = Visibility.Collapsed;
        }
        else if (_activePattern != null && _activePattern != "__sync__" &&
            Enum.TryParse<LightEffect>(_activePattern, true, out var curEff) &&
            EffectIgnoresPalette(curEff))
        {
            paletteSection.Visibility = Visibility.Collapsed;
        }

        // SPEED and BRIGHTNESS sliders are in the toggle settings row (BuildToggleSettingsRow)

    }

    // ── TEMPERATURE TAB (normal white room lighting) ──────────
    private StackPanel BuildTemperaturePanel()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
        var accent = ThemeManager.Accent;
        var current = KelvinToRgb(_roomTemperatureKelvin);

        var preview = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(current),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, current.R, current.G, current.B)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var slider = new StyledSlider
        {
            Minimum = 1500,
            Maximum = 9000,
            Value = _roomTemperatureKelvin,
            Step = 50,
            Height = 32,
            AccentColor = accent,
            ShowLabel = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var valueLabel = new TextBlock
        {
            Text = $"{_roomTemperatureKelvin:N0}K",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(accent),
            Width = 56,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(10, 0, 0, 0),
        };

        var sliderRow = new Grid { Margin = new Thickness(0, 2, 0, 10) };
        sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(preview, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(valueLabel, 2);
        sliderRow.Children.Add(preview);
        sliderRow.Children.Add(slider);
        sliderRow.Children.Add(valueLabel);
        panel.Children.Add(sliderRow);

        var presets = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var (label, kelvin) in new[]
        {
            ("EMBER", 1600),
            ("FLAME", 1800),
            ("AMBER", 2000),
            ("CANDLE", 2200),
            ("COZY", 2400),
            ("WARM", 2700),
            ("SOFT", 3000),
            ("LAMP", 3200),
            ("NEUTRAL", 3500),
            ("CLEAR", 3800),
            ("BRIGHT", 4000),
            ("WORK", 4500),
            ("DAYLIGHT", 5000),
            ("STUDIO", 5600),
            ("COOL", 6500),
            ("CRISP", 7500),
            ("SKY", 8500),
        })
        {
            presets.Children.Add(MakeTemperaturePreset(label, kelvin, slider));
        }
        panel.Children.Add(presets);

        void ApplyTemperature(int kelvin)
        {
            _roomTemperatureKelvin = Math.Clamp(kelvin, 1500, 9000);
            var rgb = KelvinToRgb(_roomTemperatureKelvin);
            preview.Background = new SolidColorBrush(rgb);
            preview.BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, rgb.R, rgb.G, rgb.B));
            valueLabel.Text = $"{_roomTemperatureKelvin:N0}K";
            UpdateTemperaturePresetSelection(presets);
            if (!_loading)
                SendRoomTemperature(_roomTemperatureKelvin);
        }

        slider.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            int snapped = (int)Math.Round(slider.Value / 50.0) * 50;
            if (snapped == _roomTemperatureKelvin) return;
            ApplyTemperature(snapped);
        };

        return panel;
    }

    private Border MakeTemperaturePreset(string label, int kelvin, StyledSlider slider)
    {
        var color = KelvinToRgb(kelvin);
        var active = Math.Abs(_roomTemperatureKelvin - kelvin) <= 100;
        var pill = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 6),
            Cursor = Cursors.Hand,
            Background = active
                ? new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B))
                : FindBrush("InputBgBrush"),
            BorderThickness = new Thickness(0),
            ToolTip = $"{kelvin:N0}K",
            Tag = kelvin,
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(color),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = active ? new SolidColorBrush(color) : FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        pill.Child = row;
        pill.MouseLeftButtonUp += (_, _) => slider.Value = kelvin;
        return pill;
    }

    private void UpdateTemperaturePresetSelection(WrapPanel presets)
    {
        foreach (var child in presets.Children.OfType<Border>())
        {
            if (child.Tag is not int kelvin) continue;

            var color = KelvinToRgb(kelvin);
            bool active = Math.Abs(_roomTemperatureKelvin - kelvin) <= 100;
            child.Background = active
                ? new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B))
                : FindBrush("InputBgBrush");

            if (child.Child is StackPanel rowPanel
                && rowPanel.Children.Count > 1
                && rowPanel.Children[1] is TextBlock labelBlock)
            {
                labelBlock.Foreground = active
                    ? new SolidColorBrush(color)
                    : FindBrush("TextSecBrush");
            }
        }
    }

    // ── LAYOUT TAB (room canvas, device placement, dimensions) ──────────
    private void BuildLayoutTab(StackPanel stack)
    {
        if (_config == null) return;
        var layout = _config.RoomLayout;

        // ── Top card: dimensions + projection ─────────────────────────────
        var topCard = MakeLayoutCard();
        var topContent = new StackPanel();

        // Row 1: Dimensions — three labeled columns
        var dimRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        dimRow.Children.Add(MakeLabeledDimension("WIDTH", layout.WidthFt,
            v => { layout.WidthFt = v; OnLayoutChanged(); _roomCanvas?.Rebuild(); }));
        dimRow.Children.Add(MakeLabeledDimension("DEPTH", layout.DepthFt,
            v => { layout.DepthFt = v; OnLayoutChanged(); _roomCanvas?.Rebuild(); }));
        dimRow.Children.Add(MakeLabeledDimension("HEIGHT", layout.HeightFt,
            v => { layout.HeightFt = v; OnLayoutChanged(); }));
        dimRow.Children.Add(new TextBlock
        {
            Text = "ft",
            FontSize = 11,
            Foreground = FindBrush("TextDimBrush"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(4, 0, 0, 8),
        });
        topContent.Children.Add(dimRow);

        // Thin divider
        var divider = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 0, 0, 14),
        };
        divider.SetResourceReference(Border.BackgroundProperty, "CardBorderBrush");
        topContent.Children.Add(divider);

        // Row 2+3: Projection mode (Mirror / Spatial) + Direction pills
        // Only Spatial uses Direction — Mirror shows the same effect on all devices.
        topContent.Children.Add(BuildProjectionRow(layout));

        topCard.Child = topContent;
        stack.Children.Add(topCard);

        // ── Room canvas ──
        _roomCanvas = new Controls.RoomCanvasControl
        {
            Height = 420,
            Margin = new Thickness(0, 0, 0, 12),
        };

        // Auto-populate devices if layout is empty (Mirror stays default)
        if (layout.Devices.Count == 0)
            AutoPopulateLayoutDevices(layout);

        _roomCanvas.SetLayout(layout);

        _roomCanvas.DeviceSelected += dev =>
        {
            Dispatcher.BeginInvoke(() => RebuildSelectedDevicePanel(dev));
        };
        _roomCanvas.LayoutChanged += () =>
        {
            OnLayoutChanged();
        };

        // Wrap the canvas in a card too so it matches the design
        var canvasCard = MakeLayoutCard();
        canvasCard.Padding = new Thickness(8);
        canvasCard.Child = _roomCanvas;
        stack.Children.Add(canvasCard);

        // Selected device properties panel
        _selectedDevicePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        stack.Children.Add(_selectedDevicePanel);

        // Unplaced devices tray (wrapped in its own card)
        BuildDeviceTray(stack, layout);
    }

    /// <summary>
    /// Dark card container used throughout the Layout tab.
    /// </summary>
    private Border MakeLayoutCard()
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 10),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }

    /// <summary>
    /// Bigger dimension input with label under it: "[ 12 ]" over "WIDTH".
    /// </summary>
    private StackPanel MakeLabeledDimension(string label, double value, Action<double> onChange)
    {
        var col = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 18, 0) };

        var box = new TextBox
        {
            Text = value.ToString("0.#"),
            Width = 64,
            Height = 34,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Background = FindBrush("CardBgBrush"),
            Foreground = FindBrush("TextPrimaryBrush"),
            BorderBrush = FindBrush("InputBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 0, 4, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            CaretBrush = FindBrush("AccentBrush"),
        };
        box.GotFocus += (_, _) =>
        {
            var ac = ThemeManager.Accent;
            box.BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, ac.R, ac.G, ac.B));
            box.SelectAll();
        };
        box.LostFocus += (_, _) =>
        {
            box.BorderBrush = FindBrush("InputBorderBrush");
            if (double.TryParse(box.Text, out double v) && v > 0 && v <= 100)
            {
                double snapped = Math.Round(v * 2) / 2;
                box.Text = snapped.ToString("0.#");
                onChange(snapped);
            }
            else
            {
                box.Text = value.ToString("0.#");
            }
        };
        col.Children.Add(box);

        col.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextDimBrush"),
            Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        return col;
    }

    /// <summary>
    /// Builds the projection block: section headers + MIRROR/SPATIAL pills + direction pills.
    /// Direction only applies in Spatial mode, so it's dimmed/disabled when Mirror is active.
    /// </summary>
    private UIElement BuildProjectionRow(RoomLayout layout)
    {
        if (_config == null) return new Border();
        bool isSpatial = _config.Ambience.SpatialSync;

        var root = new StackPanel { Orientation = Orientation.Vertical };

        // ── PROJECTION header + pills ──
        root.Children.Add(MakeCompactHeader("PROJECTION"));
        var modeLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 14) };
        var purple = Color.FromRgb(0xBB, 0x86, 0xFC);
        foreach (var (modeName, modeVal, tooltip) in new[]
        {
            ("MIRROR",  false, "All devices show the same effect"),
            ("SPATIAL", true,  "Effect flows across devices by position"),
        })
        {
            bool modeActive = isSpatial == modeVal;
            var modePill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                Background = modeActive
                    ? new SolidColorBrush(Color.FromArgb(0x38, purple.R, purple.G, purple.B))
                    : FindBrush("CardBgBrush"),
                BorderBrush = modeActive
                    ? new SolidColorBrush(Color.FromArgb(0x80, purple.R, purple.G, purple.B))
                    : FindBrush("InputBorderBrush"),
                BorderThickness = new Thickness(1),
                ToolTip = tooltip,
            };
            modePill.Child = new TextBlock
            {
                Text = modeName, FontSize = 10, FontWeight = FontWeights.SemiBold,
                Foreground = modeActive ? new SolidColorBrush(purple) : FindBrush("TextSecBrush"),
            };
            var capturedVal = modeVal;
            modePill.MouseLeftButtonDown += (_, _) =>
            {
                if (_config == null) return;
                _config.Ambience.SpatialSync = capturedVal;
                OnLayoutChanged();
                QueueSave();
                RebuildRoomTabContent();
            };
            modeLine.Children.Add(modePill);
        }
        root.Children.Add(modeLine);

        // ── DIRECTION header + pills (dimmed when Mirror) ──
        var dirHeader = MakeCompactHeader("DIRECTION");
        dirHeader.Opacity = isSpatial ? 1.0 : 0.45;
        root.Children.Add(dirHeader);

        var dirLine = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        var dirNames = new[] { "L \u2192 R", "F \u2192 B", "\u2191", "RADIAL", "DIAGONAL" };
        var dirValues = new[]
        {
            EffectDirection.LeftToRight, EffectDirection.FrontToBack,
            EffectDirection.BottomToTop, EffectDirection.Radial, EffectDirection.Diagonal,
        };
        var accent = ThemeManager.Accent;
        for (int i = 0; i < dirNames.Length; i++)
        {
            var dirVal = dirValues[i];
            bool active = layout.Direction == dirVal;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 6, 4),
                Cursor = isSpatial ? Cursors.Hand : Cursors.Arrow,
                Background = active
                    ? new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B))
                    : FindBrush("CardBgBrush"),
                BorderBrush = active
                    ? new SolidColorBrush(Color.FromArgb(0x80, accent.R, accent.G, accent.B))
                    : FindBrush("InputBorderBrush"),
                BorderThickness = new Thickness(1),
                Opacity = isSpatial ? 1.0 : 0.4,
                ToolTip = isSpatial ? null : "Enable SPATIAL mode to use direction",
            };
            pill.Child = new TextBlock
            {
                Text = dirNames[i], FontSize = 10, FontWeight = FontWeights.SemiBold,
                Foreground = active ? new SolidColorBrush(accent) : FindBrush("TextSecBrush"),
            };
            if (isSpatial)
            {
                pill.MouseLeftButtonDown += (_, _) =>
                {
                    layout.Direction = dirVal;
                    OnLayoutChanged();
                    RebuildRoomTabContent();
                };
            }
            dirLine.Children.Add(pill);
        }
        root.Children.Add(dirLine);

        return root;
    }

    /// <summary>
    /// Small dim uppercase header used inside Layout tab cards.
    /// </summary>
    private TextBlock MakeCompactHeader(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = FindBrush("TextDimBrush"),
        Margin = new Thickness(0, 0, 0, 2),
    };

    /// <summary>
    /// Returns category index for an effect: 0=static, 1=animated, 2=reactive, 3=global span.
    /// Returns -1 if unknown.
    /// </summary>
    private static int GetEffectCategory(LightEffect effect)
    {
        return effect switch
        {
            LightEffect.SingleColor or LightEffect.ColorBlend or LightEffect.PositionFill
                or LightEffect.PositionBlend or LightEffect.BlendSweep or LightEffect.PositionBlendMute or LightEffect.ColorBlendMute or LightEffect.CycleFill
                or LightEffect.RainbowFill or LightEffect.GradientFill => 0,

            LightEffect.Blink or LightEffect.Pulse or LightEffect.Breathing or LightEffect.Fire
                or LightEffect.Comet or LightEffect.Sparkle or LightEffect.PingPong or LightEffect.Stack
                or LightEffect.Wave or LightEffect.Candle or LightEffect.RainbowWave or LightEffect.RainbowCycle
                or LightEffect.Wheel or LightEffect.RainbowWheel or LightEffect.Heartbeat
                or LightEffect.Plasma or LightEffect.Drip => 1,

            LightEffect.MicStatus or LightEffect.DeviceMute or LightEffect.ObsLive or LightEffect.AudioReactive
                or LightEffect.AudioPositionBlend or LightEffect.ProgramMute or LightEffect.ProgramStatus or LightEffect.AppGroupMute
                or LightEffect.DeviceSelect => 2,

            LightEffect.Scanner or LightEffect.MeteorRain or LightEffect.ColorWave or LightEffect.Segments
                or LightEffect.TheaterChase or LightEffect.RainbowScanner or LightEffect.SparkleRain
                or LightEffect.BreathingSync or LightEffect.FireWall or LightEffect.DualRacer
                or LightEffect.Lightning or LightEffect.Fillup or LightEffect.Ocean or LightEffect.Collision
                or LightEffect.DNA or LightEffect.Rainfall or LightEffect.PoliceLights or LightEffect.Aurora
                or LightEffect.Matrix or LightEffect.Starfield or LightEffect.Equalizer
                or LightEffect.Waterfall or LightEffect.Lava or LightEffect.VuWave
                or LightEffect.NebulaDrift
                or LightEffect.OpalWave or LightEffect.Bloom or LightEffect.ColorTwinkle
                or LightEffect.Vortex or LightEffect.Shockwave or LightEffect.Tidal
                or LightEffect.Prism or LightEffect.EmberDrift or LightEffect.Glitch
                or LightEffect.AuroraVeil or LightEffect.SolarStorm or LightEffect.StarlightCanopy
                or LightEffect.PlasmaBloom or LightEffect.RippleRoom or LightEffect.PrismDrift
                or LightEffect.NebulaRain or LightEffect.ReactiveAurora or LightEffect.LiquidGlass
                or LightEffect.ChromaLayerStack
                or LightEffect.ColorMelt or LightEffect.GradientFlow or LightEffect.Kaleidoscope
                or LightEffect.NeonFlux or LightEffect.PastelDrift or LightEffect.DuetChase
                or LightEffect.CloudShift or LightEffect.SunsetGlow or LightEffect.CometTrail
                or LightEffect.SpectrumPulse
                or LightEffect.Heatwave or LightEffect.Mirage or LightEffect.CandyStripe
                or LightEffect.Riptide or LightEffect.Moonbeam
                or LightEffect.ColorClouds or LightEffect.FireflyGarden or LightEffect.Sparkler
                or LightEffect.DancingShadows or LightEffect.NovaBurst or LightEffect.ChromaticSpring
                or LightEffect.RgbOverdrive or LightEffect.LaserGrid or LightEffect.Hyperdrive
                or LightEffect.PrismPulse or LightEffect.ColorJuggle or LightEffect.SpectrumSurge
                or LightEffect.BlackHole or LightEffect.LavaLamp or LightEffect.Bubbles
                or LightEffect.FractalMotion or LightEffect.NoiseMap or LightEffect.MovingPanes
                or LightEffect.Sunrise or LightEffect.Shimmer or LightEffect.SpotsFade
                or LightEffect.StreamDual => 3,

            _ => -1,
        };
    }

    // ── DEVICES TAB (per-device power/brightness controls) ──

    /// <summary>
    /// Build a small ✕ button that hides a Govee device and persists its ID
    /// to HiddenGoveeDeviceIds so future Settings scans won't re-add it.
    /// Used from both the Room DEVICES tab and the Settings device list.
    /// </summary>
    private void RemoveGoveeDevice(GoveeDeviceConfig devConfig)
    {
            if (_config == null) return;

            // Tag both DeviceId and Ip so future scans can't sneak it back
            // via either path. Ignore blank strings so we don't poison the
            // hidden list with empty keys.
            if (!string.IsNullOrWhiteSpace(devConfig.DeviceId)
                && !_config.Ambience.HiddenGoveeDeviceIds.Contains(devConfig.DeviceId))
                _config.Ambience.HiddenGoveeDeviceIds.Add(devConfig.DeviceId);
            if (!string.IsNullOrWhiteSpace(devConfig.Ip)
                && !_config.Ambience.HiddenGoveeDeviceIds.Contains(devConfig.Ip))
                _config.Ambience.HiddenGoveeDeviceIds.Add(devConfig.Ip);

            _config.Ambience.GoveeDevices.Remove(devConfig);
            QueueSave();
            RebuildRoomTabContent();
    }

    private void BuildDevicesTab(StackPanel stack)
    {
        if (_config == null) return;

        _goveePowerControls.Clear();
        _goveeBrightnessControls.Clear();
        _deviceControls.Clear();
        _haPowerControls.Clear();
        _haStatusDots.Clear();

        stack.Children.Add(UiKit.PageHeader("Devices", "Power, brightness and sync for every light",
            icon: Material.Icons.MaterialIconKind.LightbulbGroupOutline));

        // ── Govee devices ──
        bool hasGovee = _config.Ambience.GoveeEnabled && _config.Ambience.GoveeDevices.Count > 0;
        if (hasGovee)
        {
            var goveeChildren = new List<UIElement>();

            foreach (var govDev in _config.Ambience.GoveeDevices)
            {
                bool hasLan = !string.IsNullOrWhiteSpace(govDev.Ip);
                bool hasCloud = !hasLan
                                && !string.IsNullOrWhiteSpace(govDev.DeviceId)
                                && !string.IsNullOrWhiteSpace(govDev.Sku);
                if (!hasLan && !hasCloud) continue;
                var devConfig = govDev;

                var displayName = !string.IsNullOrWhiteSpace(govDev.Name)
                    ? govDev.Name
                    : (hasLan ? govDev.Ip : govDev.DeviceId);

                // Subtitle: product name · SKU · IP/Cloud · segments
                var subParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(govDev.Sku))
                {
                    var product = AmbienceSync.GetProductName(govDev.Sku);
                    if (!string.IsNullOrWhiteSpace(product) && product != govDev.Sku && product != displayName)
                        subParts.Add(product);
                    subParts.Add(govDev.Sku);
                }
                subParts.Add(hasLan ? govDev.Ip : "Cloud API");
                int segs = AmbienceSync.GetSegmentCount(govDev);
                if (segs > 1) subParts.Add($"{segs} segments");

                // On/Off — LAN uses AmbienceSync, cloud-only falls back to Cloud API.
                // The CheckBox stays the logical model (live knob updates + Govee power
                // sync write IsChecked); the visible control is a switch mirroring it.
                var onOff = new CheckBox { IsChecked = devConfig.PoweredOn };
                var capturedDev = devConfig;
                onOff.Checked += async (_, _) =>
                {
                    if (_loading || _config == null) return;
                    capturedDev.PoweredOn = true;
                    await SendGoveePowerCommandAsync(capturedDev, true);
                    await Task.Delay(150);
                    QueueSave();
                };
                onOff.Unchecked += async (_, _) =>
                {
                    if (_loading || _config == null) return;
                    capturedDev.PoweredOn = false;
                    await SendGoveePowerCommandAsync(capturedDev, false);
                    QueueSave();
                };
                _goveePowerControls[devConfig] = onOff;

                var ampUpSync = new CheckBox { IsChecked = devConfig.SyncWithAmpUp };
                ampUpSync.Checked += (_, _) =>
                {
                    if (_loading || _config == null) return;
                    capturedDev.SyncWithAmpUp = true;
                    QueueSave();
                };
                ampUpSync.Unchecked += (_, _) =>
                {
                    if (_loading || _config == null) return;
                    capturedDev.SyncWithAmpUp = false;
                    QueueSave();
                };

                var body = new StackPanel();

                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 8, Height = 8,
                    Margin = new Thickness(0, 0, 14, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = FindBrush("TextDimBrush"),
                    ToolTip = hasLan ? "Checking device…" : "Cloud device (status not polled)",
                };

                var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                controls.Children.Add(dot);
                controls.Children.Add(MakeLabeledDeviceSwitch("Power", onOff, null));
                controls.Children.Add(MakeLabeledDeviceSwitch("Sync", ampUpSync,
                    "Sync with AmpUp — when off, AmpUp won't push room effects or DreamView/screen sync to this device."));
                var removeDev = devConfig;
                controls.Children.Add(UiKit.MoreButton(() => new List<GlassMenuItem>
                {
                    new("Remove device", MaterialIconKind.DeleteOutline, () => RemoveGoveeDevice(removeDev), IsDanger: true),
                }));

                var devColor = hasCloud ? Color.FromRgb(0x42, 0xA5, 0xF5) : Color.FromRgb(0x26, 0xC6, 0xDA);
                var devCard = UiKit.Card(devColor,
                    segs > 1 ? MaterialIconKind.LedStripVariant : MaterialIconKind.LightbulbOutline,
                    displayName, string.Join("  ·  ", subParts), controls, body);
                if (hasCloud) devCard.Subtitle.ToolTip = "Cloud-only device — controlled through the Govee API";

                // Cloud-only rows stop here — brightness/segment streaming isn't
                // viable via the REST API (100 req/min cap).
                if (hasLan)
                {
                    // Brightness slider (LAN only)
                    var brightSlider = new StyledSlider
                    {
                        Minimum = 0, Maximum = 100,
                        Value = Math.Clamp(devConfig.BrightnessScale, 0, 100),
                        Height = 30,
                        AccentColor = ThemeManager.Accent,
                        ShowLabel = false,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                    };
                    var brightLabel = new TextBlock
                    {
                        Text = $"{(int)brightSlider.Value}%", FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = FindBrush("TextSecBrush"),
                        VerticalAlignment = VerticalAlignment.Center,
                        MinWidth = 34, TextAlignment = TextAlignment.Right,
                        Margin = new Thickness(8, 0, 0, 0),
                    };
                    brightSlider.ValueChanged += (_, _) =>
                    {
                        int pct = (int)brightSlider.Value;
                        brightLabel.Text = $"{pct}%";
                        if (_loading) return;
                        MarkGoveeManualControl(devConfig);
                        devConfig.BrightnessScale = pct;
                        QueueSave();

                        bool segmentSynced = AmbienceSync.GetSegmentCount(devConfig) > 0
                            && devConfig.UseSegmentProtocol
                            && devConfig.SyncWithAmpUp;
                        if (segmentSynced)
                        {
                            AmbienceSync.ResumeSync(devConfig.Ip);
                        }
                        else
                        {
                            AmbienceSync.PauseSync(devConfig.Ip, 2);
                            _ = AmbienceSync.SendBrightnessAsync(devConfig.Ip, pct);
                        }
                    };
                    _goveeBrightnessControls[devConfig] = (brightSlider, brightLabel);
                    _deviceControls[devConfig.Ip] = (onOff, brightSlider);

                    var brightRow = new DockPanel();
                    var brightName = new TextBlock
                    {
                        Text = "Brightness", FontSize = 12, Width = 70,
                        Foreground = FindBrush("TextSecBrush"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    DockPanel.SetDock(brightName, Dock.Left);
                    DockPanel.SetDock(brightLabel, Dock.Right);
                    brightRow.Children.Add(brightName);
                    brightRow.Children.Add(brightLabel);
                    brightRow.Children.Add(brightSlider);
                    body.Children.Add(brightRow);

                    // Online/offline status — read-only probe, doesn't touch config.
                    var probeIp = devConfig.Ip;
                    _ = Task.Run(async () =>
                    {
                        bool online;
                        try { online = await AmbienceSync.GetDeviceStatusAsync(probeIp) != null; }
                        catch { online = false; }
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            dot.Fill = online
                                ? new SolidColorBrush(Color.FromRgb(0x00, 0xDD, 0x77))
                                : new SolidColorBrush(Color.FromRgb(0xFF, 0x44, 0x44));
                            dot.ToolTip = online ? "Online (LAN)" : "Not responding on LAN";
                        });
                    });
                }
                else
                {
                    dot.Fill = new SolidColorBrush(Color.FromRgb(0x42, 0xA5, 0xF5));
                }

                // ── Advanced (collapsible): White Balance for Screen Sync ──
                body.Children.Add(BuildGoveeAdvancedSection(devConfig));

                goveeChildren.Add(devCard.Root);
            }

            if (goveeChildren.Count > 0)
            {
                stack.Children.Add(UiKit.SectionHeader("GOVEE",
                    goveeChildren.Count == 1 ? "1 device" : $"{goveeChildren.Count} devices"));
                foreach (var c in goveeChildren) stack.Children.Add(c);
            }
        }

        // ── Corsair devices ──
        bool hasCorsair = _config.Corsair.Enabled && _corsairSync?.IsAvailable == true;
        if (hasCorsair)
        {
            int corsairCount = _corsairSync?.Devices.Count ?? 0;
            stack.Children.Add(UiKit.SectionHeader("CORSAIR",
                corsairCount == 0 ? "" : corsairCount == 1 ? "1 device" : $"{corsairCount} devices"));

            if (_corsairSync?.Devices.Count > 0)
            {
                var corBody = new StackPanel();
                var list = UiKit.ListContainer(out var rows);
                list.BorderThickness = new Thickness(0); // inside a card: fill only
                foreach (var dev in _corsairSync.Devices)
                {
                    var cdot = new System.Windows.Shapes.Ellipse
                    {
                        Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Fill = new SolidColorBrush(Color.FromRgb(0x00, 0xDD, 0x77)),
                        ToolTip = "Detected via iCUE",
                    };
                    var right = new StackPanel { Orientation = Orientation.Horizontal };
                    right.Children.Add(UiKit.MutedText($"{dev.LedCount} LEDs", 12));
                    right.Children.Add(cdot);
                    rows.Children.Add(UiKit.ListRow(UiKit.Icon(MaterialIconKind.LedStripVariant, 16), dev.Name, null, right));
                }
                corBody.Children.Add(list);

                // Brightness slider for all Corsair
                var corBrightSlider = new StyledSlider
                {
                    Minimum = 1, Maximum = 100,
                    Value = Math.Min(_config.Corsair.LightBrightness, 100),
                    Height = 30,
                    AccentColor = ThemeManager.Accent,
                    ShowLabel = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                var corBrightLabel = new TextBlock
                {
                    Text = $"{Math.Min(_config.Corsair.LightBrightness, 100)}%",
                    FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = FindBrush("TextSecBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 34, TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(8, 0, 0, 0),
                };
                corBrightSlider.ValueChanged += (_, _) =>
                {
                    if (_config == null) return;
                    int pct = (int)corBrightSlider.Value;
                    _config.Corsair.LightBrightness = pct;
                    corBrightLabel.Text = $"{pct}%";
                    QueueSave();
                };
                var corBrightRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var corBrightName = new TextBlock
                {
                    Text = "Brightness", FontSize = 12, Width = 70,
                    Foreground = FindBrush("TextSecBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(corBrightName, Dock.Left);
                DockPanel.SetDock(corBrightLabel, Dock.Right);
                corBrightRow.Children.Add(corBrightName);
                corBrightRow.Children.Add(corBrightLabel);
                corBrightRow.Children.Add(corBrightSlider);
                corBody.Children.Add(corBrightRow);

                stack.Children.Add(UiKit.Card(Color.FromRgb(0xFF, 0xCA, 0x28), MaterialIconKind.Keyboard,
                    "Corsair iCUE", "Brightness applies to all Corsair devices", null, corBody).Root);
            }
            else
            {
                stack.Children.Add(UiKit.EmptyState(MaterialIconKind.Keyboard, "No Corsair devices detected",
                    "Make sure iCUE is running, then come back to this tab."));
            }
        }

        // ── Home Assistant lights ──
        bool hasHaLights = BuildHaLightsSection(stack);

        if (!hasGovee && !hasCorsair && !hasHaLights)
        {
            stack.Children.Add(UiKit.SectionHeader("LIGHTS"));
            stack.Children.Add(UiKit.EmptyState(MaterialIconKind.LightbulbGroupOutline, "No devices configured",
                "Enable Govee or Corsair in Settings to control them here."));
        }

        // ── AmpUp hardware (Turn Up) ──
        var turnUpSwitch = MakeScreenSyncSwitch(_config.Ambience.ScreenSync.SyncToTurnUp, on =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.ScreenSync.SyncToTurnUp = on;
            QueueSave();
        }, out _, "Send screen colors to AmpUp hardware LEDs when Screen Sync is active");

        var mixerSwitch = MakeScreenSyncSwitch(_config.Ambience.SyncRoomToTurnUp, on =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.SyncRoomToTurnUp = on;
            if (!on) App.Rgb?.SetScreenSyncColors(null);
            QueueSave();
        }, out _, "Sync room effect and VU Fill colors to AmpUp hardware LEDs");

        var row1 = MakeDeviceSettingRow("Sync Screen to Hardware LEDs",
            "Knob LEDs show screen colors while Screen Sync is running", turnUpSwitch);
        var row2 = MakeDeviceSettingRow("Mirror Room to Hardware",
            "Knob LEDs follow the room effect and VU Fill colors", mixerSwitch);
        row2.Margin = new Thickness(0);
        var tuBody = new StackPanel();
        tuBody.Children.Add(row1);
        tuBody.Children.Add(row2);
        stack.Children.Add(UiKit.SectionHeader("TURN UP"));
        stack.Children.Add(UiKit.Card(Color.FromRgb(0x69, 0xF0, 0xAE), MaterialIconKind.Tune,
            "Hardware LEDs", "Let the knob LEDs follow your screen and room lights", null, tuBody).Root);
    }

    // ── Home Assistant lights (Room > Devices) ──

    private static readonly Color HaLightCardColor = Color.FromRgb(0x82, 0xCF, 0xFF); // matches layout tray "ha" cyan
    private readonly Dictionary<HALightConfig, CheckBox> _haPowerControls = new();
    private readonly Dictionary<HALightConfig, System.Windows.Shapes.Ellipse> _haStatusDots = new();
    private readonly Dictionary<string, DateTime> _haManualControlAt = new(StringComparer.OrdinalIgnoreCase);
    private bool _haStateRefreshInProgress;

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

    /// <summary>Builds the HOME ASSISTANT section. Returns true when at least one light is listed.</summary>
    private bool BuildHaLightsSection(StackPanel stack)
    {
        if (_config == null) return false;
        var lights = _config.Ambience.HomeAssistantLights ?? new List<HALightConfig>();

        stack.Children.Add(UiKit.SectionHeader("HOME ASSISTANT",
            lights.Count == 0 ? "" : lights.Count == 1 ? "1 light" : $"{lights.Count} lights"));

        var pickerHost = new StackPanel();
        var addRow = UiKit.LinkRow(MaterialIconKind.Plus, "Add Home Assistant lights", true,
            () => OpenHaLightPicker(pickerHost),
            "Pick light entities from Home Assistant to use in room effects");
        addRow.HorizontalAlignment = HorizontalAlignment.Left;
        addRow.Margin = new Thickness(0, 0, 0, 8);
        stack.Children.Add(addRow);
        stack.Children.Add(pickerHost);

        foreach (var light in lights)
            stack.Children.Add(BuildHaLightCard(light));

        return lights.Count > 0;
    }

    private void OpenHaLightPicker(StackPanel host)
    {
        if (_config == null) return;
        host.Children.Clear();

        var ha = _ha;
        if (!_config.HomeAssistant.Enabled || ha == null)
        {
            host.Children.Add(UiKit.EmptyState(MaterialIconKind.HomeAssistant, "Home Assistant isn't connected",
                "Connect it in Settings > Integrations > Home Assistant, then come back here to add lights.",
                UiKit.LinkRow(MaterialIconKind.CogOutline, "Open Settings", true, () => OpenIntegrations("homeassistant"))));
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

    private Border BuildHaLightCard(HALightConfig light)
    {
        var capturedLight = light;
        string displayName = string.IsNullOrWhiteSpace(light.Name) ? light.EntityId : light.Name;

        // CheckBoxes are the logical models; MakeLabeledDeviceSwitch mirrors them visually.
        var onOff = new CheckBox { IsChecked = light.PoweredOn };
        onOff.Checked += async (_, _) =>
        {
            if (_loading || _config == null) return;
            await SetHaLightPowerAsync(capturedLight, true);
        };
        onOff.Unchecked += async (_, _) =>
        {
            if (_loading || _config == null) return;
            await SetHaLightPowerAsync(capturedLight, false);
        };
        _haPowerControls[light] = onOff;

        var ampUpSync = new CheckBox { IsChecked = light.SyncWithAmpUp };
        ampUpSync.Checked += (_, _) => { if (_loading || _config == null) return; capturedLight.SyncWithAmpUp = true; App.HaLights?.Invalidate(capturedLight.EntityId); QueueSave(); };
        ampUpSync.Unchecked += (_, _) => { if (_loading || _config == null) return; capturedLight.SyncWithAmpUp = false; QueueSave(); };

        var screenSync = new CheckBox { IsChecked = light.ScreenSync };
        screenSync.Checked += (_, _) => { if (_loading || _config == null) return; capturedLight.ScreenSync = true; App.HaLights?.Invalidate(capturedLight.EntityId); QueueSave(); };
        screenSync.Unchecked += (_, _) => { if (_loading || _config == null) return; capturedLight.ScreenSync = false; QueueSave(); };

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8,
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Fill = FindBrush("TextDimBrush"),
            ToolTip = "Checking Home Assistant…",
        };
        _haStatusDots[light] = dot;

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(dot);
        controls.Children.Add(MakeLabeledDeviceSwitch("Power", onOff, null));
        controls.Children.Add(MakeLabeledDeviceSwitch("Sync", ampUpSync,
            "Sync with AmpUp — room effects, Music Reactive and VU Fill drive this light. Home Assistant updates a few times per second, so fast effects look smoother on Govee."));
        controls.Children.Add(MakeLabeledDeviceSwitch("Screen", screenSync,
            "Follow Screen Sync too. Slower than Govee: Home Assistant only updates a few times per second, so expect some lag. Off by default."));
        controls.Children.Add(UiKit.MoreButton(() => new List<GlassMenuItem>
        {
            new("Remove light", MaterialIconKind.DeleteOutline, () => RemoveHaLight(capturedLight), IsDanger: true),
        }));

        var body = new StackPanel();

        // Brightness = scale for AmpUp-driven colors. With no room effect running it
        // also sets the light's brightness in Home Assistant directly (debounced).
        var brightSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100,
            Value = Math.Clamp(light.BrightnessScale, 1, 100),
            Height = 30,
            AccentColor = ThemeManager.Accent,
            ShowLabel = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var brightLabel = new TextBlock
        {
            Text = $"{(int)brightSlider.Value}%", FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 34, TextAlignment = TextAlignment.Right,
            Margin = new Thickness(8, 0, 0, 0),
        };
        var brightDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        brightDebounce.Tick += (_, _) =>
        {
            brightDebounce.Stop();
            var ha = _ha;
            if (ha == null || _config?.HomeAssistant.Enabled != true || !capturedLight.PoweredOn) return;
            if (_roomRgb != null && capturedLight.SyncWithAmpUp) return; // the effect applies the new scale itself
            MarkHaManualControl(capturedLight.EntityId);
            _ = ha.SetLightBrightnessAsync(capturedLight.EntityId, capturedLight.BrightnessScale / 100f);
        };
        brightSlider.ValueChanged += (_, _) =>
        {
            int pct = (int)brightSlider.Value;
            brightLabel.Text = $"{pct}%";
            if (_loading) return;
            capturedLight.BrightnessScale = pct;
            QueueSave();
            brightDebounce.Stop();
            brightDebounce.Start();
        };

        var brightRow = new DockPanel();
        var brightName = new TextBlock
        {
            Text = "Brightness", FontSize = 12, Width = 70,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(brightName, Dock.Left);
        DockPanel.SetDock(brightLabel, Dock.Right);
        brightRow.Children.Add(brightName);
        brightRow.Children.Add(brightLabel);
        brightRow.Children.Add(brightSlider);
        body.Children.Add(brightRow);

        body.Children.Add(BuildWhiteBalanceAdvancedSection(
            light.WhiteBalanceR, light.WhiteBalanceG, light.WhiteBalanceB,
            v => capturedLight.WhiteBalanceR = v, v => capturedLight.WhiteBalanceG = v, v => capturedLight.WhiteBalanceB = v));

        var card = UiKit.Card(HaLightCardColor, MaterialIconKind.HomeAssistant, displayName,
            $"HA  ·  {light.EntityId}  ·  slower than Govee", controls, body);
        card.Subtitle.ToolTip = "Home Assistant light — static colors and slow effects work best. "
            + "Updates are limited to a few per second, so it won't mirror fast effects or the screen in real time.";
        return card.Root;
    }

    private void MarkHaManualControl(string entityId) => _haManualControlAt[entityId] = DateTime.UtcNow;

    private async Task SetHaLightPowerAsync(HALightConfig light, bool on)
    {
        light.PoweredOn = on;
        MarkHaManualControl(light.EntityId);
        App.HaLights?.Invalidate(light.EntityId); // resend the effect color right after turning on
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
                            ? new SolidColorBrush(Color.FromRgb(0x00, 0xDD, 0x77))
                            : new SolidColorBrush(Color.FromRgb(0xFF, 0x44, 0x44));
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

    /// <summary>Label + hint on the left, control right-aligned (Screen Sync style).</summary>
    private Grid MakeDeviceSettingRow(string label, string? hint, FrameworkElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextPrimaryBrush"), TextWrapping = TextWrapping.Wrap });
        if (hint != null)
            left.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = FindBrush("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(left, 0);
        g.Children.Add(left);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    /// <summary>
    /// Small caption + switch that mirrors a (non-visual) CheckBox model. Clicking the
    /// switch sets IsChecked (firing the CheckBox's handlers); external writes to
    /// IsChecked (knob updates, power sync) repaint the switch.
    /// </summary>
    private StackPanel MakeLabeledDeviceSwitch(string caption, CheckBox model, string? tooltip)
    {
        var sw = MakeScreenSyncSwitch(model.IsChecked == true, on => model.IsChecked = on, out var setState, tooltip);
        model.Checked += (_, _) => setState(true);
        model.Unchecked += (_, _) => setState(false);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0), ToolTip = tooltip };
        sp.Children.Add(new TextBlock
        {
            Text = caption, FontSize = 12,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        });
        sp.Children.Add(sw);
        return sp;
    }

    /// <summary>Collapsible "Advanced" block holding per-device White Balance (Screen Sync).</summary>
    private StackPanel BuildGoveeAdvancedSection(GoveeDeviceConfig wbCfg)
        => BuildWhiteBalanceAdvancedSection(
            wbCfg.WhiteBalanceR, wbCfg.WhiteBalanceG, wbCfg.WhiteBalanceB,
            v => wbCfg.WhiteBalanceR = v, v => wbCfg.WhiteBalanceG = v, v => wbCfg.WhiteBalanceB = v);

    private StackPanel BuildWhiteBalanceAdvancedSection(int wbR, int wbG, int wbB,
        Action<int> setR, Action<int> setG, Action<int> setB)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var chevron = UiKit.Icon(MaterialIconKind.ChevronRight, 14);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = new RotateTransform(0);
        chevron.Margin = new Thickness(0, 0, 6, 0);
        var toggleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = "White balance for Screen Sync — lower a channel if whites look tinted on this light.",
        };
        toggleRow.Children.Add(chevron);
        toggleRow.Children.Add(new TextBlock
        {
            Text = "ADVANCED", FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextSecBrush"), VerticalAlignment = VerticalAlignment.Center,
        });
        int wbTrimmed = (wbR < 100 ? 1 : 0) + (wbG < 100 ? 1 : 0) + (wbB < 100 ? 1 : 0);
        if (wbTrimmed > 0)
            toggleRow.Children.Add(new TextBlock
            {
                Text = "  ·  white balance adjusted", FontSize = 12,
                Foreground = FindBrush("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center,
            });
        outer.Children.Add(toggleRow);

        var panel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = "White Balance (Screen Sync) — lower a channel if whites look tinted on this light.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = FindBrush("TextDimBrush"), Margin = new Thickness(0, 0, 0, 6),
        });

        UIElement MakeWb(string name, Color col, int value, Action<int> set)
        {
            var sl = new StyledSlider
            {
                Minimum = 50, Maximum = 100, Value = Math.Clamp(value, 50, 100),
                Height = 30, ShowLabel = false, AccentColor = col,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var val = new TextBlock
            {
                Text = $"{(int)sl.Value}%", FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = FindBrush("TextSecBrush"), VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 34, TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 0, 0),
            };
            var deb = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            deb.Tick += (_, _) => { deb.Stop(); set((int)sl.Value); _onSave?.Invoke(_config!); };
            sl.ValueChanged += (_, _) =>
            {
                val.Text = $"{(int)sl.Value}%";
                if (_loading) return;
                deb.Stop(); deb.Start();
            };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var lbl = new TextBlock
            {
                Text = name, FontSize = 12, Width = 52,
                Foreground = new SolidColorBrush(col), FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(lbl, Dock.Left);
            DockPanel.SetDock(val, Dock.Right);
            row.Children.Add(lbl);
            row.Children.Add(val);
            row.Children.Add(sl);
            return row;
        }
        panel.Children.Add(MakeWb("Red", Color.FromRgb(0xFF, 0x52, 0x52), wbR, setR));
        panel.Children.Add(MakeWb("Green", Color.FromRgb(0x00, 0xE6, 0x76), wbG, setG));
        panel.Children.Add(MakeWb("Blue", Color.FromRgb(0x44, 0x8A, 0xFF), wbB, setB));
        outer.Children.Add(panel);

        toggleRow.MouseLeftButtonDown += (_, _) =>
        {
            bool open = panel.Visibility != Visibility.Visible;
            panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            ((RotateTransform)chevron.RenderTransform).Angle = open ? 90 : 0;
        };
        return outer;
    }

    // ── OLD LAYOUT TAB (dead code — kept for reference) ──

    private void BuildLayoutTabOldDead(StackPanel stack)
    {
        if (_config == null) return;
        var layout = _config.RoomLayout;

        // ── Room Dimensions ──
        var (dimBar, dimLabel) = MakeSectionHeader("ROOM DIMENSIONS");
        stack.Children.Add(WrapHeader(dimBar, dimLabel));

        var dimRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

        dimRow.Children.Add(MakeSubLabel("WIDTH"));
        var widthBox = MakeDimensionInput(layout.WidthFt, v => { layout.WidthFt = v; OnLayoutChanged(); });
        dimRow.Children.Add(widthBox);

        dimRow.Children.Add(new TextBlock { Text = "×", FontSize = 14, Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });

        dimRow.Children.Add(MakeSubLabel("DEPTH"));
        var depthBox = MakeDimensionInput(layout.DepthFt, v => { layout.DepthFt = v; OnLayoutChanged(); });
        dimRow.Children.Add(depthBox);

        dimRow.Children.Add(new TextBlock { Text = "×", FontSize = 14, Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });

        dimRow.Children.Add(MakeSubLabel("HEIGHT"));
        var heightBox = MakeDimensionInput(layout.HeightFt, v => { layout.HeightFt = v; OnLayoutChanged(); });
        dimRow.Children.Add(heightBox);

        dimRow.Children.Add(new TextBlock { Text = "ft", FontSize = 11, Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        stack.Children.Add(dimRow);

        // ── Effect Direction ──
        var (dirBar, dirLabel) = MakeSectionHeader("EFFECT DIRECTION");
        stack.Children.Add(WrapHeader(dirBar, dirLabel));

        var dirNames = new[] { "L → R", "F → B", "↑", "RADIAL", "DIAGONAL" };
        var dirValues = new[] { EffectDirection.LeftToRight, EffectDirection.FrontToBack,
            EffectDirection.BottomToTop, EffectDirection.Radial, EffectDirection.Diagonal };
        var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        for (int i = 0; i < dirNames.Length; i++)
        {
            var dirVal = dirValues[i];
            bool active = layout.Direction == dirVal;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
                Background = active
                    ? new SolidColorBrush(Color.FromArgb(0x30, 0x00, 0xE6, 0x76))
                    : FindBrush("CardBorderBrush"),
                BorderBrush = active
                    ? new SolidColorBrush(Color.FromArgb(0x60, 0x00, 0xE6, 0x76))
                    : FindBrush("InputBorderBrush"),
                BorderThickness = new Thickness(1),
            };
            pill.Child = new TextBlock
            {
                Text = dirNames[i], FontSize = 10, FontWeight = FontWeights.Bold,
                Foreground = active ? FindBrush("AccentBrush") : FindBrush("TextSecBrush"),
            };
            pill.MouseLeftButtonDown += (_, _) =>
            {
                layout.Direction = dirVal;
                OnLayoutChanged();
                RebuildRoomTabContent();
            };
            dirRow.Children.Add(pill);
        }
        stack.Children.Add(dirRow);

        // ── Room Canvas ──
        var (canvasBar, canvasLabel) = MakeSectionHeader("ROOM LAYOUT");
        stack.Children.Add(WrapHeader(canvasBar, canvasLabel));

        stack.Children.Add(new TextBlock
        {
            Text = "Drag devices to position them in your room. Effects will follow their spatial positions.",
            Style = FindStyle("SecondaryText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });

        _roomCanvas = new Controls.RoomCanvasControl
        {
            Height = 350,
            Margin = new Thickness(0, 0, 0, 12),
        };

        // Auto-populate devices from Govee + Corsair if layout is empty
        if (layout.Devices.Count == 0)
            AutoPopulateLayoutDevices(layout);

        _roomCanvas.SetLayout(layout);

        _roomCanvas.DeviceSelected += dev =>
        {
            // Rebuild to show selected device properties panel
            // (deferred to avoid rebuild during mouse event)
            Dispatcher.BeginInvoke(() => RebuildSelectedDevicePanel(dev));
        };

        _roomCanvas.LayoutChanged += () =>
        {
            OnLayoutChanged();
        };

        _roomCanvas.MonitorMoved += mon =>
        {
            OnLayoutChanged();
        };

        stack.Children.Add(_roomCanvas);

        // ── Selected Device Properties (shown below canvas) ──
        _selectedDevicePanel = new StackPanel();
        stack.Children.Add(_selectedDevicePanel);

        // ── Unplaced Devices Tray ──
        var (trayBar, trayLabel) = MakeSectionHeader("DEVICES");
        stack.Children.Add(WrapHeader(trayBar, trayLabel));
        BuildDeviceTray(stack, layout);

        // Trigger initial spatial mapper calculation
        OnLayoutChanged();
    }

    private StackPanel? _selectedDevicePanel;

    private TextBox MakeDimensionInput(double value, Action<double> onChange)
    {
        var box = new TextBox
        {
            Text = value.ToString("0.#"),
            Width = 50, Height = 28,
            FontSize = 12,
            Background = FindBrush("InputBgBrush"),
            Foreground = FindBrush("TextPrimaryBrush"),
            BorderBrush = FindBrush("InputBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        box.LostFocus += (_, _) =>
        {
            if (double.TryParse(box.Text, out double v) && v > 0 && v <= 100)
                onChange(Math.Round(v * 2) / 2); // snap to 0.5 ft
        };
        return box;
    }

    private void AutoPopulateLayoutDevices(RoomLayout layout)
    {
        if (_config == null) return;

        // Add Govee devices
        double xStep = layout.WidthFt / Math.Max(_config.Ambience.GoveeDevices.Count + 1, 2);
        int gi = 1;
        foreach (var dev in _config.Ambience.GoveeDevices)
        {
            if (string.IsNullOrWhiteSpace(dev.Ip) && string.IsNullOrWhiteSpace(dev.DeviceId)) continue;
            int segs = AmpUp.Core.Services.AmbienceSync.GetSegmentCount(dev);
            layout.Devices.Add(new RoomDevicePlacement
            {
                DeviceType = "govee",
                DeviceId = !string.IsNullOrWhiteSpace(dev.Ip) ? dev.Ip : dev.DeviceId,
                Name = dev.Name,
                X = Math.Round(xStep * gi * 2) / 2,
                Y = layout.DepthFt / 2,
                Z = segs > 1 ? 5.0 : 3.5, // bars on wall, bulbs lower
                SegmentCount = Math.Max(segs, 1),
                LengthFt = segs > 1 ? 1.5 : 0.3,
            });
            gi++;
        }

        // Add Corsair devices
        if (_corsairSync?.Devices.Count > 0)
        {
            foreach (var dev in _corsairSync.Devices)
            {
                layout.Devices.Add(new RoomDevicePlacement
                {
                    DeviceType = "corsair",
                    DeviceId = dev.Id,
                    Name = dev.Name,
                    X = layout.WidthFt / 2,
                    Y = 1.0, // near front (desk)
                    Z = 2.5,
                    SegmentCount = Math.Max(dev.LedCount, 1),
                    LengthFt = 0.5,
                });
            }
        }
    }

    private void RebuildSelectedDevicePanel(RoomDevicePlacement dev)
    {
        if (_selectedDevicePanel == null || _config == null) return;
        _selectedDevicePanel.Children.Clear();

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };

        row.Children.Add(new TextBlock
        {
            Text = dev.Name, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
        });

        // X input
        row.Children.Add(MakeSubLabel("X"));
        row.Children.Add(MakeDimensionInput(dev.X, v => { dev.X = v; OnLayoutChanged(); _roomCanvas?.Rebuild(); }));

        row.Children.Add(MakeSubLabel("Y"));
        row.Children.Add(MakeDimensionInput(dev.Y, v => { dev.Y = v; OnLayoutChanged(); _roomCanvas?.Rebuild(); }));

        row.Children.Add(MakeSubLabel("Z"));
        row.Children.Add(MakeDimensionInput(dev.Z, v => { dev.Z = v; OnLayoutChanged(); }));

        // Rotation
        row.Children.Add(MakeSubLabel("ROT"));
        var rotBox = MakeDimensionInput(dev.Rotation, v => { dev.Rotation = v; OnLayoutChanged(); _roomCanvas?.Rebuild(); });
        rotBox.Width = 40;
        row.Children.Add(rotBox);
        row.Children.Add(new TextBlock { Text = "°", FontSize = 11, Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) });

        // Reverse segments toggle (only for multi-segment devices)
        if (dev.SegmentCount > 1)
        {
            var revCheck = new CheckBox
            {
                Content = "Reverse",
                IsChecked = dev.Reversed,
                FontSize = 10,
                Foreground = FindBrush("TextSecBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "Flip segment order — use when the device's left side faces right in the room",
            };
            revCheck.Checked += (_, _) => { dev.Reversed = true; OnLayoutChanged(); };
            revCheck.Unchecked += (_, _) => { dev.Reversed = false; OnLayoutChanged(); };
            row.Children.Add(revCheck);

            // Split L/R toggle (for paired devices like light bars, wall lights)
            var splitCheck = new CheckBox
            {
                Content = "Split L/R",
                IsChecked = dev.SplitLR,
                FontSize = 10,
                Foreground = FindBrush("TextSecBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "Treat as two separate units (left + right) for spatial effects",
            };
            splitCheck.Checked += (_, _) => { dev.SplitLR = true; OnLayoutChanged(); _roomCanvas?.Rebuild(); };
            splitCheck.Unchecked += (_, _) => { dev.SplitLR = false; OnLayoutChanged(); _roomCanvas?.Rebuild(); };
            row.Children.Add(splitCheck);
        }

        // Remove button
        var removeBtn = new TextBlock
        {
            Text = "✕ Remove", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x44, 0x44)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
            Cursor = Cursors.Hand,
        };
        removeBtn.MouseLeftButtonDown += (_, _) =>
        {
            _config.RoomLayout.Devices.Remove(dev);
            OnLayoutChanged();
            _selectedDevicePanel?.Children.Clear();
            _roomCanvas?.Rebuild();
        };
        row.Children.Add(removeBtn);

        _selectedDevicePanel.Children.Add(row);
    }

    private void BuildDeviceTray(StackPanel stack, RoomLayout layout)
    {
        // Show devices that are discovered but not yet in the layout
        var placedIds = new HashSet<string>(layout.Devices.Select(d => d.DeviceId));

        var card = MakeLayoutCard();
        card.Padding = new Thickness(16, 14, 16, 14);
        var cardContent = new StackPanel();

        cardContent.Children.Add(new TextBlock
        {
            Text = "ADD DEVICE",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextDimBrush"),
            Margin = new Thickness(0, 0, 0, 8),
        });

        var trayRow = new WrapPanel { Orientation = Orientation.Horizontal };
        bool anyUnplaced = false;

        // "Place Monitor" button (only if no monitor placed yet)
        if (layout.Monitor == null)
        {
            trayRow.Children.Add(MakeDeviceTrayButton("Monitor", "monitor", () =>
            {
                layout.Monitor = new MonitorPlacement
                {
                    X = layout.WidthFt / 2,
                    Y = 1.0,
                    Z = 3.5,
                    WidthFt = 2.8,
                    HeightFt = 1.0,
                };
                OnLayoutChanged();
                RebuildRoomTabContent();
            }));
            anyUnplaced = true;
        }

        if (_config != null)
        {
            foreach (var dev in _config.Ambience.GoveeDevices)
            {
                string id = !string.IsNullOrWhiteSpace(dev.Ip) ? dev.Ip : dev.DeviceId;
                if (string.IsNullOrWhiteSpace(id) || placedIds.Contains(id)) continue;

                int segs = AmpUp.Core.Services.AmbienceSync.GetSegmentCount(dev);
                trayRow.Children.Add(MakeDeviceTrayButton(dev.Name, "govee", () =>
                {
                    layout.Devices.Add(new RoomDevicePlacement
                    {
                        DeviceType = "govee", DeviceId = id, Name = dev.Name,
                        X = layout.WidthFt / 2, Y = layout.DepthFt / 2, Z = 4.0,
                        SegmentCount = Math.Max(segs, 1), LengthFt = segs > 1 ? 1.5 : 0.3,
                    });
                    OnLayoutChanged();
                    RebuildRoomTabContent();
                }));
                anyUnplaced = true;
            }
        }

        // HA lights — show "Scan HA" button if no cache, or individual buttons from cache
        if (_config?.HomeAssistant.Enabled == true && _ha != null)
        {
            if (_haLightCache == null)
            {
                trayRow.Children.Add(MakeDeviceTrayButton("Scan HA Lights", "ha", () =>
                {
                    _ = ShowHaLightPickerAsync(layout);
                }));
                anyUnplaced = true;
            }
            else
            {
                foreach (var entity in _haLightCache)
                {
                    if (placedIds.Contains(entity.EntityId)) continue;
                    if (entity.EntityId.Contains("segment_")) continue;
                    var eid = entity.EntityId;
                    var ename = entity.FriendlyName;
                    trayRow.Children.Add(MakeDeviceTrayButton(ename, "ha", () =>
                    {
                        layout.Devices.Add(new RoomDevicePlacement
                        {
                            DeviceType = "ha", DeviceId = eid, Name = ename,
                            X = layout.WidthFt / 2, Y = layout.DepthFt / 2, Z = 4.0,
                            SegmentCount = 1, LengthFt = 0.3,
                        });
                        OnLayoutChanged();
                        RebuildRoomTabContent();
                    }));
                    anyUnplaced = true;
                }
            }
        }

        if (!anyUnplaced)
        {
            cardContent.Children.Add(new TextBlock
            {
                Text = "All discovered devices are placed in the layout.",
                FontSize = 11,
                Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 2, 0, 0),
            });
        }
        else
        {
            cardContent.Children.Add(trayRow);
        }

        card.Child = cardContent;
        stack.Children.Add(card);
    }

    /// <summary>
    /// Device tray tile: small colored icon square + name on a dark rounded pill.
    /// </summary>
    private Border MakeDeviceTrayButton(string name, string type, Action onClick)
    {
        Color tint = type switch
        {
            "monitor" => Color.FromRgb(0x7C, 0xB3, 0xFF), // blue
            "govee"   => Color.FromRgb(0xFF, 0x8A, 0x65), // orange
            "ha"      => Color.FromRgb(0x82, 0xCF, 0xFF), // cyan
            _          => ThemeManager.Accent,
        };

        var tile = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
        };
        tile.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        var content = new StackPanel { Orientation = Orientation.Horizontal };

        // Colored icon square
        var iconBg = new Border
        {
            Width = 24, Height = 24,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromArgb(0x30, tint.R, tint.G, tint.B)),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconBg.Child = new TextBlock
        {
            Text = "+",
            FontSize = 16, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(tint),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(iconBg);

        content.Children.Add(new TextBlock
        {
            Text = !string.IsNullOrWhiteSpace(name) ? name : type,
            FontSize = 12, FontWeight = FontWeights.Medium,
            Foreground = FindBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        tile.Child = content;

        tile.MouseEnter += (_, _) =>
        {
            var ac = ThemeManager.Accent;
            tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, ac.R, ac.G, ac.B));
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        };
        tile.MouseLeftButtonDown += (_, _) => onClick();
        return tile;
    }

    private List<HAEntity>? _haLightCache;

    private async Task ShowHaLightPickerAsync(RoomLayout layout)
    {
        if (_ha == null) return;
        try
        {
            // Fetch HA lights and rebuild tray to show individual add buttons
            _haLightCache = await _ha.GetEntitiesAsync("light");
            RebuildRoomTabContent(); // tray will now show individual HA light buttons
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] HA light fetch failed: {ex.Message}");
        }
    }

    private void OnLayoutChanged()
    {
        if (_config == null) return;

        // Update spatial mapper (room effects)
        if (_spatialMapper == null)
            _spatialMapper = new AmpUp.Core.Engine.SpatialMapper();
        _spatialMapper.Recalculate(_config.RoomLayout);
        _sync?.SetSpatialMapper(_config.RoomLayout.Devices.Count > 0 ? _spatialMapper : null);

        // Update screen spatial mapper (screen sync)
        if (_config.RoomLayout.Monitor != null)
        {
            if (_screenSpatialMapper == null)
                _screenSpatialMapper = new AmpUp.Core.Engine.ScreenSpatialMapper();
            _screenSpatialMapper.Recalculate(_config.RoomLayout);
            _dreamSync?.SetSpatialMapper(_screenSpatialMapper);
        }
        else
        {
            _dreamSync?.SetSpatialMapper(null);
        }

        QueueSave();
    }

    // ── GLOBAL TAB ──────────────────────────────────────────────────

    private void BuildGlobalRoomTab(StackPanel stack)
    {
        // ── Effect ──
        var (effBar, effLabel) = MakeSectionHeader("EFFECT");
        stack.Children.Add(WrapHeader(effBar, effLabel));

        // Effect picker (all 43 effects)
        var effectPicker = new Controls.EffectPickerControl(showGlobal: true)
        {
            Margin = new Thickness(0, 0, 0, 10),
        };
        if (_activePattern != null && _activePattern != "__sync__")
            effectPicker.SelectedEffect = Enum.TryParse<LightEffect>(_activePattern, true, out var eff) ? eff : LightEffect.SingleColor;
        effectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            var effect = effectPicker.SelectedEffect;
            if (effect == LightEffect.SingleColor)
            {
                StopRoomPattern();
                SendRoomColor(_roomColor1.R, _roomColor1.G, _roomColor1.B);
            }
            else
            {
                StartRoomPattern(effect.ToString());
            }
            // Deactivate sync mode if user picks an effect
            if (_config != null)
            {
                _config.Ambience.LinkToLights = false;
                _activePattern = effect == LightEffect.SingleColor ? null : effect.ToString();
            }
        };
        stack.Children.Add(effectPicker);

        // ── Section 2: COLORS ──
        stack.Children.Add(MakeSeparator());
        var (preBar, preLabel) = MakeSectionHeader("COLORS");
        stack.Children.Add(WrapHeader(preBar, preLabel));

        // Palette editor — gradient bar + color chips + built-in presets
        var paletteEditor = new PaletteEditorControl
        {
            Palette = _roomPalette,
            Margin = new Thickness(0, 4, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        paletteEditor.PaletteChanged += palette =>
        {
            if (_loading) return;
            _roomPalette = palette;
            // Update legacy color1/color2 from palette endpoints for backward compat
            if (palette.Stops.Count >= 2)
            {
                var sorted = palette.Stops.OrderBy(s => s.Position).ToList();
                _roomColor1 = Color.FromRgb(sorted[0].R, sorted[0].G, sorted[0].B);
                _roomColor2 = Color.FromRgb(sorted[^1].R, sorted[^1].G, sorted[^1].B);
            }
            // Restart pattern with new palette
            if (_activePattern != null && _activePattern != "__sync__")
                StartRoomPattern(_activePattern);
        };
        paletteEditor.StopClicked += (stopIdx, currentColor) =>
        {
            var dialog = new ColorPickerDialog(currentColor) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => paletteEditor.UpdateSelectedStopColor(c);
            dialog.ShowDialog();
            paletteEditor.ClearSelection();
        };
        stack.Children.Add(paletteEditor);

        // Speed slider
        stack.Children.Add(MakeSubLabel("SPEED"));
        var speedSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100, Value = _roomEffectSpeed,
            Height = 35,
            AccentColor = ThemeManager.Accent,
            ShowLabel = false,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        speedSlider.ValueChanged += (_, _) =>
        {
            _roomEffectSpeed = (int)speedSlider.Value;
            if (_roomRgb != null && Enum.TryParse<LightEffect>(_activePattern, true, out var eff))
            {
                _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                {
                    Enabled = true, Effect = eff,
                    R = _roomColor1.R, G = _roomColor1.G, B = _roomColor1.B,
                    R2 = _roomColor2.R, G2 = _roomColor2.G, B2 = _roomColor2.B,
                    EffectSpeed = _roomEffectSpeed,
                    PaletteName = _roomPalette.Name,
                });
            }
        };
        stack.Children.Add(speedSlider);
    }

    private void StartGlobalMusicSync()
    {
        StopCorsairMusicSync(); // stop any existing

        App.AudioAnalyzer?.Start();
        _musicRenderer = new AmpUp.Core.Engine.MusicReactiveRenderer();
        _musicFrameTimestamp = 0;
        EnsureGoveeDevicesPoweredForUserMode();

        // Marks the mode as on and logs what it hears; OnRoomFrame drives the lights.
        _corsairMusicTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _corsairMusicTimer.Tick += (_, _) =>
        {
            if (App.AudioAnalyzer?.Beats.Read() is not { Playing: true } beat) return;
            Logger.Log($"[Music] style={_config?.Ambience.MusicStyle} kicks={beat.Kick.Count} "
                + $"snares={beat.Snare.Count} hats={beat.Hat.Count} "
                + $"low={beat.Low:F2} mid={beat.Mid:F2} high={beat.High:F2}");
        };
        _corsairMusicTimer.Start();

        EnsureRoomRendererForMusicReactive();
    }

    private void EnsureRoomRendererForMusicReactive()
    {
        if (_roomRgb != null) return;

        var pattern = _activePattern;
        if (string.IsNullOrWhiteSpace(pattern) || pattern == "__sync__")
            pattern = _config?.Ambience.RoomEffect;

        if (!string.IsNullOrWhiteSpace(pattern)
            && pattern != "__sync__"
            && NormalizeRoomEffectName(pattern) != null)
        {
            StartRoomPattern(pattern);
            return;
        }

        StartTransientMusicReactivePattern();
    }

    /// <summary>No room effect is selected: flow the room palette while Music Reactive is on,
    /// without saving it as the user's room effect.</summary>
    private void StartTransientMusicReactivePattern()
    {
        _activePattern = LightEffect.GradientFlow.ToString();
        _musicOwnsPattern = true;
        _roomPatternCorsairOnly = false;
        if (_config != null)
        {
            _config.Ambience.LinkToLights = false;
            _config.Corsair.LightSyncMode = "static";
        }

        ResumeAllGoveeSync();
        _roomRgb = new RgbController();
        _roomRgb.SetBrightness(100);
        _roomRgb.UpdateCustomPalettes(_config?.CustomPalettes);
        for (int k = 0; k < 5; k++)
            _roomRgb.SetKnobPosition(k, 1.0f);
        _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
        {
            Enabled = true, Effect = LightEffect.GradientFlow,
            R = _roomColor1.R, G = _roomColor1.G, B = _roomColor1.B,
            R2 = _roomColor2.R, G2 = _roomColor2.G, B2 = _roomColor2.B,
            EffectSpeed = _roomEffectSpeed,
            PaletteName = _roomPalette.Name,
        });
        _roomRgb.OnFrameReady += OnRoomFrame;
        _roomRgb.SetOutput((_, _, _) => { }, () => true, 30);
    }

    // ── VU FILL MODE ─────────────────────────────────────────────────

    private void StartVuFill()
    {
        StopVuFill();
        _vuFillActive = true;
        _vuFillTick = 0;
        Array.Clear(_vuFillSmoothed);
        ResetVuVisualState();
        _vuFillMask = null;
        _vuGlobalBeat = 0.15f;
        _vuInputPeak = 0.08f;
        _vuVoicePeak = 0.08f;
        App.AudioAnalyzer?.Start();
        EnsureGoveeDevicesPoweredForUserMode();

        // Keep the selected room renderer alive as a moving color source. VU
        // Fill owns brightness and spatial motion, while the chosen effect
        // supplies its animated palette.
        if (_activePattern == "__sync__")
        {
            _activePattern = null;
            if (_config != null)
                _config.Ambience.LinkToLights = false;
        }

        if (_roomRgb == null)
        {
            string pattern = _config?.Ambience.RoomEffect ?? LightEffect.SingleColor.ToString();
            if (pattern == RoomTemperaturePatternId)
                SendRoomTemperature(_config?.Ambience.RoomTemperatureKelvin ?? _roomTemperatureKelvin);
            else
                StartRoomPattern(NormalizeRoomEffectName(pattern) ?? LightEffect.SingleColor.ToString());
        }

        _vuFillTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) }; // ~30fps
        _vuFillTimer.Tick += (_, _) => VuFillTick();
        _vuFillTimer.Start();
    }

    private void StopVuFill()
    {
        if (!_vuFillActive) return;
        _vuFillActive = false;
        _vuFillTimer?.Stop();
        _vuFillTimer = null;
        Array.Clear(_vuFillSmoothed);
        ResetVuVisualState();
        _vuFillMask = null;
        _vuGlobalBeat = 0;
        _vuInputPeak = 0.08f;
        _vuVoicePeak = 0.08f;
        App.Rgb?.SetScreenSyncColors(null);
    }

    private void VuFillTick()
    {
        if (_config == null || !_vuFillActive) return;
        _vuFillTick++;

        var analyzer = App.AudioAnalyzer;
        var bands = analyzer?.SmoothedBands;
        if (analyzer == null || bands == null || bands.Length < 5) return;

        var ambience = _config.Ambience;
        // Sensitivity adds useful headroom instead of doubling an already
        // normalized signal. At 100%, strong music can still rise on a beat
        // rather than remaining pinned at 1.0 for the whole song.
        float sensitivityGain = 0.62f + ambience.MusicSensitivity / 100f * 0.58f;
        float gate = Math.Clamp(ambience.VuBeatGate / 100f, 0f, 0.95f);

        for (int band = 0; band < 5; band++)
        {
            float raw = Math.Clamp(bands[band] * sensitivityGain, 0f, 1f);
            _vuFillSmoothed[band] = AdvanceVuEnvelope(
                _vuFillSmoothed[band], raw, ambience.VuAttackMs, ambience.VuReleaseMs);
        }

        Span<float> rawSpectrum = stackalloc float[15];
        analyzer.CopySpectrum(rawSpectrum);
        float rawSpectrumMax = 0.001f;
        for (int i = 0; i < rawSpectrum.Length; i++)
            rawSpectrumMax = Math.Max(rawSpectrumMax, rawSpectrum[i]);
        UpdateVuAutoPeak(ref _vuSpectrumAutoPeak, rawSpectrumMax, 0.006f);
        float spectrumMax = 0f;
        for (int i = 0; i < rawSpectrum.Length; i++)
        {
            // One shared AGC preserves the spectral shape. Per-band AGC would
            // turn every non-silent bin into 100% and flatten the visualizer.
            float normalized = Math.Clamp(
                rawSpectrum[i] / _vuSpectrumAutoPeak * sensitivityGain * 0.78f, 0f, 1f);
            normalized = ApplyVuGate(MathF.Sqrt(normalized), gate);
            _vuSpectrum[i] = AdvanceVuEnvelope(
                _vuSpectrum[i], normalized, ambience.VuAttackMs, ambience.VuReleaseMs);
            _vuSpectrumPeak[i] = Math.Max(_vuSpectrum[i], _vuSpectrumPeak[i] * 0.975f);
            spectrumMax = Math.Max(spectrumMax, _vuSpectrum[i]);
        }

        float density = 0f;
        for (int i = 1; i < _vuSpectrum.Length; i++)
            density += Math.Abs(_vuSpectrum[i] - _vuSpectrum[i - 1]);
        _vuSpectrumDensity = Math.Clamp(density / (_vuSpectrum.Length - 1) * 2.2f, 0f, 1f);

        float fineEnergy = analyzer.GetFrequencyLevel(ambience.VuBeatFrequencyHz, ambience.VuBeatWidthHz);
        float coarseEnergy = CalculateCoarseFrequencyLevel(
            bands, ambience.VuBeatFrequencyHz, ambience.VuBeatWidthHz);
        float rawFocusedEnergy = Math.Max(fineEnergy, coarseEnergy * 0.70f);
        UpdateVuAutoPeak(ref _vuInputPeak, rawFocusedEnergy, 0.025f);
        float focusedEnergy = ApplyVuGate(
            Math.Clamp(rawFocusedEnergy / _vuInputPeak * sensitivityGain * 0.78f, 0f, 1f), gate);

        float voiceFine = analyzer.GetFrequencyLevel(2100f, 5700f);
        float voiceCoarse = Math.Clamp(bands[2] * 0.68f + bands[3] * 0.32f, 0f, 1f);
        float rawVoiceEnergy = Math.Max(voiceFine, voiceCoarse * 0.75f);
        UpdateVuAutoPeak(ref _vuVoicePeak, rawVoiceEnergy, 0.02f);
        float voiceEnergy = ApplyVuGate(
            Math.Clamp(rawVoiceEnergy / _vuVoicePeak * sensitivityGain * 0.78f, 0f, 1f), gate);

        float bassEnergy = Math.Max(focusedEnergy,
            Math.Clamp(_vuSpectrum[0] * 0.55f + _vuSpectrum[1] * 0.30f + _vuSpectrum[2] * 0.15f, 0f, 1f));
        float activeEnergy = ambience.VuFillMode == VuFillMode.Classic ? voiceEnergy : bassEnergy;
        float rawBeatEnergy = Math.Max(rawFocusedEnergy,
            rawSpectrum[0] * 0.55f + rawSpectrum[1] * 0.30f + rawSpectrum[2] * 0.15f);
        bool onset = DetectVuTransient(rawSpectrum, rawBeatEnergy);

        // A moving floor removes the sustained loudness of mastered music and
        // leaves the short-term movement that people perceive as the beat.
        if (_vuEnergyBaseline <= 0f)
            _vuEnergyBaseline = activeEnergy;
        float baselineRate = activeEnergy < _vuEnergyBaseline ? 0.08f : 0.006f;
        _vuEnergyBaseline += (activeEnergy - _vuEnergyBaseline) * baselineRate;
        float dynamicEnergy = Math.Clamp(
            (activeEnergy - _vuEnergyBaseline) * 3.4f + activeEnergy * 0.14f,
            0f, 1f);
        if (onset)
        {
            _vuTransientFlash = Math.Max(_vuTransientFlash,
                Math.Clamp(0.58f + dynamicEnergy * 0.42f, 0f, 1f));
            _vuBloomRadius = 0f;
        }
        _vuTransientFlash *= MathF.Exp(-33f / Math.Max(ambience.VuReleaseMs * 0.55f, 45f));

        _vuGlobalBeat = AdvanceVuEnvelope(
            _vuGlobalBeat, dynamicEnergy, ambience.VuAttackMs, Math.Min(ambience.VuReleaseMs, 220));

        var visual = new float[15];
        switch (ambience.VuFillMode)
        {
            case VuFillMode.Split:
                RenderMirrorEq(visual);
                break;
            case VuFillMode.Rainfall:
                UpdateBeatRain(visual, dynamicEnergy, onset);
                break;
            case VuFillMode.Pulse:
                UpdateBassBloom(visual, dynamicEnergy, onset);
                break;
            case VuFillMode.Spectrum:
                Array.Copy(_vuSpectrum, visual, visual.Length);
                break;
            case VuFillMode.Drip:
                UpdateGravimeter(visual, dynamicEnergy);
                break;
            default:
                for (int i = 0; i < visual.Length; i++)
                {
                    float ripple = 0.82f + 0.18f * MathF.Sin(
                        _vuFillTick * 0.13f + i * 0.72f + _vuSpectrumDensity * 3f);
                    visual[i] = Math.Clamp(_vuGlobalBeat * ripple, 0f, 1f);
                }
                break;
        }

        if (_vuFillTick % 90 == 0)
        {
            Logger.Log($"[VU2] mode={ambience.VuFillMode} level={_vuGlobalBeat:F3} "
                + $"peak={_vuTransientFlash:F3} density={_vuSpectrumDensity:F3} "
                + $"spectrum={spectrumMax:F3} floor={_vuEnergyBaseline:F3} flux={_vuSpectralFluxAverage:F3}");
        }
        _vuFillMask = visual;
    }

    private static float ApplyVuGate(float value, float gate) => value <= gate
        ? 0f
        : Math.Clamp((value - gate) / Math.Max(1f - gate, 0.05f), 0f, 1f);

    private static void UpdateVuAutoPeak(ref float peak, float value, float floor)
    {
        peak = value > peak ? value : peak + (value - peak) * 0.0025f;
        peak = Math.Clamp(peak, floor, 1f);
    }

    private void RenderMirrorEq(float[] visual)
    {
        int center = visual.Length / 2;
        for (int i = 0; i < visual.Length; i++)
        {
            float distance = Math.Abs(i - center) / (float)center;
            int spectrumIndex = Math.Clamp((int)Math.Round(distance * 14f), 0, 14);
            float level = _vuSpectrum[spectrumIndex];
            float peakSpark = Math.Max(0f, _vuSpectrumPeak[spectrumIndex] - level) * 0.65f
                + MathF.Pow(level, 3f) * (0.10f + _vuSpectrumDensity * 0.28f);
            visual[i] = Math.Clamp(level * 0.82f + peakSpark, 0f, 1f);
        }
    }

    private void UpdateBeatRain(float[] visual, float energy, bool onset)
    {
        var ambience = _config!.Ambience;
        float trail = Math.Clamp(ambience.VuTrailLength / 100f, 0.1f, 1f);
        int density = Math.Clamp(ambience.VuDropDensity, 1, 5);
        if (_vuRainCooldown > 0) _vuRainCooldown--;

        int shiftInterval = Math.Clamp(6 - _roomEffectSpeed / 22, 2, 6);
        if (_vuFillTick % shiftInterval == 0)
        {
            for (int i = 0; i < _vuRain.Length - 1; i++)
            {
                _vuRain[i] = Math.Max(_vuRain[i] * (0.42f + trail * 0.38f), _vuRain[i + 1]);
                _vuRainHue[i] = _vuRainHue[i + 1];
            }
            _vuRain[^1] = 0f;
        }
        else
        {
            for (int i = 0; i < _vuRain.Length; i++)
                _vuRain[i] *= 0.91f + trail * 0.075f;
        }

        bool sustained = energy > 0.70f && _vuRainCooldown == 0;
        if ((onset || sustained) && _vuRainCooldown == 0)
        {
            int drops = 1 + (int)MathF.Round(energy * (density - 1));
            for (int drop = 0; drop < drops; drop++)
            {
                int position = Math.Max(0, _vuRain.Length - 1 - drop * 2);
                _vuRainHueCursor = (_vuRainHueCursor + 0.13f + _vuSpectrumDensity * 0.16f) % 1f;
                _vuRain[position] = Math.Max(_vuRain[position], 0.64f + energy * 0.36f - drop * 0.08f);
                _vuRainHue[position] = _vuRainHueCursor;
            }
            _vuRainCooldown = Math.Max(3, 10 - density);
        }
        Array.Copy(_vuRain, visual, visual.Length);
    }

    private void UpdateBassBloom(float[] visual, float energy, bool onset)
    {
        float strength = Math.Clamp((_config?.Ambience.VuBeatFlash ?? 70) / 100f, 0f, 1f);
        float speed = 0.20f + _roomEffectSpeed / 100f * 0.34f;
        if (onset) _vuBloomRadius = 0f;
        else _vuBloomRadius += speed;

        for (int i = 0; i < visual.Length; i++)
        {
            float distance = Math.Abs(i - 7f);
            float ring = MathF.Exp(-MathF.Pow(distance - _vuBloomRadius, 2f) / 1.35f);
            float core = MathF.Exp(-distance * 0.42f) * energy * 0.42f;
            visual[i] = Math.Clamp(core + ring * Math.Max(_vuTransientFlash, energy * 0.55f) * strength, 0f, 1f);
        }
    }

    private void UpdateGravimeter(float[] visual, float energy)
    {
        var ambience = _config!.Ambience;
        float target = energy * 14f;
        _vuGravityLevel = target > _vuGravityLevel
            ? target
            : _vuGravityLevel + (target - _vuGravityLevel) * 0.12f;

        if (_vuGravityLevel >= _vuGravityPeak)
        {
            _vuGravityPeak = _vuGravityLevel;
            _vuGravityVelocity = 0f;
        }
        else
        {
            float hold = ambience.VuTrailLength / 100f;
            float gravity = (0.008f + ambience.VuDropDensity * 0.005f) * (1.15f - hold * 0.75f);
            _vuGravityVelocity += gravity;
            _vuGravityPeak = Math.Max(_vuGravityLevel, _vuGravityPeak - _vuGravityVelocity);
        }

        for (int i = 0; i < visual.Length; i++)
        {
            float fill = _vuGravityLevel - i;
            visual[i] = fill >= 1f ? 0.92f : fill > 0f ? 0.12f + fill * 0.80f : 0f;
            float peakDistance = Math.Abs(i - _vuGravityPeak);
            if (peakDistance < 1.15f)
                visual[i] = Math.Max(visual[i], 1f - peakDistance / 1.15f);
        }
    }

    private void ResetVuVisualState()
    {
        Array.Clear(_vuSpectrum);
        Array.Clear(_vuSpectrumPeak);
        Array.Clear(_vuPreviousRawSpectrum);
        _vuSpectrumAutoPeak = 0.04f;
        Array.Clear(_vuRain);
        Array.Clear(_vuRainHue);
        _vuSpectrumDensity = 0f;
        _vuTransientFlash = 0f;
        _vuRainCooldown = 0;
        _vuRainHueCursor = 0f;
        _vuBloomRadius = 2f;
        _vuGravityLevel = 0f;
        _vuGravityPeak = 0f;
        _vuGravityVelocity = 0f;
        _vuEnergyBaseline = 0f;
        _vuRawEnergyAverage = 0f;
        _vuPreviousRawEnergy = 0f;
        _vuSpectralFluxAverage = 0.01f;
        _vuBeatCooldown = 0;
    }

    private static float CalculateCoarseFrequencyLevel(
        float[] bands, int centerHz, int widthHz)
    {
        ReadOnlySpan<float> lows = [20f, 80f, 250f, 2000f, 6000f];
        ReadOnlySpan<float> highs = [80f, 250f, 2000f, 6000f, 20000f];
        float windowLow = Math.Max(20f, centerHz - widthHz * 0.5f);
        float windowHigh = Math.Min(20000f, centerHz + widthHz * 0.5f);
        float weighted = 0f;
        float totalWeight = 0f;

        for (int i = 0; i < 5; i++)
        {
            float overlap = Math.Max(0f,
                Math.Min(windowHigh, highs[i]) - Math.Max(windowLow, lows[i]));
            if (overlap <= 0f) continue;
            weighted += bands[i] * overlap;
            totalWeight += overlap;
        }

        if (totalWeight > 0f)
            return Math.Clamp(weighted / totalWeight, 0f, 1f);

        int nearest = 0;
        float nearestDistance = float.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            float bandCenter = (lows[i] + highs[i]) * 0.5f;
            float distance = Math.Abs(centerHz - bandCenter);
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            nearest = i;
        }
        return Math.Clamp(bands[nearest], 0f, 1f);
    }

    private static float AdvanceVuEnvelope(float current, float target, int attackMs, int releaseMs)
    {
        int timeMs = target > current ? Math.Max(attackMs, 0) : Math.Max(releaseMs, 1);
        float amount = timeMs == 0 ? 1f : 1f - MathF.Exp(-33f / timeMs);
        return current + (target - current) * amount;
    }

    private bool DetectVuTransient(ReadOnlySpan<float> rawSpectrum, float rawEnergy)
    {
        // Spectral flux measures newly arriving energy rather than sustained
        // loudness. The first ten logarithmic bins cover roughly 40 Hz–2 kHz,
        // where kicks, snares, and rhythmic vocal attacks carry most onsets.
        float flux = 0f;
        int fluxBins = Math.Min(10, rawSpectrum.Length);
        float normalization = Math.Max(_vuSpectrumAutoPeak, 0.006f);
        for (int i = 0; i < rawSpectrum.Length; i++)
        {
            if (i < fluxBins)
                flux += Math.Max(0f, rawSpectrum[i] - _vuPreviousRawSpectrum[i]) / normalization;
            _vuPreviousRawSpectrum[i] = rawSpectrum[i];
        }
        flux /= Math.Max(fluxBins, 1);

        if (_vuRawEnergyAverage <= 0f)
            _vuRawEnergyAverage = rawEnergy;
        float rise = rawEnergy - _vuPreviousRawEnergy;
        float fluxThreshold = Math.Max(0.008f, _vuSpectralFluxAverage * 1.55f);
        float riseThreshold = Math.Max(0.0015f, _vuRawEnergyAverage * 0.055f);
        bool fluxHit = flux > fluxThreshold && rawEnergy > 0.003f;
        bool energyHit = rawEnergy > _vuRawEnergyAverage * 1.12f && rise > riseThreshold;

        if (_vuBeatCooldown > 0)
            _vuBeatCooldown--;
        bool onset = _vuBeatCooldown == 0 && (fluxHit || energyHit);
        if (onset)
            _vuBeatCooldown = 5; // about 165ms at 30fps; preserves rapid double-kicks

        _vuSpectralFluxAverage += (flux - _vuSpectralFluxAverage) * (flux > _vuSpectralFluxAverage ? 0.025f : 0.08f);
        _vuRawEnergyAverage += (rawEnergy - _vuRawEnergyAverage) * 0.025f;
        _vuPreviousRawEnergy = rawEnergy;
        return onset;
    }

    private byte[] ApplyVuFillMask(byte[] patternFrame)
    {
        var mask = _vuFillMask;
        if (!_vuFillActive || mask == null || mask.Length < 15)
            return patternFrame;
        var output = new byte[45];
        VuFillMode mode = _config?.Ambience.VuFillMode ?? VuFillMode.Classic;
        float flashStrength = Math.Clamp((_config?.Ambience.VuBeatFlash ?? 70) / 100f, 0f, 1f);
        float transient = Math.Clamp(_vuTransientFlash, 0f, 1f);
        float density = Math.Clamp(_vuSpectrumDensity, 0f, 1f);
        for (int led = 0; led < 15; led++)
        {
            int offset = led * 3;
            float position = led / 14f;
            float colorPosition = mode switch
            {
                VuFillMode.Rainfall => _vuRain[led] > 0.02f
                    ? _vuRainHue[led]
                    : (position + _vuRainHueCursor) % 1f,
                VuFillMode.Split => (Math.Abs(led - 7f) / 7f + density * 0.18f) % 1f,
                VuFillMode.Spectrum => (position + density * 0.28f) % 1f,
                VuFillMode.Pulse => (position * 0.64f + transient * 0.23f) % 1f,
                VuFillMode.Drip => (position * 0.82f + density * 0.18f) % 1f,
                _ => (position + _vuFillTick * 0.0025f + density * 0.18f) % 1f,
            };
            var (sourceR, sourceG, sourceB) = SampleVividPatternColor(patternFrame, colorPosition);

            float brightness = Math.Clamp(mask[led], 0f, 1f);
            float background = mode == VuFillMode.Classic ? 0.025f : 0.012f;
            float flash = mode switch
            {
                VuFillMode.Rainfall => transient * flashStrength * 0.30f,
                VuFillMode.Drip => transient * flashStrength * 0.10f,
                VuFillMode.Split or VuFillMode.Spectrum => transient * 0.24f,
                VuFillMode.Classic => transient * 0.18f,
                VuFillMode.Pulse => transient * flashStrength * 0.08f,
                _ => 0f,
            };
            float whiteSpark = mode switch
            {
                VuFillMode.Split or VuFillMode.Spectrum =>
                    MathF.Pow(brightness, 4f) * density * 0.10f + transient * 0.07f,
                VuFillMode.Drip when Math.Abs(led - _vuGravityPeak) < 1.1f => transient * flashStrength * 0.24f,
                VuFillMode.Classic => transient * 0.12f,
                _ => 0f,
            };
            float finalBrightness = Math.Clamp(background + brightness * 0.96f + flash, 0f, 1f);
            output[offset] = (byte)Math.Clamp(
                (int)Math.Round(sourceR * finalBrightness + 255f * whiteSpark), 0, 255);
            output[offset + 1] = (byte)Math.Clamp(
                (int)Math.Round(sourceG * finalBrightness + 255f * whiteSpark), 0, 255);
            output[offset + 2] = (byte)Math.Clamp(
                (int)Math.Round(sourceB * finalBrightness + 255f * whiteSpark), 0, 255);
        }
        return output;
    }

    private (float R, float G, float B) SampleVividPatternColor(byte[] patternFrame, float position)
    {
        float sourcePosition = Math.Clamp(position, 0f, 1f) * 14f;
        int low = Math.Min((int)sourcePosition, 14);
        int high = Math.Min(low + 1, 14);
        float fraction = sourcePosition - low;
        int lowOffset = low * 3;
        int highOffset = high * 3;
        float r = patternFrame[lowOffset] * (1f - fraction) + patternFrame[highOffset] * fraction;
        float g = patternFrame[lowOffset + 1] * (1f - fraction) + patternFrame[highOffset + 1] * fraction;
        float b = patternFrame[lowOffset + 2] * (1f - fraction) + patternFrame[highOffset + 2] * fraction;
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak < 10f)
        {
            var fallback = _roomPalette.Sample(position);
            r = fallback.R;
            g = fallback.G;
            b = fallback.B;
            peak = Math.Max(r, Math.Max(g, b));
        }
        float normalization = peak > 0f ? 255f / peak : 0f;
        return (r * normalization, g * normalization, b * normalization);
    }


    // ── GOVEE TAB ───────────────────────────────────────────────────

    private void BuildGoveeRoomTab(StackPanel stack)
    {
        if (_config == null) return;

        bool hasGoveeDevices = _config.Ambience.GoveeDevices.Count > 0 || _cloudDevices.Count > 0;
        if ((!_config.Ambience.GoveeEnabled && !_config.Ambience.GoveeCloudEnabled) || !hasGoveeDevices)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "No Govee devices — enable Govee LAN in Settings and scan for devices.",
                FontSize = 11, Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 8, 0, 0),
            });
            return;
        }

        // Govee device content — hidden when synced to Global (controlled by header toggle)
        var goveeDeviceContent = new StackPanel
        {
            Visibility = _config.Ambience.GoveeSyncToGlobal ? Visibility.Collapsed : Visibility.Visible,
        };
        stack.Children.Add(goveeDeviceContent);

        // ── Per-device controls ──
        var (devBar, devLabel) = MakeSectionHeader("DEVICES");
        goveeDeviceContent.Children.Add(WrapHeader(devBar, devLabel));

        foreach (var govDev in _config.Ambience.GoveeDevices)
        {
            bool hasLan = !string.IsNullOrWhiteSpace(govDev.Ip);
            bool hasCloud = !string.IsNullOrWhiteSpace(govDev.DeviceId) && _cloudApi != null;
            if (!hasLan && !hasCloud) continue;
            var devConfig = govDev;

            // Find matching cloud device for cloud-only control
            GoveeDeviceInfo? cloudDev = hasCloud
                ? _cloudDevices.FirstOrDefault(c => c.Device == govDev.DeviceId)
                : null;

            var devRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };

            var displayName = !string.IsNullOrWhiteSpace(govDev.Name) ? govDev.Name
                : hasLan ? govDev.Ip : govDev.DeviceId;
            devRow.Children.Add(new TextBlock
            {
                Text = displayName,
                FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = FindBrush("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Width = 140, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 12, 0),
            });

            var onOff = new CheckBox
            {
                Content = "On", FontSize = 12,
                IsChecked = devConfig.PoweredOn,
                Foreground = FindBrush("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };
            onOff.Checked += async (_, _) =>
            {
                if (_loading) return;
                devConfig.PoweredOn = true;
                await SendGoveePowerCommandAsync(devConfig, true);
                _onSave?.Invoke(_config!);
            };
            onOff.Unchecked += async (_, _) =>
            {
                if (_loading) return;
                devConfig.PoweredOn = false;
                await SendGoveePowerCommandAsync(devConfig, false);
                _onSave?.Invoke(_config!);
            };
            devRow.Children.Add(onOff);

            var ampUpSync = new CheckBox
            {
                Content = "AmpUp Sync",
                FontSize = 12,
                IsChecked = devConfig.SyncWithAmpUp,
                Foreground = FindBrush("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                ToolTip = "When off, AmpUp won't push room effects or DreamView/screen sync to this device.",
            };
            ampUpSync.Checked += (_, _) =>
            {
                if (_loading) return;
                devConfig.SyncWithAmpUp = true;
                _onSave?.Invoke(_config!);
            };
            ampUpSync.Unchecked += (_, _) =>
            {
                if (_loading) return;
                devConfig.SyncWithAmpUp = false;
                _onSave?.Invoke(_config!);
            };
            devRow.Children.Add(ampUpSync);

            var brightSlider = new StyledSlider
            {
                Minimum = 0, Maximum = 100, Value = Math.Clamp(devConfig.BrightnessScale, 0, 100),
                Width = 140, Height = 35, Suffix = "%",
                AccentColor = ThemeManager.Accent,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var brightDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            brightDebounce.Tick += async (_, _) =>
            {
                brightDebounce.Stop();
                int pct = (int)brightSlider.Value;
                devConfig.BrightnessScale = pct;
                _onSave?.Invoke(_config!);

                if (!devConfig.PoweredOn)
                {
                    devConfig.PoweredOn = true;
                    if (hasLan)
                        await AmbienceSync.SendTurnAsync(devConfig.Ip, true);
                    else if (cloudDev != null)
                        await SafeCloudCall(() => _cloudApi!.ControlDeviceAsync(
                            cloudDev.Device, cloudDev.Sku, GoveeCloudApi.TurnOnOff(true)));
                }

                if (hasLan)
                {
                    bool segmentSynced = AmbienceSync.GetSegmentCount(devConfig) > 0
                        && devConfig.UseSegmentProtocol
                        && devConfig.SyncWithAmpUp;
                    if (segmentSynced)
                    {
                        AmbienceSync.ResumeSync(devConfig.Ip);
                    }
                    else
                    {
                        AmbienceSync.PauseSync(devConfig.Ip, 2);
                        await AmbienceSync.SendBrightnessAsync(devConfig.Ip, pct);
                    }
                }
                else if (cloudDev != null)
                    await SafeCloudCall(() => _cloudApi!.ControlDeviceAsync(
                        cloudDev.Device, cloudDev.Sku, GoveeCloudApi.SetBrightness(pct)));
            };
            brightSlider.ValueChanged += (_, _) => { brightDebounce.Stop(); brightDebounce.Start(); };
            devRow.Children.Add(brightSlider);

            // Cloud-only badge
            if (!hasLan)
            {
                devRow.Children.Add(new TextBlock
                {
                    Text = "CLOUD",
                    FontSize = 9, FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x00)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0),
                });
            }

            goveeDeviceContent.Children.Add(devRow);
            string controlKey = hasLan ? devConfig.Ip : devConfig.DeviceId;
            _deviceControls[controlKey] = (onOff, brightSlider);
            if (hasLan)
                _ = QueryDeviceStateAsync(devConfig.Ip, onOff, brightSlider);
        }

        // ── Scenes (Cloud API) ──
        if (_cloudApi != null && _cloudDevices.Count > 0)
        {
            goveeDeviceContent.Children.Add(MakeSeparator());
            var (scBar, scLabel) = MakeSectionHeader("LIGHT EFFECTS");
            goveeDeviceContent.Children.Add(WrapHeader(scBar, scLabel));

            var pickerRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            pickerRow.Children.Add(MakeSubLabel("DEVICE"));
            _sceneDevicePicker = new ComboBox { Width = 240 };
            foreach (var dev in _cloudDevices)
                _sceneDevicePicker.Items.Add(!string.IsNullOrWhiteSpace(dev.DeviceName) ? dev.DeviceName : dev.Sku);
            if (_cloudDevices.Count > 0) _sceneDevicePicker.SelectedIndex = 0;

            _sceneContent = new StackPanel();
            _sceneDevicePicker.SelectionChanged += (_, _) =>
            {
                _sceneContent.Children.Clear();
                int idx = _sceneDevicePicker.SelectedIndex;
                if (idx >= 0 && idx < _cloudDevices.Count)
                    BuildGoveeSceneContent(_cloudDevices[idx]);
            };
            pickerRow.Children.Add(_sceneDevicePicker);
            goveeDeviceContent.Children.Add(pickerRow);
            goveeDeviceContent.Children.Add(_sceneContent);

            if (_cloudDevices.Count > 0)
                BuildGoveeSceneContent(_cloudDevices[0]);
        }
    }

    // ── CORSAIR TAB ─────────────────────────────────────────────────

    private void BuildCorsairRoomTab(StackPanel stack)
    {
        if (_config == null || !_config.Corsair.Enabled || _corsairSync == null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Corsair iCUE is not enabled — enable it in Settings.",
                FontSize = 11, Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 8, 0, 0),
            });
            return;
        }

        // Corsair device content — hidden when synced to Global (controlled by header toggle)
        var corsairDeviceContent = new StackPanel
        {
            Visibility = _config.Corsair.SyncToGlobal ? Visibility.Collapsed : Visibility.Visible,
        };
        stack.Children.Add(corsairDeviceContent);

        // ── Brightness ──
        var (brBar, brLabel) = MakeSectionHeader("BRIGHTNESS");
        brBar.Background = new SolidColorBrush(ThemeManager.Accent);
        brLabel.Foreground = new SolidColorBrush(ThemeManager.Accent);
        corsairDeviceContent.Children.Add(WrapHeader(brBar, brLabel));

        var corBrightRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var corBrightSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100, Value = Math.Min(_config.Corsair.LightBrightness, 100),
            Width = 200, Height = 35, AccentColor = ThemeManager.Accent, ShowLabel = false,
        };
        var corBrightLabel = new TextBlock
        {
            Text = $"{_config.Corsair.LightBrightness}%", FontSize = 12,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        corBrightSlider.ValueChanged += (_, _) =>
        {
            if (_config == null) return;
            int pct = (int)corBrightSlider.Value;
            _config.Corsair.LightBrightness = pct;
            corBrightLabel.Text = $"{pct}%";
            if (_corsairSync?.IsAvailable == true)
            {
                float boost = pct / 100f;
                _ = _corsairSync.SetStaticColorAllAsync(
                    (byte)Math.Min(_corsairColor1.R * boost, 255),
                    (byte)Math.Min(_corsairColor1.G * boost, 255),
                    (byte)Math.Min(_corsairColor1.B * boost, 255));
            }
            QueueSave();
        };
        corBrightRow.Children.Add(corBrightSlider);
        corBrightRow.Children.Add(corBrightLabel);
        corsairDeviceContent.Children.Add(corBrightRow);

        // ── Effect picker ──
        corsairDeviceContent.Children.Add(MakeSeparator());
        var (effBar2, effLabel2) = MakeSectionHeader("EFFECT");
        effBar2.Background = new SolidColorBrush(ThemeManager.Accent);
        effLabel2.Foreground = new SolidColorBrush(ThemeManager.Accent);
        corsairDeviceContent.Children.Add(WrapHeader(effBar2, effLabel2));

        var corsairEffectPicker = new Controls.EffectPickerControl(showGlobal: true)
        {
            Margin = new Thickness(0, 0, 0, 10),
        };
        corsairEffectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading || _corsairSync == null) return;
            var eff = corsairEffectPicker.SelectedEffect;
            if (eff == LightEffect.SingleColor)
            {
                StopRoomPattern();
                if (_corsairSync.IsAvailable)
                {
                    float boost = _config!.Corsair.LightBrightness / 100f;
                    _ = _corsairSync.SetStaticColorAllAsync(
                        (byte)Math.Min(_corsairColor1.R * boost, 255),
                        (byte)Math.Min(_corsairColor1.G * boost, 255),
                        (byte)Math.Min(_corsairColor1.B * boost, 255));
                }
            }
            else
            {
                StartRoomPattern(eff.ToString(), _corsairColor1, _corsairColor2, corsairOnly: true);
            }
        };
        corsairDeviceContent.Children.Add(corsairEffectPicker);

        // ── Color ──
        corsairDeviceContent.Children.Add(MakeSeparator());
        var (colBar2, colLabel2) = MakeSectionHeader("COLOR");
        colBar2.Background = new SolidColorBrush(ThemeManager.Accent);
        colLabel2.Foreground = new SolidColorBrush(ThemeManager.Accent);
        corsairDeviceContent.Children.Add(WrapHeader(colBar2, colLabel2));

        // Shared pill refs so presets can update manual pickers live
        Border? corsairPriPill = null, corsairSecPill = null;

        // Apply colors to fields + live-update pills + running effect
        void ApplyCorsairColors(Color c1, Color c2)
        {
            _corsairColor1 = c1; _corsairColor2 = c2;
            SetPillColor(corsairPriPill, c1);
            SetPillColor(corsairSecPill, c2);
            if (_roomPatternCorsairOnly && _roomRgb != null && _activePattern != null
                && Enum.TryParse<LightEffect>(_activePattern, true, out var runEff))
            {
                _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                {
                    Enabled = true, Effect = runEff,
                    R = c1.R, G = c1.G, B = c1.B, R2 = c2.R, G2 = c2.G, B2 = c2.B, EffectSpeed = _roomEffectSpeed,
                });
            }
            else if (_config?.Corsair.Enabled == true)
            {
                _config.Corsair.LightSyncMode = "static";
                ApplyCorsairStaticColor(c1, persistColor: true);
            }
        }

        // PRESETS
        corsairDeviceContent.Children.Add(MakeSubLabel("PRESETS"));
        var corsairPresetWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        foreach (var (pname, pcolors) in ColorPalettes)
        {
            var gb = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            for (int ci = 0; ci < pcolors.Length; ci++)
                gb.GradientStops.Add(new GradientStop(pcolors[ci], ci / (double)(pcolors.Length - 1)));
            var captured = pcolors;
            var tileContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            tileContent.Children.Add(new Border { Width = 52, Height = 22, CornerRadius = new CornerRadius(5), ClipToBounds = true, Background = gb });
            var nameLabel = new TextBlock { Text = pname, FontSize = 8, Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            tileContent.Children.Add(nameLabel);
            var tile = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5, 5, 5, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand, ToolTip = pname, Child = tileContent,
            };
            tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            tile.MouseEnter += (_, _) =>
            {
                var accent = ThemeManager.Accent;
                tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, accent.R, accent.G, accent.B));
                tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                nameLabel.Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
                nameLabel.Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77));
            };
            tile.MouseLeftButtonDown += (_, _) => ApplyCorsairColors(captured[0], captured[captured.Length > 1 ? captured.Length - 1 : 0]);
            corsairPresetWrap.Children.Add(tile);
        }
        corsairDeviceContent.Children.Add(corsairPresetWrap);

        // MANUAL pickers
        corsairDeviceContent.Children.Add(MakeSubLabel("MANUAL"));
        var corsairColorRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };

        Border MakeCorsairPill(string lbl, bool isSecondary)
        {
            var initial = isSecondary ? _corsairColor2 : _corsairColor1;
            var pill = MakeColorPill(lbl, initial, $"{lbl} color — click to change", () =>
            {
                var current = isSecondary ? _corsairColor2 : _corsairColor1;
                var dlg = new ColorPickerDialog(current) { Owner = Window.GetWindow(this) };
                if (dlg.ShowDialog() != true) return;
                ApplyCorsairColors(isSecondary ? _corsairColor1 : dlg.SelectedColor, isSecondary ? dlg.SelectedColor : _corsairColor2);
                // Also send static color if no pattern running
                if (!_roomPatternCorsairOnly && !isSecondary && _corsairSync?.IsAvailable == true && _config!.Corsair.Enabled)
                {
                    float boost = _config!.Corsair.LightBrightness / 100f;
                    _ = _corsairSync.SetStaticColorAllAsync(
                        (byte)Math.Min(_corsairColor1.R * boost, 255),
                        (byte)Math.Min(_corsairColor1.G * boost, 255),
                        (byte)Math.Min(_corsairColor1.B * boost, 255));
                }
            });
            if (isSecondary) corsairSecPill = pill;
            else corsairPriPill = pill;
            return pill;
        }

        corsairColorRow.Children.Add(MakeCorsairPill("PRIMARY", false));
        corsairColorRow.Children.Add(MakeCorsairPill("SECONDARY", true));
        corsairDeviceContent.Children.Add(corsairColorRow);

        // Speed slider
        corsairDeviceContent.Children.Add(MakeSubLabel("SPEED"));
        var corsairSpeedSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100, Value = 50,
            Height = 35, AccentColor = ThemeManager.Accent, ShowLabel = false,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        corsairSpeedSlider.ValueChanged += (_, _) =>
        {
            if (_roomPatternCorsairOnly && _roomRgb != null && _activePattern != null
                && Enum.TryParse<LightEffect>(_activePattern, true, out var eff))
            {
                _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                {
                    Enabled = true, Effect = eff,
                    R = _corsairColor1.R, G = _corsairColor1.G, B = _corsairColor1.B,
                    R2 = _corsairColor2.R, G2 = _corsairColor2.G, B2 = _corsairColor2.B,
                    EffectSpeed = (int)corsairSpeedSlider.Value,
                });
            }
        };
        corsairDeviceContent.Children.Add(corsairSpeedSlider);
    }

    private void BuildGoveeSceneContent(GoveeDeviceInfo device)
    {
        if (_sceneContent == null) return;
        string? lanIp = FindLanIp(device);

        var colorsContainer = new StackPanel();
        _sceneContent.Children.Add(colorsContainer);
        BuildColorsSection(device, colorsContainer, lanIp, null);
        // Music Sync handled by toggle card in tab header
    }

    // ══════════════════════════════════════════════════════════════════
    // ██  CARD 2: SCREEN SYNC
    // ══════════════════════════════════════════════════════════════════


    private void StopScreenSyncPreviewTimers()
    {
        _screenSyncStatusTimer?.Stop();
        _screenSyncStatusTimer = null;
        _screenSyncPreviewTimer?.Stop();
        _screenSyncPreviewTimer = null;
    }

    // ── SCREEN SYNC TAB ────────────────────────────────────────────────

    private void BuildScreenSyncTab(StackPanel stack)
    {
        if (_config == null) return;

        stack.Children.Add(UiKit.PageHeader("Screen Sync", "Mirror your screen's colors to your room lights",
            icon: Material.Icons.MaterialIconKind.MonitorShimmer));
        stack.Children.Add(UiKit.SectionHeader("MODES"));

        bool syncRunning = _config.Ambience.ScreenSync.Enabled;
        Action<bool> setSyncSwitch = _ => { };
        bool syncSwitchShown = syncRunning;
        var screenSyncSwitch = MakeScreenSyncSwitch(syncRunning, on =>
            {
                if (_loading || _config == null) return;
                syncSwitchShown = on;
                SetScreenSyncEnabled(on);
                // Music Reactive / VU Fill tiles live on the ROOM EFFECT tab and are
                // rebuilt from live state whenever that tab is opened.
            }, out setSyncSwitch, "Turn Screen Sync on or off");
        var syncBadge = UiKit.StatusBadge(out var badgeUpdate);
        badgeUpdate(syncRunning ? "ACTIVE" : "STANDBY", syncRunning);
        // settings status timer routes through this — also keeps the switch in step
        // when Game Mode turns Screen Sync on/off behind the user's back.
        _screenSyncTileStatusUpdater = (status, active) =>
        {
            badgeUpdate(status, active);
            if (active != syncSwitchShown) { syncSwitchShown = active; setSyncSwitch(active); }
        };
        var syncActions = new StackPanel { Orientation = Orientation.Horizontal };
        syncActions.Children.Add(syncBadge);
        syncActions.Children.Add(screenSyncSwitch);
        var screenSyncTile = UiKit.Card(Color.FromRgb(0x44, 0x8A, 0xFF), MaterialIconKind.MonitorShimmer,
            "Screen Sync", "Lights follow your screen", syncActions).Root;

        // Game Mode — auto-enable screen sync when fullscreen app detected
        bool gameMode = _config.Ambience.GameModeEnabled;
        var gameSwitch = MakeScreenSyncSwitch(gameMode, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.GameModeEnabled = on;
                QueueSave();
            }, out _, "Turn Game Mode on or off");
        var gameTile = UiKit.Card(Color.FromRgb(0xFF, 0x6B, 0x35), MaterialIconKind.GamepadVariantOutline,
            "Game Mode",
            "Turns Screen Sync on while a fullscreen game is focused (browsers and video players ignored)",
            gameSwitch).Root;
        // One column — side-by-side cards read as confusing.
        stack.Children.Add(screenSyncTile);
        stack.Children.Add(Spaced(gameTile));

        // ── Settings cards ──
        _screenSyncSettingsPanel = new StackPanel();
        BuildScreenSyncSettings(_screenSyncSettingsPanel, (status, active) => _screenSyncTileStatusUpdater?.Invoke(status, active));
        stack.Children.Add(_screenSyncSettingsPanel);
    }

    /// <summary>Pill-style single-select row (matches the DIRECTION pills).</summary>
    private WrapPanel MakeScreenSyncPillRow(string[] labels, int activeIdx, Action<int> onSelect)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        var pills = new Border[labels.Length];
        int current = activeIdx;
        void Paint()
        {
            var accent = ThemeManager.Accent;
            for (int i = 0; i < pills.Length; i++)
            {
                bool active = i == current;
                pills[i].Background = active
                    ? new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B))
                    : FindBrush("InputBgBrush");
                if (pills[i].Child is TextBlock tb)
                    tb.Foreground = active ? new SolidColorBrush(accent) : FindBrush("TextSecBrush");
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 6, 0),
                MinWidth = 48,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0),
                Child = new TextBlock
                {
                    Text = labels[i], FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            };
            pill.MouseLeftButtonDown += (_, _) =>
            {
                if (current == idx) return;
                current = idx;
                Paint();
                onSelect(idx);
            };
            pills[i] = pill;
            row.Children.Add(pill);
        }
        Paint();
        // Lets a caller change the highlighted pill later (Tag = Action<int>)
        row.Tag = (Action<int>)(i => { current = i; Paint(); });
        return row;
    }

    /// <summary>Compact accent-aware on/off switch. Returns the switch + a visual-only state setter.</summary>
    private Border MakeScreenSyncSwitch(bool initial, Action<bool> onChanged, out Action<bool> setState, string? tooltip = null)
    {
        bool on = initial;
        var knob = new System.Windows.Shapes.Ellipse
        {
            Width = 14, Height = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var track = new Border
        {
            Width = 38, Height = 22,
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3),
            Cursor = Cursors.Hand,
            Child = knob,
            ToolTip = tooltip,
        };
        void Paint()
        {
            var a = ThemeManager.Accent;
            track.Background = on
                ? new SolidColorBrush(Color.FromArgb(0x55, a.R, a.G, a.B))
                : FindBrush("InputBgBrush");
            track.BorderBrush = on ? new SolidColorBrush(a) : FindBrush("InputBorderBrush");
            knob.Fill = on ? new SolidColorBrush(a) : FindBrush("TextDimBrush");
            knob.Margin = new Thickness(on ? 16 : 0, 0, 0, 0);
        }
        track.MouseLeftButtonDown += (_, _) =>
        {
            on = !on;
            Paint();
            onChanged(on);
        };
        setState = v => { on = v; Paint(); };
        Paint();
        return track;
    }

    private void BuildScreenSyncSettings(StackPanel stack, Action<string, bool> statusTileUpdater)
    {
        StopScreenSyncPreviewTimers();
        var cfg = _config!.Ambience.ScreenSync;
        var accent = ThemeManager.Accent;

        // Helper: labeled setting row (label + hint on the left, control on the right)
        Grid MakeSettingRow(string label, string? hint, FrameworkElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = FindBrush("TextPrimaryBrush") });
            if (hint != null)
                left.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Foreground = FindBrush("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(left, 0);
            g.Children.Add(left);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        // Helper: slider block (label + value on top, slider full width)
        StackPanel MakeSliderBlock(string label, string tooltip, StyledSlider slider, TextBlock valLabel)
        {
            var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 12), ToolTip = tooltip };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            valLabel.FontWeight = FontWeights.SemiBold;
            valLabel.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(valLabel, Dock.Right);
            head.Children.Add(valLabel);
            head.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = FindBrush("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
            outer.Children.Add(head);
            slider.HorizontalAlignment = HorizontalAlignment.Stretch;
            outer.Children.Add(slider);
            return outer;
        }

        // ══════════════════ SOURCE ══════════════════
        var sourceBody = new StackPanel();

        // Combo index = monitor index (Screen.AllScreens order); labels numbered like the other pickers
        var monitors = DisplayMonitorResolver.GetMonitors();
        var monitorCombo = new ComboBox { MinWidth = 180, MaxWidth = 280 };
        foreach (var monitor in monitors)
            monitorCombo.Items.Add(monitor.Label);
        monitorCombo.SelectedIndex = Math.Min(DisplayMonitorResolver.ResolveScreenSyncMonitorIndex(cfg), monitors.Count - 1);
        monitorCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            DisplayMonitorResolver.RememberScreenSyncMonitor(_config.Ambience.ScreenSync, monitorCombo.SelectedIndex);
            _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
            QueueSave();
        };
        var monitorRow = new StackPanel { Orientation = Orientation.Horizontal };
        monitorRow.Children.Add(monitorCombo);
        var identify = MonitorIdentifyOverlay.CreateButton();
        identify.Margin = new Thickness(6, 0, 0, 0);
        monitorRow.Children.Add(identify);
        sourceBody.Children.Add(MakeSettingRow("Monitor", "Screen to capture colors from", monitorRow));

        var fpsPills = MakeScreenSyncPillRow(new[] { "15", "30", "60" },
            cfg.TargetFps switch { 15 => 0, 60 => 2, _ => 1 }, idx =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.ScreenSync.TargetFps = idx switch { 0 => 15, 2 => 60, _ => 30 };
                _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
                QueueSave();
            });
        sourceBody.Children.Add(MakeSettingRow("Frame rate", "Capture updates per second", fpsPills));

        // ZoneCount = capture grid column count in DreamSyncController (ScreenCapture accepts 4/8/16)
        var zonePills = MakeScreenSyncPillRow(new[] { "4", "8", "16" },
            cfg.ZoneCount switch { 4 => 0, 16 => 2, _ => 1 }, idx =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.ScreenSync.ZoneCount = idx switch { 0 => 4, 2 => 16, _ => 8 };
                _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
                RebuildZonePreview(stack);
                QueueSave();
            });
        sourceBody.Children.Add(MakeSettingRow("Zones", "Sampling columns across the screen", zonePills));

        void SetCropMode(ScreenSyncCropMode mode)
        {
            if (_config == null) return;
            _config.Ambience.ScreenSync.CropMode = mode;
            _config.Ambience.ScreenSync.CropBlackBars = mode != ScreenSyncCropMode.Off; // older code paths
            _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
            QueueSave();
        }
        var cropPills = MakeScreenSyncPillRow(new[] { "Off", "Auto", "Always" }, (int)cfg.EffectiveCropMode, idx =>
        {
            if (_loading) return;
            SetCropMode((ScreenSyncCropMode)idx);
        });
        void setCropState(bool hasCrop)
        {
            if (cropPills.Tag is Action<int> paint)
                paint((int)(_config?.Ambience.ScreenSync.EffectiveCropMode ?? ScreenSyncCropMode.Off));
        }
        var cropHelp = UiKit.HelpTip(
            "Leaves the black (or grey) bars beside a video out of the light colors.\n\n"
            + "Off: always use the whole screen.\n"
            + "Auto: crop only while a browser or video player is fullscreen on this monitor, "
            + "like fullscreen YouTube on an ultrawide. Games and the desktop use the whole screen.\n"
            + "Always: always crop, using the lines on the preview below (or auto-detected bars).",
            "Crop bars");
        var cropControl = new StackPanel { Orientation = Orientation.Horizontal };
        cropHelp.Margin = new Thickness(0, 0, 10, 0);
        cropHelp.VerticalAlignment = VerticalAlignment.Center;
        cropControl.Children.Add(cropHelp);
        cropControl.Children.Add(cropPills);
        var cropRow = MakeSettingRow("Crop bars", "Leave video bars out of the colors", cropControl);
        cropRow.Margin = new Thickness(0);
        sourceBody.Children.Add(cropRow);

        var sourceCard = UiKit.Card(Color.FromRgb(0x42, 0xA5, 0xF5), MaterialIconKind.Monitor,
            "Source", "What gets captured and how often", null, sourceBody).Root;

        // ══════════════════ LOOK ══════════════════
        var lookBody = new StackPanel();

        var satSlider = new StyledSlider
        {
            Minimum = 50, Maximum = 300, Value = (int)(cfg.Saturation * 100),
            Height = 28, AccentColor = accent, ShowLabel = false,
        };
        var satLabel = new TextBlock { Text = $"{cfg.Saturation:F1}×", FontSize = 12,
            Foreground = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center };
        satSlider.ValueChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.ScreenSync.Saturation = (float)(satSlider.Value / 100.0);
            satLabel.Text = $"{satSlider.Value / 100.0:F1}×";
            _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
            QueueSave();
        };
        lookBody.Children.Add(MakeSliderBlock("Saturation", "Boost the color intensity of captured colors", satSlider, satLabel));

        var sensSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 20, Value = cfg.Sensitivity,
            Height = 28, AccentColor = accent, ShowLabel = false,
        };
        var sensLabel = new TextBlock { Text = $"{cfg.Sensitivity}", FontSize = 12,
            Foreground = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center };
        sensSlider.ValueChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.ScreenSync.Sensitivity = (int)sensSlider.Value;
            sensLabel.Text = $"{(int)sensSlider.Value}";
            _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
            QueueSave();
        };
        lookBody.Children.Add(MakeSliderBlock("Sensitivity (higher = more responsive)",
            "Higher values react faster to on-screen changes; lower values are smoother", sensSlider, sensLabel));

        if (_config!.Corsair.Enabled)
        {
            var cbs = new StyledSlider
            {
                Minimum = 1, Maximum = 100, Value = Math.Min(_config.Corsair.LightBrightness, 100),
                Height = 28, AccentColor = accent, ShowLabel = false,
            };
            var cbl = new TextBlock { Text = $"{_config.Corsair.LightBrightness}%", FontSize = 12,
                Foreground = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center };
            cbs.ValueChanged += (_, _) =>
            {
                if (_config == null) return;
                _config.Corsair.LightBrightness = (int)cbs.Value;
                cbl.Text = $"{(int)cbs.Value}%";
                QueueSave();
            };
            lookBody.Children.Add(MakeSliderBlock("iCUE brightness", "Brightness of Corsair iCUE devices", cbs, cbl));
        }
        if (lookBody.Children[lookBody.Children.Count - 1] is FrameworkElement lastLook)
            lastLook.Margin = new Thickness(0);

        var lookCard = UiKit.Card(Color.FromRgb(0xAB, 0x47, 0xBC), MaterialIconKind.PaletteOutline,
            "Look", "Color intensity and responsiveness", null, lookBody).Root;

        stack.Children.Add(UiKit.SectionHeader("SETTINGS"));
        stack.Children.Add(Spaced(sourceCard));
        stack.Children.Add(Spaced(lookCard));

        // ══════════════════ PREVIEW ══════════════════
        _screenEdgeControl = new Controls.ScreenEdgeControl
        {
            Height = 300,
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _screenEdgeControl.SetContentBounds(cfg.ContentBounds);
        _screenEdgeControl.ContentBoundsChanged += bounds =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.ScreenSync.ContentBounds = bounds;
            // CropBlackBars = true when auto-detecting OR when user has manual crop set
            bool hasCrop = bounds.AutoDetect || bounds.LeftPct > 0 || bounds.RightPct > 0 || bounds.TopPct > 0 || bounds.BottomPct > 0;
            // Moving the crop lines means "use these": Always. Clearing them turns cropping off.
            if (hasCrop || _config.Ambience.ScreenSync.EffectiveCropMode == ScreenSyncCropMode.Always)
                SetCropMode(hasCrop ? ScreenSyncCropMode.Always : ScreenSyncCropMode.Off);
            setCropState(hasCrop);
            _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
            QueueSave();
        };
        if (_dreamSync != null)
        {
            if (_screenSyncZoneGridHandler != null)
                _dreamSync.OnZoneGrid -= _screenSyncZoneGridHandler;

            _screenSyncZoneGridHandler = (grid2, cols, rows) =>
            {
                Dispatcher.BeginInvoke(() => _screenEdgeControl?.UpdateZoneColors(grid2, cols, rows));
            };
            _dreamSync.OnZoneGrid += _screenSyncZoneGridHandler;
        }

        _dreamStatusLabel = new TextBlock
        {
            Text = _dreamSync?.Status ?? "Stopped",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextSecBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        };
        var previewBody = new StackPanel();
        previewBody.Children.Add(_screenEdgeControl);
        previewBody.Children.Add(_dreamStatusLabel);
        stack.Children.Add(UiKit.Card(Color.FromRgb(0x26, 0xC6, 0xDA), MaterialIconKind.EyeOutline,
            "Preview", "Live capture zones — drag the crop lines to set content boundaries", null, previewBody).Root);

        // Status update timer — updates status label and the SCREEN SYNC tile badge.
        // When sync isn't running the preview timer owns the status label
        // (sets it to "Preview"), so only write _dreamSync.Status here when
        // sync is actually running, otherwise the two timers fight.
        _screenSyncStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _screenSyncStatusTimer.Tick += (_, _) =>
        {
            if (!this.IsVisible) return;
            if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
            if (_dreamStatusLabel != null && _dreamSync != null && _dreamSync.IsRunning)
                _dreamStatusLabel.Text = _dreamSync.Status;
            bool active = _config?.Ambience.ScreenSync.Enabled == true;
            statusTileUpdater(active ? "ACTIVE" : "STANDBY", active);
        };
        _screenSyncStatusTimer.Start();

        // Preview capture timer — low-FPS screen capture when sync isn't actively running.
        // IsVisible walks the ancestor chain, so the GDI capture stops the moment the
        // Room page (or this tab) isn't shown. Timers are also stopped on tab switch.
        _screenSyncPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; // ~5 FPS
        _screenSyncPreviewTimer.Tick += (_, _) =>
        {
            if (_dreamSync == null || _dreamSync.IsRunning) return;
            if (!this.IsVisible) return;
            if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
            if (_screenSyncSettingsPanel == null || !_screenSyncSettingsPanel.IsVisible) return;

            try
            {
                var grid = _dreamSync.CapturePreviewGrid();
                if (grid != null)
                {
                    int cols = grid.GetLength(1);
                    int rows = grid.GetLength(0);
                    _screenEdgeControl?.UpdateZoneColors(grid, cols, rows);
                    if (_dreamStatusLabel != null)
                        _dreamStatusLabel.Text = "Preview";
                }
            }
            catch { /* preview is best-effort */ }
        };
        _screenSyncPreviewTimer.Start();

        // Settings can be (re)built while the window is hidden in tray —
        // immediately re-apply the quiesce state so the fresh timers don't run.
        UpdateScreenSyncTimersForWindowState();

        // ══════════════════ DEVICES ══════════════════
        var devList = UiKit.ListContainer(out var devBody);
        devList.BorderThickness = new Thickness(0); // inside a card: fill only
        bool hasMonitor = _config.RoomLayout.Monitor != null;
        int devRows = 0;
        foreach (var goveeDevice in _config.Ambience.GoveeDevices)
        {
            if (string.IsNullOrWhiteSpace(goveeDevice.Ip)) continue;

            int segCount = AmbienceSync.GetSegmentCount(goveeDevice);
            var mapping = cfg.DeviceMappings.FirstOrDefault(m => m.DeviceIp == goveeDevice.Ip);
            if (mapping == null)
            {
                mapping = new ZoneDeviceMapping { DeviceIp = goveeDevice.Ip, Side = ZoneSide.Full };
                cfg.DeviceMappings.Add(mapping);
            }
            var capturedMapping = mapping;

            string segText = segCount > 0 && goveeDevice.UseSegmentProtocol ? $"{segCount} segments" : "Single color";
            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var rowBorder = UiKit.ListRow(
                UiKit.Icon(segCount > 1 ? MaterialIconKind.LedStripVariant : MaterialIconKind.LightbulbOutline, 16),
                !string.IsNullOrWhiteSpace(goveeDevice.Name) ? goveeDevice.Name : goveeDevice.Ip,
                segText, controls, null, out var subInfo);
            void UpdateSub() => subInfo.Text = capturedMapping.UseAutoSpatial && hasMonitor
                ? $"{segText} · edge auto from room layout" : segText;
            UpdateSub();


            var autoCaption = new TextBlock { Text = "Auto", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            autoCaption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            controls.Children.Add(autoCaption);

            var sideCombo = new ComboBox { Width = 130, Margin = new Thickness(12, 0, 8, 0), ToolTip = "Screen edge" };
            sideCombo.Items.Add("Full"); sideCombo.Items.Add("Left"); sideCombo.Items.Add("Right");
            sideCombo.Items.Add("Top"); sideCombo.Items.Add("Bottom");
            sideCombo.Items.Add("LeftVertical"); sideCombo.Items.Add("RightVertical");
            sideCombo.SelectedItem = mapping.Side.ToString();
            sideCombo.IsEnabled = !mapping.UseAutoSpatial;
            sideCombo.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                if (Enum.TryParse<ZoneSide>(sideCombo.SelectedItem?.ToString(), out var side))
                    capturedMapping.Side = side;
                _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
                QueueSave();
            };

            var autoSwitch = MakeScreenSyncSwitch(mapping.UseAutoSpatial, on =>
            {
                if (_loading || _config == null) return;
                capturedMapping.UseAutoSpatial = on;
                sideCombo.IsEnabled = !on;
                UpdateSub();
                _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
                QueueSave();
            }, out _, hasMonitor
                ? "Automatically determine screen edge from device position in room layout"
                : "Place a monitor in the room layout to enable spatial mapping");
            autoSwitch.VerticalAlignment = VerticalAlignment.Center;
            if (!hasMonitor) { autoSwitch.IsHitTestVisible = false; autoSwitch.Opacity = 0.4; }
            controls.Children.Add(autoSwitch);
            controls.Children.Add(sideCombo);

            var cropCombo = new ComboBox { Width = 120, ToolTip = "Crop mode" };
            cropCombo.Items.Add("Content"); cropCombo.Items.Add("Full Screen"); cropCombo.Items.Add("Ambient");
            cropCombo.SelectedIndex = mapping.CropMode switch
            {
                DeviceCropMode.FullScreen => 1,
                DeviceCropMode.Ambient => 2,
                _ => 0,
            };
            cropCombo.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                capturedMapping.CropMode = cropCombo.SelectedIndex switch
                {
                    1 => DeviceCropMode.FullScreen,
                    2 => DeviceCropMode.Ambient,
                    _ => DeviceCropMode.Content,
                };
                _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
                QueueSave();
            };
            controls.Children.Add(cropCombo);

            devBody.Children.Add(rowBorder);
            devRows++;
        }
        stack.Children.Add(UiKit.SectionHeader("DEVICES",
            devRows == 0 ? "" : devRows == 1 ? "1 light" : $"{devRows} lights"));
        if (devRows == 0)
        {
            stack.Children.Add(UiKit.EmptyState(MaterialIconKind.LightbulbGroupOutline, "No LAN Govee devices yet",
                "Add devices in the DEVICES tab to map them to screen edges."));
        }
        else
        {
            stack.Children.Add(UiKit.Card(Color.FromRgb(0x69, 0xF0, 0xAE), MaterialIconKind.BorderOutside,
                "Edge mapping", "Which part of the screen each light follows", null, devList).Root);
        }
    }

    private void RebuildZonePreview(StackPanel stack)
    {
        _dreamZoneSwatches.Clear();
        // Find and replace the zone preview wrap
        for (int i = 0; i < stack.Children.Count; i++)
        {
            if (stack.Children[i] is WrapPanel wp && wp.Tag as string == "zonePreview")
            {
                wp.Children.Clear();
                int zoneCount = _config?.Ambience.ScreenSync.ZoneCount ?? 8;
                for (int z = 0; z < zoneCount; z++)
                {
                    var swatch = new Border
                    {
                        Width = 28, Height = 28,
                        CornerRadius = new CornerRadius(4),
                        Margin = new Thickness(0, 0, 4, 4),
                        ToolTip = $"Zone {z + 1}",
                    };
                    swatch.SetResourceReference(Border.BackgroundProperty, "CardBorderBrush");
                    _dreamZoneSwatches.Add(swatch);
                    wp.Children.Add(swatch);
                }
                break;
            }
        }
    }

    private void UpdateDreamZonePreview((byte R, byte G, byte B)[] colors)
    {
        for (int i = 0; i < _dreamZoneSwatches.Count && i < colors.Length; i++)
            _dreamZoneSwatches[i].Background = new SolidColorBrush(
                Color.FromRgb(colors[i].R, colors[i].G, colors[i].B));
    }

    // ══════════════════════════════════════════════════════════════════
    // ██  CARD 2: DEVICES
    // ══════════════════════════════════════════════════════════════════

    private Border BuildDevicesCard()
    {
        var card = new Border
        {
            Style = FindStyle("CardPanel") as Style,
            Margin = new Thickness(0, 0, 0, 12),
        };
        var stack = new StackPanel();
        card.Child = stack;

        // ── Header ──
        var (headerBar, headerLabel) = MakeSectionHeader("DEVICES");
        stack.Children.Add(WrapHeader(headerBar, headerLabel));

        bool hasAnyDevice = false;

        // ── Govee devices ──
        var goveeDevices = _cloudDevices.Count > 0 ? _cloudDevices : null;
        var lanDevices = _config!.Ambience.GoveeDevices;

        if (goveeDevices != null)
        {
            foreach (var device in goveeDevices)
            {
                string? ip = FindLanIp(device);
                if (ip == null)
                {
                    var lan = lanDevices.FirstOrDefault(d =>
                        d.Name == device.DeviceName || d.DeviceId == device.Device);
                    ip = lan?.Ip;
                }
                stack.Children.Add(BuildGoveeDeviceRow(device, ip));
                hasAnyDevice = true;
            }
        }
        else if (lanDevices.Count > 0)
        {
            foreach (var lan in lanDevices)
            {
                if (string.IsNullOrWhiteSpace(lan.Ip)) continue;
                var deviceInfo = new GoveeDeviceInfo
                {
                    Device = lan.DeviceId,
                    Sku = lan.Sku,
                    DeviceName = lan.Name,
                    Capabilities = new List<string>(),
                };
                stack.Children.Add(BuildGoveeDeviceRow(deviceInfo, lan.Ip));
                hasAnyDevice = true;
            }
        }

        // ── Corsair devices ──
        if (_config.Corsair.Enabled && _corsairSync != null)
        {
            if (hasAnyDevice)
                stack.Children.Add(MakeSeparator());

            _corsairDeviceRows = new StackPanel();

            if (_corsairSync.IsAvailable && _corsairSync.Devices.Count > 0)
            {
                foreach (var dev in _corsairSync.Devices)
                    _corsairDeviceRows.Children.Add(BuildCorsairDeviceRow(dev));
                hasAnyDevice = true;
            }
            else
            {
                // Trigger async device discovery
                _ = RefreshCorsairDevices();

                _corsairDeviceRows.Children.Add(new TextBlock
                {
                    Text = _corsairSync.IsAvailable ? "Discovering devices..." : "Connecting to iCUE...",
                    FontSize = 11,
                    Foreground = FindBrush("TextSecBrush"),
                    Margin = new Thickness(0, 4, 0, 4),
                });
            }

            stack.Children.Add(_corsairDeviceRows);
        }

        if (!hasAnyDevice && !_config.Corsair.Enabled)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "No devices found — configure Govee or Corsair in Settings.",
                FontSize = 11,
                Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 4, 0, 8),
            });
        }

        return card;
    }

    private Border BuildGoveeDeviceRow(GoveeDeviceInfo device, string? overrideIp)
    {
        var row = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = FindBrush("CardBorderBrush"),
            Padding = new Thickness(0, 8, 0, 8),
        };

        var content = new StackPanel { Orientation = Orientation.Horizontal };

        // Device name
        var deviceLabel = !string.IsNullOrWhiteSpace(device.DeviceName) ? device.DeviceName
            : !string.IsNullOrEmpty(device.Sku) ? AmbienceSync.GetProductName(device.Sku)
            : "Govee Device";

        content.Children.Add(new TextBlock
        {
            Text = deviceLabel,
            FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Width = 160,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 12, 0),
        });

        string? lanIp = overrideIp ?? FindLanIp(device);
        var devConfig = EnsureGoveeDeviceConfig(device, lanIp);

        // Power toggle
        var onOffCheck = new CheckBox
        {
            Content = "On",
            Foreground = FindBrush("TextPrimaryBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        onOffCheck.Checked += async (_, _) =>
        {
            if (_loading) return;
            if (devConfig != null) { devConfig.PoweredOn = true; _onSave?.Invoke(_config!); }
            await SendGoveePowerCommandAsync(devConfig, true);
        };
        onOffCheck.Unchecked += async (_, _) =>
        {
            if (_loading) return;
            if (devConfig != null) { devConfig.PoweredOn = false; _onSave?.Invoke(_config!); }
            await SendGoveePowerCommandAsync(devConfig, false);
        };
        content.Children.Add(onOffCheck);

        var ampUpSyncCheck = new CheckBox
        {
            Content = "Sync",
            IsChecked = devConfig.SyncWithAmpUp,
            IsEnabled = true,
            Foreground = FindBrush("TextPrimaryBrush"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            ToolTip = "When off, AmpUp won't push room effects or screen sync to this device.",
        };
        ampUpSyncCheck.Checked += (_, _) =>
        {
            if (_loading) return;
            devConfig.SyncWithAmpUp = true;
            _onSave?.Invoke(_config!);
        };
        ampUpSyncCheck.Unchecked += (_, _) =>
        {
            if (_loading) return;
            devConfig.SyncWithAmpUp = false;
            _onSave?.Invoke(_config!);
        };
        content.Children.Add(ampUpSyncCheck);

        // Brightness slider
        var brightnessSlider = new StyledSlider
        {
            Minimum = 0, Maximum = 100, Value = Math.Clamp(devConfig.BrightnessScale, 0, 100),
            Width = 140, Height = 35,
            Suffix = "%",
            AccentColor = ThemeManager.Accent,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var brightnessDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        brightnessDebounce.Tick += async (_, _) =>
        {
            brightnessDebounce.Stop();
            int pct = (int)brightnessSlider.Value;
            devConfig.BrightnessScale = pct;
            _onSave?.Invoke(_config!);

            if (lanIp != null)
            {
                bool segmentSynced = AmbienceSync.GetSegmentCount(devConfig) > 0
                    && devConfig.UseSegmentProtocol
                    && devConfig.SyncWithAmpUp;
                if (!segmentSynced)
                {
                    AmbienceSync.PauseSync(lanIp, 2);
                    await AmbienceSync.SendBrightnessAsync(lanIp, pct);
                }
                else
                {
                    AmbienceSync.ResumeSync(lanIp);
                }
            }
            else if (_cloudApi != null)
                await SafeCloudCall(() => _cloudApi.ControlDeviceAsync(
                    device.Device, device.Sku, GoveeCloudApi.SetBrightness(pct)));
        };
        brightnessSlider.ValueChanged += (_, _) =>
        {
            brightnessDebounce.Stop();
            brightnessDebounce.Start();
        };
        content.Children.Add(brightnessSlider);

        // White balance (Screen Sync): trim R/G/B so whites look white and devices match.
        if (devConfig != null)
        {
            var wbCfg = devConfig;
            content.Children.Add(new TextBlock
            {
                Text = "WB", FontSize = 10, Foreground = FindBrush("TextDimBrush"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0),
                ToolTip = "White balance for Screen Sync — lower a channel if whites look tinted on this light.",
            });
            StyledSlider MakeWb(System.Windows.Media.Color col, int value, Action<int> set)
            {
                var sl = new StyledSlider
                {
                    Minimum = 50, Maximum = 100, Value = Math.Clamp(value, 50, 100),
                    Width = 78, Height = 35, Suffix = "%", AccentColor = col,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var deb = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                deb.Tick += (_, _) => { deb.Stop(); set((int)sl.Value); _onSave?.Invoke(_config!); };
                sl.ValueChanged += (_, _) => { if (_loading) return; deb.Stop(); deb.Start(); };
                return sl;
            }
            content.Children.Add(MakeWb(System.Windows.Media.Color.FromRgb(0xFF, 0x52, 0x52), wbCfg.WhiteBalanceR, v => wbCfg.WhiteBalanceR = v));
            content.Children.Add(MakeWb(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76), wbCfg.WhiteBalanceG, v => wbCfg.WhiteBalanceG = v));
            content.Children.Add(MakeWb(System.Windows.Media.Color.FromRgb(0x44, 0x8A, 0xFF), wbCfg.WhiteBalanceB, v => wbCfg.WhiteBalanceB = v));
        }

        // Store references for live knob updates
        if (lanIp != null)
            _deviceControls[lanIp] = (onOffCheck, brightnessSlider);
        if (devConfig != null && !string.IsNullOrWhiteSpace(devConfig.Ip))
            _deviceControls[devConfig.Ip] = (onOffCheck, brightnessSlider);

        // Query actual device state
        if (lanIp != null)
            _ = QueryDeviceStateAsync(lanIp, onOffCheck, brightnessSlider);

        row.Child = content;
        return row;
    }

    private GoveeDeviceConfig EnsureGoveeDeviceConfig(GoveeDeviceInfo device, string? overrideIp = null)
    {
        if (_config == null)
            return new GoveeDeviceConfig();

        var existing = FindGoveeDeviceConfig(device, overrideIp);
        if (existing != null)
            return existing;

        var created = new GoveeDeviceConfig
        {
            Ip = overrideIp ?? FindLanIp(device) ?? "",
            Name = !string.IsNullOrWhiteSpace(device.DeviceName)
                ? device.DeviceName
                : (!string.IsNullOrWhiteSpace(device.Sku) ? AmbienceSync.GetProductName(device.Sku) : "Govee Device"),
            Sku = device.Sku ?? "",
            DeviceId = device.Device ?? "",
            SyncMode = "off",
            SyncWithAmpUp = true,
            PoweredOn = true,
        };

        _config.Ambience.GoveeDevices.Add(created);
        _onSave?.Invoke(_config);
        return created;
    }

    private Border BuildCorsairDeviceRow(CorsairDevice dev)
    {
        var row = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = FindBrush("CardBorderBrush"),
            Padding = new Thickness(0, 8, 0, 8),
        };

        var content = new StackPanel { Orientation = Orientation.Horizontal };

        // Device name
        content.Children.Add(new TextBlock
        {
            Text = dev.Name,
            FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD3, 0x00)), // Corsair yellow
            VerticalAlignment = VerticalAlignment.Center,
            Width = 160,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 12, 0),
        });

        // Type badge
        content.Children.Add(new TextBlock
        {
            Text = dev.Type.Replace("_", " "),
            FontSize = 10,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        });

        // LED count
        content.Children.Add(new TextBlock
        {
            Text = $"{dev.LedCount} LEDs",
            FontSize = 10,
            Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        row.Child = content;
        return row;
    }

    private async Task RefreshCorsairDevices()
    {
        if (_corsairSync == null || _corsairDeviceRows == null) return;

        await Task.Delay(800); // give Start() a moment to finish
        var devices = await _corsairSync.GetDevicesAsync();

        _ = Dispatcher.BeginInvoke(() =>
        {
            _corsairDeviceRows.Children.Clear();

            if (devices.Count > 0)
            {
                foreach (var dev in devices)
                    _corsairDeviceRows.Children.Add(BuildCorsairDeviceRow(dev));
            }
            else
            {
                _corsairDeviceRows.Children.Add(new TextBlock
                {
                    Text = _corsairSync.IsAvailable
                        ? "No devices found — check iCUE"
                        : "iCUE not detected — make sure it's running with SDK enabled",
                    FontSize = 11,
                    Foreground = FindBrush("TextSecBrush"),
                    Margin = new Thickness(0, 4, 0, 4),
                });
            }

            UpdateTopBarStatus();
        });
    }

    // ── Corsair Music Reactive ─────────────────────────────────────

    private void StartCorsairMusicSync()
    {
        if (_corsairMusicTimer != null) return;

        // Ensure AudioAnalyzer is running
        App.AudioAnalyzer?.Start();

        _corsairMusicTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _corsairMusicTimer.Tick += (_, _) =>
        {
            var bands = App.AudioAnalyzer?.SmoothedBands;
            if (bands == null || _corsairSync == null) return;
            // Respect Corsair.Enabled — group/iCUE toggle flips it off and we
            // must not repaint through the music-reactive path.
            if (_config == null || !_config.Corsair.Enabled || !_corsairSync.IsAvailable) return;

            // Map 5 frequency bands to RGB color
            float bass = bands[0] + bands[1];     // sub-bass + bass → warm/red
            float mid = bands[2];                  // low-mid → green
            float treble = bands[3] + bands[4];    // high-mid + treble → cool/blue

            byte r = (byte)Math.Min(bass * 400, 255);
            byte g = (byte)Math.Min(mid * 400, 255);
            byte b = (byte)Math.Min(treble * 400, 255);

            // Apply Corsair brightness scale
            if (_config != null)
            {
                float boost = _config.Corsair.LightBrightness / 100f;
                r = (byte)Math.Min(r * boost, 255);
                g = (byte)Math.Min(g * boost, 255);
                b = (byte)Math.Min(b * boost, 255);
            }

            _ = _corsairSync.SetStaticColorAllAsync(r, g, b);
        };
        _corsairMusicTimer.Start();
        Logger.Log("Corsair music sync started");
    }

    private void StopCorsairMusicSync()
    {
        if (_corsairMusicTimer == null) return;
        _corsairMusicTimer.Stop();
        _corsairMusicTimer = null;
    }

    // ══════════════════════════════════════════════════════════════════
    // ██  CARD 3: SCENES & COLORS (Govee Cloud only)
    // ══════════════════════════════════════════════════════════════════

    private ComboBox? _sceneDevicePicker;
    private StackPanel? _sceneContent;
    private int _sceneTabIndex = 2; // 0=Govee, 1=Corsair, 2=Global (default to Global)

    private Border BuildScenesCard()
    {
        var card = new Border
        {
            Style = FindStyle("CardPanel") as Style,
            Margin = new Thickness(0, 0, 0, 12),
        };
        var stack = new StackPanel();
        card.Child = stack;

        // ── Header ──
        var (headerBar, headerLabel) = MakeSectionHeader("SCENES & COLORS");
        stack.Children.Add(WrapHeader(headerBar, headerLabel));

        // ── Segmented selector: Govee | Corsair | Global ──
        var segmented = new Controls.SegmentedControl
        {
            Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        segmented.AddSegment("Govee", "govee");
        segmented.AddSegment("Corsair", "corsair");
        segmented.AddSegment("Global", "global");
        segmented.SelectedIndex = _sceneTabIndex;
        stack.Children.Add(segmented);

        // ── Tab content ──
        _sceneContent = new StackPanel();
        stack.Children.Add(_sceneContent);

        segmented.SelectionChanged += (_, _) =>
        {
            _sceneTabIndex = segmented.SelectedIndex;
            RefreshSceneContent();
        };

        RefreshSceneContent();

        return card;
    }

    private void RefreshSceneContent()
    {
        if (_sceneContent == null) return;
        _sceneContent.Children.Clear();

        switch (_sceneTabIndex)
        {
            case 0: BuildGoveeTab(); break;
            case 1: BuildCorsairTab(); break;
            case 2: BuildGlobalTab(); break;
        }
    }

    private void BuildGoveeTab()
    {
        if (_sceneContent == null || _cloudApi == null) return;

        // Device picker
        var pickerRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        pickerRow.Children.Add(MakeSubLabel("DEVICE"));
        _sceneDevicePicker = new ComboBox { Width = 240 };
        foreach (var dev in _cloudDevices)
        {
            var name = !string.IsNullOrWhiteSpace(dev.DeviceName) ? dev.DeviceName : dev.Sku;
            _sceneDevicePicker.Items.Add(name);
        }
        if (_cloudDevices.Count > 0) _sceneDevicePicker.SelectedIndex = 0;
        _sceneDevicePicker.SelectionChanged += (_, _) =>
        {
            // Rebuild just the Govee content below the picker
            while (_sceneContent!.Children.Count > 1)
                _sceneContent.Children.RemoveAt(1);
            int idx = _sceneDevicePicker.SelectedIndex;
            if (idx >= 0 && idx < _cloudDevices.Count)
                BuildGoveeDeviceContent(_cloudDevices[idx]);
        };
        _sceneContent.Children.Add(pickerRow);

        if (_cloudDevices.Count > 0)
            BuildGoveeDeviceContent(_cloudDevices[0]);

        if (_cloudDevices.Count == 0)
        {
            _sceneContent.Children.Add(new TextBlock
            {
                Text = "No Govee Cloud devices — enable Cloud API in Settings.",
                FontSize = 11, Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 8, 0, 0),
            });
        }
    }

    private void BuildGoveeDeviceContent(GoveeDeviceInfo device)
    {
        if (_sceneContent == null) return;
        string? lanIp = FindLanIp(device);

        var colorsContainer = new StackPanel();
        _sceneContent.Children.Add(colorsContainer);
        BuildColorsSection(device, colorsContainer, lanIp, null);

        bool hasMusic = device.Capabilities?.Contains("devices.capabilities.music_setting") == true;
        if (hasMusic)
        {
            _sceneContent.Children.Add(MakeSeparator());
            var (musBar, musLabel) = MakeSectionHeader("MUSIC REACTIVE");
            _sceneContent.Children.Add(WrapHeader(musBar, musLabel));
            BuildMusicSection(device, _sceneContent);
        }
    }

    private void ApplyCorsairStaticColor(Color color, bool persistColor)
    {
        if (_config == null) return;

        if (persistColor)
        {
            _config.Corsair.StaticColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            QueueSave();
        }

        if (_corsairSync?.IsAvailable != true || !_config.Corsair.Enabled)
            return;

        float brightness = Math.Clamp(_config.Corsair.LightBrightness, 0, 200) / 100f;
        byte r = (byte)Math.Clamp((int)Math.Round(color.R * brightness), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(color.G * brightness), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(color.B * brightness), 0, 255);
        _ = _corsairSync.SetStaticColorAllAsync(r, g, b);
    }

    private Color GetSavedCorsairStaticColor()
    {
        try { return (Color)ColorConverter.ConvertFromString(_config?.Corsair.StaticColor ?? "#00E676"); }
        catch { return Color.FromRgb(0, 230, 118); }
    }

    private void BuildCorsairTab()
    {
        if (_sceneContent == null) return;

        if (_corsairSync == null || !(_config?.Corsair.Enabled ?? false))
        {
            _sceneContent.Children.Add(new TextBlock
            {
                Text = "Corsair iCUE is not enabled — enable it in Settings.",
                FontSize = 11, Foreground = FindBrush("TextSecBrush"),
                Margin = new Thickness(0, 8, 0, 0),
            });
            return;
        }

        // Corsair-specific description
        _sceneContent.Children.Add(new TextBlock
        {
            Text = "Corsair iCUE receives colors directly from Amp Up. Choose a mode below.",
            Style = FindStyle("SecondaryText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });

        // Mode options as tiles
        var modeWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var corsairYellow = Color.FromRgb(0xFF, 0xD3, 0x00);

        var modes = new (string label, string mode, string desc)[]
        {
            ("Sync to AmpUp", "vu_reactive", "Mirror AmpUp knob LED effects"),
            ("Static Color", "static", "Set a single color for all LEDs"),
            ("Off", "off", "No colors sent to Corsair"),
        };

        foreach (var (label, mode, desc) in modes)
        {
            bool isActive = _config!.Corsair.LightSyncMode == mode;
            var tile = new Border
            {
                Width = 140, Height = 60,
                CornerRadius = new CornerRadius(8),
                Background = isActive
                    ? new SolidColorBrush(Color.FromArgb(0x30, corsairYellow.R, corsairYellow.G, corsairYellow.B))
                    : FindBrush("CardInsetBrush"),
                BorderBrush = isActive
                    ? new SolidColorBrush(corsairYellow)
                    : FindBrush("CardBorderBrush"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                ToolTip = desc,
                Padding = new Thickness(10, 8, 10, 8),
            };

            var tileStack = new StackPanel();
            tileStack.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = isActive
                    ? new SolidColorBrush(corsairYellow)
                    : FindBrush("TextPrimaryBrush"),
            });
            tileStack.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 9,
                Foreground = FindBrush("TextSecBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
            tile.Child = tileStack;

            var capturedMode = mode;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (_config == null) return;
                _config.Corsair.LightSyncMode = capturedMode;
                if (capturedMode == "static")
                    ApplyCorsairStaticColor(GetSavedCorsairStaticColor(), persistColor: false);
                QueueSave();
                RefreshSceneContent(); // rebuild to update active state
            };

            modeWrap.Children.Add(tile);
        }
        _sceneContent.Children.Add(modeWrap);

        // Static color picker (only when in static mode)
        if (_config!.Corsair.LightSyncMode == "static")
        {
            _sceneContent.Children.Add(MakeSubLabel("CORSAIR COLOR"));
            var colorWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };

            var quickColors = new (string name, byte r, byte g, byte b)[]
            {
                ("White", 255, 255, 255), ("Red", 255, 30, 30), ("Orange", 255, 120, 0),
                ("Gold", 255, 200, 0), ("Green", 0, 230, 118), ("Cyan", 0, 220, 240),
                ("Blue", 40, 80, 255), ("Purple", 140, 60, 255), ("Pink", 255, 50, 150),
            };

            foreach (var (name, r, g, b) in quickColors)
            {
                var color = Color.FromRgb(r, g, b);
                var swatch = new Border
                {
                    Width = 32, Height = 32,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(color),
                    Margin = new Thickness(0, 0, 6, 6),
                    Cursor = Cursors.Hand,
                    ToolTip = name,
                };
                swatch.MouseLeftButtonUp += (_, _) =>
                {
                    ApplyCorsairStaticColor(color, persistColor: true);
                };
                colorWrap.Children.Add(swatch);
            }
            _sceneContent.Children.Add(colorWrap);
        }

        // Brightness
        var brightRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        brightRow.Children.Add(MakeSubLabel("BRIGHTNESS"));
        var brightSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100, Value = Math.Min(_config.Corsair.LightBrightness, 100),
            Width = 140, Height = 35,
            AccentColor = corsairYellow,
            ShowLabel = false,
        };
        var brightLabel = new TextBlock
        {
            Text = $"{_config.Corsair.LightBrightness}%",
            FontSize = 12, Foreground = FindBrush("TextSecBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        brightSlider.ValueChanged += (_, _) =>
        {
            if (_config == null) return;
            _config.Corsair.LightBrightness = (int)brightSlider.Value;
            brightLabel.Text = $"{(int)brightSlider.Value}%";
            if (_config.Corsair.LightSyncMode == "static")
                ApplyCorsairStaticColor(GetSavedCorsairStaticColor(), persistColor: false);
            QueueSave();
        };
        brightRow.Children.Add(brightSlider);
        brightRow.Children.Add(brightLabel);
        _sceneContent.Children.Add(brightRow);
    }

    // Color palettes (same as Lights tab)
    private static readonly (string Name, Color[] Colors)[] ColorPalettes = new[]
    {
        ("Fire",      new[] { Color.FromRgb(0x1A, 0x00, 0x00), Color.FromRgb(0x6B, 0x08, 0x00), Color.FromRgb(0xCC, 0x22, 0x00), Color.FromRgb(0xFF, 0x5E, 0x00), Color.FromRgb(0xFF, 0x9E, 0x00), Color.FromRgb(0xFF, 0xCC, 0x22), Color.FromRgb(0xFF, 0xE0, 0x66) }),
        ("Ocean",     new[] { Color.FromRgb(0x00, 0x0C, 0x1A), Color.FromRgb(0x00, 0x2E, 0x5C), Color.FromRgb(0x00, 0x6E, 0xAA), Color.FromRgb(0x00, 0xAA, 0xCC), Color.FromRgb(0x00, 0xDD, 0xEE), Color.FromRgb(0x66, 0xEE, 0xFF), Color.FromRgb(0xBB, 0xF5, 0xFF) }),
        ("Sunset",    new[] { Color.FromRgb(0xAA, 0x00, 0x44), Color.FromRgb(0xFF, 0x17, 0x44), Color.FromRgb(0xFF, 0x6B, 0x35), Color.FromRgb(0xFF, 0xAA, 0x00), Color.FromRgb(0xFF, 0xD7, 0x00), Color.FromRgb(0xCC, 0x44, 0xCC), Color.FromRgb(0x55, 0x00, 0x88) }),
        ("Neon",      new[] { Color.FromRgb(0xFF, 0x00, 0xDD), Color.FromRgb(0xBB, 0x00, 0xFF), Color.FromRgb(0x00, 0x44, 0xFF), Color.FromRgb(0x00, 0xFF, 0xCC), Color.FromRgb(0x00, 0xFF, 0x44), Color.FromRgb(0xFF, 0x00, 0x88) }),
        ("Arctic",    new[] { Color.FromRgb(0x00, 0x33, 0x66), Color.FromRgb(0x00, 0x6E, 0x99), Color.FromRgb(0x00, 0xAA, 0xCC), Color.FromRgb(0x66, 0xDD, 0xEE), Color.FromRgb(0xBB, 0xEE, 0xF5), Color.FromRgb(0xE8, 0xF8, 0xFF) }),
        ("Forest",    new[] { Color.FromRgb(0x00, 0x22, 0x00), Color.FromRgb(0x00, 0x44, 0x11), Color.FromRgb(0x00, 0x77, 0x22), Color.FromRgb(0x22, 0xAA, 0x44), Color.FromRgb(0x66, 0xCC, 0x55), Color.FromRgb(0xAA, 0xDD, 0x77), Color.FromRgb(0xDD, 0xEE, 0x88) }),
        ("Lava",      new[] { Color.FromRgb(0x11, 0x00, 0x00), Color.FromRgb(0x44, 0x00, 0x00), Color.FromRgb(0x88, 0x00, 0x00), Color.FromRgb(0xDD, 0x22, 0x00), Color.FromRgb(0xFF, 0x55, 0x00), Color.FromRgb(0xFF, 0x99, 0x00), Color.FromRgb(0xFF, 0xDD, 0x22) }),
        ("Galaxy",    new[] { Color.FromRgb(0x06, 0x00, 0x1A), Color.FromRgb(0x14, 0x00, 0x44), Color.FromRgb(0x44, 0x11, 0x88), Color.FromRgb(0x7C, 0x4D, 0xFF), Color.FromRgb(0xBB, 0x66, 0xDD), Color.FromRgb(0xFF, 0x77, 0xAA), Color.FromRgb(0xDD, 0x44, 0xEE) }),
        ("Aurora",    new[] { Color.FromRgb(0x00, 0xEE, 0x77), Color.FromRgb(0x00, 0xCC, 0x99), Color.FromRgb(0x00, 0x88, 0xDD), Color.FromRgb(0x55, 0x33, 0xFF), Color.FromRgb(0xAA, 0x00, 0xEE), Color.FromRgb(0x44, 0xDD, 0x88), Color.FromRgb(0x00, 0xFF, 0x66) }),
        ("Vaporwave", new[] { Color.FromRgb(0xFF, 0x00, 0x99), Color.FromRgb(0xEE, 0x66, 0xDD), Color.FromRgb(0xAA, 0x55, 0xFF), Color.FromRgb(0x22, 0xBB, 0xFF), Color.FromRgb(0x00, 0xEE, 0xCC), Color.FromRgb(0x44, 0xFF, 0xBB), Color.FromRgb(0xFF, 0x44, 0xAA) }),
        ("Cyberpunk", new[] { Color.FromRgb(0x0A, 0x00, 0x1A), Color.FromRgb(0x22, 0x00, 0x44), Color.FromRgb(0x66, 0x00, 0x88), Color.FromRgb(0xFF, 0x00, 0x66), Color.FromRgb(0xDD, 0x00, 0xCC), Color.FromRgb(0x00, 0x88, 0xFF), Color.FromRgb(0x00, 0xCC, 0xFF) }),
        ("Sakura",    new[] { Color.FromRgb(0xFF, 0xDD, 0xE8), Color.FromRgb(0xFF, 0xAA, 0xCC), Color.FromRgb(0xFF, 0x88, 0xAA), Color.FromRgb(0xFF, 0xCC, 0xDD), Color.FromRgb(0xFF, 0xEE, 0xEE), Color.FromRgb(0xCC, 0xEE, 0xBB), Color.FromRgb(0xAA, 0xDD, 0x99) }),
        ("Twilight",  new[] { Color.FromRgb(0x0D, 0x00, 0x22), Color.FromRgb(0x33, 0x00, 0x55), Color.FromRgb(0x77, 0x11, 0x77), Color.FromRgb(0xCC, 0x33, 0x66), Color.FromRgb(0xFF, 0x66, 0x44), Color.FromRgb(0xFF, 0xAA, 0x33), Color.FromRgb(0xFF, 0xDD, 0x77) }),
        ("Coral Reef",new[] { Color.FromRgb(0x00, 0x22, 0x44), Color.FromRgb(0x00, 0x66, 0x77), Color.FromRgb(0x00, 0xAA, 0x99), Color.FromRgb(0x33, 0xDD, 0xAA), Color.FromRgb(0xFF, 0x77, 0x66), Color.FromRgb(0xFF, 0xAA, 0x55), Color.FromRgb(0xFF, 0xDD, 0x88) }),
        ("Lavender",  new[] { Color.FromRgb(0x2A, 0x00, 0x55), Color.FromRgb(0x55, 0x22, 0x99), Color.FromRgb(0x88, 0x55, 0xCC), Color.FromRgb(0xBB, 0x88, 0xEE), Color.FromRgb(0xDD, 0xBB, 0xFF), Color.FromRgb(0xEE, 0xDD, 0xFF) }),
        ("Copper",    new[] { Color.FromRgb(0x1A, 0x0A, 0x00), Color.FromRgb(0x55, 0x22, 0x00), Color.FromRgb(0x99, 0x44, 0x00), Color.FromRgb(0xCC, 0x66, 0x11), Color.FromRgb(0xDD, 0x88, 0x33), Color.FromRgb(0xEE, 0xAA, 0x55), Color.FromRgb(0xFF, 0xCC, 0x88) }),
        ("Opaline",   new[] { Color.FromRgb(0x1F, 0x12, 0x35), Color.FromRgb(0x4B, 0x39, 0x89), Color.FromRgb(0x7A, 0x6F, 0xD7), Color.FromRgb(0x92, 0xE3, 0xE6), Color.FromRgb(0xB8, 0xF1, 0xD7), Color.FromRgb(0xF6, 0xB7, 0xE8), Color.FromRgb(0xF3, 0xF2, 0xFF) }),
        ("Voltage",   new[] { Color.FromRgb(0x05, 0x0A, 0x20), Color.FromRgb(0x00, 0x2A, 0x7A), Color.FromRgb(0x00, 0x6A, 0xFF), Color.FromRgb(0x00, 0xF5, 0xFF), Color.FromRgb(0x4A, 0xFF, 0xD9), Color.FromRgb(0x8A, 0xFF, 0x00), Color.FromRgb(0xF8, 0xFF, 0xD1) }),
        ("Ember Bloom", new[] { Color.FromRgb(0x18, 0x04, 0x00), Color.FromRgb(0x4B, 0x08, 0x00), Color.FromRgb(0x8A, 0x14, 0x00), Color.FromRgb(0xD9, 0x34, 0x00), Color.FromRgb(0xFF, 0x63, 0x00), Color.FromRgb(0xFF, 0xB1, 0x2A), Color.FromRgb(0xFF, 0xE6, 0x9A) }),
        ("Deep Sea",  new[] { Color.FromRgb(0x01, 0x06, 0x10), Color.FromRgb(0x00, 0x16, 0x2D), Color.FromRgb(0x00, 0x2D, 0x52), Color.FromRgb(0x00, 0x76, 0x8F), Color.FromRgb(0x00, 0xA5, 0xAF), Color.FromRgb(0x2E, 0xC4, 0xC7), Color.FromRgb(0xB7, 0xFF, 0xF4) }),
        ("Candy Pop", new[] { Color.FromRgb(0xFF, 0x3C, 0x8E), Color.FromRgb(0xFF, 0x5B, 0x77), Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0xFF, 0xD1, 0x3B), Color.FromRgb(0xB7, 0xF0, 0x48), Color.FromRgb(0x6A, 0xF0, 0x7D), Color.FromRgb(0x47, 0xB8, 0xFF) }),
        ("Midnight City", new[] { Color.FromRgb(0x06, 0x08, 0x16), Color.FromRgb(0x18, 0x12, 0x34), Color.FromRgb(0x32, 0x1B, 0x59), Color.FromRgb(0xA5, 0x23, 0xA7), Color.FromRgb(0xFF, 0x4A, 0xA3), Color.FromRgb(0x00, 0xC2, 0xFF), Color.FromRgb(0xF4, 0x63, 0x7B) }),
        ("Tropical Punch", new[] { Color.FromRgb(0x4A, 0x00, 0x5E), Color.FromRgb(0xA0, 0x11, 0x75), Color.FromRgb(0xFF, 0x4D, 0x6D), Color.FromRgb(0xFF, 0x8C, 0x42), Color.FromRgb(0xFF, 0xB8, 0x50), Color.FromRgb(0xFF, 0xD1, 0x66), Color.FromRgb(0x00, 0xD6, 0xB9) }),
        ("Northern Sky", new[] { Color.FromRgb(0x03, 0x0D, 0x1D), Color.FromRgb(0x00, 0x2C, 0x46), Color.FromRgb(0x00, 0x56, 0x7A), Color.FromRgb(0x00, 0xC9, 0x88), Color.FromRgb(0x35, 0xE1, 0xC3), Color.FromRgb(0x70, 0x6C, 0xFF), Color.FromRgb(0xD8, 0xF5, 0xFF) }),
        ("Rose Gold", new[] { Color.FromRgb(0x20, 0x0B, 0x12), Color.FromRgb(0x55, 0x1F, 0x33), Color.FromRgb(0x8F, 0x3B, 0x57), Color.FromRgb(0xD7, 0x86, 0x8A), Color.FromRgb(0xE8, 0xA0, 0x92), Color.FromRgb(0xF0, 0xB2, 0x91), Color.FromRgb(0xFF, 0xE8, 0xD0) }),
        ("Dream State", new[] { Color.FromRgb(0x12, 0x0E, 0x33), Color.FromRgb(0x2A, 0x1C, 0x61), Color.FromRgb(0x4A, 0x2D, 0x8C), Color.FromRgb(0x9A, 0x63, 0xFF), Color.FromRgb(0xD4, 0x7D, 0xF0), Color.FromRgb(0xFF, 0x8F, 0xD8), Color.FromRgb(0x8D, 0xF1, 0xFF) }),
        ("Ember",     new[] { Color.FromRgb(0x22, 0x00, 0x00), Color.FromRgb(0x44, 0x00, 0x00), Color.FromRgb(0x88, 0x11, 0x00), Color.FromRgb(0xBB, 0x22, 0x00), Color.FromRgb(0xDD, 0x44, 0x00), Color.FromRgb(0xFF, 0x55, 0x00), Color.FromRgb(0xFF, 0x33, 0x00) }),
        ("Rainbow",   new[] { Color.FromRgb(0xFF, 0x00, 0x00), Color.FromRgb(0xFF, 0x88, 0x00), Color.FromRgb(0xFF, 0xFF, 0x00), Color.FromRgb(0x00, 0xFF, 0x00), Color.FromRgb(0x00, 0x88, 0xFF), Color.FromRgb(0x88, 0x00, 0xFF), Color.FromRgb(0xFF, 0x00, 0x88) }),
        ("Inferno",   new[] { Color.FromRgb(0x00, 0x00, 0x04), Color.FromRgb(0x33, 0x00, 0x22), Color.FromRgb(0x77, 0x00, 0x44), Color.FromRgb(0xCC, 0x33, 0x00), Color.FromRgb(0xFF, 0x77, 0x00), Color.FromRgb(0xFF, 0xBB, 0x00), Color.FromRgb(0xFF, 0xEE, 0x55), Color.FromRgb(0xFF, 0xFF, 0xCC) }),
        ("Storm",     new[] { Color.FromRgb(0x0D, 0x0D, 0x1A), Color.FromRgb(0x22, 0x22, 0x44), Color.FromRgb(0x44, 0x44, 0x66), Color.FromRgb(0xBB, 0xBB, 0xEE), Color.FromRgb(0xEE, 0xEE, 0xFF), Color.FromRgb(0x33, 0x33, 0x55), Color.FromRgb(0x11, 0x11, 0x22) }),
    };

    private Color _roomColor1 = ThemeManager.Accent;
    private Color _roomColor2 = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private ColorPalette _roomPalette = BuiltInPalettes.Fire;
    private string? _roomActivePreset;
    private int _roomEffectSpeed = 50;
    private int _roomTemperatureKelvin = 3500;
    private Color[]? _paletteColors;
    private System.Windows.Threading.DispatcherTimer? _paletteCycleTimer;
    private int _paletteIndex;

    private void BuildGlobalTab()
    {
        if (_sceneContent == null) return;

        _sceneContent.Children.Add(new TextBlock
        {
            Text = "Shared controls that sync to all room devices (Govee + Corsair) simultaneously.",
            Style = FindStyle("SecondaryText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });

        // ── Effect Picker ──
        _sceneContent.Children.Add(MakeSubLabel("EFFECT"));
        var effectPicker = new Controls.EffectPickerControl(showGlobal: true)
        {
            Margin = new Thickness(0, 0, 0, 10),
            ToolTip = "Choose the room lighting effect — synced to Govee + Corsair",
        };
        if (_activePattern != null)
        {
            // Try to select the matching effect
            effectPicker.SelectedEffect = Enum.TryParse<LightEffect>(_activePattern, true, out var eff) ? eff : LightEffect.SingleColor;
        }
        effectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            var effect = effectPicker.SelectedEffect;
            string effectName = effect.ToString();

            if (effect == LightEffect.SingleColor)
            {
                // Static color — stop patterns, send current room color
                StopRoomPattern();
                SendRoomColor(_roomColor1.R, _roomColor1.G, _roomColor1.B);
            }
            else
            {
                // Start the pattern based on selected effect
                StartRoomPattern(effectName);
            }
        };
        _sceneContent.Children.Add(effectPicker);

        // ── Palette Editor ──
        _sceneContent.Children.Add(MakeSubLabel("COLORS"));
        var goveePaletteEditor = new PaletteEditorControl
        {
            Palette = _roomPalette,
            Margin = new Thickness(0, 4, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        goveePaletteEditor.PaletteChanged += palette =>
        {
            if (_loading) return;
            _roomPalette = palette;
            if (palette.Stops.Count >= 2)
            {
                var sorted = palette.Stops.OrderBy(s => s.Position).ToList();
                _roomColor1 = Color.FromRgb(sorted[0].R, sorted[0].G, sorted[0].B);
                _roomColor2 = Color.FromRgb(sorted[^1].R, sorted[^1].G, sorted[^1].B);
            }
            if (_activePattern != null && _activePattern != "__sync__")
                StartRoomPattern(_activePattern);
        };
        goveePaletteEditor.StopClicked += (stopIdx, currentColor) =>
        {
            var dialog = new ColorPickerDialog(currentColor) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => goveePaletteEditor.UpdateSelectedStopColor(c);
            dialog.ShowDialog();
            goveePaletteEditor.ClearSelection();
        };
        _sceneContent.Children.Add(goveePaletteEditor);

        // ── Speed slider ──
        _sceneContent.Children.Add(MakeSubLabel("SPEED"));
        var speedSlider = new StyledSlider
        {
            Minimum = 1, Maximum = 100, Value = 50,
            Width = 200, Height = 35,
            AccentColor = ThemeManager.Accent,
            ShowLabel = false,
            Margin = new Thickness(0, 0, 0, 12),
        };
        speedSlider.ValueChanged += (_, _) =>
        {
            // Update the headless RgbController's effect speed
            if (_roomRgb != null)
            {
                var gl = new GlobalLightConfig
                {
                    Enabled = true,
                    Effect = Enum.TryParse<LightEffect>(_activePattern, true, out var eff) ? eff : LightEffect.RainbowWave,
                    R = _roomColor1.R, G = _roomColor1.G, B = _roomColor1.B,
                    R2 = _roomColor2.R, G2 = _roomColor2.G, B2 = _roomColor2.B,
                    EffectSpeed = (int)speedSlider.Value,
                    PaletteName = _roomPalette.Name,
                };
                _roomRgb.UpdateGlobalConfig(gl);
            }
        };
        _sceneContent.Children.Add(speedSlider);

        // Sync to Amp Up toggle
        _sceneContent.Children.Add(MakeSeparator());
        var syncCheck = new CheckBox
        {
            Content = "Sync to Amp Up — mirror knob LED effects to all room devices",
            IsChecked = _config?.Ambience.LinkToLights == true,
            FontSize = 12,
            Foreground = FindBrush("TextPrimaryBrush"),
            Margin = new Thickness(0, 0, 0, 8),
        };
        syncCheck.Checked += (_, _) =>
        {
            if (_loading || _config == null) return;
            StopRoomPattern();
            _config.Ambience.LinkToLights = true;
            _config.Corsair.LightSyncMode = "vu_reactive";
            QueueSave();
        };
        syncCheck.Unchecked += (_, _) =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.LinkToLights = false;
            QueueSave();
        };
        _sceneContent.Children.Add(syncCheck);
    }

    // ── Room preset/color helpers ──────────────────────────────────

    private static FrameworkElement Spaced(FrameworkElement e)
    {
        e.Margin = new Thickness(e.Margin.Left, Math.Max(e.Margin.Top, 12), e.Margin.Right, e.Margin.Bottom);
        return e;
    }

    private Border BuildToggleTile(MaterialIconKind icon, string title, string subtitle, bool initialActive, Action<bool> onToggle, Color? iconColor = null)
        => BuildToggleTile(icon, title, subtitle, initialActive, onToggle, iconColor, null, out _);

    /// <summary>
    /// UiKit-style toggle card: coloured icon tile, title + muted subtitle, UiKit.Switch on the right.
    /// Clicking anywhere on the card toggles (same as the switch).
    /// </summary>
    private Border BuildToggleTile(MaterialIconKind icon, string title, string subtitle, bool initialActive, Action<bool> onToggle, Color? iconColor, string? extraStatus, out Action<string, bool>? extraStatusUpdater)
    {
        extraStatusUpdater = null;
        bool isActive = initialActive;
        var icoColor = iconColor ?? ThemeManager.Accent;

        var tile = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            MinWidth = 220,
        };

        var iconTile = UiKit.IconTile(icoColor, icon, 30);
        iconTile.Margin = new Thickness(0, 0, 10, 0);
        iconTile.VerticalAlignment = VerticalAlignment.Center;

        var titleText = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var subtitleText = new TextBlock { Text = subtitle, FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 270 };
        subtitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        leftStack.Children.Add(titleText);
        leftStack.Children.Add(subtitleText);

        if (extraStatus != null)
        {
            var extraRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            var eDot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            var eLbl = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
            extraRow.Children.Add(eDot);
            extraRow.Children.Add(eLbl);
            leftStack.Children.Add(extraRow);
            extraStatusUpdater = (s, active) =>
            {
                eLbl.Text = s;
                if (active)
                {
                    var a = ThemeManager.Accent;
                    eDot.Background = new SolidColorBrush(a);
                    eLbl.Foreground = new SolidColorBrush(a);
                }
                else
                {
                    eDot.SetResourceReference(Border.BackgroundProperty, "TextDimBrush");
                    eLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
                }
            };
            extraStatusUpdater(extraStatus, false);
        }

        void UpdateVisuals(bool hover = false)
        {
            var a = ThemeManager.Accent;
            // Fill only — active = accent-tinted fill, no outline.
            if (isActive)
                tile.Background = new SolidColorBrush(Color.FromArgb(hover ? (byte)0x2C : (byte)0x1F, a.R, a.G, a.B));
            else
                tile.SetResourceReference(Border.BackgroundProperty, hover ? "InputBgBrush" : "CardBgBrush");
        }

        Action<bool> setSwitch = _ => { };
        var sw = UiKit.Switch(isActive, on =>
        {
            isActive = on;
            UpdateVisuals(tile.IsMouseOver);
            onToggle(on);
        }, out setSwitch, title);
        sw.Margin = new Thickness(12, 0, 0, 0);

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(iconTile, 0);
        Grid.SetColumn(leftStack, 1);
        Grid.SetColumn(sw, 2);
        content.Children.Add(iconTile);
        content.Children.Add(leftStack);
        content.Children.Add(sw);
        tile.Child = content;
        UpdateVisuals();

        tile.MouseLeftButtonDown += (_, _) =>
        {
            isActive = !isActive;
            setSwitch(isActive);
            UpdateVisuals(true);
            onToggle(isActive);
        };
        tile.MouseEnter += (_, _) => UpdateVisuals(true);
        tile.MouseLeave += (_, _) => UpdateVisuals(false);

        return tile;
    }

    private Border BuildStatusTile(string status, bool isActive, out Action<string, bool> updater)
    {
        var tile = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 8),
            MinWidth = 110,
        };
        tile.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        var titleText = new TextBlock
        {
            Text = "STATUS", FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
            Margin = new Thickness(0, 0, 0, 3),
        };
        var dot = new Border
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        var statusText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
        statusRow.Children.Add(dot);
        statusRow.Children.Add(statusText);
        var inner = new StackPanel();
        inner.Children.Add(titleText);
        inner.Children.Add(statusRow);
        tile.Child = inner;

        updater = (s, active) =>
        {
            var c = active ? ThemeManager.Accent : Color.FromRgb(0x66, 0x66, 0x66);
            dot.Background = new SolidColorBrush(c);
            statusText.Text = s;
            statusText.Foreground = new SolidColorBrush(active ? ThemeManager.Accent : Color.FromRgb(0x88, 0x88, 0x88));
        };
        updater(status, isActive);
        return tile;
    }

    private Border BuildSyncToGlobalTile(bool isActive, Action<bool> onToggle)
    {
        var accent = Color.FromRgb(0x69, 0xF0, 0xAE);
        var tile = new Border
        {
            Width = 82, Height = 58,
            CornerRadius = new CornerRadius(6),
            Background = isActive
                ? new SolidColorBrush(Color.FromArgb(0x30, accent.R, accent.G, accent.B))
                : FindBrush("CardInsetBrush"),
            BorderBrush = isActive
                ? new SolidColorBrush(accent)
                : FindBrush("CardBorderBrush"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 12),
            Cursor = Cursors.Hand,
            ToolTip = isActive
                ? "Following Global effects — click to control independently"
                : "Click to sync with Global tab effects",
        };
        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(new Material.Icons.WPF.MaterialIcon
        {
            Kind = MaterialIconKind.LinkVariant, Width = 20, Height = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = isActive ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
        });
        content.Children.Add(new TextBlock
        {
            Text = "Global", FontSize = 9,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = isActive
                ? new SolidColorBrush(accent)
                : new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            Margin = new Thickness(0, 2, 0, 0),
        });
        tile.Child = content;

        tile.MouseEnter += (_, _) =>
        {
            if (!isActive)
            {
                tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, accent.R, accent.G, accent.B));
            }
        };
        tile.MouseLeave += (_, _) =>
        {
            if (!isActive)
            {
                tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
                tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            }
        };
        tile.MouseLeftButtonUp += (_, _) =>
        {
            onToggle(!isActive);
            RebuildRoomTabContent(); // rebuild to update tile state
        };

        return tile;
    }

    private Border MakePresetTile(string name, Brush tileBg, Color[] colors, WrapPanel wrap)
    {
        var tileContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var gradientBorder = new Border
        {
            Width = 46, Height = 24,
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Background = tileBg,
        };
        tileContent.Children.Add(gradientBorder);
        tileContent.Children.Add(new TextBlock
        {
            Text = name, FontSize = 8,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0),
        });

        bool isActive = _roomActivePreset == name;
        var tile = new Border
        {
            Background = isActive
                ? new SolidColorBrush(Color.FromArgb(0x30, colors[0].R, colors[0].G, colors[0].B))
                : FindBrush("CardInsetBrush"),
            CornerRadius = new CornerRadius(6),
            BorderBrush = isActive
                ? new SolidColorBrush(Colors.White)
                : FindBrush("CardBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 4, 4, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Cursor = Cursors.Hand,
            Child = tileContent,
            ToolTip = name,
        };

        tile.MouseEnter += (_, _) =>
        {
            if (_roomActivePreset != name)
            {
                tile.BorderBrush = new SolidColorBrush(Colors.White);
                tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            }
        };
        tile.MouseLeave += (_, _) =>
        {
            if (_roomActivePreset != name)
            {
                tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
            }
        };

        var capturedColors = colors;
        tile.MouseLeftButtonDown += (_, _) =>
        {
            _roomColor1 = capturedColors[0];
            _roomColor2 = capturedColors[capturedColors.Length > 1 ? capturedColors.Length - 1 : 0];
            _roomActivePreset = name;

            // Start palette cycling if preset has 3+ colors and an effect is running
            StopPaletteCycle();
            if (capturedColors.Length >= 3 && _roomRgb != null && _activePattern != null && _activePattern != "__sync__")
            {
                _paletteColors = capturedColors;
                _paletteIndex = 0;
                _paletteCycleTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(3), // cycle every 3 seconds
                };
                _paletteCycleTimer.Tick += (_, _) => CyclePaletteColors();
                _paletteCycleTimer.Start();
                CyclePaletteColors(); // apply first pair immediately
            }
            else if (_roomRgb != null && _activePattern != null && _activePattern != "__sync__"
                && Enum.TryParse<LightEffect>(_activePattern, true, out var eff))
            {
                _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                {
                    Enabled = true, Effect = eff,
                    R = _roomColor1.R, G = _roomColor1.G, B = _roomColor1.B,
                    R2 = _roomColor2.R, G2 = _roomColor2.G, B2 = _roomColor2.B,
                    EffectSpeed = _roomEffectSpeed,
                });
            }
            else
            {
                SendRoomColor(_roomColor1.R, _roomColor1.G, _roomColor1.B);
            }
            RebuildRoomTabContent();
        };

        return tile;
    }

    private Border MakeColorPill(string label, Color initial, string tooltip, Action onClick)
    {
        var c = initial;
        var darkBg = Color.FromArgb(0x33, c.R, c.G, c.B);
        var borderColor = Color.FromArgb(0x66, c.R, c.G, c.B);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(darkBg),
            BorderBrush = new SolidColorBrush(borderColor),
            BorderThickness = new Thickness(0), // fill only
            Padding = new Thickness(6, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 4),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };

        var dot = new Border
        {
            Width = 16, Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(c),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(dot);

        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            VerticalAlignment = VerticalAlignment.Center,
        });

        pill.Tag = dot; // SetPillColor uses Tag to find inner dot
        pill.Child = row;

        pill.MouseEnter += (_, _) =>
        {
            var dotColor = ((SolidColorBrush)dot.Background).Color;
            pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, dotColor.R, dotColor.G, dotColor.B));
            pill.Background = new SolidColorBrush(Color.FromArgb(0x44, dotColor.R, dotColor.G, dotColor.B));
        };
        pill.MouseLeave += (_, _) =>
        {
            var dotColor = ((SolidColorBrush)dot.Background).Color;
            pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, dotColor.R, dotColor.G, dotColor.B));
            pill.Background = new SolidColorBrush(Color.FromArgb(0x33, dotColor.R, dotColor.G, dotColor.B));
        };

        pill.MouseLeftButtonDown += (_, _) => onClick();
        return pill;
    }

    private static void SetPillColor(Border? pill, Color color)
    {
        if (pill == null) return;
        if (pill.Tag is Border inner)
            inner.Background = new SolidColorBrush(color);
        pill.Background = new SolidColorBrush(Color.FromArgb(0x33, color.R, color.G, color.B));
        pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, color.R, color.G, color.B));
    }

    private Border MakeRoomColorPill(string label, Color initial, bool isSecondary)
    {
        var dot = new Border
        {
            Width = 16, Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(initial),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var labelBlock = new TextBlock
        {
            Text = label, FontSize = 9, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(labelBlock);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x33, initial.R, initial.G, initial.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, initial.R, initial.G, initial.B)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 4),
            Cursor = Cursors.Hand,
            ToolTip = $"{label} color — click to change",
            Child = row,
        };

        pill.MouseLeftButtonDown += (_, _) =>
        {
            var current = isSecondary ? _roomColor2 : _roomColor1;
            var dialog = new ColorPickerDialog(current) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true)
            {
                var c = dialog.SelectedColor;
                if (isSecondary) _roomColor2 = c; else _roomColor1 = c;
                dot.Background = new SolidColorBrush(c);
                pill.Background = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B));
                pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B));
                _roomActivePreset = null;
                // Update running effect colors or send static
                if (_roomRgb != null && _activePattern != null && _activePattern != "__sync__"
                    && Enum.TryParse<LightEffect>(_activePattern, true, out var eff2))
                {
                    _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
                    {
                        Enabled = true, Effect = eff2,
                        R = _roomColor1.R, G = _roomColor1.G, B = _roomColor1.B,
                        R2 = _roomColor2.R, G2 = _roomColor2.G, B2 = _roomColor2.B,
                        EffectSpeed = _roomEffectSpeed,
                    });
                }
                else if (!isSecondary)
                {
                    SendRoomColor(c.R, c.G, c.B);
                }
            }
        };

        return pill;
    }

    private void CyclePaletteColors()
    {
        if (_paletteColors == null || _paletteColors.Length < 2 || _roomRgb == null || _activePattern == null) return;
        if (!Enum.TryParse<LightEffect>(_activePattern, true, out var eff)) return;

        int len = _paletteColors.Length;
        var c1 = _paletteColors[_paletteIndex % len];
        var c2 = _paletteColors[(_paletteIndex + 1) % len];
        _paletteIndex = (_paletteIndex + 1) % len;

        _roomColor1 = c1;
        _roomColor2 = c2;
        _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
        {
            Enabled = true, Effect = eff,
            R = c1.R, G = c1.G, B = c1.B,
            R2 = c2.R, G2 = c2.G, B2 = c2.B,
            EffectSpeed = _roomEffectSpeed,
        });
    }

    private void StopPaletteCycle()
    {
        _paletteCycleTimer?.Stop();
        _paletteCycleTimer = null;
        _paletteColors = null;
    }

    private void SendRoomColor(byte r, byte g, byte b)
    {
        StopRoomPattern();
        int brightness = _config?.Ambience.BrightnessScale ?? 100;

        // Govee LAN — sequential per-device so clear-razer finishes before color.
        // (Previously fire-and-forget, which caused a race where the disable-razer
        // packet arrived after the color command and reverted the device.)
        if (_config?.Ambience.GoveeEnabled == true)
        {
            foreach (var dev in _config.Ambience.GoveeDevices)
            {
                if (string.IsNullOrWhiteSpace(dev.Ip) || !dev.PoweredOn || !dev.SyncWithAmpUp) continue;
                bool inSegmentMode = AmbienceSync.GetSegmentCount(dev) > 0;
                string ip = dev.Ip;
                _ = Task.Run(async () =>
                {
                    if (inSegmentMode)
                    {
                        await AmbienceSync.DisableSegmentMode(ip);
                        _sync?.ClearSegmentMode(ip);
                        await Task.Delay(120); // let the device settle out of razer mode
                    }
                    await AmbienceSync.SendColorAsync(ip, r, g, b);
                    await AmbienceSync.SendBrightnessAsync(ip, brightness);
                });
            }
        }
        // Corsair
        if (_corsairSync?.IsAvailable == true && _config?.Corsair.Enabled == true)
        {
            _config!.Corsair.LightSyncMode = "static";
            ApplyCorsairStaticColor(Color.FromRgb(r, g, b), persistColor: true);
        }
        // Govee Cloud
        if (_cloudApi != null)
            foreach (var dev in _cloudDevices)
            {
                var devConfig = FindGoveeDeviceConfig(dev);
                if (devConfig != null && !devConfig.SyncWithAmpUp) continue;
                _ = SafeCloudCall(() => _cloudApi.ControlDeviceAsync(
                    dev.Device, dev.Sku, GoveeCloudApi.SetColor(r, g, b)));
            }
    }

    private void SendRoomTemperature(int kelvin)
    {
        _roomTemperatureKelvin = Math.Clamp(kelvin, 1500, 9000);
        if (_activePattern == RoomTemperaturePatternId
            && _roomRgb != null
            && _lastSentRoomTemperatureKelvin == _roomTemperatureKelvin)
        {
            int currentBrightness = _config?.Ambience.BrightnessScale ?? 100;
            SendRgbicTemperatureFallback(KelvinToRgb(_roomTemperatureKelvin), currentBrightness);
            return;
        }

        StopRoomPattern();
        _activePattern = RoomTemperaturePatternId;
        _lastSentRoomTemperatureKelvin = _roomTemperatureKelvin;
        int brightness = _config?.Ambience.BrightnessScale ?? 100;
        var rgb = KelvinToRgb(_roomTemperatureKelvin);

        if (_config != null)
        {
            _config.Ambience.RoomEffect = RoomTemperaturePatternId;
            _config.Ambience.RoomTemperatureKelvin = _roomTemperatureKelvin;
            _config.Ambience.RoomColor1 = $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
            _config.Ambience.RoomColor2 = _config.Ambience.RoomColor1;
            _config.Ambience.LinkToLights = false;
            _config.Corsair.LightSyncMode = "static";
            _onSave?.Invoke(_config);
        }

        StartRoomTemperatureFrameLoop(rgb);
        SendRgbicTemperatureFallback(rgb, brightness);

        if (_corsairSync?.IsAvailable == true && _config?.Corsair.Enabled == true)
            _ = _corsairSync.SetStaticColorAllAsync(rgb.R, rgb.G, rgb.B);

        if (_config?.Ambience.SyncRoomToTurnUp == true)
        {
            var frame = new byte[45];
            for (int i = 0; i < 15; i++)
            {
                int offset = i * 3;
                frame[offset] = rgb.R;
                frame[offset + 1] = rgb.G;
                frame[offset + 2] = rgb.B;
            }
            App.Rgb?.SetScreenSyncColors(frame);
        }

        if (_ha != null && _config?.HomeAssistant.Enabled == true)
        {
            int scaledBrightness = Math.Clamp(brightness * 255 / 100, 1, 255);
            foreach (var dev in _config.RoomLayout.Devices)
            {
                if (dev.DeviceType != "ha") continue;
                if (IsRoomDevicesHaLight(_config, dev.DeviceId)) continue; // driven by HALightSync
                _ha.SetLightColorFireAndForget(dev.DeviceId, rgb.R, rgb.G, rgb.B, scaledBrightness);
            }
        }
    }

    private void StartRoomTemperatureFrameLoop(Color color)
    {
        StopRoomPattern();
        _activePattern = RoomTemperaturePatternId;
        _lastSentRoomTemperatureKelvin = _roomTemperatureKelvin;
        _roomPatternCorsairOnly = false;

        if (_config?.Ambience.GoveeEnabled == true)
        {
            foreach (var dev in _config.Ambience.GoveeDevices)
                if (!string.IsNullOrWhiteSpace(dev.Ip))
                    AmbienceSync.ResumeSync(dev.Ip);
        }

        _roomFrameCount = 0;
        _roomRgb = new RgbController();
        _roomRgb.SetBrightness(100);
        for (int k = 0; k < 5; k++)
            _roomRgb.SetKnobPosition(k, 1.0f);

        _roomRgb.UpdateGlobalConfig(new GlobalLightConfig
        {
            Enabled = true,
            Effect = LightEffect.SingleColor,
            R = color.R,
            G = color.G,
            B = color.B,
            R2 = color.R,
            G2 = color.G,
            B2 = color.B,
            EffectSpeed = _roomEffectSpeed,
            PaletteName = "",
        });
        _roomRgb.OnFrameReady += OnRoomFrame;
        _roomRgb.SetOutput((_, _, _) => { }, () => true, 30);

        var firstFrame = CreateSolidRoomFrame(color);
        OnRoomFrame(firstFrame);
    }

    private void SendRgbicTemperatureFallback(Color color, int brightness)
    {
        if (_config?.Ambience.GoveeEnabled != true || _sync == null) return;

        foreach (var dev in _config.Ambience.GoveeDevices)
        {
            if (!IsRgbicTemperatureFallbackDevice(dev)
                || string.IsNullOrWhiteSpace(dev.Ip)
                || !dev.SyncWithAmpUp)
                continue;

            string ip = dev.Ip;
            int segmentCount = AmbienceSync.GetSegmentCount(dev);
            if (segmentCount <= 0) continue;

            var segmentColors = Enumerable
                .Repeat((color.R, color.G, color.B), segmentCount)
                .ToArray();

            _ = Task.Run(async () =>
            {
                AmbienceSync.ResumeSync(ip);
                await AmbienceSync.DisableSegmentMode(ip);
                _sync.ClearSegmentTracking(ip);
                await Task.Delay(160);
                await AmbienceSync.SendColorAsync(ip, color.R, color.G, color.B);
                await AmbienceSync.SendBrightnessAsync(ip, brightness);
                await Task.Delay(260);
                _sync.SendSegmentFrame(ip, segmentColors);
                await Task.Delay(220);
                _sync.ClearSegmentTracking(ip);
                _sync.SendSegmentFrame(ip, segmentColors);
            });
        }
    }

    private static bool IsRgbicTemperatureFallbackDevice(GoveeDeviceConfig dev)
        => dev.Sku?.Trim().ToUpperInvariant() is "H610A" or "H610B" or "H61A0" or "H6056";

    private static byte[] CreateSolidRoomFrame(Color color)
    {
        var frame = new byte[45];
        for (int i = 0; i < 15; i++)
        {
            int offset = i * 3;
            frame[offset] = color.R;
            frame[offset + 1] = color.G;
            frame[offset + 2] = color.B;
        }
        return frame;
    }

    private static Color KelvinToRgb(int kelvin)
    {
        kelvin = Math.Clamp(kelvin, 1500, 40000);
        double temp = kelvin / 100.0;

        double red = temp <= 66
            ? 255
            : 329.698727446 * Math.Pow(temp - 60, -0.1332047592);

        double green = temp <= 66
            ? 99.4708025861 * Math.Log(temp) - 161.1195681661
            : 288.1221695283 * Math.Pow(temp - 60, -0.0755148492);

        double blue = temp >= 66
            ? 255
            : temp <= 19
                ? 0
                : 138.5177312231 * Math.Log(temp - 10) - 305.0447927307;

        if (kelvin <= 2600)
        {
            double t = (2600 - kelvin) / 1100.0;
            t = Math.Clamp(t, 0, 1);
            var amber = (R: 255.0, G: 82.0, B: 0.0);
            red = red * (1 - t) + amber.R * t;
            green = green * (1 - t) + amber.G * t;
            blue *= 1 - t;
        }

        return Color.FromRgb(
            (byte)Math.Clamp((int)Math.Round(red), 0, 255),
            (byte)Math.Clamp((int)Math.Round(green), 0, 255),
            (byte)Math.Clamp((int)Math.Round(blue), 0, 255));
    }

    // Saved state for game mode restore
    private string? _savedPatternForGameMode;
    private bool _savedMusicReactive;
    private bool _savedVuFill;

    /// <summary>
    /// Stop room effect for screen sync (game mode or manual toggle).
    /// Saves the active pattern so it can be restarted later.
    /// </summary>
    /// <summary>
    /// Called when a device group is turned back on — restart room effect so lights resume
    /// the running effect instead of going to solid color.
    /// </summary>
    /// <summary>
    /// Public entry point used by button actions to set the active room
    /// effect by name (LightEffect enum value as string). Persists the
    /// choice to config.Ambience.RoomEffect so it survives restart.
    /// </summary>
    private static bool HasRoomEffectTarget(AppConfig config)
    {
        return config.Ambience.GoveeEnabled
            || config.Ambience.GoveeCloudEnabled
            || config.Corsair.Enabled
            || config.HomeAssistant.Enabled
            || config.Ambience.SyncRoomToTurnUp;
    }

    private static bool HasActiveRoomEffectTarget(AppConfig config)
    {
        if (config.Corsair.Enabled || config.HomeAssistant.Enabled || config.Ambience.SyncRoomToTurnUp)
            return true;

        return (config.Ambience.GoveeEnabled || config.Ambience.GoveeCloudEnabled)
            && config.Ambience.GoveeDevices.Any(dev =>
                dev.PoweredOn
                && dev.SyncWithAmpUp
                && (!string.IsNullOrWhiteSpace(dev.Ip) || !string.IsNullOrWhiteSpace(dev.DeviceId)));
    }

    private async Task ResumePersistedRoomEffectOnStartupAsync()
    {
        try
        {
            var config = _config;
            if (config == null
                || string.IsNullOrWhiteSpace(config.Ambience.RoomEffect)
                || config.Ambience.ScreenSync.Enabled)
                return;

            await RefreshGoveePowerStatesBeforeStartupResumeAsync(config);

            if (_config != config
                || string.IsNullOrWhiteSpace(config.Ambience.RoomEffect)
                || config.Ambience.ScreenSync.Enabled)
                return;

            if (!HasActiveRoomEffectTarget(config))
            {
                Logger.Log("[Room] Startup room effect suppressed; no active room-light targets are powered on.");
                return;
            }

            if (_roomRgb != null
                && string.Equals(_activePattern, config.Ambience.RoomEffect, StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(config.Ambience.RoomEffect, RoomTemperaturePatternId, StringComparison.OrdinalIgnoreCase))
            {
                SendRoomTemperature(config.Ambience.RoomTemperatureKelvin);
                return;
            }

            StartRoomPattern(config.Ambience.RoomEffect);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] Startup room effect resume failed: {ex.Message}");
        }
    }

    private async Task RefreshGoveePowerStatesBeforeStartupResumeAsync(AppConfig config)
    {
        if (!config.Ambience.GoveeEnabled && !config.Ambience.GoveeCloudEnabled)
            return;

        var lanTasks = config.Ambience.GoveeDevices
            .Where(dev => dev.SyncWithAmpUp
                && !string.IsNullOrWhiteSpace(dev.Ip))
            .Select(RefreshLanGoveePowerStateForStartupAsync)
            .ToArray();

        if (lanTasks.Length > 0)
            await Task.WhenAll(lanTasks);

        if (!config.Ambience.GoveeCloudEnabled || _cloudApi == null)
            return;

        foreach (var dev in config.Ambience.GoveeDevices.Where(dev =>
            dev.SyncWithAmpUp
            && string.IsNullOrWhiteSpace(dev.Ip)
            && !string.IsNullOrWhiteSpace(dev.DeviceId)
            && !string.IsNullOrWhiteSpace(dev.Sku)))
        {
            try
            {
                var state = await _cloudApi.GetDeviceStateAsync(dev.DeviceId, dev.Sku);
                if (state != null && state.Online)
                {
                    dev.PoweredOn = state.On;
                    if (state.Brightness > 0)
                        dev.BrightnessScale = state.Brightness;
                }
                else
                {
                    dev.PoweredOn = false;
                    Logger.Log($"[Room] Startup Govee cloud state unavailable for {dev.Name}; suppressing auto-resume for that device.");
                }
            }
            catch (Exception ex)
            {
                dev.PoweredOn = false;
                Logger.Log($"[Room] Startup Govee cloud state failed for {dev.Name}: {ex.Message}");
            }
        }
    }

    private static async Task RefreshLanGoveePowerStateForStartupAsync(GoveeDeviceConfig dev)
    {
        try
        {
            var state = await AmbienceSync.GetDeviceStatusAsync(dev.Ip);
            if (state.HasValue)
            {
                dev.PoweredOn = state.Value.On;
                if (state.Value.Brightness > 0
                    && (AmbienceSync.GetSegmentCount(dev) == 0 || !dev.UseSegmentProtocol))
                    dev.BrightnessScale = state.Value.Brightness;
            }
            else
            {
                Logger.Log($"[Room] Startup Govee LAN state unavailable for {dev.Name}; keeping prior startup power state.");
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] Startup Govee LAN state failed for {dev.Name}: {ex.Message}");
        }
    }

    private static string? NormalizeRoomEffectName(string effectName)
    {
        if (string.IsNullOrWhiteSpace(effectName)) return null;

        var trimmed = effectName.Trim();
        if (Enum.TryParse<LightEffect>(trimmed, true, out var direct))
            return direct.ToString();

        static string Key(string value) => new(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        var key = Key(trimmed);
        var aliases = new Dictionary<string, LightEffect>
        {
            ["aura"] = LightEffect.Aurora,
            ["auroraborealis"] = LightEffect.Aurora,
            ["northernlights"] = LightEffect.Aurora,
            ["fire"] = LightEffect.FireWall,
            ["water"] = LightEffect.Waterfall,
        };

        if (aliases.TryGetValue(key, out var alias))
            return alias.ToString();

        foreach (LightEffect effect in Enum.GetValues<LightEffect>())
        {
            var effectKey = Key(effect.ToString());
            if (effectKey == key || effectKey.Contains(key) || key.Contains(effectKey))
                return effect.ToString();
        }

        return null;
    }

    public void ApplyRoomEffect(string effectName)
    {
        if (_config == null || string.IsNullOrEmpty(effectName)) return;
        var normalized = NormalizeRoomEffectName(effectName);
        if (normalized == null)
        {
            Logger.Log($"[Room] Unknown room effect '{effectName}'");
            return;
        }

        StopScreenSyncForUserMode(); // an effect key means "show this effect"
        _config.Ambience.RoomEffect = normalized;
        _activePattern = normalized;
        StartRoomPattern(normalized);
        QueueSave();
    }

    public void ResumeRoomEffect()
    {
        Dispatcher.BeginInvoke(() =>
        {
            // Lights just came back on while Screen Sync owns them: restarting the room
            // effect here made both drive the lights (flashing until Screen Sync was
            // toggled). Re-arm Screen Sync instead: the power cycle dropped the devices'
            // segment mode, so clear the cache and let DreamSync re-enable it.
            if (IsScreenSyncOn)
            {
                if (_roomRgb != null) StopRoomPattern();
                _sync?.ClearAllSegmentTracking();
                _dreamSync?.UpdateConfig(_config!.Ambience.ScreenSync, _config.Ambience);
                return;
            }

            // Prefer the live pattern; fall back to the persisted RoomEffect
            // so room_toggle/group_toggle on-press restores color even when
            // the user hasn't opened the Room tab this session.
            var pattern = _activePattern != null && _activePattern != "__sync__"
                ? _activePattern
                : _config?.Ambience.RoomEffect;
            if (pattern == RoomTemperaturePatternId)
                SendRoomTemperature(_config?.Ambience.RoomTemperatureKelvin ?? _roomTemperatureKelvin);
            else if (!string.IsNullOrWhiteSpace(pattern) && pattern != "__sync__")
                StartRoomPattern(pattern);
        });
    }

    public void StopRoomPatternForScreenSync()
    {
        Dispatcher.BeginInvoke(() =>
        {
            // Save current state before stopping
            _savedMusicReactive = _corsairMusicTimer?.IsEnabled == true;
            _savedVuFill = _vuFillActive;
            // Always overwrite (null when nothing is running) so a pattern saved by a PREVIOUS
            // game session isn't resurrected on this session's exit.
            _savedPatternForGameMode = (_activePattern != null && _activePattern != "__sync__" && !_musicOwnsPattern)
                ? _activePattern : null;

            // Stop all room modes — screen sync needs exclusive control
            StopCorsairMusicSync();
            StopVuFill();
            if (_roomRgb != null)
                StopRoomPattern();
            if (_config != null) _config.Ambience.LinkToLights = false;
            RebuildRoomTabContent();
        });
    }

    /// <summary>
    /// Restart room effect after screen sync ends (game mode exit).
    /// </summary>
    public void RestartRoomEffectAfterScreenSync()
    {
        Dispatcher.BeginInvoke(() =>
        {
            // Restore room effect
            var pattern = _savedPatternForGameMode;
            if (pattern == RoomTemperaturePatternId)
                SendRoomTemperature(_config?.Ambience.RoomTemperatureKelvin ?? _roomTemperatureKelvin);
            else if (!string.IsNullOrEmpty(pattern))
                StartRoomPattern(pattern);

            // Restore Music Reactive / VU Fill
            if (_savedVuFill)
                StartVuFill();
            else if (_savedMusicReactive)
                StartGlobalMusicSync();

            RebuildRoomTabContent();
        });
    }

    // ── Room Pattern Engine (headless RgbController) ──────────────

    private void StartRoomPattern(string patternId, Color? c1 = null, Color? c2 = null, bool corsairOnly = false)
    {
        var normalizedPattern = NormalizeRoomEffectName(patternId);
        if (normalizedPattern == null)
        {
            Logger.Log($"[Room] Unknown room effect '{patternId}'");
            return;
        }
        patternId = normalizedPattern;

        StopRoomPattern();
        _activePattern = patternId;
        _roomPatternCorsairOnly = corsairOnly;

        var color1 = c1 ?? _roomColor1;
        var color2 = c2 ?? _roomColor2;

        // AUTO color mode: the scene uses its own signature colors (the same pair its
        // preview tile renders with) instead of the user's custom palette. Explicitly
        // passed colors (SingleColor, toggles) still win.
        bool autoColors = false;
        if (_roomColorsAuto && c1 == null && c2 == null
            && Enum.TryParse<LightEffect>(patternId, true, out var autoFx)
            && autoFx != LightEffect.SingleColor)
        {
            autoColors = true;
            (color1, color2) = GetEffectDefaultColors(autoFx);
        }

        // Persist the active room effect so it resumes on next launch
        if (!corsairOnly && _config != null)
        {
            _config.Ambience.RoomEffect = patternId;
            _config.Ambience.RoomColor1 = $"#{color1.R:X2}{color1.G:X2}{color1.B:X2}";
            _config.Ambience.RoomColor2 = $"#{color2.R:X2}{color2.G:X2}{color2.B:X2}";
            _config.Ambience.RoomEffectSpeed = _roomEffectSpeed;

            // Keep the reconnect/static fallback aligned with Global when a
            // solid room color is selected. Also send it immediately below so
            // LINK hubs do not depend on the first asynchronous effect frame.
            if (_config.Corsair.SyncToGlobal
                && string.Equals(patternId, LightEffect.SingleColor.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                _config.Corsair.StaticColor = _config.Ambience.RoomColor1;
            }
            _onSave?.Invoke(_config);
        }

        // Disable other sync modes so pattern isn't overwritten
        if (_config != null)
        {
            _config.Ambience.LinkToLights = false;
            _config.Corsair.LightSyncMode = "static";
        }

        if (!corsairOnly
            && _config?.Corsair.Enabled == true
            && _config.Corsair.SyncToGlobal
            && string.Equals(patternId, LightEffect.SingleColor.ToString(), StringComparison.OrdinalIgnoreCase)
            && _corsairSync?.IsAvailable == true)
        {
            float boost = Math.Clamp(_config.Corsair.LightBrightness, 0, 200) / 100f;
            byte r = (byte)Math.Clamp((int)Math.Round(color1.R * boost), 0, 255);
            byte g = (byte)Math.Clamp((int)Math.Round(color1.G * boost), 0, 255);
            byte b = (byte)Math.Clamp((int)Math.Round(color1.B * boost), 0, 255);
            _ = _corsairSync.SetStaticColorAllAsync(r, g, b);
        }

        // Resume any paused sync (don't send brightness — it kicks segment devices out of razer mode)
        if (!corsairOnly && _config?.Ambience.GoveeEnabled == true)
            foreach (var dev in _config.Ambience.GoveeDevices)
                if (!string.IsNullOrWhiteSpace(dev.Ip))
                    AmbienceSync.ResumeSync(dev.Ip);

        // Create a headless RgbController to render effects
        _roomFrameCount = 0;
        _roomRgb = new RgbController();
        _roomRgb.SetBrightness(100);
        _roomRgb.SetAudioBandsProvider(() => App.AudioAnalyzer?.SmoothedBands ?? Array.Empty<float>());
        _roomRgb.UpdateCustomPalettes(_config?.CustomPalettes);

        // Set knob positions to full so effects render at full brightness
        for (int k = 0; k < 5; k++)
            _roomRgb.SetKnobPosition(k, 1.0f);

        // Configure as global lighting with the selected effect + palette.
        // For SingleColor we blank the palette name so ResolvePalette falls back to
        // the two-color palette built from color1/color2 — since SendRoomColor sets
        // both to the same color, every LED renders as a uniform solid.
        if (Enum.TryParse<LightEffect>(patternId, true, out var effect))
        {
            var gl = new GlobalLightConfig
            {
                Enabled = true,
                Effect = effect,
                R = color1.R, G = color1.G, B = color1.B,
                R2 = color2.R, G2 = color2.G, B2 = color2.B,
                EffectSpeed = _roomEffectSpeed,
                PaletteName = (effect == LightEffect.SingleColor || autoColors) ? "" : _roomPalette.Name,
            };
            _roomRgb.UpdateGlobalConfig(gl);
        }

        // Subscribe to rendered frames
        _roomRgb.OnFrameReady += OnRoomFrame;

        // Start with a dummy output (no serial port — just runs the timer for rendering)
        _roomRgb.SetOutput((_, _, _) => { }, () => true, 30);
    }

    /// <summary>
    /// Resume sync for all Govee devices — clears any PauseSync timers so frames send immediately.
    /// Called when starting room patterns or screen sync to avoid stale pauses from UI interactions.
    /// </summary>
    private void ResumeAllGoveeSync()
    {
        if (_config?.Ambience.GoveeEnabled != true) return;
        foreach (var dev in _config.Ambience.GoveeDevices)
            if (!string.IsNullOrWhiteSpace(dev.Ip))
                AmbienceSync.ResumeSync(dev.Ip);
    }

    private void EnsureGoveeDevicesPoweredForUserMode()
    {
        if (_config?.Ambience.GoveeEnabled != true) return;

        foreach (var dev in _config.Ambience.GoveeDevices)
        {
            if (string.IsNullOrWhiteSpace(dev.Ip) || !dev.SyncWithAmpUp)
                continue;

            AmbienceSync.ResumeSync(dev.Ip);
            if (dev.PoweredOn)
                continue;

            dev.PoweredOn = true;
            string ip = dev.Ip;
            _ = Task.Run(() => AmbienceSync.SendTurnAsync(ip, true));
        }
    }

    private void StopRoomPattern()
    {
        StopPaletteCycle();
        if (_roomRgb != null)
        {
            _roomRgb.OnFrameReady -= OnRoomFrame;
            _roomRgb.SetOutput(null, null);
            _roomRgb.Dispose();
            _roomRgb = null;
        }
        _activePattern = null;
        _musicOwnsPattern = false;
        _roomPatternCorsairOnly = false;
        _lastSentRoomTemperatureKelvin = null;
        App.Rgb?.SetScreenSyncColors(null); // restore Lights tab effect on Turn Up
    }

    private int _roomFrameCount;
    // Replaced on every start; its state is only touched by the room render thread
    private volatile AmpUp.Core.Engine.MusicReactiveRenderer _musicRenderer = new();
    private long _musicFrameTimestamp;
    private void OnRoomFrame(byte[] linearColors)
    {
        var config = _config; // snapshot for thread safety (called from timer thread)
        if (config == null) return;
        _roomFrameCount++;

        // Average the 15 LED colors to get a single room color
        int totalR = 0, totalG = 0, totalB = 0;
        for (int i = 0; i < 15; i++)
        {
            totalR += linearColors[i * 3];
            totalG += linearColors[i * 3 + 1];
            totalB += linearColors[i * 3 + 2];
        }
        byte r = (byte)(totalR / 15);
        byte g = (byte)(totalG / 15);
        byte b = (byte)(totalB / 15);

        // Music Reactive makes the running effect dance to the beat. Skipped for effects that
        // already render audio themselves, so they aren't modulated twice.
        bool isAudioReactivePattern = _activePattern == "AudioReactive" || _activePattern == "AudioPositionBlend";
        bool isTemperaturePattern = _activePattern == RoomTemperaturePatternId;
        bool musicReactive = _corsairMusicTimer?.IsEnabled == true && !_vuFillActive && !isAudioReactivePattern;
        byte[] frameForSync = linearColors;
        var analyzer = App.AudioAnalyzer;
        if (musicReactive && analyzer != null)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            float dt = _musicFrameTimestamp == 0 ? 0.03f
                : (float)System.Diagnostics.Stopwatch.GetElapsedTime(_musicFrameTimestamp, now).TotalSeconds;
            _musicFrameTimestamp = now;
            frameForSync = _musicRenderer.Render(linearColors, analyzer.Beats.Read(),
                new AmpUp.Core.Engine.MusicReactiveSettings(config.Ambience.MusicStyle,
                    config.Ambience.MusicSensitivity, _roomEffectSpeed, config.Ambience.MusicMultiColor), dt);
        }

        // VU Fill renders a dedicated audio canvas. The selected room effect
        // remains the moving color source, so every pattern can drive all six
        // visualizers without crushing them through a second brightness mask.
        if (_vuFillActive)
        {
            frameForSync = ApplyVuFillMask(frameForSync);
        }
        if (_vuFillActive || musicReactive)
        {
            totalR = totalG = totalB = 0;
            for (int i = 0; i < 15; i++)
            {
                totalR += frameForSync[i * 3];
                totalG += frameForSync[i * 3 + 1];
                totalB += frameForSync[i * 3 + 2];
            }
            r = (byte)(totalR / 15);
            g = (byte)(totalG / 15);
            b = (byte)(totalB / 15);
        }

        // Sync room effect to Turn Up hardware LEDs
        if (config.Ambience.SyncRoomToTurnUp)
            App.Rgb?.SetScreenSyncColors(frameForSync);

        // Send music-modulated frame to Govee (brightness pulses with beats)
        if (!_roomPatternCorsairOnly && (config.Ambience.GoveeEnabled || config.Ambience.GoveeCloudEnabled))
        {
            if (config.Ambience.GoveeEnabled)
                _sync?.OnRoomFrame(
                    frameForSync,
                    config.Ambience,
                    allowNativeSegmentEffects: _corsairMusicTimer?.IsEnabled != true && !_vuFillActive,
                    forceMirrorPerDevice: _vuFillActive
                        && config.Ambience.VuFillMode is VuFillMode.Rainfall or VuFillMode.Drip,
                    preserveSegmentOrder: _vuFillActive
                        && config.Ambience.VuFillMode is VuFillMode.Rainfall or VuFillMode.Drip);

            // Lights without LAN that AmpUp reaches over Bluetooth: zone colors, a few per second each
            App.GoveeBle?.OnRoomFrame(frameForSync, config.Ambience);

            // Cloud-only devices (no LAN IP) — throttle to ~1/sec (Cloud API rate limit)
            if (config.Ambience.GoveeCloudEnabled
                && !isTemperaturePattern
                && _cloudApi != null
                && (DateTime.UtcNow - _lastCloudRoomSend).TotalMilliseconds >= 1000)
            {
                _lastCloudRoomSend = DateTime.UtcNow;
                foreach (var dev in config.Ambience.GoveeDevices)
                {
                    if (!string.IsNullOrWhiteSpace(dev.Ip) || !dev.PoweredOn || !dev.SyncWithAmpUp) continue;
                    if (string.IsNullOrWhiteSpace(dev.DeviceId)) continue;
                    if (App.GoveeBle?.Handles(dev) == true) continue; // Bluetooth path above
                    var cloud = _cloudDevices.FirstOrDefault(c => c.Device == dev.DeviceId);
                    if (cloud == null) continue;
                    _ = SafeCloudCall(() => _cloudApi.ControlDeviceAsync(
                        cloud.Device, cloud.Sku, GoveeCloudApi.SetColor(r, g, b)));
                }
            }
        }

        // Send full 15-LED frame to Corsair (skip if Turn Up hardware is already feeding Corsair)
        if (_corsairSync?.IsAvailable == true && config.Corsair.Enabled
            && config.Corsair.LightSyncMode != "vu_reactive")
        {
            float boost = config.Corsair.LightBrightness / 100f;
            if ((_vuFillActive || musicReactive || !TrySyncCorsairNativeRoomEffect(boost))
                && !TrySyncCorsairSpatialFrame(frameForSync, boost))
            {
                var boosted = new byte[45];
                for (int i = 0; i < 45; i++)
                    boosted[i] = (byte)Math.Min(frameForSync[i] * boost, 255);
                _corsairSync.SyncColors(boosted);
            }
        }

        // ── LG UltraGear monitor LEDs (48 LEDs, maps from 15-LED buffer) ──
        if (_lgMonitor?.IsAvailable == true)
        {
            _lgMonitor.SyncFromRoomEffect(frameForSync);
        }

        // ── HA lights in room layout (~2/sec — HA/BLE devices are slow) ──
        if (_ha != null && config.HomeAssistant.Enabled && config.RoomLayout.Devices.Count > 0)
        {
            foreach (var dev in config.RoomLayout.Devices)
            {
                if (dev.DeviceType != "ha") continue;
                if (IsRoomDevicesHaLight(config, dev.DeviceId)) continue; // driven by HALightSync below
                if (!_haLastSend.TryGetValue(dev.DeviceId, out var last) ||
                    (DateTime.UtcNow - last).TotalMilliseconds >= 500)
                {
                    _haLastSend[dev.DeviceId] = DateTime.UtcNow;
                    // Use spatial position if mapper has this device, otherwise averaged room color
                    int hr = r, hg = g, hb = b;
                    if (_spatialMapper?.GetDevicePosition(dev.DeviceId) != null)
                    {
                        var sampled = _spatialMapper.SampleForDevice(dev.DeviceId, frameForSync, 1);
                        if (sampled.Length > 0) { hr = sampled[0].R; hg = sampled[0].G; hb = sampled[0].B; }
                    }
                    // Separate brightness from color for proper dimming
                    int brightness = Math.Max(hr, Math.Max(hg, hb));
                    if (brightness > 0)
                    {
                        int nr = hr * 255 / brightness, ng = hg * 255 / brightness, nb = hb * 255 / brightness;
                        _ha.SetLightColorFireAndForget(dev.DeviceId,
                            (byte)nr, (byte)ng, (byte)nb, Math.Max(brightness, 1));
                    }
                }
            }
        }

        // ── HA lights added in Room > Devices (HALightSync coalesces + rate-limits off-thread) ──
        var haLightSync = App.HaLights;
        if (haLightSync != null && !_roomPatternCorsairOnly && config.HomeAssistant.Enabled)
        {
            foreach (var light in config.Ambience.HomeAssistantLights ?? new List<HALightConfig>())
            {
                if (!light.Enabled || !light.SyncWithAmpUp || !light.PoweredOn) continue;
                int hr = r, hg = g, hb = b;
                if (_spatialMapper?.GetDevicePosition(light.EntityId) != null)
                {
                    var sampled = _spatialMapper.SampleForDevice(light.EntityId, frameForSync, 1);
                    if (sampled.Length > 0) { hr = sampled[0].R; hg = sampled[0].G; hb = sampled[0].B; }
                }
                haLightSync.Submit(light, (byte)Math.Clamp(hr, 0, 255), (byte)Math.Clamp(hg, 0, 255), (byte)Math.Clamp(hb, 0, 255));
            }
        }

        // ── Live preview on room canvas (every 5th frame = ~4fps) ──
        if (_roomCanvas != null && _spatialMapper?.HasLayout == true && _roomFrameCount % 5 == 0)
        {
            // Copy the frame for the dispatcher
            var frameCopy = new byte[45];
            Array.Copy(frameForSync, frameCopy, 45);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (_spatialMapper == null || _config == null) return;
                foreach (var dev in _config.RoomLayout.Devices)
                {
                    var colors = _spatialMapper.SampleForDevice(dev.DeviceId, frameCopy, dev.SegmentCount);
                    var byteColors = new (byte R, byte G, byte B)[colors.Length];
                    for (int ci = 0; ci < colors.Length; ci++)
                        byteColors[ci] = ((byte)colors[ci].R, (byte)colors[ci].G, (byte)colors[ci].B);
                    _roomCanvas.SetDeviceColors(dev.DeviceId, byteColors);
                }
            });
        }
    }

    // ══════════════════════════════════════════════════════════════════
    // ██  COLORS (Solid + Scenes)
    // ══════════════════════════════════════════════════════════════════

    private bool TrySyncCorsairNativeRoomEffect(float boost)
    {
        if (_corsairSync?.IsAvailable != true || string.IsNullOrWhiteSpace(_activePattern))
            return false;
        if (!Enum.TryParse<LightEffect>(_activePattern, true, out var effect))
            return false;

        var c1 = _roomPatternCorsairOnly ? _corsairColor1 : _roomColor1;
        var c2 = _roomPatternCorsairOnly ? _corsairColor2 : _roomColor2;
        return _corsairSync.SyncNativeRoomEffect(
            effect,
            (c1.R, c1.G, c1.B),
            (c2.R, c2.G, c2.B),
            _roomEffectSpeed,
            boost);
    }

    private bool TrySyncCorsairSpatialFrame(byte[] frameForSync, float boost)
    {
        if (_corsairSync?.IsAvailable != true || _config == null || _spatialMapper?.HasLayout != true)
            return false;

        var colorsByDevice = new Dictionary<string, (int R, int G, int B)[]>();
        foreach (var device in _corsairSync.Devices)
        {
            if (string.IsNullOrWhiteSpace(device.Id) || device.LedCount <= 0) continue;

            bool hasPlacement = _config.RoomLayout.Devices.Any(d =>
                d.DeviceType.Equals("corsair", StringComparison.OrdinalIgnoreCase)
                && d.DeviceId == device.Id);

            if (!hasPlacement) continue;

            colorsByDevice[device.Id] = _spatialMapper.SampleForDevice(device.Id, frameForSync, device.LedCount);
        }

        if (colorsByDevice.Count == 0) return false;
        _corsairSync.SyncDeviceColors(colorsByDevice, boost);
        return true;
    }

    private void BuildColorsSection(GoveeDeviceInfo device, StackPanel container, string? lanIp, CheckBox? powerCheck)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        container.Children.Add(wrap);

        // Always add Solid tile first
        BuildSolidTile(wrap, device, lanIp);

        // Add scene tiles only if Cloud API is connected
        if (_cloudApi == null) return;

        var scenes = GoveeCloudApi.ExtractScenesFromCapabilities(device.RawCapabilities, "dynamic");
        if (scenes.Count > 0)
        {
            RenderSceneTilesIntoWrap(wrap, device, scenes, powerCheck);
        }
        else
        {
            _ = FetchScenesIntoWrapAsync(device, wrap, powerCheck);
        }
    }

    private void BuildSolidTile(WrapPanel wrap, GoveeDeviceInfo device, string? lanIp)
    {
        var solidColor = Color.FromRgb(0x00, 0xE6, 0x76);
        var tile = new Border
        {
            Width = 82, Height = 58,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 6, 6),
            Cursor = Cursors.Hand,
            ToolTip = "Set a solid color",
            Tag = "__solid__",
        };
        tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        var tileContent = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        tileContent.Children.Add(new TextBlock
        {
            Text = "🎨",
            FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Foreground = new SolidColorBrush(solidColor),
        });
        tileContent.Children.Add(new TextBlock
        {
            Text = "Solid",
            FontSize = 9,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            Margin = new Thickness(0, 2, 0, 0),
        });
        tile.Child = tileContent;

        tile.MouseEnter += (_, _) =>
        {
            tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, solidColor.R, solidColor.G, solidColor.B));
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        };

        tile.MouseLeftButtonUp += (_, _) =>
        {
            foreach (var child in wrap.Children)
                if (child is Border b)
                {
                    b.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
                    b.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                }

            tile.Background = new SolidColorBrush(Color.FromArgb(0x30, solidColor.R, solidColor.G, solidColor.B));
            tile.BorderBrush = new SolidColorBrush(solidColor);

            var current = Colors.White;
            var dialog = new ColorPickerDialog(current) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true)
            {
                var c = dialog.SelectedColor;
                if (lanIp != null)
                {
                    AmbienceSync.PauseSync(lanIp, 30);
                    _ = AmbienceSync.SendColorAsync(lanIp, c.R, c.G, c.B);
                }
                else if (_cloudApi != null)
                    _ = SafeCloudCall(() => _cloudApi.ControlDeviceAsync(
                        device.Device, device.Sku, GoveeCloudApi.SetColor(c.R, c.G, c.B)));

                // Sync to Corsair iCUE
                if (_corsairSync?.IsAvailable == true && _config?.Corsair.Enabled == true)
                    _ = _corsairSync.SetStaticColorAllAsync(c.R, c.G, c.B);
            }
        };

        wrap.Children.Add(tile);
    }

    private async Task FetchScenesIntoWrapAsync(GoveeDeviceInfo device, WrapPanel wrap, CheckBox? powerCheck = null)
    {
        try
        {
            var scenes = await _cloudApi!.GetDynamicScenesAsync(device.Device, device.Sku);
            Dispatcher.Invoke(() =>
            {
                if (scenes != null && scenes.Count > 0)
                    RenderSceneTilesIntoWrap(wrap, device, scenes, powerCheck);
            });
        }
        catch (Exception ex)
        {
            Logger.Log($"[Ambience] Scene fetch error: {ex.Message}");
        }
    }

    private void RenderSceneTilesIntoWrap(WrapPanel wrap, GoveeDeviceInfo device, List<GoveeScene> scenes, CheckBox? powerCheck = null)
    {
        string? activeSceneId = null;

        foreach (var scene in scenes)
        {
            var sceneId = scene.Id;
            var tileColor = GetSceneTileColor(scene.Name);
            var icon = GetSceneIcon(scene.Name);

            var tile = new Border
            {
                Width = 82, Height = 58,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                ToolTip = scene.Name,
                Tag = sceneId,
            };
            tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
            tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

            var tileContent = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            tileContent.Children.Add(new TextBlock
            {
                Text = icon,
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(
                    (byte)(tileColor.R * 0.7), (byte)(tileColor.G * 0.7), (byte)(tileColor.B * 0.7))),
            });
            tileContent.Children.Add(new TextBlock
            {
                Text = scene.Name,
                FontSize = 9,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 74,
                Margin = new Thickness(0, 2, 0, 0),
            });
            tile.Child = tileContent;

            tile.MouseEnter += (_, _) =>
            {
                if (tile.Tag as string != activeSceneId)
                {
                    tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                    tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, tileColor.R, tileColor.G, tileColor.B));
                }
            };
            tile.MouseLeave += (_, _) =>
            {
                if (tile.Tag as string != activeSceneId)
                {
                    tile.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
                    tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                }
            };
            tile.MouseLeftButtonUp += async (_, _) =>
            {
                foreach (var child in wrap.Children)
                {
                    if (child is Border b && b.Tag as string != sceneId)
                    {
                        b.SetResourceReference(Border.BackgroundProperty, "CardInsetBrush");
                        b.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                    }
                }

                tile.Background = new SolidColorBrush(Color.FromArgb(0x30, tileColor.R, tileColor.G, tileColor.B));
                tile.BorderBrush = new SolidColorBrush(tileColor);
                activeSceneId = sceneId;

                var sc = scenes.FirstOrDefault(s => s.Id == sceneId);
                var sceneValue = sc?.RawValue ?? (object)new { id = sceneId };
                await SafeCloudCall(() => _cloudApi!.ControlDeviceAsync(
                    device.Device, device.Sku, GoveeCloudApi.SetScene(sceneValue)));

                // Sync scene color to Corsair iCUE
                if (_corsairSync?.IsAvailable == true && _config?.Corsair.Enabled == true)
                    _ = _corsairSync.SetStaticColorAllAsync(tileColor.R, tileColor.G, tileColor.B);

                if (powerCheck != null && powerCheck.IsChecked != true)
                {
                    _loading = true;
                    powerCheck.IsChecked = true;
                    _loading = false;
                }
            };

            wrap.Children.Add(tile);
        }
    }

    // ── Music Mode ────────────────────────────────────────────────────

    private void BuildMusicSection(GoveeDeviceInfo device, StackPanel parent)
    {
        string? lanIp = FindLanIp(device);

        var musicCheck = new CheckBox
        {
            Content = "Enable Music Sync",
            IsChecked = _goveeLanMusicTimer?.IsEnabled == true && _goveeLanMusicIp == lanIp,
            FontSize = 12,
            Foreground = FindBrush("TextPrimaryBrush"),
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Drive this device's colors from system audio — bass=red, mids=green, treble=blue",
        };
        musicCheck.Checked += (_, _) =>
        {
            if (string.IsNullOrEmpty(lanIp)) return;
            StartGoveeLanMusicSync(lanIp);
        };
        musicCheck.Unchecked += (_, _) =>
        {
            StopGoveeLanMusicSync();
        };
        parent.Children.Add(musicCheck);
    }

    private void StartGoveeLanMusicSync(string ip)
    {
        StopGoveeLanMusicSync();
        _goveeLanMusicIp = ip;

        App.AudioAnalyzer?.Start();

        _goveeLanMusicTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _goveeLanMusicTimer.Tick += (_, _) =>
        {
            var bands = App.AudioAnalyzer?.SmoothedBands;
            if (bands == null || bands.Length < 5) return;

            float bass = bands[0] + bands[1];
            float mid = bands[2];
            float treble = bands[3] + bands[4];
            byte r = (byte)Math.Min(bass * 400, 255);
            byte g = (byte)Math.Min(mid * 400, 255);
            byte b = (byte)Math.Min(treble * 400, 255);

            _ = AmbienceSync.SendColorAsync(ip, r, g, b);
        };
        _goveeLanMusicTimer.Start();
    }

    private void StopGoveeLanMusicSync()
    {
        if (_goveeLanMusicTimer == null) return;
        _goveeLanMusicTimer.Stop();
        _goveeLanMusicTimer = null;
        _goveeLanMusicIp = null;
    }

    // ── Scene tile colors ─────────────────────────────────────────────

    private static readonly Color[] ScenePalette =
    {
        Color.FromRgb(0xFF, 0x6B, 0x35),
        Color.FromRgb(0x64, 0xB5, 0xF6),
        Color.FromRgb(0xFF, 0x80, 0xAB),
        Color.FromRgb(0x69, 0xF0, 0xAE),
        Color.FromRgb(0xBA, 0x68, 0xC8),
        Color.FromRgb(0xFF, 0xD7, 0x40),
        Color.FromRgb(0x4D, 0xD0, 0xE1),
        Color.FromRgb(0xFF, 0x52, 0x52),
        Color.FromRgb(0xAE, 0xD5, 0x81),
        Color.FromRgb(0xE0, 0x40, 0xFF),
    };

    private static Color GetSceneTileColor(string name)
    {
        int hash = 0;
        foreach (var c in name) hash = hash * 31 + c;
        return ScenePalette[Math.Abs(hash) % ScenePalette.Length];
    }

    private static string GetSceneIcon(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("snow") || n.Contains("flake")) return "❄";
        if (n.Contains("fire") || n.Contains("flame")) return "🔥";
        if (n.Contains("rain")) return "🌧";
        if (n.Contains("aurora")) return "🌌";
        if (n.Contains("ocean") || n.Contains("stream")) return "🌊";
        if (n.Contains("desert")) return "🏜";
        if (n.Contains("bloom") || n.Contains("flower")) return "🌸";
        if (n.Contains("sand")) return "⏳";
        if (n.Contains("meteor")) return "☄";
        if (n.Contains("tunnel")) return "🕳";
        if (n.Contains("forest")) return "🌲";
        if (n.Contains("sunrise")) return "🌅";
        if (n.Contains("sunset")) return "🌇";
        if (n.Contains("rainbow")) return "🌈";
        if (n.Contains("candle")) return "🕯";
        if (n.Contains("white light") || n.Contains("reading")) return "💡";
        if (n.Contains("glitter") || n.Contains("sparkle")) return "✨";
        if (n.Contains("colorful")) return "🎨";
        if (n.Contains("neon")) return "💜";
        if (n.Contains("romantic") || n.Contains("romance")) return "💕";
        if (n.Contains("party")) return "🎉";
        if (n.Contains("energetic") || n.Contains("energic")) return "⚡";
        if (n.Contains("breathe") || n.Contains("breathing")) return "🫧";
        if (n.Contains("asleep") || n.Contains("sleep")) return "😴";
        if (n.Contains("fright") || n.Contains("horror")) return "👻";
        if (n.Contains("siren")) return "🚨";
        if (n.Contains("drum") || n.Contains("beat")) return "🥁";
        if (n.Contains("movie") || n.Contains("film")) return "🎬";
        if (n.Contains("comedy") || n.Contains("comedies")) return "😂";
        if (n.Contains("action")) return "💥";
        if (n.Contains("suspense") || n.Contains("thriller")) return "😱";
        if (n.Contains("documentary") || n.Contains("documentaries")) return "📽";
        if (n.Contains("war")) return "⚔";
        if (n.Contains("science fiction") || n.Contains("sci-fi")) return "🚀";
        if (n.Contains("season")) return "🍂";
        if (n.Contains("christmas") || n.Contains("xmas")) return "🎄";
        if (n.Contains("halloween")) return "🎃";
        if (n.Contains("crossing")) return "🚦";
        if (n.Contains("literary")) return "📖";
        if (n.Contains("pulse")) return "💓";
        return "◆";
    }

    // ── Device state & knob updates ──────────────────────────────────

    /// <summary>
    /// Refresh power state that may have changed outside AmpUp (Govee app,
    /// Google Home, Alexa, etc.). LAN is preferred and the cloud API is used
    /// as a fallback when it is configured.
    /// </summary>
    private async Task RefreshGoveeDeviceStatesAsync(bool allowHidden = false)
    {
        if (_goveeStateRefreshInProgress)
        {
            _goveeStateRefreshPending = true;
            _goveeStateRefreshPendingAllowHidden |= allowHidden;
            return;
        }
        if (!allowHidden && (!IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized))
            return;

        var config = _config;
        if (config == null || config.Ambience.GoveeDevices.Count == 0)
            return;

        _goveeStateRefreshInProgress = true;
        try
        {
            var cloudApi = _cloudApi;
            var devices = config.Ambience.GoveeDevices.ToArray();
            var results = await Task.WhenAll(devices.Select(dev =>
                QueryCurrentGoveeDeviceStateAsync(
                    dev,
                    cloudApi,
                    _goveeManualControlRevisions.GetValueOrDefault(dev))));

            // LoadConfig can replace the config while network queries are in flight.
            if (!ReferenceEquals(_config, config))
                return;

            bool detectedPoweredOn = false;
            bool stateChanged = false;
            var changedPowerStates = new List<string>();
            _loading = true;
            try
            {
                foreach (var result in results)
                {
                    if (!result.HasValue) continue;

                    var (device, on, brightness, queryRevision) = result.Value;
                    if (_goveeManualControlRevisions.GetValueOrDefault(device) != queryRevision)
                        continue;

                    bool powerChanged = device.PoweredOn != on;
                    detectedPoweredOn |= on && powerChanged && device.SyncWithAmpUp;
                    stateChanged |= powerChanged;
                    if (powerChanged)
                        changedPowerStates.Add($"{device.Name}={(on ? "on" : "off")}");
                    device.PoweredOn = on;

                    bool reflectDeviceBrightness = brightness > 0
                        && (AmbienceSync.GetSegmentCount(device) == 0 || !device.UseSegmentProtocol);
                    if (reflectDeviceBrightness)
                        device.BrightnessScale = Math.Clamp(brightness, 1, 100);

                    if (_goveePowerControls.TryGetValue(device, out var powerControl))
                        powerControl.IsChecked = on;

                    if (reflectDeviceBrightness
                        && _goveeBrightnessControls.TryGetValue(device, out var brightnessControls))
                    {
                        brightnessControls.Slider.Value = device.BrightnessScale;
                        brightnessControls.Label.Text = $"{device.BrightnessScale}%";
                    }
                }
            }
            finally
            {
                _loading = false;
            }

            UpdateTopBarStatus();

            if (stateChanged)
            {
                _sync?.UpdateConfig(config.Ambience);
                _onSave?.Invoke(config);
                Logger.Log($"[Room] Govee power state updated: {string.Join(", ", changedPowerStates)}.");
            }

            // The saved effect may have been suppressed earlier in startup
            // because every device still had a stale PoweredOn=false value.
            // Once an external-on state is detected, start it immediately.
            if (detectedPoweredOn
                && _roomRgb == null
                && !config.Ambience.ScreenSync.Enabled
                && !string.IsNullOrWhiteSpace(config.Ambience.RoomEffect))
            {
                Logger.Log($"[Room] External Govee power-on detected; resuming {config.Ambience.RoomEffect}.");
                if (string.Equals(config.Ambience.RoomEffect, RoomTemperaturePatternId, StringComparison.OrdinalIgnoreCase))
                    SendRoomTemperature(config.Ambience.RoomTemperatureKelvin);
                else
                    StartRoomPattern(config.Ambience.RoomEffect);
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] Govee state refresh failed: {ex.Message}");
        }
        finally
        {
            _goveeStateRefreshInProgress = false;

            if (_goveeStateRefreshPending)
            {
                bool pendingAllowHidden = _goveeStateRefreshPendingAllowHidden;
                _goveeStateRefreshPending = false;
                _goveeStateRefreshPendingAllowHidden = false;
                _ = Dispatcher.BeginInvoke(new Action(() =>
                    _ = RefreshGoveeDeviceStatesAsync(pendingAllowHidden)));
            }
        }
    }

    private void MarkGoveeManualControl(GoveeDeviceConfig device)
        => _goveeManualControlRevisions[device] = _goveeManualControlRevisions.GetValueOrDefault(device) + 1;

    /// <summary>
    /// Sends a per-device power command without letting an active RGBIC segment
    /// frame keep the LEDs illuminated. H61A0 additionally receives a cloud-off
    /// fallback because its LAN controller can report off while retaining the
    /// last Razer frame on the physical rope.
    /// </summary>
    private async Task SendGoveePowerCommandAsync(GoveeDeviceConfig? device, bool on)
    {
        if (device == null || _config == null) return;

        MarkGoveeManualControl(device);
        bool hasLan = !string.IsNullOrWhiteSpace(device.Ip);
        if (hasLan)
        {
            _sync?.ClearSegmentTracking(device.Ip);
            await AmbienceSync.SendDevicePowerAsync(device, on);
            if (on) _sync?.ClearSegmentTracking(device.Ip);
        }

        bool isH61A0OffFallback = !on
            && string.Equals(device.Sku?.Trim(), "H61A0", StringComparison.OrdinalIgnoreCase);
        bool needsCloud = !hasLan || isH61A0OffFallback;
        if (!needsCloud
            || string.IsNullOrWhiteSpace(device.DeviceId)
            || string.IsNullOrWhiteSpace(device.Sku))
            return;

        string apiKey = _config.Ambience.GoveeApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Logger.Log($"[Room] Cloud power fallback skipped for {device.Name}: missing API key.");
            return;
        }

        try
        {
            // A one-shot client cannot be disposed by a concurrent config reload,
            // which previously produced ObjectDisposedException during state refresh.
            using var api = new GoveeCloudApi(apiKey);
            bool ok = await api.ControlDeviceAsync(
                device.DeviceId, device.Sku, GoveeCloudApi.TurnOnOff(on));
            Logger.Log($"[Room] Govee power {device.Name}={(on ? "on" : "off")}: "
                + $"LAN={(hasLan ? "sent" : "n/a")}, cloud={(ok ? "sent" : "failed")}.");
        }
        catch (Exception ex)
        {
            Logger.Log($"[Room] Govee cloud power fallback failed for {device.Name}: {ex.Message}");
        }
    }

    private static async Task<(GoveeDeviceConfig Device, bool On, int Brightness, int Revision)?>
        QueryCurrentGoveeDeviceStateAsync(GoveeDeviceConfig device, GoveeCloudApi? cloudApi, int revision)
    {
        if (!string.IsNullOrWhiteSpace(device.Ip))
        {
            var lanState = await AmbienceSync.GetDeviceStatusAsync(device.Ip);
            if (lanState.HasValue)
                return (device, lanState.Value.On, lanState.Value.Brightness, revision);
        }

        if (cloudApi != null
            && !string.IsNullOrWhiteSpace(device.DeviceId)
            && !string.IsNullOrWhiteSpace(device.Sku))
        {
            var cloudState = await cloudApi.GetDeviceStateAsync(device.DeviceId, device.Sku);
            if (cloudState != null && cloudState.Online)
                return (device, cloudState.On, cloudState.Brightness, revision);
        }

        return null;
    }

    public void UpdateDeviceBrightness(string ip, float normalized, bool poweredOn)
    {
        if (!_deviceControls.TryGetValue(ip, out var controls)) return;
        _loading = true;
        controls.onOff.IsChecked = poweredOn;
        controls.brightness.Value = Math.Max(1, (int)Math.Round(normalized * 100));
        _loading = false;
    }

    public void UpdateAllDeviceBrightness(float normalized, bool poweredOn)
    {
        _loading = true;
        foreach (var (_, controls) in _deviceControls)
        {
            controls.onOff.IsChecked = poweredOn;
            controls.brightness.Value = Math.Max(1, (int)Math.Round(normalized * 100));
        }
        _loading = false;
    }

    private async Task QueryDeviceStateAsync(string ip, CheckBox onOffCheck, StyledSlider brightnessSlider)
    {
        try
        {
            var status = await AmbienceSync.GetDeviceStatusAsync(ip);
            if (status == null) return;

            var dev = _config?.Ambience.GoveeDevices.FirstOrDefault(d => d.Ip == ip);
            if (dev != null)
            {
                dev.PoweredOn = status.Value.On;
                if (AmbienceSync.GetSegmentCount(dev) == 0 || !dev.UseSegmentProtocol)
                    dev.BrightnessScale = Math.Clamp(status.Value.Brightness, 1, 100);
            }

            Dispatcher.Invoke(() =>
            {
                _loading = true;
                onOffCheck.IsChecked = status.Value.On;
                bool useConfiguredBrightness = dev != null
                    && AmbienceSync.GetSegmentCount(dev) > 0
                    && dev.UseSegmentProtocol;
                brightnessSlider.Value = useConfiguredBrightness
                    ? Math.Clamp(dev!.BrightnessScale, 0, 100)
                    : Math.Max(1, status.Value.Brightness);
                _loading = false;
            });
        }
        catch (Exception ex)
        {
            Logger.Log($"[Ambience] Device state query failed ({ip}): {ex.Message}");
        }
    }

    // ── LAN/Cloud routing ──────────────────────────────────────────────

    private string? FindLanIp(GoveeDeviceInfo device)
    {
        if (_config == null || !_config.Ambience.GoveeEnabled) return null;
        foreach (var lan in _config.Ambience.GoveeDevices)
        {
            if (!string.IsNullOrWhiteSpace(lan.DeviceId) && lan.DeviceId == device.Device)
                return lan.Ip;
            if (!string.IsNullOrWhiteSpace(lan.Sku) && lan.Sku == device.Sku)
                return lan.Ip;
        }
        return null;
    }

    private GoveeDeviceConfig? FindGoveeDeviceConfig(GoveeDeviceInfo device, string? overrideIp = null)
    {
        if (_config == null) return null;

        string? lanIp = overrideIp ?? FindLanIp(device);
        if (!string.IsNullOrWhiteSpace(lanIp))
        {
            var byIp = _config.Ambience.GoveeDevices.FirstOrDefault(d => d.Ip == lanIp);
            if (byIp != null) return byIp;
        }

        if (!string.IsNullOrWhiteSpace(device.Device))
        {
            var byDeviceId = _config.Ambience.GoveeDevices.FirstOrDefault(d => d.DeviceId == device.Device);
            if (byDeviceId != null) return byDeviceId;
        }

        if (!string.IsNullOrWhiteSpace(device.Sku))
            return _config.Ambience.GoveeDevices.FirstOrDefault(d => d.Sku == device.Sku && d.Name == device.DeviceName);

        return null;
    }

    private static async Task SafeCloudCall(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { Logger.Log($"[Ambience] Cloud API error: {ex.Message}"); }
    }

    // ── Panel dimming (Screen Sync active) ─────────────────────────────

    private void SetDevicePanelDimmed(bool syncActive)
    {
        // All cards stay interactive — scenes/devices work independently of Screen Sync
    }

    // ── Setup card ──────────────────────────────────────────────────────

    private Border MakeSetupCard(string title, string description, string buttonText, Action onClick)
    {
        var card = new Border
        {
            Style = FindStyle("CardPanel") as Style,
            Margin = new Thickness(0, 0, 0, 12),
        };
        var stack = new StackPanel();
        card.Child = stack;

        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = FindBrush("TextPrimaryBrush"),
            Margin = new Thickness(0, 0, 0, 8),
        });
        stack.Children.Add(new TextBlock
        {
            Text = description,
            Style = FindStyle("SecondaryText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14),
        });
        var btn = new Button
        {
            Content = buttonText,
            Padding = new Thickness(16, 6, 16, 6),
            FontSize = 12,
        };
        btn.Click += (_, _) => onClick();
        stack.Children.Add(btn);

        return card;
    }

    // ── Save ──────────────────────────────────────────────────────────

    private void QueueSave()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void Save()
    {
        if (_config == null || _onSave == null || _loading) return;
        _onSave(_config);
    }

    // ── UI Helpers ────────────────────────────────────────────────────

    /// <summary>Quiet grey section label (matches UiKit.SectionHeader). The accent bar is kept
    /// as a collapsed element so existing (bar, label) call sites stay unchanged.</summary>
    private (Border bar, TextBlock label) MakeSectionHeader(string text)
    {
        var bar = new Border { Visibility = Visibility.Collapsed };
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _sectionHeaders.Add((bar, label));
        return (bar, label);
    }

    private StackPanel WrapHeader(Border bar, TextBlock label)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 10),
        };
        row.Children.Add(bar);
        row.Children.Add(label);
        return row;
    }

    private TextBlock MakeSubLabel(string text) => new()
    {
        Text = text,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 8, 0),
    };

    private Border MakeSeparator() => new()
    {
        Height = 1,
        Background = FindBrush("CardBorderBrush"),
        Margin = new Thickness(0, 4, 0, 12),
    };

    private Border MakeSectionCard(string title, params UIElement[] children)
    {
        var content = new StackPanel();
        var (bar, label) = MakeSectionHeader(title);
        content.Children.Add(WrapHeader(bar, label));
        foreach (var child in children)
            content.Children.Add(child);
        // One box per section: fill only, no outline.
        var border = new Border
        {
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 10),
            Child = content,
        };
        border.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        return border;
    }

    private TextBlock MakeErrorText(string text) => new()
    {
        Text = text,
        Foreground = FindBrush("DangerRedBrush"),
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 8),
    };

    // ── Accent color refresh ──────────────────────────────────────────

    private void RefreshAccentColors()
    {
        // Section headers are quiet grey labels (DynamicResource) — nothing to recolor.
    }

    // ── Resource helpers ──────────────────────────────────────────────

    private Brush FindBrush(string key) => (Brush)(FindResource(key) ?? Brushes.White);
    private Style? FindStyle(string key) => FindResource(key) as Style;
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
