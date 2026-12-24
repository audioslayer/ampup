using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;
using Newtonsoft.Json;

namespace AmpUp.Views;

/// <summary>
/// The On-Screen Display page. This file loads and saves; OsdView.Overlays.cs is the Overlays tab,
/// OsdView.Wheels.cs and OsdView.Look.cs the Quick Wheels tab.
/// </summary>
public partial class OsdView : UserControl
{
    private AppConfig? _config;
    private Action<AppConfig>? _onSave;
    private readonly DispatcherTimer _debounceTimer;
    private bool _loading;
    private bool _configLoaded;
    private bool _displaySettingsSubscribed;

    /// <summary>Set by MainWindow — called when Quick Wheel changes require a full view refresh.</summary>
    public Action? OnRequestRefresh;

    private readonly FrameworkElement _header;
    private readonly StackPanel _overlaysTab = new();
    private readonly StackPanel _wheelsTab = new() { Visibility = Visibility.Collapsed };

    public OsdView()
    {
        InitializeComponent();

        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _debounceTimer.Tick += (_, _) => { _debounceTimer.Stop(); CollectAndSave(); };

        var help = UiKit.HelpTip("Overlays are small cards that show volume, profile and audio device changes over any app.\n\n" +
                          "Quick Wheels are radial menus: hold a button, turn a knob, let go to pick.", "On-Screen Display");
        _header = UiKit.PageHeader("On-Screen Display", "Pop-up overlays and Quick Wheels", BuildTabDock(), MaterialIconKind.MonitorDashboard, titleHelp: help);
        RootPanel.Children.Add(_header);
        RootPanel.Children.Add(_overlaysTab);
        RootPanel.Children.Add(_wheelsTab);
        BuildOverlaysTab();
        BuildWheelsTab();

        PageScroll.SizeChanged += (_, _) => LayoutPage();
        RootPanel.SizeChanged += (_, e) => { if (e.WidthChanged) LayoutPage(); };

        // Tiles carry the accent color themselves, so draw them again when it changes
        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(() =>
        {
            PaintOverlaysAccent();
            PaintWheelsAccent();
        });

        // Refresh monitor list when display config changes (monitors added/removed)
        Loaded += (_, _) => SubscribeDisplaySettingsChanged();
        IsVisibleChanged += OnVisibilityChanged;
        Unloaded += (_, _) => UnsubscribeDisplaySettingsChanged();
    }

    private FrameworkElement BuildTabDock()
    {
        var dock = new IconDock();
        dock.AddItem("overlays", "OVERLAYS", MaterialIconKind.BellOutline, "Overlays");
        dock.AddItem("wheels", "QUICK WHEELS", MaterialIconKind.ChartDonut, "Quick Wheels");
        dock.SelectedIndex = 0;
        dock.SelectionChanged += (_, _) =>
        {
            if (dock.SelectedIndex < 0) return;
            _overlaysTab.Visibility = Vis(dock.SelectedIndex == 0);
            _wheelsTab.Visibility = Vis(dock.SelectedIndex == 1);
            RestPopup();
            LayoutPage();
        };
        return dock;
    }

    private void LayoutPage()
    {
        double width = RootPanel.ActualWidth, height = PageScroll.ActualHeight - _header.ActualHeight - 26; // the header's own bottom margin is part of the 26
        if (width < 1 || PageScroll.ActualHeight < 1) return;
        if (_overlaysTab.Visibility == Visibility.Visible) LayoutOverlays(width, height);
        else LayoutWheels(width, height);
    }

    // ══════════════════ Load and save ══════════════════

    public void LoadConfig(AppConfig config, Action<AppConfig> onSave)
    {
        _loading = true;
        _config = config;
        _onSave = onSave;
        config.Osd.WheelLook ??= new QuickWheelLook();
        config.Osd.MonitorIndex = DisplayMonitorResolver.ResolveOsdMonitorIndex(config.Osd);
        LoadOverlays();
        LoadWheels();
        _loading = false;
        _configLoaded = true;
    }

