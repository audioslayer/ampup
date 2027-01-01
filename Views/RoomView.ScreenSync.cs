using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Engine;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// The Screen sync tab: the captured monitor on a stage with its live colors, the settings beside
/// it, and below which part of the screen each light follows.
/// </summary>
public partial class RoomView
{
    private static readonly Color ScreenColor = Color.FromRgb(0x44, 0x8A, 0xFF);

    private void StopScreenSyncPreviewTimers()
    {
        _screenSyncStatusTimer?.Stop();
        _screenSyncStatusTimer = null;
        _screenSyncPreviewTimer?.Stop();
        _screenSyncPreviewTimer = null;
    }

    private void BuildScreenSyncTab(StackPanel stack)
    {
        if (_config == null) return;
        StopScreenSyncPreviewTimers();

        var modes = new UniformGrid2 { Margin = new Thickness(-3, 0, -3, 5) };
        bool shown = IsScreenSyncOn;
        var sync = BuildSwitchTile(MaterialIconKind.MonitorShimmer, ScreenColor, "Screen Sync", "The lights follow your screen", shown, on =>
        {
            if (_loading || _config == null) return;
            shown = on;
            ToggleScreenSync(on);
        }, out var showSync);
        var game = BuildSwitchTile(MaterialIconKind.GamepadVariant, Color.FromRgb(0xFF, 0x6B, 0x35), "Game Mode",
            "Turns Screen Sync on while you play a fullscreen game (not for browsers and video players)", _config.Ambience.GameModeEnabled, on =>
            {
                if (_loading || _config == null) return;
                _config.Ambience.GameModeEnabled = on;
                QueueSave();
            }, out _);
        sync.Margin = game.Margin = new Thickness(3);
        modes.Children.Add(sync);
        modes.Children.Add(game);
        stack.Children.Add(modes);

        // Stage and settings side by side, or below each other in a narrow window
        var stage = BuildScreenStage();
        var settings = _screenSyncSettingsPanel = BuildScreenSettings();
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        top.Children.Add(stage);
        top.Children.Add(settings);
        void Arrange()
        {
            if (top.ActualWidth < 1) return;
            bool wide = top.ActualWidth >= 860;
            Grid.SetColumnSpan(stage, wide ? 1 : 2);
            Grid.SetRow(settings, wide ? 0 : 1);
            Grid.SetColumn(settings, wide ? 1 : 0);
            Grid.SetColumnSpan(settings, wide ? 1 : 2);
            settings.Width = wide ? Math.Clamp(top.ActualWidth * 0.34, 340, 460) : double.NaN;
            settings.Margin = wide ? new Thickness(8, 0, 0, 0) : new Thickness(0, 8, 0, 0);
            stage.MinHeight = wide ? Math.Clamp(RoomScroll.ActualHeight * 0.52, 380, 700) : 320;
        }
        top.SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(); };
        stack.Children.Add(top);

        BuildScreenLights(stack);

