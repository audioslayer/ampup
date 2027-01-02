using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using AmpUp.Controls;
using AmpUp.Core.Services;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

// Tabs, loading and saving. The tabs themselves are in SettingsView.Devices / .General / .Profiles / .Integrations.cs.
public partial class SettingsView : UserControl
{
    private AppConfig? _config;
    private Action<AppConfig>? _onSave;
    private CorsairSync? _corsairSyncRef;
    private SignalRgbBridgeService? _signalRgbBridgeRef;
    public Action? OnNavigateToOverview { get; set; }
    public Action<string>? OnEditProfile { get; set; }
    public Action? OnHardwareModeChangedExternal { get; set; }
    private readonly DispatcherTimer _debounceTimer;
    private bool _loading;
    private bool _loadingSignalRgbProfileMapping;
    private bool _configLoaded;
    private bool _turnUpConnected;
    private bool _streamControllerConnected;
    private static readonly string[] SettingsTabTitles = { "Devices", "General", "Profiles", "Integrations" };
    private int _settingsTabIndex;
    private const int DevicesTabIndex = 0, GeneralTabIndex = 1, ProfilesTabIndex = 2, IntegrationsTabIndex = 3;

    public SettingsView()
    {
        InitializeComponent();
        BindReveal(ChkSignalRgbProfileSync, SignalRgbProfileSyncPanel);

        _debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            CollectAndSave();
        };

        InitDevicesPage();
        InitGeneralPage();
        InitProfilesPage();
        InitIntegrationsPage();

        // Home Assistant
        TxtHaUrl.TextChanged += OnValueChanged;
        TxtHaToken.PasswordChanged += OnPasswordChanged;
        BtnHaTest.Click += OnHaTest;
        BtnHaRefresh.Click += OnHaRefresh;
        OnSwitch(ChkHaEnabled, RefreshHaStatus);

        // Govee
        ChkGoveeEnabled.Checked += OnGoveeEnabledChanged;
        ChkGoveeEnabled.Unchecked += OnGoveeEnabledChanged;
        BtnGoveeScan.Click += OnGoveeScan;
        BtnGoveeRestoreRemoved.Click += OnGoveeRestoreRemoved;
        BtnGoveeLanHelp.Click += (_, _) => GlassDialog.ShowInfo(
            "Enable LAN Control in the Govee Home app:\n\n" +
            "1. Open Govee Home on your phone\n" +
            "2. Tap the device → ⚙ Settings\n" +
            "3. Find \"LAN Control\" and toggle ON\n" +
            "4. Repeat for each device\n\n" +
            "Then click Find lights again.",
            owner: Window.GetWindow(this));
        ChkGoveeCloudEnabled.Checked += OnGoveeCloudEnabledChanged;
        ChkGoveeCloudEnabled.Unchecked += OnGoveeCloudEnabledChanged;
        TxtGoveeApiKey.PasswordChanged += OnPasswordChanged;

        // OBS Studio
        TxtObsHost.TextChanged += OnValueChanged;
        TxtObsPort.TextChanged += OnValueChanged;
        TxtObsPassword.PasswordChanged += OnPasswordChanged;
        ChkObsReplayFlash.Checked += OnValueChanged;
        ChkObsReplayFlash.Unchecked += OnValueChanged;
        BtnObsTest.Click += OnObsTest;
        OnSwitch(ChkObsEnabled, RefreshObsStatus);

        // VoiceMeeter
        BtnVmBrowse.Click += OnVmBrowse;
        BtnVmAutomatic.Click += (_, _) =>
        {
            if (_loading || _config == null) return;
            TxtVmInstallFolder.Text = "";
            CollectAndSave();
        };

