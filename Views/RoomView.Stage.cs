using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// The Room effect tab: the room's lights on a stage playing the effect, the lighting modes, the
/// effects below, and a panel with colors, mode settings or one light, which slides in on click.
/// </summary>
public partial class RoomView
{
    // What the panel shows when it isn't a light (lights are 0 and up)
    private const int ColorsPanel = -1, MusicPanel = -2, VuPanel = -3;
    private const int AllEffects = -1;

    private static readonly Color MusicColor = Color.FromRgb(0xFF, 0xB8, 0x00), VuColor = Color.FromRgb(0xFF, 0x40, 0x81);

    private enum LightGroup { Govee, Corsair, HomeAssistant, TurnUp, Logitech, Fiio, PcLights }

    /// <summary>A light on the stage, or on a card of the Devices tab.</summary>
    private sealed class StageLight
    {
        public LightGroup Group;
        public string Name = "";
        public RoomDevicePicture Picture = null!;
        public Func<string> Detail = null!;
        /// <summary>On, and following what the room does.</summary>
        public Func<bool> Lit = null!;
        /// <summary>Zones it takes from the effect when that's spread over several lights; 0 = it shows the whole effect.</summary>
        public int Zones;
        /// <summary>Shows one color only.</summary>
        public bool Single;
        public Func<int> Brightness = () => 100;
        /// <summary>What it really shows, for a light that can't show every color.</summary>
        public Func<Color[]?>? Live;
        public Func<bool>? On;
        public Action<bool>? SetOn;
        /// <summary>Its card. With a picture on the Devices tab, without in the panel, as the stage shows it.</summary>
        public Func<RoomDevicePicture?, FrameworkElement> Settings = null!;
        public FrameworkElement Cell = null!;
        public TextBlock DetailText = null!;
        public MaterialIcon? PowerIcon;
    }

    private Grid? _effectRoot; // the whole tab
    private KnobStage? _stage;
    private List<StageLight> _stageLights = new();
    private UniformGrid _stageCells = null!;
    private FrameworkElement _moreCell = null!;
    private TextBlock _moreText = null!;
    private GradientStop[] _wash = Array.Empty<GradientStop>();
    private int _stageColumns;
    private int _panelLight = -1; // whose card is in the panel

    private EffectPreviewControl _nowPicture = null!;
    private Border _nowColor = null!; // instead of the picture, for white light and no effect
    private TextBlock _nowName = null!, _nowDetail = null!;
    private FrameworkElement _speedCell = null!, _brightnessCell = null!;
    private StyledSlider _speedSlider = null!, _brightnessSlider = null!;
    private UniformGrid _modeTiles = null!;
    private readonly List<(Func<bool> On, Action<bool> Show)> _modes = new();

    private TextBlock _galleryTitle = null!;
    private WrapPanel _galleryChips = null!;
    private FrameworkElement _colorsButton = null!;
    private ScrollViewer _galleryScroll = null!;
    private StackPanel _temperaturePanel = null!;
    private readonly ScaleTransform _tileScale = new(1, 1);

    // Colors for the stage. The frames come from the render threads.
    private readonly DispatcherTimer _stageTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private volatile bool _stageShown;
    private FrameworkElement? _liveRoot;
    private Action? _unhookLive;
    private volatile byte[]? _roomFrame, _knobFrame;
    private volatile (byte R, byte G, byte B)[]? _screenColors;
    private RgbController? _hoverRgb; // plays the effect under the mouse, on the stage only
    private static readonly float[] FullKnobs = { 1, 1, 1, 1, 1 };
    private readonly DispatcherTimer _hoverEnd = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private (string? Pattern, bool ScreenSync) _shownState;
    private int _stageTick;

    // Tab index: -1=All, 0=Favorites, 1=Static, 2=Animated, 3=Reactive, 4=Scenes, 5=Temperature
    private int _effectCategory = 4; // default to Scenes
    private const int TemperatureCategoryIndex = 5;