    private void QueueSave()
    {
        if (_loading) return;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    /// <summary>The wheels are edited as copies; everything else on the page is already in the config.</summary>
    private void CollectAndSave()
    {
        if (_config == null || _onSave == null || !_configLoaded) return;

        // Key each trigger by (Device, LocalIdx) so a Turn Up Button 0 and an
        // N3 Side Button 0 don't collide in the diff below.
        var oldBindings = CollectTriggerBindings(_config.Osd.QuickWheels);
        _config.Osd.QuickWheels = _wheels.Select(CleanCopy).ToList();
        var newBindings = CollectTriggerBindings(_config.Osd.QuickWheels);

        SyncWheelButtonActions(oldBindings, newBindings);

        _onSave(_config);

        if (!oldBindings.SetEquals(newBindings)) OnRequestRefresh?.Invoke();
    }

    /// <summary>A copy of a wheel in which each slot only keeps the setting its action uses.</summary>
    private static QuickWheelConfig CleanCopy(QuickWheelConfig wheel)
    {
        var copy = Copy(wheel);
        copy.TriggerGesture = "hold";
        foreach (var slot in copy.CustomSlots)
        {
            if (slot.ActionId is not ("launch_exe" or "open_url" or "signalrgb_effect")) slot.Path = "";
            if (slot.ActionId != "macro") slot.MacroKeys = "";
            if (slot.ActionId != "switch_profile") slot.ProfileName = "";
            if (!UsesDevice(slot.ActionId)) slot.DeviceId = "";
        }
        return copy;
    }

    private static QuickWheelConfig Copy(QuickWheelConfig wheel) =>
        JsonConvert.DeserializeObject<QuickWheelConfig>(JsonConvert.SerializeObject(wheel))!;

    private static HashSet<(QuickWheelDevice Device, int LocalIdx)> CollectTriggerBindings(List<QuickWheelConfig> wheels)
    {
        var set = new HashSet<(QuickWheelDevice, int)>();
        foreach (var w in wheels)
            if (w.Enabled) set.Add((w.Device, w.TriggerButton));
        return set;
    }

    /// <summary>
    /// Sync HoldAction="quick_wheel" across the Turn Up + N3 button lists.
    /// Routes each binding to the right config slot based on Device.
    /// </summary>
    private void SyncWheelButtonActions(
        HashSet<(QuickWheelDevice Device, int LocalIdx)> oldBindings,
        HashSet<(QuickWheelDevice Device, int LocalIdx)> newBindings)
    {
        if (_config == null) return;

        foreach (var b in oldBindings.Except(newBindings))
            SetQuickWheelHoldAction(b.Device, b.LocalIdx, clear: true);

        foreach (var b in newBindings)
            SetQuickWheelHoldAction(b.Device, b.LocalIdx, clear: false);
    }

    /// <summary>
    /// Set or clear HoldAction="quick_wheel" on the right ButtonConfig.
    /// Turn Up uses position-indexed _config.Buttons; N3 uses sparse
    /// _config.N3.Buttons keyed by virtual Idx (find-or-create on set).
    /// Clears only stomp our own action so user edits survive.
    /// </summary>
    private void SetQuickWheelHoldAction(QuickWheelDevice device, int localIdx, bool clear)
    {
        if (_config == null) return;

        if (device == QuickWheelDevice.TurnUp)
        {
            var buttons = _config.Buttons;
            if (localIdx < 0 || localIdx >= buttons.Count) return;
            if (clear)
            {
                if (buttons[localIdx].HoldAction == "quick_wheel")
                    buttons[localIdx].HoldAction = "none";
            }
            else
            {
                buttons[localIdx].HoldAction = "quick_wheel";
            }
            return;
        }

        int virtualIdx = device switch
        {
            QuickWheelDevice.ScSideButton    => 10000 + localIdx,
            QuickWheelDevice.ScEncoderPress  => 10003 + localIdx,
            _                                => -1,
        };
        if (virtualIdx < 0) return;

        var list = _config.N3.Buttons;
        var btn = list.FirstOrDefault(b => b.Idx == virtualIdx);

        if (clear)
        {
            if (btn != null && btn.HoldAction == "quick_wheel")
                btn.HoldAction = "none";
            return;
        }

        if (btn == null)
        {
            btn = new ButtonConfig { Idx = virtualIdx, Action = "none", HoldAction = "quick_wheel" };
            list.Add(btn);
        }
        else
        {
            btn.HoldAction = "quick_wheel";
        }
    }

    // ══════════════════ Monitors added or removed ══════════════════

    private void SubscribeDisplaySettingsChanged()
    {
        if (_displaySettingsSubscribed) return;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _displaySettingsSubscribed = true;
    }

    private void UnsubscribeDisplaySettingsChanged()
    {
        if (!_displaySettingsSubscribed) return;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _displaySettingsSubscribed = false;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ReloadMonitors);

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) ReloadMonitors();
        else RestPopup();
    }

    private void ReloadMonitors()
    {
        if (_config == null) return;
        _config.Osd.MonitorIndex = DisplayMonitorResolver.ResolveOsdMonitorIndex(_config.Osd);
        RefreshMonitors();
    }

    // ══════════════════ Small parts ══════════════════

    private static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private static TextBlock Text(string text, double size, string brush = "TextPrimaryBrush", bool bold = false)
    {
        var tb = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return tb;
    }

    /// <summary>Rounded card in the theme's colors.</summary>
    private static Border Card(UIElement content, Thickness padding, double radius = 14, string fill = "CardBgBrush")
    {
        var card = new Border { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), Padding = padding, Child = content };
        card.SetResourceReference(Border.BackgroundProperty, fill);
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }

    /// <summary>A grid of equal tiles with as many columns as fit.</summary>
    private static UniformGrid TileGrid(double minTileWidth, int columns = 2)
    {
        var grid = new UniformGrid { Columns = columns };
        grid.SizeChanged += (_, e) => grid.Columns = Math.Max(1, (int)(e.NewSize.Width / minTileWidth));
        return grid;
    }

    /// <summary>Section title with a "?" card behind it and room for something at the right.</summary>
    private static FrameworkElement Section(string title, string? help = null, FrameworkElement? right = null, double top = 12)
    {
        var row = new Grid { Margin = new Thickness(4, top, 2, 6), MinHeight = 24 };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(Text(title, 12, "TextDimBrush", bold: true));
        if (help != null)
        {
            var tip = UiKit.HelpTip(help, title);
            tip.Margin = new Thickness(4, 0, 0, 0);
            left.Children.Add(tip);
        }
        row.Children.Add(left);
        if (right != null)
        {
            right.HorizontalAlignment = HorizontalAlignment.Right;
            row.Children.Add(right);
        }
        return row;
    }

    private static RadialGradientBrush NewGlow() => new() { RadiusX = 0.55, RadiusY = 0.75, Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42) };

    private static void PaintGlow(RadialGradientBrush glow)
    {
        var a = ThemeManager.Accent;
        glow.GradientStops = new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x44), 0), new(ThemeManager.WithAlpha(a, 0x24), 0.45),
            new(ThemeManager.WithAlpha(a, 0x0A), 0.8), new(ThemeManager.WithAlpha(a, 0), 1),
        };
    }
}