        // Game Mode and buttons switch Screen Sync too
        _screenSyncTileStatusUpdater = (_, active) =>
        {
            if (active == shown) return;
            shown = active;
            showSync(active);
        };
        StartScreenSyncTimers();
    }

    /// <summary>Two switches side by side, below each other when narrow.</summary>
    private sealed class UniformGrid2 : System.Windows.Controls.Primitives.UniformGrid
    {
        protected override Size MeasureOverride(Size available)
        {
            Columns = available.Width >= 620 ? 2 : 1;
            return base.MeasureOverride(available);
        }
    }

    // ── Stage ─────────────────────────────────────────────────────────

    private Border BuildScreenStage()
    {
        var cfg = _config!.Ambience.ScreenSync;
        var screen = _screenEdgeControl = new ScreenEdgeControl { Height = double.NaN, MinHeight = 260, MaxHeight = 660, ScreenAspect = CapturedAspect() };
        screen.SetContentBounds(cfg.ContentBounds);
        screen.ContentBoundsChanged += bounds =>
        {
            if (_loading || _config == null) return;
            _config.Ambience.ScreenSync.ContentBounds = bounds;
            bool hasCrop = bounds.AutoDetect || bounds.LeftPct > 0 || bounds.RightPct > 0 || bounds.TopPct > 0 || bounds.BottomPct > 0;
            // Moving the crop lines means "use these": Always. Clearing them turns cropping off.
            if (hasCrop || _config.Ambience.ScreenSync.EffectiveCropMode == ScreenSyncCropMode.Always)
                SetCropMode(hasCrop ? ScreenSyncCropMode.Always : ScreenSyncCropMode.Off);
            _cropPicker.SelectedIndex = (int)_config.Ambience.ScreenSync.EffectiveCropMode;
            ApplyScreenSync();
        };
        if (_dreamSync != null)
        {
            if (_screenSyncZoneGridHandler != null) _dreamSync.OnZoneGrid -= _screenSyncZoneGridHandler;
            _screenSyncZoneGridHandler = (grid, cols, rows) => Dispatcher.BeginInvoke(() =>
            {
                _screenEdgeControl?.UpdateZoneColors(grid, cols, rows);
                ShowScreenLightColors();
            });
            _dreamSync.OnZoneGrid += _screenSyncZoneGridHandler;
        }

        _dreamStatusLabel = new TextBlock { Text = _dreamSync?.Status ?? "Stopped", FontSize = 12, FontWeight = FontWeights.SemiBold };
        _dreamStatusLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var hint = UiKit.MutedText("Drag the lines on the edges to leave bars out");
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        hint.Margin = new Thickness(0);
        var foot = new Grid { Margin = new Thickness(16, 0, 16, 12) };
        foot.Children.Add(_dreamStatusLabel);
        foot.Children.Add(hint);

        var a = ThemeManager.Accent;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var glow = new Rectangle
        {
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush(ThemeManager.WithAlpha(a, 0x3C), ThemeManager.WithAlpha(a, 0)) { RadiusX = 0.55, RadiusY = 0.65 },
        };
        Grid.SetRowSpan(glow, 2);
        Grid.SetRow(foot, 1);
        layout.Children.Add(glow);
        layout.Children.Add(screen);
        layout.Children.Add(foot);
        return ButtonsView.NewBlueprintCard(layout);
    }

    /// <summary>Shape of the captured monitor, so the picture looks like the real one.</summary>
    private double CapturedAspect()
    {
        var monitors = DisplayMonitorResolver.GetMonitors();
        int index = DisplayMonitorResolver.ResolveScreenSyncMonitorIndex(_config!.Ambience.ScreenSync);
        if (index < 0 || index >= monitors.Count || monitors[index].Bounds.Height < 1) return 16.0 / 9;
        return monitors[index].Bounds.Width / (double)monitors[index].Bounds.Height;
    }

    private void ApplyScreenSync()
    {
        if (_config == null) return;
        _dreamSync?.UpdateConfig(_config.Ambience.ScreenSync, _config.Ambience);
        QueueSave();
    }

    private void SetCropMode(ScreenSyncCropMode mode)
    {
        if (_config == null) return;
        _config.Ambience.ScreenSync.CropMode = mode;
        _config.Ambience.ScreenSync.CropBlackBars = mode != ScreenSyncCropMode.Off; // older code paths
        ApplyScreenSync();
    }

    private void StartScreenSyncTimers()
    {
        // While sync runs this one shows its status; otherwise the preview timer writes "Preview".
        _screenSyncStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _screenSyncStatusTimer.Tick += (_, _) =>
        {
            if (!IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
            if (_dreamStatusLabel != null && _dreamSync is { IsRunning: true }) _dreamStatusLabel.Text = _dreamSync.Status;
            _screenSyncTileStatusUpdater?.Invoke("", IsScreenSyncOn);
            if (_dreamSync is not { IsRunning: true }) ShowScreenLightColors(); // goes dark when it stops
        };
        _screenSyncStatusTimer.Start();

        // Low-FPS capture while sync isn't running. IsVisible walks the ancestors, so it stops the
        // moment the page or this tab isn't shown. Both timers also stop on tab switch.
        _screenSyncPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _screenSyncPreviewTimer.Tick += (_, _) =>
        {
            if (_dreamSync == null || _dreamSync.IsRunning) return;
            if (!IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
            if (_screenSyncSettingsPanel is not { IsVisible: true }) return;
            try
            {
                var grid = _dreamSync.CapturePreviewGrid();
                if (grid == null) return;
                _screenEdgeControl?.UpdateZoneColors(grid, grid.GetLength(1), grid.GetLength(0));
                if (_dreamStatusLabel != null) _dreamStatusLabel.Text = "Preview";
            }
            catch { /* preview is best-effort */ }
        };
        _screenSyncPreviewTimer.Start();

        // The tab can be (re)built while the window is hidden in the tray
        UpdateScreenSyncTimersForWindowState();
    }

    // ── Settings ──────────────────────────────────────────────────────

    private StackPanel BuildScreenSettings()
    {
        var cfg = _config!.Ambience.ScreenSync;
        var panel = new StackPanel();

        // Tile index = monitor index (Screen.AllScreens order)
        var monitors = DisplayMonitorResolver.GetMonitors();
        var tiles = new StackPanel();
        void FillMonitors()
        {
            tiles.Children.Clear();
            int current = Math.Min(DisplayMonitorResolver.ResolveScreenSyncMonitorIndex(cfg), monitors.Count - 1);
            for (int i = 0; i < monitors.Count; i++)
            {
                int index = i;
                var m = monitors[i];
                var item = new CatalogItem("", m.NumberedName, $"{m.Bounds.Width} × {m.Bounds.Height}{(m.IsPrimary ? "  ·  Primary" : "")}", MaterialIconKind.Monitor, ScreenColor, "");
                tiles.Children.Add(CatalogPanel.BuildTile(item, i == current, false, () =>
                {
                    if (_config == null) return;
                    DisplayMonitorResolver.RememberScreenSyncMonitor(_config.Ambience.ScreenSync, index);
                    ApplyScreenSync();
                    if (_screenEdgeControl != null) _screenEdgeControl.ScreenAspect = CapturedAspect();
                    FillMonitors();
                }));
            }
        }
        FillMonitors();
        var monitorHead = new DockPanel { Margin = new Thickness(0, -4, 0, 2) };
        var identify = MonitorIdentifyOverlay.CreateButton();
        DockPanel.SetDock(identify, Dock.Right);
        monitorHead.Children.Add(identify);
        var monitorTitle = PanelHeader("Monitor", null);
        monitorTitle.Margin = new Thickness(2, 0, 0, 0);
        monitorTitle.VerticalAlignment = VerticalAlignment.Center;
        monitorHead.Children.Add(monitorTitle);
        var monitorStack = new StackPanel();
        monitorStack.Children.Add(monitorHead);
        monitorStack.Children.Add(tiles);
        var monitorCard = MakeCard(monitorStack, 12);
        monitorCard.CornerRadius = new CornerRadius(12);
        monitorCard.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(monitorCard);

        SegmentedControl Choice(string[] names, int selected, Action<int> set)
        {
            var picker = new SegmentedControl { AccentColor = ThemeManager.Accent, SizeToText = true };
            foreach (var name in names) picker.AddSegment(name);
            picker.SelectedIndex = selected;
            picker.SelectionChanged += (_, _) =>
            {
                if (!_loading && _config != null && picker.SelectedIndex >= 0) set(picker.SelectedIndex);
            };
            return picker;
        }
        var capture = PanelCard("Capture", null,
            SettingLine("Frame rate", "How many times per second the screen is read.", Choice(new[] { "15", "30", "60" }, cfg.TargetFps switch { 15 => 0, 60 => 2, _ => 1 }, i =>
            {
                _config!.Ambience.ScreenSync.TargetFps = i switch { 0 => 15, 2 => 60, _ => 30 };
                ApplyScreenSync();
            })),
            SettingLine("Zones", "Into how many columns the screen is split. More zones give the lights more detail.", Choice(new[] { "4", "8", "16" }, cfg.ZoneCount switch { 4 => 0, 16 => 2, _ => 1 }, i =>
            {
                _config!.Ambience.ScreenSync.ZoneCount = i switch { 0 => 4, 2 => 16, _ => 8 };
                ApplyScreenSync();
            })),
            SettingLine("Crop bars", "Leaves the black (or grey) bars beside a video out of the light colors.\n\n"
                + "Off: always use the whole screen.\n"
                + "Auto: crop only while a browser or video player is fullscreen on this monitor, like fullscreen YouTube on an ultrawide. "
                + "Games and the desktop use the whole screen.\n"
                + "Always: always crop, using the lines on the picture of the screen (or the bars found by Amp Up).",
                _cropPicker = Choice(new[] { "Off", "Auto", "Always" }, (int)cfg.EffectiveCropMode, i => SetCropMode((ScreenSyncCropMode)i))));
        capture.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(capture);

        FrameworkElement Slider(string name, string tooltip, double min, double max, double current, Func<double, string> show, Action<double> set)
        {
            var slider = MakeSlider(min, max, current);
            var value = MakeValueText(show(current));
            slider.ValueChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                value.Text = show(slider.Value);
                set(slider.Value);
            };
            var row = SliderLine(name, slider, value);
            row.ToolTip = tooltip;
            return row;
        }
        var strength = Slider("Strength", "From a gentle pulse to a full flash", 1, 100, Math.Clamp(cfg.SoundStrength, 1, 100), v => $"{(int)v}%", v =>
        {
            _config!.Ambience.ScreenSync.SoundStrength = (int)v;
            ApplyScreenSync();
        });
        strength.Margin = new Thickness(0, 8, 0, 0);
        void ShowStrength() => strength.Visibility = cfg.SoundMode == ScreenSoundMode.Off ? Visibility.Collapsed : Visibility.Visible;
        ShowStrength();
        var soundPicker = Choice(ScreenSounds.Select(s => s.Name).ToArray(), (int)cfg.SoundMode, i =>
        {
            cfg.SoundMode = ScreenSounds[i].Mode;
            ShowStrength();
            ApplyScreenSync();
        });
        soundPicker.HorizontalAlignment = HorizontalAlignment.Left;
        var soundCard = PanelCard("React to sound", "The screen picks the colors, the sound of your PC the brightness. Works in Game Mode too.\n\n"
            + "Bass flash: every light jumps up on a bass hit, like an explosion.\n"
            + "Waves: each hit runs through your lights, one after the other.\n"
            + "VU fill: every light fills up with the loudness.\n\n"
            + "Without sound the lights just follow the screen.", soundPicker, strength);
        soundCard.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(soundCard);

        var match = UiKit.LinkRow(MaterialIconKind.EyedropperVariant, "Match colors to the screen", true, OpenMatchColors, "Adjust each light until it looks like your screen");
        match.HorizontalAlignment = HorizontalAlignment.Left;
        match.Margin = new Thickness(-6, 0, 0, 2);
        var look = new List<UIElement>
        {
            match,
            Slider("Saturation", "How strong the captured colors look. 1.0× matches the screen.", 50, 300, (int)(cfg.Saturation * 100), v => $"{v / 100:F1}×", v =>
            {
                _config!.Ambience.ScreenSync.Saturation = (float)(v / 100.0);
                ApplyScreenSync();
            }),
            Slider("Sensitivity", "Higher reacts faster to changes on the screen, lower is smoother", 1, 20, cfg.Sensitivity, v => $"{(int)v}", v =>
            {
                _config!.Ambience.ScreenSync.Sensitivity = (int)v;
                ApplyScreenSync();
            }),
        };
        if (_config.Corsair.Enabled)
            look.Add(Slider("iCUE light", "Brightness of Corsair iCUE devices", 1, 100, Math.Min(_config.Corsair.LightBrightness, 100), v => $"{(int)v}%", v =>
            {
                _config!.Corsair.LightBrightness = (int)v;
                QueueSave();
            }));
        var lookCard = PanelCard("Look", null, look.ToArray());
        lookCard.Margin = new Thickness(0);
        panel.Children.Add(lookCard);
        return panel;
    }

    internal static readonly (ScreenSoundMode Mode, string Name)[] ScreenSounds =
        { (ScreenSoundMode.Off, "Off"), (ScreenSoundMode.BassFlash, "Bass flash"), (ScreenSoundMode.Waves, "Waves"), (ScreenSoundMode.VuFill, "VU fill") };

    internal static string ScreenSoundName(ScreenSoundMode mode) => ScreenSounds.First(s => s.Mode == mode).Name;

    private void OpenMatchColors()
    {
        if (_config == null || _dreamSync == null) return;
        var cfg = _config.Ambience.ScreenSync;
        var lights = new List<MatchColorsDialog.MatchLight>();
        if (_config.Ambience.GoveeEnabled)
            foreach (var dev in _config.Ambience.GoveeDevices)
                if (!string.IsNullOrWhiteSpace(dev.Ip) && dev.PoweredOn && dev.SyncWithAmpUp && cfg.DeviceMappings.Any(m => m.DeviceIp == dev.Ip))
                    lights.Add(new(GoveeName(dev), dev.Ip, dev, RoomDevicePicture.ShapeFor(dev)));
                else if (string.IsNullOrWhiteSpace(dev.Ip) && dev.BleScreenColors && dev.PoweredOn && dev.SyncWithAmpUp && App.GoveeBle?.Handles(dev) == true)
                    lights.Add(new(GoveeName(dev), dev.DeviceId, dev, RoomDevicePicture.ShapeFor(dev)));
        if (_config.Corsair.Enabled && _corsairSync?.IsAvailable == true)
            lights.Add(new("Corsair iCUE", DreamSyncController.CorsairTarget, _config.Corsair, RoomDeviceShape.LinkHub));
        if (_config.Logitech.Enabled && App.Logitech is { } logitech)
            foreach (var device in logitech.Devices)
                if (!device.Away && _config.Logitech.Devices.FirstOrDefault(d => d.Id == device.Id) is { PoweredOn: true, SyncWithAmpUp: true } settings)
                    lights.Add(new(device.Name, device.Id, settings, ShapeFor(device)));
        if (lights.Count == 0)
        {
            GlassDialog.ShowInfo("Turn on a Govee light on your network, Corsair iCUE or a Logitech device first.", "No lights to match", Window.GetWindow(this));
            return;
        }

        ShowWithTestLights(new DreamSyncController.TestColor((255, 255, 255), lights[0].Target), () => new MatchColorsDialog(Window.GetWindow(this), lights,
            ScreenCapture.GetMonitorBounds(DisplayMonitorResolver.ResolveScreenSyncMonitorIndex(cfg)),
            color => _dreamSync.Test = color, () => cfg.Saturation, v => cfg.Saturation = (float)v));
    }

    private void OpenTestSections(GoveeDeviceConfig dev)
    {
        if (_config == null || _dreamSync == null) return;
        if (!_config.Ambience.GoveeEnabled || !dev.PoweredOn || !dev.SyncWithAmpUp)
        {
            GlassDialog.ShowInfo("Turn this light on in Amp Up first.", "The light is off", Window.GetWindow(this));
            return;
        }
        ShowWithTestLights(new DreamSyncController.TestColor(default, dev.Ip),
            () => new TestSectionsDialog(Window.GetWindow(this), dev, GoveeName(dev), color => _dreamSync.Test = color));
    }

    /// <summary>
    /// Shows a dialog that puts test colors on the lights. It needs Screen Sync to reach them, so that runs
    /// meanwhile, borrowed the way Game Mode does it: the room effect comes back afterwards.
    /// </summary>
    private void ShowWithTestLights(DreamSyncController.TestColor first, Func<DialogFrame> dialog)
    {
        if (_config == null || _dreamSync == null) return;
        var cfg = _config.Ambience.ScreenSync;
        bool wasOn = cfg.Enabled;
        string corsairMode = _config.Corsair.LightSyncMode;
        if (!wasOn)
        {
            StopRoomPatternForScreenSync();
            cfg.Enabled = true;
            _config.Ambience.GameModeOwnsScreenSync = true; // turned off again at the next start if we don't get to it
        }
        _config.Corsair.LightSyncMode = "dreamview";
        _dreamSync.Test = first;
        _dreamSync.UpdateConfig(cfg, _config.Ambience);
        try
        {
            dialog().ShowDialog();
        }
        finally
        {
            _dreamSync.Test = null;
            _config.Corsair.LightSyncMode = corsairMode;
            if (!wasOn)
            {
                _config.Ambience.GameModeOwnsScreenSync = false;
                cfg.Enabled = false;
                _dreamSync.UpdateConfig(cfg, _config.Ambience);
                _sync?.ClearAllSegmentTracking();
                RestartRoomEffectAfterScreenSync();
                Dispatcher.BeginInvoke(() => // nothing plays: iCUE would stay on the last test color
                {
                    if (_config.Corsair.LightSyncMode == "static" || _roomRgb == null && !_config.Ambience.LinkToLights && _config.Corsair.LightSyncMode != "off")
                        ApplyCorsairStaticColor(GetSavedCorsairStaticColor(), persistColor: false);
                });
            }
            QueueSave();
            RebuildRoomTabContent(); // saturation, white balance or sections may have changed
        }
    }
    private SegmentedControl _cropPicker = null!;

    // ── Which light follows which part ────────────────────────────────

    private static readonly (ZoneSide Side, string Name, Rect Part)[] ScreenParts =
    {
        (ZoneSide.Full, "Whole screen", new Rect(0, 0, 1, 1)),
        (ZoneSide.Left, "Left side", new Rect(0, 0, 0.25, 1)),
        (ZoneSide.Right, "Right side", new Rect(0.75, 0, 0.25, 1)),
        (ZoneSide.Top, "Top edge", new Rect(0, 0, 1, 0.25)),
        (ZoneSide.Bottom, "Bottom edge", new Rect(0, 0.75, 1, 0.25)),
        (ZoneSide.LeftVertical, "Left edge, for upright lights", new Rect(0, 0, 0.12, 1)),
        (ZoneSide.RightVertical, "Right edge, for upright lights", new Rect(0.88, 0, 0.12, 1)),
    };

    private void BuildScreenLights(StackPanel stack)
    {
        _screenLightPictures.Clear();
        var lights = _config!.Ambience.GoveeDevices.Where(d => !string.IsNullOrWhiteSpace(d.Ip) || App.GoveeBle?.Handles(d) == true && AmpUp.Services.GoveeBleController.CanFollowScreen(d)).ToList();
        var head = UiKit.SectionHeader("Lights", lights.Count == 0 ? "" : $"{lights.Count}");
        head.Margin = new Thickness(head.Margin.Left, 12, 0, head.Margin.Bottom);
        stack.Children.Add(head);
        if (lights.Count == 0)
        {
            stack.Children.Add(UiKit.EmptyState(MaterialIconKind.LightbulbGroupOutline, "No Govee lights on your network yet",
                "Lights that Amp Up reaches over your network show up here, so you can pick the part of the screen each one follows."));
            return;
        }
        var cards = new FlowColumns { MinColumnWidth = 320, MaxColumnWidth = 520 };
        foreach (var dev in lights) cards.Children.Add(string.IsNullOrWhiteSpace(dev.Ip) ? BuildBluetoothLightCard(dev) : BuildScreenLightCard(dev));
        ShowScreenLightColors();
        stack.Children.Add(cards);
    }

    private readonly List<(GoveeDeviceConfig Light, RoomDevicePicture Picture)> _screenLightPictures = new();

    /// <summary>The pictures on the cards glow in what Screen Sync sends to the lights.</summary>
    private void ShowScreenLightColors()
    {
        foreach (var (light, picture) in _screenLightPictures)
            picture.ShowBright(light.PoweredOn && light.SyncWithAmpUp ? _dreamSync?.ColorsOf(string.IsNullOrWhiteSpace(light.Ip) ? light.DeviceId : light.Ip)?.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToArray() : null);
    }

    /// <summary>The part of the screen a light gets from its place in the room layout. Null = it isn't in there.</summary>
    private string? PlacedPart(GoveeDeviceConfig dev, out Rect? part)
    {
        part = null;
        if (_config?.RoomLayout.Monitor == null) return null;
        var mapper = new AmpUp.Core.Engine.ScreenSpatialMapper();
        mapper.Recalculate(_config.RoomLayout);
        if (mapper.GetRegion(dev.Ip) is not { } region) return null;
        if (mapper.GetRegion(dev.Ip + ":R") is { } right && right.PrimaryEdge != region.PrimaryEdge) return "Both sides";
        part = new Rect(region.XStart, region.YStart, Math.Max(0, region.XEnd - region.XStart), Math.Max(0, region.YEnd - region.YStart));
        return region.PrimaryEdge switch
        {
            ZoneSide.Left => "Left side",
            ZoneSide.Right => "Right side",
            ZoneSide.Top => "Top edge",
            ZoneSide.Bottom => "Bottom edge",
            _ => "Whole screen",
        };
    }

    /// <summary>A light with its own camera that Amp Up reaches over Bluetooth: who watches the screen, and how.</summary>
    private Border BuildBluetoothLightCard(GoveeDeviceConfig dev)
    {
        var details = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        details.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        FrameworkElement? colors = null;
        void Refresh()
        {
            details.Text = !dev.PoweredOn ? "Off" : !dev.SyncWithAmpUp ? "Not synced with Amp Up"
                : dev.BleScreenColors ? "Around the screen  ·  Bluetooth" : "Its own camera  ·  Bluetooth";
            if (colors != null) colors.Visibility = dev.BleScreenColors ? Visibility.Visible : Visibility.Collapsed;
        }
        SegmentedControl Pick(string first, string second, bool isSecond, Action<bool> set)
        {
            var picker = new SegmentedControl { AccentColor = ThemeManager.Accent, SizeToText = true };
            picker.AddSegment(first);
            picker.AddSegment(second);
            picker.SelectedIndex = isSecond ? 1 : 0;
            picker.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                set(picker.SelectedIndex == 1);
                ApplyScreenSync();
                Refresh();
            };
            return picker;
        }

        var picture = new RoomDevicePicture(RoomDevicePicture.ShapeFor(dev)) { Width = 92, Height = 69, VerticalAlignment = VerticalAlignment.Center };
        _screenLightPictures.Add((dev, picture));
        var title = new TextBlock { Text = GoveeName(dev), ToolTip = GoveeName(dev), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        text.Children.Add(title);
        text.Children.Add(details);
        var head = new DockPanel();
        DockPanel.SetDock(picture, Dock.Left);
        head.Children.Add(picture);
        head.Children.Add(text);
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(SettingLine("Follows", "Camera: the light watches the screen with its own camera. Fastest.\n"
            + "Screen: Amp Up sends it the colors of the screen, dot by dot. Cleaner colors, a few updates per second.",
            Pick("Camera", "Screen", dev.BleScreenColors, screen => dev.BleScreenColors = screen)));
        colors = SettingLine("Colors", "Smooth: follows the edge of the screen, with soft changes along the light.\n"
            + "Vivid: looks further into the screen, and the strongest color wins. More colors at once, but busier.",
            Pick("Smooth", "Vivid", dev.ColorVariety == LightColorVariety.Vivid, vivid => dev.ColorVariety = vivid ? LightColorVariety.Vivid : LightColorVariety.Smooth));
        Refresh();
        var layout = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(stack, Dock.Top);
        layout.Children.Add(stack);
        DockPanel.SetDock(colors, Dock.Bottom);
        layout.Children.Add(colors);
        var card = MakeCard(layout, 12);
        card.CornerRadius = new CornerRadius(14);
        return card;
    }

    private Border BuildScreenLightCard(GoveeDeviceConfig dev)
    {
        var cfg = _config!.Ambience.ScreenSync;
        var mapping = cfg.DeviceMappings.FirstOrDefault(m => m.DeviceIp == dev.Ip);
        if (mapping == null)
        {
            mapping = new ZoneDeviceMapping { DeviceIp = dev.Ip, Side = ZoneSide.Full };
            cfg.DeviceMappings.Add(mapping);
        }
        bool hasSections = AmbienceSync.GetSegmentCount(dev) > 0 && dev.UseSegmentProtocol;
        string? placed = PlacedPart(dev, out var placedPart);
        bool FollowsPlace() => mapping.UseAutoSpatial && placed != null;

        var details = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        details.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var pick = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; // only while the user picks the part
        void Refresh()
        {
            string follows = FollowsPlace() ? placed! : ScreenParts.First(p => p.Side == mapping.Side).Name.Split(',')[0];
            string sections = hasSections ? $"{AmbienceSync.GetSegmentCount(dev)} sections" : "One color";
            details.Text = !dev.PoweredOn ? "Off" : !dev.SyncWithAmpUp ? "Not synced with Amp Up" : $"{follows}  ·  {sections}";
            details.ToolTip = details.Text;

            pick.Children.Clear();
            pick.Visibility = FollowsPlace() ? Visibility.Collapsed : Visibility.Visible;
            if (FollowsPlace()) return;
            if (mapping.UseAutoSpatial)
            {
                var note = UiKit.MutedText("Not in your room layout yet, so pick a part of the screen:");
                note.Margin = new Thickness(0, 0, 0, 4);
                pick.Children.Add(note);
            }
            var parts = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var part in ScreenParts)
                parts.Children.Add(BuildScreenPart(part.Name, part.Part, mapping.Side == part.Side, () =>
                {
                    if (_loading || _config == null) return;
                    mapping.Side = part.Side;
                    ApplyScreenSync();
                    Refresh();
                }));
            pick.Children.Add(parts);
            if (!mapping.UseAutoSpatial)
                pick.Children.Add(SettingLine("Include black bars", "Also use the bars that Crop bars leaves out.", UiKit.Switch(mapping.CropMode == DeviceCropMode.FullScreen, on =>
                {
                    if (_loading || _config == null) return;
                    mapping.CropMode = on ? DeviceCropMode.FullScreen : DeviceCropMode.Content;
                    ApplyScreenSync();
                }, out _)));
        }

        SegmentedControl Pick(string first, string second, bool isSecond, Action<bool> set)
        {
            var picker = new SegmentedControl { AccentColor = ThemeManager.Accent, SizeToText = true };
            picker.AddSegment(first);
            picker.AddSegment(second);
            picker.SelectedIndex = isSecond ? 1 : 0;
            picker.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null) return;
                set(picker.SelectedIndex == 1);
                ApplyScreenSync();
                Refresh();
            };
            return picker;
        }

        var body = new List<UIElement>
        {
            SettingLine("Follows", "Auto: the part of the screen next to the light, from where it stands in your room layout.\nPick: choose the part yourself.",
                Pick("Auto", "Pick", !mapping.UseAutoSpatial, own => mapping.UseAutoSpatial = !own)),
            pick,
        };
        FrameworkElement? colors = null;
        if (hasSections)
            colors = SettingLine("Colors", "Smooth: follows the edge of the screen, with soft changes along the light.\n"
                + "Vivid: looks further into the screen, and the strongest color in each part wins. More colors at once, but busier.",
                Pick("Smooth", "Vivid", dev.ColorVariety == LightColorVariety.Vivid, vivid => dev.ColorVariety = vivid ? LightColorVariety.Vivid : LightColorVariety.Smooth));
        Refresh();

        // Its picture, name and menu on top
        var picture = new RoomDevicePicture(RoomDevicePicture.ShapeFor(dev)) { Width = 92, Height = 69, VerticalAlignment = VerticalAlignment.Center };
        _screenLightPictures.Add((dev, picture));
        var title = new TextBlock { Text = GoveeName(dev), ToolTip = GoveeName(dev), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        text.Children.Add(title);
        text.Children.Add(details);
        var head = new DockPanel();
        DockPanel.SetDock(picture, Dock.Left);
        head.Children.Add(picture);
        if (hasSections)
        {
            var more = UiKit.MoreButton(() => new List<GlassMenuItem> { new("Test sections", MaterialIconKind.LedStripVariant, () => OpenTestSections(dev)) });
            more.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(more, Dock.Right);
            head.Children.Add(more);
        }
        head.Children.Add(text);
        var stack = new StackPanel();
        stack.Children.Add(head);
        foreach (var line in body) stack.Children.Add(line);
        // At the bottom, so the rows of cards side by side line up when one of them is taller
        var layout = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(stack, Dock.Top);
        layout.Children.Add(stack);
        if (colors != null)
        {
            DockPanel.SetDock(colors, Dock.Bottom);
            layout.Children.Add(colors);
        }
        var card = MakeCard(layout, 12);
        card.CornerRadius = new CornerRadius(14);

        // Show on the big screen what this light looks at
        card.MouseEnter += (_, _) => _screenEdgeControl?.Highlight(FollowsPlace() ? placedPart : ScreenParts.First(p => p.Side == mapping.Side).Part);
        card.MouseLeave += (_, _) => _screenEdgeControl?.Highlight(null);
        return card;
    }

    /// <summary>A little screen with the followed part filled in.</summary>
    private Border BuildScreenPart(string name, Rect part, bool on, Action pick)
    {
        const double w = 27, h = 17;
        var fill = new Rectangle { Width = Math.Max(4, w * part.Width), Height = Math.Max(4, h * part.Height), RadiusX = 2, RadiusY = 2 };
        fill.SetResourceReference(Shape.FillProperty, on ? "AccentBrush" : "TextDimBrush");
        Canvas.SetLeft(fill, w * part.X);
        Canvas.SetTop(fill, h * part.Y);
        var canvas = new Canvas { Width = w, Height = h };
        canvas.Children.Add(fill);
        var screen = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Child = canvas };
        screen.SetResourceReference(Border.BorderBrushProperty, on ? "AccentBrush" : "TextDimBrush");
        var tile = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(4, 6, 4, 6), Margin = new Thickness(0, 2, 3, 2),
            Cursor = Cursors.Hand, Child = screen, ToolTip = name,
        };
        var a = ThemeManager.Accent;
        void Paint(bool hover)
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (on || hover) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        Paint(false);
        tile.MouseEnter += (_, _) =>
        {
            Paint(true);
            _screenEdgeControl?.Highlight(part);
        };
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            pick();
        };
        return tile;
    }
}