        // Corsair iCUE
        ChkCorsairEnabled.Checked += OnCorsairEnabledChanged;
        ChkCorsairEnabled.Unchecked += OnCorsairEnabledChanged;
        ChkLogitechEnabled.Checked += OnLogitechEnabledChanged;
        ChkLogitechEnabled.Unchecked += OnLogitechEnabledChanged;
        ChkFiioEnabled.Checked += OnFiioEnabledChanged;
        ChkFiioEnabled.Unchecked += OnFiioEnabledChanged;
        ChkPcLightsEnabled.Checked += OnPcLightsEnabledChanged;
        ChkPcLightsEnabled.Unchecked += OnPcLightsEnabledChanged;
        BtnRemovePawnIo.Click += OnRemovePawnIo;
        OnSwitch(ChkVmEnabled, RefreshVmStatus);

        // SignalRGB
        ChkSignalRgbEnabled.Checked += OnSignalRgbEnabledChanged;
        ChkSignalRgbEnabled.Unchecked += OnSignalRgbEnabledChanged;
        ChkSignalRgbProfileSync.Checked += OnValueChanged;
        ChkSignalRgbProfileSync.Unchecked += OnValueChanged;
        TxtSignalRgbProfileEffect.TextChanged += OnSignalRgbProfileMappingChanged;
        TxtSignalRgbProfileLayout.TextChanged += OnSignalRgbProfileMappingChanged;
        BtnSignalRgbApplyProfileSync.Click += OnSignalRgbApplyProfileSync;
        BtnSignalRgbPickEffect.Click += (_, _) => ShowSignalEffects(SignalEffectScroll.Visibility != Visibility.Visible);
        BtnSignalRgbInstallPlugin.Click += OnSignalRgbInstallPlugin;
        BtnSignalRgbOpenPluginFolder.Click += OnSignalRgbOpenPluginFolder;

        // Discord and Spotify
        BtnDiscordConnect.Click += OnDiscordConnect;
        BtnDiscordDisconnect.Click += OnDiscordDisconnect;
        BtnDiscordJoinCommunity.Click += (_, _) => OpenDiscordCommunity();
        BtnDiscordJoinCommunity.Visibility = string.IsNullOrWhiteSpace(DiscordRpcIntegration.CommunityInviteUrl)
            ? Visibility.Collapsed
            : Visibility.Visible;
        TxtSpotifyClientId.TextChanged += OnValueChanged;
        BtnSpotifyConnect.Click += OnSpotifyConnect;
        BtnSpotifyDisconnect.Click += OnSpotifyDisconnect;