    private void InitializeStage()
    {
        _stageTimer.Tick += (_, _) => PaintStage();
        _hoverEnd.Tick += (_, _) => EndHoverPreview();
        // Click an empty spot on the page or press Esc to put the panel away.
        RoomScroll.MouseLeftButtonUp += (_, _) => _stage?.Close();
        RoomScroll.SizeChanged += (_, _) => LayoutStage(false);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _stage is not { Open: true }) return;
            _stage.Close();
            e.Handled = true;
        };
    }

    // ── Build ─────────────────────────────────────────────────────────

    private void BuildRoomEffectTab(StackPanel stack)
    {
        if (_config == null) return;
        int reopen = _stage is { Open: true } ? _stage.Selected : int.MinValue;
        EndHoverPreview();

        _stageLights = FindStageLights();
        _effectRoot = new Grid();
        _stageCells = new UniformGrid { HorizontalAlignment = HorizontalAlignment.Center };
        var stage = _stage = new KnobStage(_effectRoot, _stageLights.Count, _stageCells, RefreshEffectTab, LayoutStage, PaintStageLight) { Selected = ColorsPanel };
        for (int i = 0; i < _stageLights.Count; i++) _stageCells.Children.Add(_stageLights[i].Cell = BuildStageCell(i));
        _stageCells.Children.Add(_moreCell = BuildMoreCell());

        var modes = _modeTiles = BuildModeTiles();
        var gallery = BuildGallery();
        var below = new Grid();
        below.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        below.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        below.Children.Add(modes);
        Grid.SetRow(gallery, 1);
        below.Children.Add(gallery);
        stage.Show(BuildStageContent(), below);
        stack.Children.Add(_effectRoot);

        _effectRoot.Loaded += (_, _) => LayoutStage(false);
        HookLiveColors(_effectRoot);

        ShowCategory(StartCategory());
        RefreshEffectTab();
        if (reopen > int.MinValue && reopen < _stageLights.Count) stage.Select(reopen);
    }

    /// <summary>Keep the pictures of the lights moving while this is on screen.</summary>
    private void HookLiveColors(FrameworkElement root)
    {
        // The tabs share one panel, so unhook the last one first
        _unhookLive?.Invoke();
        Action<byte[]> onKnobFrame = _ => { if (_stageShown && App.Rgb is { } rgb) _knobFrame = rgb.GetShownColors(); };
        DependencyPropertyChangedEventHandler onVisible = (_, _) => UpdateStageTimer();
        root.IsVisibleChanged += onVisible;
        if (App.Rgb != null) App.Rgb.OnFrameReady += onKnobFrame;
        _liveRoot = root;
        _unhookLive = () =>
        {
            root.IsVisibleChanged -= onVisible;
            if (App.Rgb != null) App.Rgb.OnFrameReady -= onKnobFrame;
            _liveRoot = null;
            _unhookLive = null;
            UpdateStageTimer();
        };
        UpdateStageTimer();
    }

    private void UpdateStageTimer()
    {
        bool on = _liveRoot?.IsVisible == true;
        _stageShown = on;
        if (on) _stageTimer.Start();
        else
        {
            _stageTimer.Stop();
            EndHoverPreview();
        }
    }

    /// <summary>Every light the room effect plays on, in the order the effect runs through them.</summary>
    private List<StageLight> FindStageLights()
    {
        var lights = new List<StageLight>();
        var ambience = _config!.Ambience;
        if (ambience.GoveeEnabled)
            foreach (var dev in ambience.GoveeDevices)
            {
                bool lan = !string.IsNullOrWhiteSpace(dev.Ip);
                if (!lan && (string.IsNullOrWhiteSpace(dev.DeviceId) || string.IsNullOrWhiteSpace(dev.Sku))) continue;
                int segments = dev.UseSegmentProtocol ? Math.Max(1, AmbienceSync.GetSegmentCount(dev)) : 1;
                lights.Add(new StageLight
                {
                    Group = LightGroup.Govee,
                    Name = GoveeName(dev),
                    Picture = new RoomDevicePicture(RoomDevicePicture.ShapeFor(dev)),
                    Detail = () => !dev.PoweredOn ? "Off" : !dev.SyncWithAmpUp ? "Not synced" : $"{dev.BrightnessScale}% bright",
                    Lit = () => dev.PoweredOn && dev.SyncWithAmpUp,
                    Zones = lan ? segments : 0,
                    Single = segments == 1,
                    Brightness = () => dev.BrightnessScale,
                    On = () => dev.PoweredOn,
                    SetOn = on => _ = SetGoveePowerAsync(dev, on),
                    Settings = picture => BuildGoveeCard(dev, picture),
                });
            }
        if (_config.Corsair.Enabled && _corsairSync?.IsAvailable == true)
            foreach (var dev in _corsairSync.Devices)
                lights.Add(new StageLight
                {
                    Group = LightGroup.Corsair,
                    Name = dev.Name,
                    Picture = new RoomDevicePicture(RoomDevicePicture.ShapeFor(dev)),
                    Detail = () => $"{Math.Min(_config?.Corsair.LightBrightness ?? 100, 100)}% bright",
                    Lit = () => true,
                    Brightness = () => _config?.Corsair.LightBrightness ?? 100,
                    Settings = _ => BuildCorsairCard(null),
                });
        AddLogitechLights(lights);
        AddFiioLight(lights);
        AddPcLights(lights);
        foreach (var light in ambience.HomeAssistantLights ?? new List<HALightConfig>())
            lights.Add(new StageLight
            {
                Group = LightGroup.HomeAssistant,
                Name = HaName(light),
                Picture = new RoomDevicePicture(RoomDeviceShape.Bulb),
                Detail = () => !light.PoweredOn ? "Off" : !light.SyncWithAmpUp ? "Not synced" : $"{light.BrightnessScale}% bright",
                Lit = () => light.PoweredOn && light.SyncWithAmpUp,
                Single = true,
                Brightness = () => light.BrightnessScale,
                On = () => light.PoweredOn,
                SetOn = on => _ = SetHaLightPowerAsync(light, on),
                Settings = picture => BuildHaLightCard(light, picture),
            });
        lights.Add(new StageLight
        {
            Group = LightGroup.TurnUp,
            Name = "Turn Up",
            Picture = new RoomDevicePicture(RoomDeviceShape.TurnUp),
            Detail = () => ambience.SyncRoomToTurnUp ? "Mirrors the room" : ambience.PulseTurnUpToMusic ? "Pulses to music" : "Own effects",
            // While the lights follow the knobs, the knobs are where the colors come from
            Lit = () => ambience.SyncRoomToTurnUp || _activePattern == "__sync__",
            Settings = _ => BuildTurnUpTiles(1),
        });
        return lights;
    }

    /// <summary>A light with its name and state below, clicked and hovered as one.</summary>
    private FrameworkElement BuildStageCell(int idx)
    {
        var light = _stageLights[idx];
        var name = new TextBlock { Text = light.Name, ToolTip = light.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        light.DetailText = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        light.DetailText.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(name);
        text.Children.Add(light.DetailText);
        var row = new DockPanel { Margin = new Thickness(5, 0, 0, 0), MinHeight = 32 };
        if (light.SetOn != null)
        {
            var power = UiKit.IconButton(MaterialIconKind.Power, "", _ =>
            {
                light.SetOn(!light.On!());
                RefreshStageLights();
            });
            light.PowerIcon = (MaterialIcon)power.Child;
            power.MouseLeave += (_, _) => RefreshStageLights(); // the button paints its icon grey again
            DockPanel.SetDock(power, Dock.Right);
            row.Children.Add(power);
        }
        row.Children.Add(text);

        var card = _stage!.AddCard(idx, row);
        card.Margin = new Thickness(4, 2, 4, 0);
        card.Padding = new Thickness(6, 5, 4, 6);
        card.ToolTip = null;
        var picture = new Border { Child = light.Picture, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        _stage.Hook(idx, picture);
        var cell = new StackPanel();
        cell.Children.Add(picture);
        cell.Children.Add(card);
        return cell;
    }

    /// <summary>Stands in for the lights that don't fit.</summary>
    private FrameworkElement BuildMoreCell()
    {
        _moreText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _moreText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var more = new Border { Child = _moreText, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "See every light on the Devices tab" };
        more.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _roomTabDock?.SelectAndNotify(1);
        };
        return more;
    }

    private void PaintStageLight(int idx, bool selected, bool hover)
    {
        // A spotlight on the picture too, so it's clear which one the card belongs to
        _stageLights[idx].Picture.Effect = hover || selected && _stage!.Selected == idx
            ? new System.Windows.Media.Effects.DropShadowEffect { Color = ThemeManager.Accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.9 } : null;
    }

    private FrameworkElement BuildStageContent()
    {
        // The wall behind the lights takes on their colors
        _wash = Enumerable.Range(0, 7).Select(i => new GradientStop(Colors.Transparent, i / 6.0)).ToArray();
        var wall = new Rectangle
        {
            RadiusX = 15, RadiusY = 15, IsHitTestVisible = false, Opacity = 0.34,
            Fill = new LinearGradientBrush(new GradientStopCollection(_wash), 0),
            OpacityMask = new RadialGradientBrush(Colors.Black, Colors.Transparent) { RadiusX = 0.62, RadiusY = 0.8, Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.3) },
        };

        var status = BuildStatusLine();
        status.Margin = new Thickness(16, 10, 16, 0);
        status.HorizontalAlignment = HorizontalAlignment.Left;
        status.VerticalAlignment = VerticalAlignment.Top;

        var rows = new StackPanel { Margin = new Thickness(0, 26, 0, 0) };
        rows.Children.Add(_stageCells);
        rows.Children.Add(BuildNowPlaying());
        var content = new Grid();
        content.Children.Add(wall);
        content.Children.Add(rows);
        content.Children.Add(status);
        return content;
    }

    /// <summary>What the lights are doing, with its speed and brightness.</summary>
    private FrameworkElement BuildNowPlaying()
    {
        _nowPicture = new EffectPreviewControl { Width = 42, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _nowColor = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var frame = new Grid();
        frame.Children.Add(_nowPicture);
        frame.Children.Add(_nowColor);
        var picture = new Border { Width = 50, Height = 34, CornerRadius = new CornerRadius(8), Child = frame, Margin = new Thickness(0, 0, 10, 0) };
        picture.SetResourceReference(Border.BackgroundProperty, "BgBaseBrush");
        _nowName = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _nowName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _nowDetail = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        _nowDetail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_nowName);
        text.Children.Add(_nowDetail);

        _speedCell = BuildStageSlider(MaterialIconKind.Speedometer, "Speed", "Animation speed. Higher = faster.", _roomEffectSpeed, value =>
        {
            SetEffectSpeed(value);
        }, out _speedSlider);
        _brightnessCell = BuildStageSlider(MaterialIconKind.Brightness6, "Brightness", "Brightness of all room lights", _config!.Ambience.BrightnessScale, value =>
        {
            if (_config == null) return;
            _config.Ambience.BrightnessScale = value;
            foreach (var dev in _config.Ambience.GoveeDevices)
            {
                dev.BrightnessScale = value;
                if (!string.IsNullOrWhiteSpace(dev.Ip) && dev.PoweredOn)
                {
                    bool segmentSynced = AmbienceSync.GetSegmentCount(dev) > 0 && dev.UseSegmentProtocol && dev.SyncWithAmpUp;
                    if (!segmentSynced) _ = AmbienceSync.SendBrightnessAsync(dev.Ip, value);
                }
            }
            foreach (var device in _config.Logitech.Devices)
                if (device.SyncWithAmpUp) device.Brightness = value;
            foreach (var light in new[] { _config.PcLights.Ram, _config.PcLights.Board })
                if (light.SyncWithAmpUp) light.Brightness = value;
            RememberBrightness(value);
            RefreshStageLights();
            QueueSave();
        }, out _brightnessSlider);

        var row = new Grid { Margin = new Thickness(16, 12, 16, 14) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star), MaxWidth = 380 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star), MaxWidth = 380 });
        void Put(UIElement e, int column)
        {
            Grid.SetColumn(e, column);
            row.Children.Add(e);
        }
        Put(picture, 0);
        Put(text, 1);
        Put(_speedCell, 2);
        Put(_brightnessCell, 3);
        return row;
    }

    private FrameworkElement BuildStageSlider(MaterialIconKind kind, string name, string tooltip, int value, Action<int> set, out StyledSlider made)
    {
        var icon = UiKit.Icon(kind, 15);
        var label = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var slider = made = MakeSlider(1, 100, value);
        var number = MakeValueText($"{value}%");
        slider.ValueChanged += (_, _) =>
        {
            number.Text = $"{(int)slider.Value}%";
            if (!_loading) set((int)slider.Value);
        };
        var row = new DockPanel { Margin = new Thickness(18, 0, 0, 0), ToolTip = tooltip, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(label);
        row.Children.Add(number);
        row.Children.Add(slider);
        return row;
    }

    private static StyledSlider MakeSlider(double min, double max, double value) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Height = 28, AccentColor = ThemeManager.Accent, ShowLabel = false,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static TextBlock MakeValueText(string text)
    {
        var value = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 38, TextAlignment = TextAlignment.Right };
        value.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        return value;
    }

    // ── Lighting modes ────────────────────────────────────────────────

    private UniformGrid BuildModeTiles()
    {
        _modes.Clear();
        var grid = new UniformGrid { Margin = new Thickness(-3, 8, -3, -2) };
        void Add(MaterialIconKind kind, Color color, string name, string what, Func<bool> isOn, Action<bool> set, int panel = 0)
        {
            var settings = panel == 0 ? null : UiKit.IconButton(MaterialIconKind.Tune, $"{name} settings", _ => _stage?.Select(panel), size: 28);
            var tile = BuildSwitchTile(kind, color, name, what, isOn(), on =>
            {
                if (_loading || _config == null) return;
                set(on);
                QueueSave();
                if (on && panel != 0) _stage?.Select(panel); // refreshes too
                else RefreshEffectTab();
            }, out var show, settings);
            tile.Margin = new Thickness(3);
            if (settings != null) settings.Visibility = isOn() ? Visibility.Visible : Visibility.Collapsed;
            _modes.Add((isOn, on =>
            {
                show(on);
                if (settings != null) settings.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }));
            grid.Children.Add(tile);
        }

        Add(MaterialIconKind.LinkVariant, Color.FromRgb(0x69, 0xF0, 0xAE), "Amp Up", "Mirror the knob lights in the room", () => _activePattern == "__sync__", on =>
        {
            if (on)
            {
                StopScreenSyncForUserMode();
                StopCorsairMusicSync();
                StopVuFill();
                ResumeAllGoveeSync();
                StopRoomPattern();
                _activePattern = "__sync__";
                _config!.Ambience.LinkToLights = true;
                _config.Corsair.LightSyncMode = "vu_reactive";
                RememberAudioMode();
            }
            else
            {
                _activePattern = null;
                _config!.Ambience.LinkToLights = false;
                _config.Corsair.LightSyncMode = "static";
            }
        });
        Add(MaterialIconKind.MusicNote, MusicColor, "Music Reactive", "Make the effect dance to the beat", () => IsMusicReactiveOn, on =>
        {
            if (on)
            {
                StopScreenSyncForUserMode();
                StopVuFill();
                StartGlobalMusicSync();
            }
            else
            {
                StopCorsairMusicSync();
                if (_musicOwnsPattern) StopRoomPattern();
            }
            RememberAudioMode();
        }, MusicPanel);
        Add(MaterialIconKind.Equalizer, VuColor, "VU Fill", "Fill the lights with the music's level", () => _vuFillActive, on =>
        {
            if (on)
            {
                StopScreenSyncForUserMode();
                StopCorsairMusicSync();
                StartVuFill();
            }
            else StopVuFill();
            RememberAudioMode();
        }, VuPanel);
        // Same setting as on the Screen sync tab
        Add(MaterialIconKind.GamepadVariant, Color.FromRgb(0xFF, 0x6B, 0x35), "Game Mode", "Screen Sync while you play a fullscreen game",
            () => _config?.Ambience.GameModeEnabled == true, on => _config!.Ambience.GameModeEnabled = on);
        return grid;
    }

    /// <summary>Icon tile with an on/off switch; a click anywhere on it flips the switch.</summary>
    private static Border BuildSwitchTile(MaterialIconKind kind, Color color, string name, string what, bool initial, Action<bool> onToggle,
        out Action<bool> show, FrameworkElement? extra = null, bool wrap = false)
    {
        bool on = initial;
        var icon = UiKit.IconTile(color, kind);
        var title = new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var detail = new TextBlock { Text = what, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        if (wrap) detail.TextWrapping = TextWrapping.Wrap;
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(title);
        text.Children.Add(detail);

        var row = new DockPanel();
        var tile = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(9, 7, 12, 7),
            Cursor = Cursors.Hand, Child = row, ToolTip = $"{name}: {what}",
        };
        ToolTipService.SetInitialShowDelay(tile, 700);
        void Paint()
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(color, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            if (on || tile.IsMouseOver) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            icon.Effect = on || tile.IsMouseOver ? new System.Windows.Media.Effects.DropShadowEffect { Color = color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.75 } : null;
        }
        var sw = UiKit.Switch(on, v =>
        {
            on = v;
            Paint();
            onToggle(v);
        }, out var showSwitch);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(sw);
        if (extra != null)
        {
            extra.Margin = new Thickness(0, 0, 8, 0);
            extra.MouseLeftButtonDown += (_, e) => e.Handled = true; // not a click on the tile
            DockPanel.SetDock(extra, Dock.Right);
            row.Children.Add(extra);
        }
        row.Children.Add(text);

        void Set(bool v)
        {
            on = v;
            showSwitch(v);
            Paint();
        }
        show = Set;
        // Down, like the switch, which keeps its own clicks to itself
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Set(!on);
            onToggle(on);
        };
        tile.MouseLeftButtonUp += (_, e) => e.Handled = true;
        tile.MouseEnter += (_, _) => Paint();
        tile.MouseLeave += (_, _) => Paint();
        Paint();
        return tile;
    }

    // ── Effects ───────────────────────────────────────────────────────

    private Border BuildGallery()
    {
        _galleryTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _galleryTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _galleryChips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };
        _colorsButton = ButtonsView.BuildV2BarButton(MaterialIconKind.PaletteOutline, "Colors", filled: false, () =>
        {
            if (_stage is { Open: true, Selected: ColorsPanel }) _stage.Close();
            else _stage?.Select(ColorsPanel);
        }, out _);
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8), MinHeight = 32 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_galleryTitle);
        Grid.SetColumn(_galleryChips, 1);
        head.Children.Add(_galleryChips);
        Grid.SetColumn(_colorsButton, 2);
        head.Children.Add(_colorsButton);

        var picker = _roomEffectPicker = new EffectPickerControl(showGlobal: true, scene: MiniLights.Scene.Room) { LayoutTransform = _tileScale };
        picker.SetFavorites(_config!.FavoriteEffects
            .Select(name => Enum.TryParse<LightEffect>(name, true, out var effect) ? effect : (LightEffect?)null)
            .Where(e => e != null).Select(e => e!.Value));
        picker.FavoritesChanged += (_, favorites) =>
        {
            if (_config == null) return;
            _config.FavoriteEffects = favorites.Select(f => f.ToString()).ToList();
            QueueSave();
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            EndHoverPreview();
            var effect = picker.SelectedEffect;
            StopScreenSyncForUserMode(); // picking an effect means "show this", not "fight Screen Sync"
            // Run SingleColor through the pattern loop too, otherwise the Govee device falls out of
            // razer mode after a few seconds (no keepalive frames). Both colors are the same then.
            if (effect == LightEffect.SingleColor) StartRoomPattern(effect.ToString(), _roomColor1, _roomColor1);
            else StartRoomPattern(effect.ToString());
            if (_config != null)
            {
                _config.Ambience.LinkToLights = false;
                _activePattern = effect.ToString();
            }
            RefreshEffectTab();
        };
        picker.EffectHovered += (_, effect) => HoverPreview(effect);
        picker.EffectHoverEnd += (_, _) => _hoverEnd.Start();

        _temperaturePanel = BuildTemperaturePanel();
        var body = new StackPanel { Margin = new Thickness(14, 0, 8, 10) };
        body.Children.Add(picker);
        body.Children.Add(_temperaturePanel);
        _galleryScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body, Margin = new Thickness(0, 0, 4, 4) };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(_galleryScroll, 1);
        layout.Children.Add(_galleryScroll);
        var card = MakeCard(layout);
        card.Margin = new Thickness(0, 8, 0, 0);
        KnobStage.KeepOpenOnPick(card);
        return card;
    }

    private static Border MakeCard(UIElement child, double padding = 0)
    {
        var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(padding), Child = child };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }

    /// <summary>Favorites first, unless the effect that's playing isn't one of them.</summary>
    private int StartCategory()
    {
        var current = CategoryOfCurrentEffect();
        bool favorite = Enum.TryParse<LightEffect>(_activePattern, true, out var effect) && _roomEffectPicker!.IsFavorite(effect);
        return _roomEffectPicker!.Favorites.Count > 0 && (current == null || favorite) ? 0 : current ?? _effectCategory;
    }

    private int? CategoryOfCurrentEffect()
    {
        if (_activePattern == RoomTemperaturePatternId) return TemperatureCategoryIndex;
        if (_activePattern == null || _activePattern == "__sync__" || !Enum.TryParse<LightEffect>(_activePattern, true, out var effect)) return null;
        int category = GetEffectCategory(effect);
        return category < 0 ? null : category + 1;
    }

    /// <summary>Show one kind of effect; the numbers are those of <see cref="_effectCategory"/>.</summary>
    private void ShowCategory(int category)
    {
        _effectCategory = category;
        bool temperature = category == TemperatureCategoryIndex;
        _roomEffectPicker!.Visibility = temperature ? Visibility.Collapsed : Visibility.Visible;
        _temperaturePanel.Visibility = temperature ? Visibility.Visible : Visibility.Collapsed;
        if (!temperature) _roomEffectPicker.SetVisibleCategory(category switch
        {
            AllEffects => -1,
            0 => EffectPickerControl.FavoritesCategoryIndex,
            _ => category - 1,
        });
        LayoutStage(false); // fewer effects, bigger tiles
        _galleryTitle.Text = temperature ? "White light" : "Effect for the room";
        _galleryScroll.ScrollToTop();

        _galleryChips.Children.Clear();
        foreach (var (name, index) in new[] { ("All", AllEffects), ("Favorites", 0), ("Static", 1), ("Animated", 2), ("Reactive", 3), ("Scenes", 4), ("Temperature", TemperatureCategoryIndex) })
            _galleryChips.Children.Add(TargetGallery.BuildChip(name, index == category, () =>
            {
                ShowCategory(index);
                if (index == TemperatureCategoryIndex) SendRoomTemperature(_roomTemperatureKelvin);
                RefreshEffectTab();
            }, index == TemperatureCategoryIndex ? "Switch to plain white light, from warm to cool" : null));
    }

    private static readonly (string Name, int Kelvin)[] WhiteTones =
    {
        ("Ember", 1600), ("Flame", 1800), ("Amber", 2000), ("Candle", 2200), ("Cozy", 2400), ("Warm", 2700), ("Soft", 3000), ("Lamp", 3200), ("Neutral", 3500),
        ("Clear", 3800), ("Bright", 4000), ("Work", 4500), ("Daylight", 5000), ("Studio", 5600), ("Cool", 6500), ("Crisp", 7500), ("Sky", 8500),
    };

    private string? CurrentTone => WhiteTones.Where(t => Math.Abs(_roomTemperatureKelvin - t.Kelvin) <= 100)
        .OrderBy(t => Math.Abs(_roomTemperatureKelvin - t.Kelvin)).Select(t => t.Name).FirstOrDefault();

    private Action? _showTemperature; // a key or knob can change the white light too

    /// <summary>White light: a slider from warm to cool, and named tones.</summary>
    private StackPanel BuildTemperaturePanel()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2, 6, 2) };
        var tones = new FlowColumns { MinColumnWidth = 150, MaxColumnWidth = 230, Gap = 4 };
        var slider = MakeSlider(1500, 9000, _roomTemperatureKelvin);
        slider.Step = 50;
        var value = MakeValueText($"{_roomTemperatureKelvin:N0} K");
        value.MinWidth = 56;

        // The whole range as a color strip above the slider
        var range = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 10; i++) range.GradientStops.Add(new GradientStop(KelvinToRgb(1500 + 750 * i), i / 10.0));
        var strip = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = range, Margin = new Thickness(7, 2, 7, 0) };
        var both = new StackPanel();
        both.Children.Add(strip);
        both.Children.Add(slider);
        var row = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        value.VerticalAlignment = VerticalAlignment.Bottom;
        value.Margin = new Thickness(8, 0, 0, 7);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(both);
        panel.Children.Add(row);
        panel.Children.Add(tones);

        string? shown = null;
        void ShowTones(bool force)
        {
            string? now = CurrentTone;
            if (!force && now == shown) return;
            shown = now;
            tones.Children.Clear();
            foreach (var (name, kelvin) in WhiteTones)
                tones.Children.Add(CatalogPanel.BuildTile(new CatalogItem(name, name, $"{kelvin:N0} K", MaterialIconKind.LightbulbOn, KelvinToRgb(kelvin), ""),
                    name == now, false, () => Apply(kelvin)));
        }
        void Apply(int kelvin)
        {
            _roomTemperatureKelvin = Math.Clamp(kelvin, 1500, 9000);
            value.Text = $"{_roomTemperatureKelvin:N0} K";
            slider.Value = _roomTemperatureKelvin;
            ShowTones(false);
            SendRoomTemperature(_roomTemperatureKelvin);
            RefreshEffectTab();
        }
        slider.ValueChanged += (_, _) =>
        {
            int snapped = (int)Math.Round(slider.Value / 50.0) * 50;
            if (_loading || snapped == _roomTemperatureKelvin) return;
            Apply(snapped);
        };
        ShowTones(true);
        _showTemperature = () =>
        {
            value.Text = $"{_roomTemperatureKelvin:N0} K";
            slider.Value = _roomTemperatureKelvin;
            ShowTones(false);
        };
        return panel;
    }

    // ── Panel ─────────────────────────────────────────────────────────

    private void FillPanel()
    {
        if (_stage is not { Open: true } stage || _config == null)
        {
            _panelLight = -1;
            return;
        }
        int show = stage.Selected;
        if (show >= 0 && show == _panelLight) return; // its card keeps itself up to date
        _panelLight = show;
        stage.PanelBody.Children.Clear();
        switch (show)
        {
            case MusicPanel:
                stage.PanelTag.Text = "Music Reactive";
                foreach (var part in BuildMusicSettings()) stage.PanelBody.Children.Add(part);
                break;
            case VuPanel:
                stage.PanelTag.Text = "VU Fill";
                foreach (var part in BuildVuSettings()) stage.PanelBody.Children.Add(part);
                break;
            case ColorsPanel:
                stage.PanelTag.Text = "Colors";
                stage.PanelBody.Children.Add(BuildColorSettings());
                stage.PanelBody.Children.Add(PanelCard("Speed and brightness", "Each effect comes back at the speed and brightness you last gave it. The others keep the brightness the room has.",
                    BuildSwitchTile(MaterialIconKind.History, ThemeManager.Accent, "Remember for each effect", "Its own speed and brightness", _config!.Ambience.RememberEffectTuning, on =>
                    {
                        _config.Ambience.RememberEffectTuning = on;
                        QueueSave();
                    }, out _)));
                break;
            default:
                stage.PanelTag.Text = _stageLights[show].Name;
                stage.PanelBody.Children.Add(_stageLights[show].Settings(null));
                break;
        }
    }

    /// <summary>A titled group in the panel.</summary>
    private static Border PanelCard(string title, string? help, params UIElement[] parts)
    {
        var stack = new StackPanel();
        stack.Children.Add(PanelHeader(title, help));
        foreach (var part in parts) stack.Children.Add(part);
        var card = MakeCard(stack, 12);
        card.CornerRadius = new CornerRadius(12);
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }

    private static FrameworkElement PanelHeader(string title, string? help)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 7) };
        var label = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        head.Children.Add(label);
        if (help != null) head.Children.Add(UiKit.HelpTip(help, title));
        return head;
    }

    internal static readonly (MusicReactiveStyle Style, string Name, LightEffect Picture, string What)[] MusicStyles =
    {
        (MusicReactiveStyle.BassFlash, "Bass Flash", LightEffect.Pulse, "The whole room flashes on each bass hit"),
        (MusicReactiveStyle.Groove, "Groove", LightEffect.RippleRoom, "Kicks punch, snares ripple out, hats sparkle"),
        (MusicReactiveStyle.Waves, "Waves", LightEffect.Wave, "Dark room, kicks roll out, snares roll back"),
        (MusicReactiveStyle.ColorDrop, "Color Drop", LightEffect.InkDrop, "Every kick drops the room into a new color"),
        (MusicReactiveStyle.PingPong, "Ping Pong", LightEffect.PingPong, "Kicks bounce from one side to the other"),
        (MusicReactiveStyle.Comets, "Comets", LightEffect.CometTrail, "Every kick shoots a comet across the room"),
        (MusicReactiveStyle.Energy, "Energy", LightEffect.FusionCore, "Fills up as the song builds, bursts on the drop"),
    };

    internal static readonly (VuFillMode Mode, string Name, LightEffect Picture, string What)[] VuModes =
    {
        (VuFillMode.Classic, "Voice Glow", LightEffect.BreathingSync, "Glows when someone sings or talks"),
        (VuFillMode.Split, "Mirror EQ", LightEffect.DNA, "Bass in the middle, high notes at both ends"),
        (VuFillMode.Rainfall, "Beat Rain", LightEffect.Rainfall, "Every beat drops a color through the room"),
        (VuFillMode.Pulse, "Bass Bloom", LightEffect.Pulse, "Every beat sends a wave out from the middle"),
        (VuFillMode.Spectrum, "Prism EQ", LightEffect.Equalizer, "Bass at one end, high notes at the other"),
        (VuFillMode.Drip, "Gravimeter", LightEffect.Drip, "Fills up with the beat, a dot falls from the top"),
        (VuFillMode.River, "Sound River", LightEffect.Waterfall, "The sound itself flows along every light"),
        (VuFillMode.HeadOn, "Head-On", LightEffect.Collision, "Bass and high notes push at each other from both ends"),
        (VuFillMode.Pads, "Beat Pads", LightEffect.MovingPanes, "Beats light up blocks around the room like a drum pad"),
        (VuFillMode.Ripples, "Ripples", LightEffect.RippleRoom, "Beats drop in like stones, the ripples cross and bounce"),
    };

    private IEnumerable<FrameworkElement> BuildMusicSettings()
    {
        var ambience = _config!.Ambience;
        yield return PanelCard("Style", null, MusicStyles.Select(s => BuildPictureTile(s.Name, s.What, s.Picture, MusicColor, ambience.MusicStyle == s.Style,
            () => ambience.MusicStyle = s.Style)).ToArray());
        yield return BuildMusicColors(MusicColor, ambience.MusicMultiColor, multi => ambience.MusicMultiColor = multi);
        yield return BuildSensitivity();
    }

    private IEnumerable<FrameworkElement> BuildVuSettings()
    {
        var ambience = _config!.Ambience;
        yield return PanelCard("Mode", null, VuModes.Select(m => BuildPictureTile(m.Name, m.What, m.Picture, VuColor, ambience.VuFillMode == m.Mode, () =>
        {
            ambience.VuFillMode = m.Mode;
            _vuRenderer = new AmpUp.Core.Engine.VuFillRenderer();
        })).ToArray());

        var options = BuildVuOptions();
        if (options.Children.Count > 0) yield return PanelCard("How it reacts", null, options);
        yield return BuildMusicColors(VuColor, ambience.VuMultiColor, multi => ambience.VuMultiColor = multi);
        yield return BuildSensitivity();
    }

    /// <summary>How the current VU Fill mode reacts, as named choices (see <see cref="AmpUp.Core.Engine.VuFillOptions"/>).</summary>
    private StackPanel BuildVuOptions()
    {
        var panel = new StackPanel();
        foreach (var option in AmpUp.Core.Engine.VuFillOptions.For(_config!.Ambience.VuFillMode))
        {
            var picker = new SegmentedControl { AccentColor = VuColor, SizeToText = true };
            foreach (var (name, values) in option.Choices) picker.AddSegment(name, values);
            int selected = option.IndexOf(_config.Ambience);
            string help = option.Help;
            if (selected < 0)
            {
                // Tuned with the old dials: keep those values until the user picks something else
                selected = option.Choices.Length;
                picker.AddSegment("Custom", option.Get(_config.Ambience));
                help += "\nCustom: the values you set before.";
            }
            picker.SelectedIndex = selected;
            picker.SelectionChanged += (_, _) =>
            {
                if (_loading || _config == null || picker.SelectedTag is not int[] values) return;
                option.Set(_config.Ambience, values);
                QueueSave();
            };
            var head = PanelHeader(option.Title[..1] + option.Title[1..].ToLowerInvariant(), help);
            head.Margin = new Thickness(2, panel.Children.Count == 0 ? 0 : 10, 0, 4);
            panel.Children.Add(head);
            panel.Children.Add(picker);
        }
        return panel;
    }

    private Border BuildSensitivity()
    {
        var slider = MakeSlider(1, 100, _config!.Ambience.MusicSensitivity);
        var value = MakeValueText($"{_config.Ambience.MusicSensitivity}%");
        slider.ValueChanged += (_, _) =>
        {
            value.Text = $"{(int)slider.Value}%";
            if (_loading || _config == null) return;
            _config.Ambience.MusicSensitivity = (int)slider.Value;
            QueueSave();
        };
        var row = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(slider);
        return PanelCard("Sensitivity", "How strongly the lights react to the music. Music Reactive and VU Fill share this.", row);
    }

    /// <summary>Multicolor / Effect colors choice for Music Reactive and VU Fill.</summary>
    private Border BuildMusicColors(Color accent, bool multi, Action<bool> set) => PanelCard("Colors", null,
        BuildPictureTile("Multicolor", "A spread of colors that moves with the beat", LightEffect.RainbowWave, accent, multi, () => set(true)),
        BuildPictureTile("Effect colors", "The colors of the selected room effect", LightEffect.GradientFlow, accent, !multi, () => set(false)));

    /// <summary>A choice with a moving picture, for how the lights react to music.</summary>
    private Border BuildPictureTile(string name, string what, LightEffect picture, Color accent, bool on, Action pick)
    {
        var frame = new Border
        {
            Width = 54, Height = 34, CornerRadius = new CornerRadius(8),
            Child = new EffectPreviewControl { Width = 46, Height = 26, EffectKind = picture, TileColor = accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        frame.SetResourceReference(Border.BackgroundProperty, "BgBaseBrush");
        var title = new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
        if (on) title.Foreground = new SolidColorBrush(accent);
        else title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var detail = new TextBlock { Text = what, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        text.Children.Add(title);
        text.Children.Add(detail);
        var row = new DockPanel();
        row.Children.Add(frame);
        row.Children.Add(text);
        var tile = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(6, 5, 8, 5), Margin = new Thickness(0, 0, 0, 4),
            Cursor = Cursors.Hand, Child = row, ToolTip = $"{name}: {what}",
        };
        ToolTipService.SetInitialShowDelay(tile, 700);
        void Paint(bool hover)
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (on || hover) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(accent, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_config == null) return;
            pick();
            QueueSave();
            RefreshEffectTab();
        };
        return tile;
    }

    /// <summary>Colors for the effect that's playing: its own, a palette, or one color.</summary>
    private FrameworkElement BuildColorSettings()
    {
        bool known = Enum.TryParse<LightEffect>(_activePattern, true, out var effect);
        if (known && EffectIgnoresPalette(effect))
        {
            var note = new TextBlock { Text = $"{_roomEffectPicker!.LabelOf(effect)} always uses its own colors. Pick another effect to choose colors.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 2) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            return PanelCard("Colors", null, note);
        }
        if (!known || effect == LightEffect.SingleColor) return PanelCard("Color", null, BuildSolidColorTile());

        var editor = new PaletteEditorControl { Palette = _roomPalette, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        Action<bool> showAuto = _ => { };
        void ShowAuto()
        {
            showAuto(_roomColorsAuto);
            editor.Opacity = _roomColorsAuto ? 0.45 : 1;
        }
        var auto = BuildSwitchTile(MaterialIconKind.AutoFix, ThemeManager.Accent, "Effect's own colors", "The colors on the effect's tile", _roomColorsAuto, on =>
        {
            _roomColorsAuto = on;
            if (_config != null)
            {
                _config.Ambience.RoomColorsAuto = on;
                if (!on) _config.Ambience.RoomPalette ??= _roomPalette.Copy();
                QueueSave();
            }
            ShowAuto();
            if (_activePattern != null && _activePattern != "__sync__" && _activePattern != RoomTemperaturePatternId) StartRoomPattern(_activePattern);
        }, out showAuto);
        ShowAuto();

        editor.PaletteChanged += palette =>
        {
            if (_loading) return;
            // Touching the palette takes over from the effect's own colors
            if (_roomColorsAuto)
            {
                _roomColorsAuto = false;
                if (_config != null) _config.Ambience.RoomColorsAuto = false;
                ShowAuto();
            }
            _roomPalette = palette;
            if (_config != null) _config.Ambience.RoomPalette = palette.Copy();
            if (palette.Stops.Count >= 2)
            {
                var sorted = palette.Stops.OrderBy(s => s.Position).ToList();
                _roomColor1 = Color.FromRgb(sorted[0].R, sorted[0].G, sorted[0].B);
                _roomColor2 = Color.FromRgb(sorted[^1].R, sorted[^1].G, sorted[^1].B);
            }
            if (_activePattern != null && _activePattern != "__sync__") StartRoomPattern(_activePattern);
        };
        editor.StopClicked += (_, current) =>
        {
            var dialog = new ColorPickerDialog(current) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => editor.UpdateSelectedStopColor(c);
            dialog.ShowDialog();
            editor.ClearSelection();
        };
        return PanelCard("Palette", "Use the colors the effect was designed with, or your own: pick a palette, click a color dot to change it, drag it to move it, right-click to remove it.", auto, editor);
    }

    private FrameworkElement BuildSolidColorTile()
    {
        var host = new Border();
        void Fill()
        {
            var item = new CatalogItem("", "Solid color", $"#{_roomColor1.R:X2}{_roomColor1.G:X2}{_roomColor1.B:X2}", MaterialIconKind.Circle, _roomColor1, "");
            host.Child = CatalogPanel.BuildTile(item, true, false, () =>
            {
                var dialog = new ColorPickerDialog(_roomColor1) { Owner = Window.GetWindow(this) };
                dialog.ColorChanged += c =>
                {
                    _roomColor1 = _roomColor2 = c; // the same, so every light is uniform
                    Fill();
                    if (_activePattern == "SingleColor") StartRoomPattern("SingleColor", c, c);
                };
                dialog.ShowDialog();
            }, MaterialIconKind.Eyedropper);
        }
        Fill();
        return host;
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>The tab fills the window: the stage takes what it needs, the effects scroll in the rest.</summary>
    private void LayoutStage(bool animate)
    {
        if (_roomTabIndex != 0 || _stage == null || _effectRoot is not { IsLoaded: true } root) return;
        double full = root.ActualWidth, page = RoomScroll.ActualHeight;
        if (full < 1 || page < 1) return;
        double room = full - _stage.PanelRoom - 28;
        int count = _stageLights.Count;
        _stageColumns = Math.Max(1, (int)(room / 112));
        int rows = count <= _stageColumns ? 1 : 2, fit = _stageColumns * rows;
        _modeTiles.Columns = full - _stage.PanelRoom >= 1040 ? 4 : 2;
        // In a small window the page scrolls, so that a few rows of effects always fit
        double height = Math.Max(640 + (rows == 2 ? 80 : 0) + (_modeTiles.Columns == 2 ? 50 : 0), page - RoomHeaderHost.ActualHeight - 4);
        root.Height = height;
        bool more = count > fit;
        int shown = more ? fit - 1 : count;
        for (int i = 0; i < count; i++) _stageLights[i].Cell.Visibility = i < shown ? Visibility.Visible : Visibility.Collapsed;
        _moreCell.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        _moreText.Text = $"+{count - shown} more";
        int columns = rows == 1 ? count : more ? _stageColumns : (count + 1) / 2;
        _stageCells.Columns = columns;
        double cell = Math.Min(room / columns, 188), tall = rows == 2 ? 62 : height > 850 ? 108 : 84;
        foreach (var light in _stageLights) light.Picture.Height = tall;
        _stage.Resize(cell * columns, animate);

        // Bigger tiles on a big window. Sized as if the panel were open, so opening it changes nothing.
        double scale = _roomEffectPicker!.FitScale(full - 370, height - 400, 1.6);
        if (Math.Abs(scale - _tileScale.ScaleX) > 0.01) _tileScale.ScaleX = _tileScale.ScaleY = scale;
    }

    // ── Refresh ───────────────────────────────────────────────────────

    /// <summary>
    /// Bring the tab in line with what the lights are doing. Doesn't rebuild the effect tiles, which
    /// are dozens of moving previews.
    /// </summary>
    private void RefreshEffectTab()
    {
        if (_config == null || _stage?.Panel == null || _roomTabIndex != 0) return;
        bool wasLoading = _loading;
        _loading = true;
        _shownState = (_activePattern, IsScreenSyncOn);
        ShowStageLevels();
        if (_effectCategory == TemperatureCategoryIndex) _showTemperature?.Invoke();

        foreach (var (on, show) in _modes) show(on());
        // Settings of a mode that was switched off
        if (_stage.Open && (_stage.Selected == MusicPanel && !IsMusicReactiveOn || _stage.Selected == VuPanel && !_vuFillActive))
        {
            _loading = wasLoading;
            _stage.Selected = ColorsPanel;
            _stage.Close(); // refreshes again
            return;
        }

        bool temperature = _activePattern == RoomTemperaturePatternId;
        bool playing = Enum.TryParse<LightEffect>(_activePattern, true, out var effect);
        if (playing) _roomEffectPicker!.SelectedEffect = effect; // the setter doesn't raise SelectionChanged
        else _roomEffectPicker!.SelectedIndex = -1;
        _colorsButton.Visibility = temperature || _effectCategory == TemperatureCategoryIndex ? Visibility.Collapsed : Visibility.Visible;

        var extras = new List<string>();
        if (IsMusicReactiveOn) extras.Add("Music Reactive");
        if (_vuFillActive) extras.Add("VU Fill");
        string Detail(string what) => string.Join("  ·  ", extras.Prepend(what));
        if (IsScreenSyncOn) (_nowName.Text, _nowDetail.Text) = ("Screen Sync", "The lights follow your screen");
        else if (_activePattern == "__sync__") (_nowName.Text, _nowDetail.Text) = ("Amp Up", "The lights follow your knobs");
        else if (temperature) (_nowName.Text, _nowDetail.Text) = (CurrentTone ?? "White light", Detail($"{_roomTemperatureKelvin:N0} K"));
        else if (playing) (_nowName.Text, _nowDetail.Text) = (_roomEffectPicker.LabelOf(effect), extras.Count > 0 ? string.Join("  ·  ", extras) : "Playing now");
        else (_nowName.Text, _nowDetail.Text) = ("No effect", "Pick one below");
        bool picture = playing && !IsScreenSyncOn;
        _nowPicture.Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        _nowColor.Visibility = picture ? Visibility.Collapsed : Visibility.Visible;
        if (picture)
        {
            _nowPicture.EffectKind = effect;
            (_nowPicture.TileColor, _nowPicture.AccentColor) = GetEffectDefaultColors(effect);
            if (effect == LightEffect.SingleColor) _nowPicture.TileColor = _roomColor1;
        }
        else if (temperature) _nowColor.Background = new SolidColorBrush(KelvinToRgb(_roomTemperatureKelvin));
        else if (IsScreenSyncOn || _activePattern == "__sync__") _nowColor.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        else _nowColor.SetResourceReference(Border.BackgroundProperty, "InputBorderBrush");

        void Enable(FrameworkElement cell, bool on)
        {
            cell.IsHitTestVisible = on;
            cell.Opacity = on ? 1 : 0.4;
        }
        Enable(_speedCell, playing && effect != LightEffect.SingleColor || IsMusicReactiveOn || _vuFillActive);
        Enable(_brightnessCell, playing || temperature || IsMusicReactiveOn || _vuFillActive);

        FillPanel();
        RefreshStageLights();
        for (int i = 0; i < _stageLights.Count; i++) _stage.Paint(i);
        _loading = wasLoading;
    }

    private void RefreshStageLights()
    {
        foreach (var light in _stageLights)
        {
            if (light.DetailText == null) continue; // on the Devices tab
            string detail = light.Detail();
            if (light.DetailText.Text != detail) light.DetailText.Text = detail;
            if (light.PowerIcon == null || ((Border)light.PowerIcon.Parent).IsMouseOver && light.PowerIcon.Tag is bool shown && shown == light.On!()) continue;
            bool on = light.On!();
            light.PowerIcon.Tag = on;
            light.PowerIcon.SetResourceReference(Control.ForegroundProperty, on ? "AccentBrush" : "TextDimBrush");
            ((Border)light.PowerIcon.Parent).ToolTip = on ? $"Turn {light.Name} off" : $"Turn {light.Name} on";
        }
    }

    // ── Live colors ───────────────────────────────────────────────────

    /// <summary>The settings the room engine runs an effect with.</summary>
    private GlobalLightConfig RoomEffectConfig(LightEffect effect, bool ownColors)
    {
        ownColors &= effect != LightEffect.SingleColor;
        var (c1, c2) = ownColors ? GetEffectDefaultColors(effect) : (_roomColor1, _roomColor2);
        return new GlobalLightConfig
        {
            Enabled = true, Effect = effect,
            R = c1.R, G = c1.G, B = c1.B,
            R2 = c2.R, G2 = c2.G, B2 = c2.B,
            EffectSpeed = _roomEffectSpeed,
            PaletteName = ownColors || effect == LightEffect.SingleColor ? "" : _roomPalette.Name,
            Palette = ownColors || effect == LightEffect.SingleColor ? null : _roomPalette.Copy(),
        };
    }

    /// <summary>Play the effect under the mouse on the stage. The real lights don't change until it's clicked.</summary>
    private void HoverPreview(LightEffect effect)
    {
        _hoverEnd.Stop();
        _hoverRgb ??= new RgbController { RoomLook = true };
        _hoverRgb.SetBrightness(100);
        _hoverRgb.UpdateCustomPalettes(_config?.CustomPalettes);
        _hoverRgb.SetAudioBandsProvider(() => App.AudioAnalyzer?.SmoothedBands ?? Array.Empty<float>());
        _hoverRgb.UpdateGlobalConfig(RoomEffectConfig(effect, _roomColorsAuto));
    }

    private void EndHoverPreview()
    {
        _hoverEnd.Stop();
        _hoverRgb?.Dispose();
        _hoverRgb = null;
    }

    /// <summary>The colors running through the room right now, or null while the lights are left alone.</summary>
    private Color[]? CurrentRoomColors()
    {
        static Color[]? Read(byte[]? frame) => frame == null ? null
            : Enumerable.Range(0, frame.Length / 3).Select(i => Color.FromRgb(frame[i * 3], frame[i * 3 + 1], frame[i * 3 + 2])).ToArray();
        if (_hoverRgb != null) return Read(_hoverRgb.RenderOffline(FullKnobs));
        if (IsScreenSyncOn) return _screenColors?.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToArray();
        if (_activePattern == "__sync__") return Read(_knobFrame);
        return _roomRgb == null ? null : Read(_roomFrame);
    }

    /// <summary>Knobs and the effects themselves change speed and brightness too.</summary>
    private void ShowStageLevels()
    {
        if (_config == null || _stage?.Panel == null || _speedSlider == null || _brightnessSlider == null) return;
        bool wasLoading = _loading;
        _loading = true;
        if ((int)_speedSlider.Value != _roomEffectSpeed) _speedSlider.Value = _roomEffectSpeed;
        int bright = Math.Clamp(_config.Ambience.BrightnessScale, 1, 100);
        if ((int)_brightnessSlider.Value != bright) _brightnessSlider.Value = bright;
        _loading = wasLoading;
    }

    private double _effectPeak; // brightest color of the last seconds, 0-255

    private void PaintStage()
    {
        if (_stageLights.Count == 0 || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        // Buttons, Game Mode and power changes elsewhere also change what's playing
        if (_stage != null && (_activePattern, IsScreenSyncOn) != _shownState) RefreshEffectTab();
        else if (++_stageTick % 12 == 0)
        {
            if (_stage != null) foreach (var (on, show) in _modes) show(on());
            RefreshStageLights();
            ShowStageLevels();
        }

        var colors = CurrentRoomColors();
        Color At(double t)
        {
            double at = Math.Clamp(t, 0, 1) * (colors!.Length - 1);
            int i = Math.Min((int)at, colors.Length - 2);
            return colors.Length == 1 ? colors[0] : ThemeManager.Mix(colors[i], colors[i + 1], at - i);
        }

        if (_stage != null)
            for (int i = 0; i < _wash.Length; i++)
            {
                var c = colors == null ? Colors.Transparent : At(i / (double)(_wash.Length - 1));
                _wash[i].Color = colors == null ? c : ThemeManager.WithAlpha(c, (byte)(255 * RoomDevicePicture.Light(c)));
            }
        // Same split as AmbienceSync: the effect runs through the lights in order. Falling VU modes repeat on each.
        bool repeat = _config != null && RepeatsOnEachLight(_config);
        bool effectShown = colors != null && (_hoverRgb != null || !IsScreenSyncOn);
        // Many effects are dark, which looks grey in a picture. The same gain for every light, and it changes slowly,
        // so pulses and dark parts stay.
        _effectPeak = effectShown ? Math.Max(_effectPeak * 0.985, colors!.Max(c => Math.Max(c.R, Math.Max(c.G, c.B)))) : 0;
        double gain = Math.Clamp(255 / Math.Max(1, _effectPeak), 1, 5);
        int total = _stageLights.Where(l => l.Lit()).Sum(l => l.Zones), first = 0;
        foreach (var light in _stageLights)
        {
            // In product colors on the Devices tab, and on the stage unless an effect is playing or previewed: a
            // dark screen would leave them grey. The knobs have their own effects while they don't mirror the room.
            if (light.DetailText == null || !effectShown || light.Group == LightGroup.TurnUp && !light.Lit())
            {
                light.Picture.ShowProduct(light.On?.Invoke() ?? true, light.Brightness());
                continue;
            }
            if (colors == null || !light.Lit())
            {
                light.Picture.Show(null);
                continue;
            }
            if (_hoverRgb == null && light.Live?.Invoke() is { } live)
            {
                light.Picture.Show(live);
                continue;
            }
            int zones = light.Zones;
            bool split = zones > 0 && !repeat;
            int from = first;
            first += zones;
            var shown = Enumerable.Range(0, light.Single ? 1 : zones > 0 ? zones : 15).Select(z =>
                split ? At((from + z) / (double)Math.Max(1, total - 1)) : At(light.Single ? 0.5 : z / (zones > 0 ? Math.Max(1.0, zones - 1) : 14.0)));
            double bright = 0.45 + 0.55 * Math.Clamp(light.Brightness(), 0, 100) / 100;
            light.Picture.Show(shown.Select(c => RoomDevicePicture.Brighten(c, gain * bright)).ToArray());
        }
    }
}