        BuildSettingsTabs();
        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(RepaintAccent);
        IsVisibleChanged += (_, _) => { if (IsVisible && _configLoaded) ShowTabContent(); };
    }

    /// <summary>Update the status and save when an integration is turned on or off.</summary>
    private void OnSwitch(SettingsSwitch sw, Action refresh)
    {
        RoutedEventHandler changed = (sender, e) =>
        {
            if (_loading) return;
            refresh();
            RefreshIntegrationBody();
            OnValueChanged(sender, e);
        };
        sw.Checked += changed;
        sw.Unchecked += changed;
    }

    /// <summary>Redraw everything that's tinted in code. The rest follows the theme by itself.</summary>
    private void RepaintAccent()
    {
        PaintStageGlows();
        SldN3IdleSleep.AccentColor = ThemeManager.Accent;
        foreach (var sw in new[] { ChkStartWithWindows, ChkAutoSuggestLayout, ChkHaEnabled, ChkObsEnabled, ChkObsReplayFlash, ChkVmEnabled,
                     ChkCorsairEnabled, ChkLogitechEnabled, ChkFiioEnabled, ChkPcLightsEnabled, ChkSignalRgbEnabled, ChkSignalRgbProfileSync, ChkGoveeEnabled, ChkGoveeCloudEnabled })
            sw.Repaint();
        if (_config == null) return;
        RefreshDevicesPage();
        BuildFileTiles();
        BuildAccentSwatches();
        UpdateLookPreview();
        BuildProfileTiles();
        PaintSignalRgb();
        RefreshIntegrationNav();
    }

    /// <summary>Show <paramref name="panel"/> only while <paramref name="sw"/> is on.</summary>
    private static void BindReveal(SettingsSwitch sw, FrameworkElement panel)
    {
        void Apply() => panel.Visibility = sw.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        sw.Checked += (_, _) => Apply();
        sw.Unchecked += (_, _) => Apply();
        Apply();
    }

    private void BuildSettingsTabs()
    {
        MaterialIconKind[] icons =
        {
            MaterialIconKind.Devices, MaterialIconKind.CogOutline,
            MaterialIconKind.AccountSwitchOutline, MaterialIconKind.Apps,
        };
        SettingsIconHost.Content = AmpUp.Controls.UiKit.PageIcon(Material.Icons.MaterialIconKind.CogOutline);
        for (int i = 0; i < SettingsTabTitles.Length; i++)
            SettingsDock.AddItem(SettingsTabTitles[i].ToLowerInvariant(), SettingsTabTitles[i].ToUpperInvariant(), icons[i], SettingsTabTitles[i]);
        SettingsDock.SelectionChanged += (_, _) =>
        {
            if (SettingsDock.SelectedIndex >= 0 && SettingsDock.SelectedIndex != _settingsTabIndex)
                SelectSettingsTab(SettingsDock.SelectedIndex);
        };

        SelectSettingsTab(_settingsTabIndex, scrollToTop: false);
    }

    private void SelectSettingsTab(int index, bool scrollToTop = true)
    {
        _settingsTabIndex = Math.Clamp(index, 0, SettingsTabTitles.Length - 1);
        SettingsDock.SelectedIndex = _settingsTabIndex;

        Visibility On(int tab) => _settingsTabIndex == tab ? Visibility.Visible : Visibility.Collapsed;
        ConnectionCard.Visibility = DevicesStatusPill.Visibility = On(DevicesTabIndex);
        GeneralPage.Visibility = On(GeneralTabIndex);
        ProfilesPage.Visibility = On(ProfilesTabIndex);
        // Which service shows is SelectIntegration's job; the choice survives tab switches.
        IntegrationsCard.Visibility = On(IntegrationsTabIndex);
        if (_configLoaded) ShowTabContent();

        if (scrollToTop)
            SettingsScrollViewer.ScrollToTop();
    }

    /// <summary>The parts of the open tab that take some time to draw, so only when they're on screen.</summary>
    private void ShowTabContent()
    {
        if (_settingsTabIndex == DevicesTabIndex) RefreshN3Keys();
        else if (_settingsTabIndex == GeneralTabIndex) BuildCardThemeSwatches();
        else if (_settingsTabIndex == ProfilesTabIndex) BuildProfileTiles();
        else
        {
            RefreshCorsairStatus();
            RefreshLogitechStatus();
            RefreshFiioStatus();
            RefreshPcLightsStatus();
        }
    }

    // ── Layout helpers ─────────────────────────────────────────────────

    /// <summary>As many columns as fit, each at least <paramref name="minWidth"/> wide.</summary>
    private static void AutoColumns(UniformGrid grid, double minWidth, int max)
    {
        void Apply() => grid.Columns = Math.Clamp((int)(grid.ActualWidth / minWidth), 1, max);
        grid.SizeChanged += (_, e) => { if (e.WidthChanged) Apply(); };
        Apply();
    }

    /// <summary>Two parts side by side in the given shares, or below each other when there's no room.</summary>
    /// <returns>Call it after showing or hiding the left part.</returns>
    private static Action SideBySide(Grid host, FrameworkElement left, FrameworkElement right, double leftShare, double rightShare, double breakpoint)
    {
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < 3; i++) host.ColumnDefinitions.Add(new ColumnDefinition());
        void Apply()
        {
            bool both = left.Visibility == Visibility.Visible;
            bool wide = both && host.ActualWidth >= breakpoint;
            host.ColumnDefinitions[0].Width = new GridLength(leftShare, GridUnitType.Star);
            host.ColumnDefinitions[1].Width = new GridLength(wide ? 12 : 0);
            host.ColumnDefinitions[2].Width = wide ? new GridLength(rightShare, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(right, wide ? 2 : 0);
            Grid.SetRow(right, wide || !both ? 0 : 1);
        }
        host.SizeChanged += (_, e) => { if (e.WidthChanged) Apply(); };
        Apply();
        return Apply;
    }

    private static void AddHelp(StackPanel head, string text, string? title = null)
    {
        var tip = UiKit.HelpTip(text, title);
        tip.Margin = new Thickness(6, 0, 0, 0);
        head.Children.Add(tip);
    }

    private static CatalogItem Item(string title, string? description, MaterialIconKind kind, Color? color = null, ImageSource? image = null)
        => new(title, title, description, kind, color ?? ThemeManager.Accent, "", Image: image);

    // ── Load ───────────────────────────────────────────────────────────

    public void LoadConfig(AppConfig config, Action<AppConfig> onSave)
    {
        _loading = true;
        _config = config;
        _onSave = onSave;

        TxtSerialPort.Text = config.Serial.Port;
        TxtBaudRate.Text = config.Serial.Baud.ToString();
        _mode = config.HardwareMode;
        _turnUpDrawing.Config = config;
        _turnUpDrawing.ShowButtons(config);
        int sleep = NearestN3IdleStopIndex(config.N3.IdleSleepSeconds);
        SldN3IdleSleep.Value = sleep;
        TxtN3IdleSleepLabel.Text = FormatN3IdleDuration(N3IdleStops[sleep]);
        RefreshPortList();
        RefreshDevicesPage();
        ChkStartWithWindows.IsChecked = config.StartWithWindows;
        ChkAutoSuggestLayout.IsChecked = config.AutoSuggestLayout;

        // Home Assistant
        ChkHaEnabled.IsChecked = config.HomeAssistant.Enabled;
        TxtHaUrl.Text = config.HomeAssistant.Url;
        TxtHaToken.Password = config.HomeAssistant.Token;
        RefreshHaStatus();

        // Auto-test HA connection if enabled
        if (config.HomeAssistant.Enabled && !string.IsNullOrWhiteSpace(config.HomeAssistant.Token))
            _ = AutoTestHaAsync();

        // OBS Studio
        ChkObsEnabled.IsChecked = config.Obs.Enabled;
        TxtObsHost.Text = config.Obs.Host;
        TxtObsPort.Text = config.Obs.Port.ToString();
        TxtObsPassword.Password = config.Obs.Password;
        ChkObsReplayFlash.IsChecked = config.Obs.FlashOnReplaySave;
        RefreshObsStatus();

        // VoiceMeeter
        ChkVmEnabled.IsChecked = config.VoiceMeeter.Enabled;
        TxtVmInstallFolder.Text = config.VoiceMeeter.InstallDirectory;
        RefreshVmStatus();

        // Corsair iCUE
        ChkCorsairEnabled.IsChecked = config.Corsair.Enabled;
        RefreshCorsairStatus();
        ChkLogitechEnabled.IsChecked = config.Logitech.Enabled;
        RefreshLogitechStatus();
        ChkPcLightsEnabled.IsChecked = config.PcLights.Enabled;
        RefreshPcLightsStatus();
        ChkFiioEnabled.IsChecked = config.Fiio.Enabled;
        RefreshFiioStatus();

        // SignalRGB
        ChkSignalRgbEnabled.IsChecked = config.SignalRgb.Enabled;
        _signalShape = NormalizeSignalRgbCanvasShape(config.SignalRgb.CanvasShape);
        LoadSignalRgbIgnoredKnobs(config.SignalRgb.IgnoredLedIndexes);
        ChkSignalRgbProfileSync.IsChecked = config.SignalRgb.ProfileSyncEnabled;
        LoadSignalRgbProfileMappings(config);
        RefreshSignalRgbStatus();

        // Spotify
        TxtSpotifyClientId.Text = config.Spotify.ClientId;
        RefreshDiscordStatus();
        RefreshSpotifyStatus();

        // Govee
        ChkGoveeEnabled.IsChecked = config.Ambience.GoveeEnabled;
        GoveeLanSection.Visibility = config.Ambience.GoveeEnabled ? Visibility.Visible : Visibility.Collapsed;
        ChkGoveeCloudEnabled.IsChecked = config.Ambience.GoveeCloudEnabled;
        GoveeCloudSection.Visibility = config.Ambience.GoveeCloudEnabled ? Visibility.Visible : Visibility.Collapsed;
        TxtGoveeApiKey.Password = config.Ambience.GoveeApiKey;
        RefreshGoveeStatus();
        RefreshGoveeCloudStatus();
        RefreshGoveeDeviceList();
        RefreshGoveeHiddenDevicesUi();
        RefreshGoveeAmbienceHint();

        BuildFileTiles();
        BuildAccentSwatches();
        UpdateLookPreview();
        PaintSignalRgb();
        LoadIntegrationIcons(config.VoiceMeeter.InstallDirectory);

        _loading = false;
        _configLoaded = true;
        RefreshIntegrationNav();
        RefreshIntegrationBody();
        ShowTabContent();
    }

    public void SetAmbienceSync(AmbienceSync sync) => _ambienceSync = sync;

    public void SetSignalRgbBridge(SignalRgbBridgeService bridge)
    {
        _signalRgbBridgeRef = bridge;
        bridge.StatusChanged += _ => Dispatcher.BeginInvoke(RefreshSignalRgbStatus);
        RefreshSignalRgbStatus();
    }

    private void OnValueChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender == TxtGoveeApiKey) RefreshGoveeCloudStatus();
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    // ── Save ───────────────────────────────────────────────────────────

    private void CollectAndSave()
    {
        if (_config == null || _onSave == null || !_configLoaded) return;

        _config.Serial.Port = TxtSerialPort.Text.Trim();
        if (int.TryParse(TxtBaudRate.Text.Trim(), out var baud))
            _config.Serial.Baud = baud;
        _config.HardwareMode = _mode;

        _config.StartWithWindows = ChkStartWithWindows.IsChecked == true;
        _config.AutoSuggestLayout = ChkAutoSuggestLayout.IsChecked == true;

        // Integrations
        _config.HomeAssistant.Enabled = ChkHaEnabled.IsChecked == true;
        _config.HomeAssistant.Url = TxtHaUrl.Text.Trim();
        _config.HomeAssistant.Token = TxtHaToken.Password;

        // OBS Studio
        _config.Obs.Enabled = ChkObsEnabled.IsChecked == true;
        _config.Obs.Host = TxtObsHost.Text.Trim();
        if (int.TryParse(TxtObsPort.Text.Trim(), out var obsPort))
            _config.Obs.Port = obsPort;
        _config.Obs.Password = TxtObsPassword.Password;
        _config.Obs.FlashOnReplaySave = ChkObsReplayFlash.IsChecked == true;

        // Govee
        _config.Ambience.GoveeEnabled = ChkGoveeEnabled.IsChecked == true;
        _config.Ambience.GoveeCloudEnabled = ChkGoveeCloudEnabled.IsChecked == true;
        _config.Ambience.GoveeApiKey = TxtGoveeApiKey.Password;
        _config.Spotify.ClientId = TxtSpotifyClientId.Text.Trim();

        // VoiceMeeter
        _config.VoiceMeeter.Enabled = ChkVmEnabled.IsChecked == true;
        _config.VoiceMeeter.InstallDirectory = TxtVmInstallFolder.Text.Trim();

        // Corsair iCUE
        _config.Corsair.Enabled = ChkCorsairEnabled.IsChecked == true;
        _config.Logitech.Enabled = ChkLogitechEnabled.IsChecked == true;
        _config.Fiio.Enabled = ChkFiioEnabled.IsChecked == true;
        _config.PcLights.Enabled = ChkPcLightsEnabled.IsChecked == true;

        // SignalRGB
        _config.SignalRgb.Enabled = ChkSignalRgbEnabled.IsChecked == true;
        _config.SignalRgb.CanvasShape = _signalShape;
        _config.SignalRgb.IgnoredLedIndexes = GetSignalRgbIgnoredLedIndexes();
        _config.SignalRgb.ProfileSyncEnabled = ChkSignalRgbProfileSync.IsChecked == true;
        SaveCurrentSignalRgbProfileMapping();

        _onSave(_config);
    }

}

