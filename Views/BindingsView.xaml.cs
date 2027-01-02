using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// The Overview: your profiles, and each device as it is on the desk with what every knob, button
/// and key does next to it. Pointing at one lights up the other; a click opens it where it's edited.
/// </summary>
public class BindingsView : UserControl
{
    /// <summary>What one knob, button or key does. Lit together with it on the drawing.</summary>
    private sealed class Part
    {
        public Border Box = null!;
        public Action<bool> Light = null!;
    }

    private AppConfig? _config;
    private Action<string>? _onSwitchProfile, _onPreviewOsd;

    private readonly ScrollViewer _scroll;
    private readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 0, 24) };
    private readonly System.Windows.Threading.DispatcherTimer _colorTimer;

    // Reused across rebuilds, so they are detached from the old page first
    private readonly TurnUpDeviceDrawing _device = new();
    private readonly N3DeviceDrawing _n3Device = new();
    private readonly Viewbox _deviceBox, _n3Box;
    private readonly Part?[] _knobParts = new Part?[5], _buttonParts = new Part?[5], _n3ButtonParts = new Part?[9], _n3KnobParts = new Part?[3];
    private Action? _layout;

    /// <summary>A button or knob of the Turn Up was clicked.</summary>
    public Action<int>? OnEditButton { get; set; }
    public Action<int>? OnEditKnob { get; set; }
    /// <summary>A key or button of the N3 was clicked; its button index on the Home page.</summary>
    public Action<int>? OnEditN3Button { get; set; }
    public Action<int>? OnEditN3Knob { get; set; }
    /// <summary>Where an N3 knob is now, 0 to 1.</summary>
    public Func<KnobConfig, float>? N3Level { get; set; }

    public Action<string>? OnDuplicateProfile { get; set; }
    public Action<string, int>? OnMoveProfile { get; set; } // profileName, direction (-1=up, +1=down)

    public BindingsView()
    {
        _deviceBox = new Viewbox { Child = _device };
        _n3Box = new Viewbox { Child = _n3Device, VerticalAlignment = VerticalAlignment.Center };
        _device.WireFromKnobs();
        _device.HookKnobs(knob => OnEditKnob?.Invoke(knob));
        _device.HookButtons(button => OnEditButton?.Invoke(button));
        for (int n = 0; n < 5; n++)
        {
            int i = n;
            Link(_device.Columns[i].KnobHit, on => { _device.PaintKnob(i, false, on); _knobParts[i]?.Light(on); });
            Link(_device.Columns[i].KeyHit, on => _buttonParts[i]?.Light(on));
        }
        for (int n = 0; n < _n3Device.ButtonHits.Length; n++)
        {
            int i = n;
            Link(_n3Device.ButtonHits[i], on => _n3ButtonParts[i]?.Light(on));
            _n3Device.ButtonHits[i].MouseLeftButtonUp += (_, e) => { e.Handled = true; OnEditN3Button?.Invoke(N3DeviceDrawing.ButtonIdx(i)); };
        }
        for (int n = 0; n < 3; n++)
        {
            int i = n;
            Link(_n3Device.KnobHits[i], on => { _n3Device.PaintKnob(i, false, on); _n3KnobParts[i]?.Light(on); });
            _n3Device.KnobHits[i].MouseLeftButtonUp += (_, e) => { e.Handled = true; OnEditN3Knob?.Invoke(i); };
        }

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _root,
        };
        _scroll.SizeChanged += (_, _) => _layout?.Invoke();
        Content = _scroll;

        // View lives for the app's lifetime (MainWindow field), so a permanent subscription is fine.
        ThemeManager.OnAccentChanged += OnThemeChanged;
        ThemeManager.OnCardThemeChanged += OnThemeChanged;

        _colorTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _colorTimer.Tick += (_, _) =>
        {
            // Second line of defense: the window hooks below stop the timer when hidden or minimized
            if (IsVisible && Window.GetWindow(this)?.WindowState != WindowState.Minimized) PaintN3Levels();
        };

        Loaded += (_, _) =>
        {
            HookOwnerWindow();
            UpdateColorTimerForWindowState();
            Rebuild(); // knobs and buttons may have changed on the other pages
        };
        Unloaded += (_, _) => { UnhookOwnerWindow(); _colorTimer.Stop(); };
    }

    private static void Link(UIElement hit, Action<bool> light)
    {
        hit.MouseEnter += (_, _) => light(true);
        hit.MouseLeave += (_, _) => light(false);
    }

    // ── Hidden-window timer quiesce ─────────────────────────────────────
    // Hide-to-tray uses Hide(), which never raises Unloaded — without these
    // window hooks the 100ms color timer ticks forever with nothing visible.
    // Mirrors the _hwPreviewTimer pattern in MainWindow.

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
        => UpdateColorTimerForWindowState();

    private void OwnerWindow_StateChanged(object? sender, EventArgs e)
        => UpdateColorTimerForWindowState();

    private void UpdateColorTimerForWindowState()
    {
        bool quiesced = !IsLoaded || _ownerWindow == null
            || !_ownerWindow.IsVisible || _ownerWindow.WindowState == WindowState.Minimized;
        if (quiesced)
            _colorTimer.Stop();
        else
            _colorTimer.Start();
    }

    public void SetNavigationCallbacks(Action<string> onSwitchProfile, Action<string> onPreviewOsd)
    {
        _onSwitchProfile = onSwitchProfile;
        _onPreviewOsd = onPreviewOsd;
    }

    public void LoadConfig(AppConfig config)
    {
        _config = config;
        Rebuild();
    }

    /// <summary>
    /// Live device status. Called by MainWindow whenever a device connects or disconnects; repaints
    /// in place (no full rebuild).
    /// </summary>
    public void SetDeviceConnection(bool turnUpConnected, bool streamControllerConnected)
    {
        bool hadBoth = _turnUpConnected && _streamControllerConnected;
        _turnUpConnected = turnUpConnected;
        _streamControllerConnected = streamControllerConnected;
        if (_config?.HardwareMode == HardwareMode.Auto && hadBoth != (turnUpConnected && streamControllerConnected))
        {
            LoadConfig(_config); // shows one device or both
            return;
        }
        foreach (var paint in _connectionPainters) paint();
    }

    private bool _turnUpConnected, _streamControllerConnected;
    private readonly List<Action> _connectionPainters = new();

    // Off screen it's drawn again anyway when the page opens
    private void OnThemeChanged() => Dispatcher.BeginInvoke(() => { if (IsLoaded) Rebuild(); });

    // ── Page ──────────────────────────────────────────────────────────

    private void Rebuild()
    {
        if (_config == null) return;
        _root.Children.Clear();
        _connectionPainters.Clear();
        _layout = null;
        (_deviceBox.Parent as Panel)?.Children.Remove(_deviceBox);
        (_n3Box.Parent as Panel)?.Children.Remove(_n3Box);

        bool showTurnUp = ShouldShowTurnUpOverview(), showSc = ShouldShowStreamControllerOverview();
        _root.Children.Add(UiKit.PageHeader("Overview", "What every knob, button and key does",
            ButtonsView.BuildV2BarButton(MaterialIconKind.EyeOutline, "Preview OSD", filled: false, () => _onPreviewOsd?.Invoke(_config.ActiveProfile), out _),
            MaterialIconKind.ViewDashboardOutline,
            UiKit.HelpTip("Point at a knob, button or key to see what it does. Click it to change it.\n\nClick a profile to switch to it.", "Overview")));
        _root.Children.Add(BuildProfiles(showTurnUp, showSc));

        if (!showTurnUp && !showSc)
        {
            _root.Children.Add(UiKit.EmptyState(MaterialIconKind.Devices, "No device selected",
                "Pick Turn Up or N3 in Settings \u203A Devices to see what it does here."));
            return;
        }

        var stages = new Grid();
        var turnUp = showTurnUp ? BuildTurnUp() : default((Border Card, Action<double, double> Size)?);
        var n3 = showSc ? BuildN3() : default((Border Card, Action<double, double> Size)?);
        if (turnUp != null) stages.Children.Add(turnUp.Value.Card);
        if (n3 != null) stages.Children.Add(n3.Value.Card);
        _root.Children.Add(stages);

        // Below each other, or side by side in a wide, low window
        _layout = () =>
        {
            double width = _root.ActualWidth, height = _scroll.ActualHeight;
            if (width < 1 || height < 1) return;
            bool beside = turnUp != null && n3 != null && width >= 2200 && height < 1000;
            stages.ColumnDefinitions.Clear();
            stages.RowDefinitions.Clear();
            for (int i = 0; i < 2; i++)
            {
                if (beside) stages.ColumnDefinitions.Add(new ColumnDefinition());
                else stages.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            double each = beside ? width / 2 - 7 : width;
            if (turnUp is { } t)
            {
                t.Card.Margin = beside ? new Thickness(0, 0, 7, 0) : new Thickness(0, 0, 0, 12);
                t.Size(each, height);
            }
            if (n3 is { } s)
            {
                Grid.SetColumn(s.Card, beside ? 1 : 0);
                Grid.SetRow(s.Card, beside || turnUp == null ? 0 : 1);
                s.Card.Margin = new Thickness(beside ? 7 : 0, 0, 0, 0);
                s.Size(each, height);
            }
        };
        _root.SizeChanged -= OnRootSize;
        _root.SizeChanged += OnRootSize;
        _layout();
    }

    private void OnRootSize(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) _layout?.Invoke();
    }

    // ── Profiles ──────────────────────────────────────────────────────

    private FrameworkElement BuildProfiles(bool showTurnUp, bool showSc)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (string profile in _config!.Profiles)
        {
            string name = profile;
            bool active = name == _config.ActiveProfile;
            var config = active ? _config : ConfigManager.LoadProfile(name) ?? new AppConfig();
            int set = (showTurnUp ? CountTurnUpAssigned(config) : 0) + (showSc ? CountStreamControllerAssigned(config) : 0);
            int all = (showTurnUp ? 10 : 0) + (showSc ? 12 : 0);
            var (color, kind) = GetProfileVisuals(name);
            var tile = CatalogPanel.BuildTile(new CatalogItem("", name, active ? $"Active \u00B7 {set} of {all} set" : $"{set} of {all} set \u00B7 Click to switch", kind, color, "", null, null),
                active, false, () => { if (!active) _onSwitchProfile?.Invoke(name); });
            var more = UiKit.MoreButton(() => ProfileMenu(name, active), "Preview, duplicate or move this profile");
            more.HorizontalAlignment = HorizontalAlignment.Right;
            more.Margin = new Thickness(0, 0, 8, 0);
            var host = new Grid { Width = 262, Margin = new Thickness(-2, 0, 8, 4) };
            host.Children.Add(tile);
            host.Children.Add(more);
            row.Children.Add(host);
        }
        return row;
    }

    private IReadOnlyList<GlassMenuItem> ProfileMenu(string name, bool active)
    {
        int at = _config!.Profiles.IndexOf(name);
        return new List<GlassMenuItem>
        {
            new("Switch to this profile", MaterialIconKind.Check, () => _onSwitchProfile?.Invoke(name), IsEnabled: !active),
            new("Preview OSD", MaterialIconKind.EyeOutline, () => _onPreviewOsd?.Invoke(name)),
            new("Duplicate", MaterialIconKind.ContentCopy, () => OnDuplicateProfile?.Invoke(name)),
            GlassMenuItem.Sep,
            new("Move left", MaterialIconKind.ArrowLeft, () => OnMoveProfile?.Invoke(name, -1), IsEnabled: at > 0),
            new("Move right", MaterialIconKind.ArrowRight, () => OnMoveProfile?.Invoke(name, 1), IsEnabled: at >= 0 && at < _config.Profiles.Count - 1),
        };
    }

    private (Color Color, MaterialIconKind Kind) GetProfileVisuals(string profileName)
    {
        var iconCfg = _config?.ProfileIcons.GetValueOrDefault(profileName) ?? new ProfileIconConfig();
        Color color;
        try { color = (Color)ColorConverter.ConvertFromString(iconCfg.Color); }
        catch { color = ThemeManager.Accent; }
        if (!Enum.TryParse<MaterialIconKind>(iconCfg.Symbol, out var kind))
            kind = MaterialIconKind.AccountCircleOutline;
        return (color, kind);
    }

    // ── Devices ───────────────────────────────────────────────────────

    /// <summary>The stage the other pages put a device on, with its name and connection in the corner.</summary>
    private Border BuildStage(string name, Func<bool> connected, int set, int all, UIElement content)
    {
        var a = ThemeManager.Accent;
        var glow = new RadialGradientBrush
        {
            GradientStops = { new(ThemeManager.WithAlpha(a, 0x3C), 0), new(ThemeManager.WithAlpha(a, 0x1E), 0.45), new(ThemeManager.WithAlpha(a, 0), 1) },
        };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 11, 16, 0) };
        var title = new TextBlock { Text = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        head.Children.Add(title);
        var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(12, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var status = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        void Paint()
        {
            bool on = connected();
            status.Text = on ? "Connected" : "Not connected";
            status.SetResourceReference(TextBlock.ForegroundProperty, on ? "SuccessGrnBrush" : "TextDimBrush");
            dot.SetResourceReference(Shape.FillProperty, on ? "SuccessGrnBrush" : "TextDimBrush");
        }
        Paint();
        _connectionPainters.Add(Paint);
        head.Children.Add(dot);
        head.Children.Add(status);
        var count = UiKit.MutedText($"{set} of {all} set", 12);
        count.Margin = new Thickness(12, 0, 0, 0);
        count.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(count);

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var light = new Rectangle { Fill = glow, IsHitTestVisible = false };
        Grid.SetRowSpan(light, 2);
        layout.Children.Add(light);
        layout.Children.Add(head);
        Grid.SetRow(content, 1);
        layout.Children.Add(content);
        return ButtonsView.NewBlueprintCard(layout);
    }

    private (Border Card, Action<double, double> Size) BuildTurnUp()
    {
        _device.Config = _config;
        _device.ShowButtons(_config);
        _device.ShowKnobTips(_config);
        var cards = new Grid();
        for (int n = 0; n < 5; n++)
        {
            int i = n;
            var knob = _config!.Knobs.FirstOrDefault(k => k.Idx == i) ?? new KnobConfig { Idx = i, Target = "none" };
            var button = _config.Buttons.FirstOrDefault(b => b.Idx == i);
            _device.PaintKnob(i, false, false);
            _device.PaintKey(i, false, false);

            string name = string.IsNullOrEmpty(knob.Label) || knob.Label == "None" ? $"Knob {i + 1}" : knob.Label;
            _knobParts[i] = KnobPart(knob, name, !IsKnobAssigned(knob) ? "Nothing set" : FormatTarget(knob) is var does && does.Equals(name, StringComparison.OrdinalIgnoreCase) ? $"Knob {i + 1}" : does, on => _device.PaintKnob(i, false, on), () => OnEditKnob?.Invoke(i));
            var lines = Gestures(button, b => "");
            _buttonParts[i] = MakePart(ButtonsView.BlueprintActionIcon(MainAction(button)) ?? MaterialIconKind.Plus, null, ActionColor(MainAction(button)), lines[0],
                lines.Count > 1 ? lines.Skip(1) : new[] { $"Button {i + 1}" }, HasAnyAction(button), on => _device.PaintKey(i, false, on), () => OnEditButton?.Invoke(i));

            var line = new Border { Height = 1, Margin = new Thickness(10, 3, 10, 3) };
            line.SetResourceReference(Border.BackgroundProperty, "CardBorderBrush");
            var both = new StackPanel();
            both.Children.Add(_knobParts[i]!.Box);
            both.Children.Add(line);
            both.Children.Add(_buttonParts[i]!.Box);
            var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(4, 0, 4, 0), Child = both };
            card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            cards.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(card, i);
            cards.Children.Add(card);
        }
        _device.PaintLive();
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 0, 16) };
        stack.Children.Add(_deviceBox);
        stack.Children.Add(cards);
        const double shape = TurnUpDeviceDrawing.DrawingWidth / TurnUpDeviceDrawing.DrawingHeight;
        return (BuildStage("Turn Up", () => _turnUpConnected, CountTurnUpAssigned(_config!), 10, stack),
            (width, height) => stack.Width = Math.Max(200, Math.Min(width - 32, Math.Clamp(height * 0.27, 170, 420) * shape)));
    }

    private (Border Card, Action<double, double> Size) BuildN3()
    {
        var n3 = _config!.N3;
        _n3Device.ShowButtons(_config);
        var parts = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Center };
        for (int n = 0; n < 9; n++)
        {
            int i = n;
            var button = n3.Buttons.FirstOrDefault(b => b.Idx == N3DeviceDrawing.ButtonIdx(i));
            bool key = i < 6;
            var design = key ? n3.DisplayKeys.FirstOrDefault(k => k.Idx == i) : null;
            var lines = Gestures(button, b => b.FolderName);
            string where = key ? $"Key {i + 1}" : $"Button {i - 5}", label = (key ? design?.Title : button?.Label)?.Trim() ?? "";
            _n3ButtonParts[i] = MakePart(ButtonsView.N3ActionIcon(button) ?? MaterialIconKind.Plus, IsDisplayKeyDesigned(design) ? _n3Device.KeyImage(i) : null, ActionColor(MainAction(button)), lines[0],
                lines.Skip(1).Prepend(label.Length > 0 ? $"{where} \u00B7 {label}" : where), HasAnyAction(button) || IsDisplayKeyDesigned(design),
                on => _n3Device.PaintButton(i, on), () => OnEditN3Button?.Invoke(N3DeviceDrawing.ButtonIdx(i)));
            parts.Children.Add(Boxed(_n3ButtonParts[i]!));
        }
        for (int n = 0; n < 3; n++)
        {
            int i = n;
            var knob = n3.Knobs.FirstOrDefault(k => k.Idx == i) ?? new KnobConfig { Idx = i, Target = "none" };
            var press = n3.Buttons.FirstOrDefault(b => b.Idx == ButtonsView.StreamControllerEncoderPressBase + i);
            _n3Device.PaintKnob(i, false, false);
            string does = IsKnobAssigned(knob) ? FormatTarget(knob) : "Nothing set", where = ButtonsView.V2KnobName(i);
            _n3KnobParts[i] = KnobPart(knob, does, HasAnyAction(press) ? $"{where} \u00B7 Press: {Gestures(press, b => b.FolderName)[0]}" : where,
                on => _n3Device.PaintKnob(i, false, on), () => OnEditN3Knob?.Invoke(i));
            _n3Device.KnobHits[i].ToolTip = $"{where}: {does}\nClick to edit in Mixer";
            parts.Children.Add(Boxed(_n3KnobParts[i]!));
        }
        PaintN3Levels();

        var layout = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 10, 16, 16) };
        layout.Children.Add(_n3Box);
        layout.Children.Add(parts);
        const double shape = N3DeviceDrawing.DrawingWidth / N3DeviceDrawing.DrawingHeight;
        return (BuildStage("N3 stream controller", () => _streamControllerConnected, CountStreamControllerAssigned(_config), 12, layout), (width, height) =>
        {
            bool beside = width >= 860;
            double room = width - 34;
            layout.ColumnDefinitions.Clear();
            layout.RowDefinitions.Clear();
            for (int i = 0; i < 2; i++)
            {
                if (beside) layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                else layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            Grid.SetColumn(parts, beside ? 1 : 0);
            Grid.SetRow(parts, beside ? 0 : 1);
            _n3Box.Width = Math.Min(Math.Clamp(height * 0.29, 180, 430) * shape, beside ? room * 0.42 : room);
            parts.Width = beside ? Math.Min(room - _n3Box.Width - 24, 1200) : room;
            parts.Margin = beside ? new Thickness(24, 0, 0, 0) : new Thickness(0, 16, 0, 0);
        });
    }

    private void PaintN3Levels()
    {
        if (_config == null || !_n3Box.IsVisible) return;
        for (int i = 0; i < 3; i++)
            if (_config.N3.Knobs.FirstOrDefault(k => k.Idx == i) is { } knob) _n3Device.SetLevel(i, N3Level?.Invoke(knob) ?? 0);
    }

    // ── What one knob, button or key does ─────────────────────────────

    private static Part KnobPart(KnobConfig knob, string title, string line, Action<bool> lightDevice, Action onClick)
    {
        bool set = IsKnobAssigned(knob);
        // A plain app shows its own icon
        ImageSource? app = set && IsApp(knob.Target) ? MixerView.GetAppIcon(knob.Target) : knob.Target == "apps" && knob.Apps.Count == 1 ? MixerView.GetAppIcon(knob.Apps[0]) : null;
        return MakePart(set ? GetTargetIcon(knob.Target) : MaterialIconKind.Plus, app, TargetColor(knob.Target), title, new[] { line }, set, lightDevice, onClick);
    }

    private static Part MakePart(MaterialIconKind kind, ImageSource? image, Color color, string title, IEnumerable<string> lines, bool set, Action<bool> lightDevice, Action onClick)
    {
        var row = new Grid { Opacity = set ? 1 : 0.6 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = GridPicker.BuildTile(kind, null, image, color, 34);
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        var name = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        text.Children.Add(name);
        string all = title;
        foreach (string line in lines)
        {
            var sub = UiKit.MutedText(line, 11);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Add(sub);
            all += "\n" + line;
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(7, 6, 7, 6), Child = row, Cursor = Cursors.Hand, ToolTip = all + "\nClick to edit", MinHeight = 48 };
        ToolTipService.SetInitialShowDelay(box, 700);
        var part = new Part { Box = box };
        part.Light = on =>
        {
            var a = ThemeManager.Accent;
            box.Background = on ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x24)) : Brushes.Transparent;
            box.BorderBrush = on ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0xCC)) : Brushes.Transparent;
        };
        part.Light(false);
        Link(box, on => { part.Light(on); lightDevice(on); });
        box.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return part;
    }

    private static Border Boxed(Part part)
    {
        var card = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(3), Child = part.Box };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        return card;
    }

    /// <summary>What a tap does, then "Hold: …" and "Double press: …". Without a tap the first one set leads.</summary>
    private static List<string> Gestures(ButtonConfig? b, Func<ButtonConfig, string> space)
    {
        var lines = new List<string>();
        if (b != null)
        {
            if (IsSet(b.Action)) lines.Add(ActionText(b.Action, b.Path, b.MacroKeys, b.ProfileName, space(b)));
            if (IsSet(b.DoublePressAction)) lines.Add("Double press: " + ActionText(b.DoublePressAction, b.DoublePressPath, b.DoublePressMacroKeys, b.DoublePressProfileName, b.DoublePressFolderName is { Length: > 0 } two ? two : space(b)));
            if (IsSet(b.HoldAction)) lines.Add("Hold: " + ActionText(b.HoldAction, b.HoldPath, b.HoldMacroKeys, b.HoldProfileName, b.HoldFolderName is { Length: > 0 } held ? held : space(b)));
        }
        if (lines.Count == 0) lines.Add("Nothing set");
        return lines;
    }

    /// <summary>The action by the name the Buttons page uses, with what it acts on.</summary>
    private static string ActionText(string action, string path, string keys, string profile, string space) => action switch
    {
        "open_folder" => string.IsNullOrEmpty(space) ? "Go Home" : $"Open {space}",
        "launch_exe" when !string.IsNullOrEmpty(path) => $"Open {AppPathPicker.NameFor(path)}",
        "close_program" when !string.IsNullOrEmpty(path) => $"Close {AppPathPicker.NameFor(path)}",
        "mute_program" when !string.IsNullOrEmpty(path) => $"Mute {AppPathPicker.NameFor(path)}",
        "spotify_playlist" when AmpUp.Core.Services.SpotifyLink.NameOf(path) is { Length: > 0 } playlist => $"Play {playlist}",
        "group_toggle" when !string.IsNullOrEmpty(path) => $"{path} on / off",
        "switch_profile" when !string.IsNullOrEmpty(profile) => $"Switch to {profile}",
        "switch_profile" when !string.IsNullOrEmpty(path) => $"Switch to {path}",
        "sc_go_to_page" when !string.IsNullOrEmpty(path) => $"Go to page {path}",
        "macro" or "macro_hold" when !string.IsNullOrEmpty(keys) => $"Press {string.Join(" + ", keys.Split('+').Select(k => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(k.Trim())))}",
        _ => ActionName(action),
    };

    private static string? MainAction(ButtonConfig? b) => b == null ? null : IsSet(b.Action) ? b.Action : IsSet(b.DoublePressAction) ? b.DoublePressAction : b.HoldAction;

    private static Color ActionColor(string? action) => action != null && ButtonsView.ActionColors.TryGetValue(action, out var color) ? color : ThemeManager.Accent;

    internal static string ButtonTip(ButtonConfig? b)
    {
        var lines = Gestures(b, x => x.FolderName);
        if (IsSet(b?.Action)) lines[0] = "Tap: " + lines[0];
        lines.Add("Click to edit in Buttons");
        return string.Join("\n", lines);
    }

    private static bool IsKnobAssigned(KnobConfig? k)
        => k != null && !string.IsNullOrEmpty(k.Target) && k.Target != "none";

    private static bool HasAnyAction(ButtonConfig? b)
        => b != null && (IsSet(b.Action) || IsSet(b.DoublePressAction) || IsSet(b.HoldAction));

    private static bool IsSet(string? action) => !string.IsNullOrEmpty(action) && action != "none";

    private static bool IsDisplayKeyDesigned(StreamControllerDisplayKeyConfig? key)
        => key != null && (!string.IsNullOrWhiteSpace(key.Title)
                           || !string.IsNullOrWhiteSpace(key.ImagePath)
                           || !string.IsNullOrWhiteSpace(key.PresetIconKind)
                           || key.DisplayType != DisplayKeyType.Normal);

    private static int CountTurnUpAssigned(AppConfig c)
        => Enumerable.Range(0, 5).Count(i => IsKnobAssigned(c.Knobs.FirstOrDefault(k => k.Idx == i)))
         + Enumerable.Range(0, 5).Count(i => HasAnyAction(c.Buttons.FirstOrDefault(b => b.Idx == i)));

    private static int CountStreamControllerAssigned(AppConfig c)
        => Enumerable.Range(0, 6).Count(i => IsDisplayKeyDesigned(c.N3.DisplayKeys.FirstOrDefault(k => k.Idx == i))
                                             || HasAnyAction(c.N3.Buttons.FirstOrDefault(b => b.Idx == 100 + i)))
         + Enumerable.Range(0, 6).Count(i => HasAnyAction(c.N3.Buttons.FirstOrDefault(b => b.Idx == 10000 + i)));

    private static MaterialIconKind GetTargetIcon(string? target)
    {
        var t = target ?? "";
        return t switch
        {
            "master" => MaterialIconKind.VolumeHigh,
            "mic" => MaterialIconKind.Microphone,
            "system" => MaterialIconKind.BellOutline,
            "any" or "active_window" => MaterialIconKind.Application,
            "apps" => MaterialIconKind.Apps,
            "output_device" => MaterialIconKind.Speaker,
            "input_device" => MaterialIconKind.MicrophoneVariant,
            "monitor" => MaterialIconKind.MonitorShimmer,
            "led_brightness" => MaterialIconKind.Brightness6,
            "discord_input_volume" => MaterialIconKind.Microphone,
            "discord_output_volume" => MaterialIconKind.Headset,
            "room_lights" => MaterialIconKind.HomeLightbulbOutline,
            _ when AmpUp.Services.RoomKnobs.Find(t) is { } room => room.Icon,
            _ when AmpUp.Services.FanKnobs.Find(t) is { } fans => fans.Icon,
            _ when t.StartsWith("ha_") => MaterialIconKind.HomeAssistant,
            _ when t.StartsWith("govee") => MaterialIconKind.LightbulbOutline,
            _ when t.StartsWith("corsair_") => MaterialIconKind.Fan,
            _ when t.StartsWith("vm_") => MaterialIconKind.TuneVertical,
            _ when t.StartsWith("obs:") => MaterialIconKind.Broadcast,
            _ => MaterialIconKind.Knob,
        };
    }

    /// <summary>A target that is the name of a program, not something built in.</summary>
    private static bool IsApp(string target) => GetTargetIcon(target) == MaterialIconKind.Knob && !target.Contains(':') && !target.StartsWith("sc_") && target != "room_lights";

    private static Color TargetColor(string? target) => target switch
    {
        "master" => Color.FromRgb(0x66, 0xBB, 0x6A),
        "mic" or "input_device" or "discord_input_volume" => Color.FromRgb(0xEF, 0x53, 0x50),
        "active_window" => Color.FromRgb(0xAB, 0x47, 0xBC),
        "any" or "apps" => Color.FromRgb(0x26, 0xC6, 0xDA),
        "system" or "output_device" => Color.FromRgb(0x42, 0xA5, 0xF5),
        "monitor" or "led_brightness" => Color.FromRgb(0xFF, 0xD5, 0x4F),
        _ when AmpUp.Services.RoomKnobs.Find(target) is { } room => room.Color,
        _ when AmpUp.Services.FanKnobs.Find(target) is { } fans => fans.Color,
        _ => ThemeManager.Accent,
    };

    /// <summary>
    /// Which surfaces to render on the Overview. Driven by:
    ///   1. HardwareMode (hard gates — SC-only never shows Turn Up, etc.)
    ///   2. Both when both are in use, else the device last shown (PreferredSurface).
    /// </summary>
    private bool ShouldShowTurnUpOverview()
    {
        if (_config == null) return false;
        if (_config.HardwareMode == HardwareMode.StreamControllerOnly) return false;
        if (_config.HardwareMode == HardwareMode.TurnUpOnly) return true;
        if (_config.HardwareMode == HardwareMode.DualMode || (_turnUpConnected && _streamControllerConnected)) return true;
        var surface = _config.TabSelection.PreferredSurface;
        return surface == DeviceSurface.TurnUp || surface == DeviceSurface.Both;
    }

    private bool ShouldShowStreamControllerOverview()
    {
        if (_config == null) return false;
        if (_config.HardwareMode == HardwareMode.TurnUpOnly) return false;
        if (_config.HardwareMode == HardwareMode.StreamControllerOnly) return true;
        if (_config.HardwareMode == HardwareMode.DualMode || (_turnUpConnected && _streamControllerConnected)) return true;
        var surface = _config.TabSelection.PreferredSurface;
        return surface == DeviceSurface.StreamController || surface == DeviceSurface.Both;
    }

    internal static string FormatTarget(KnobConfig knob)
    {
        var t = knob.Target ?? "none";
        return t switch
        {
            "none" or "" => "—",
            "master" => "Master volume",
            "mic" => "Microphone",
            "system" => "System sounds",
            "any" => "Next playing app",
            "active_window" => "Focused app",
            "apps" => knob.Apps.Count > 0
                ? string.Join(", ", knob.Apps.Select(FormatAppName))
                : "App group",
            "output_device" => "Speaker / headset",
            "input_device" => "Mic device",
            "monitor" => "Monitor brightness",
            "led_brightness" => "Turn Up LED brightness",
            "discord_input_volume" => "Discord input volume",
            "discord_output_volume" => "Discord output volume",
            _ when AmpUp.Services.RoomKnobs.Find(t) is { } room => room.Name,
            _ when AmpUp.Services.FanKnobs.Find(t) is { } fans => fans.Name,
            _ when t.StartsWith("ha_") => FormatHATarget(t),
            _ when t.StartsWith("govee:") => "Govee",
            _ when t == "govee" => "Govee",
            _ when t.StartsWith("vm_strip:") => $"VM Strip {t.Split(':')[1]}",
            _ when t.StartsWith("vm_bus:") => $"VM Bus {t.Split(':')[1]}",
            _ when t.StartsWith("obs:") => $"OBS · {t.Substring(4)}",
            _ => FormatAppName(t)
        };
    }

    private static string FormatHATarget(string target)
    {
        // Config stores "ha_light:light.office_lamp" — extract domain and entity
        var parts = target.Split(':', 2);
        var domain = parts[0];
        var entityId = parts.Length > 1 ? parts[1] : "";

        var domainName = domain switch
        {
            "ha_light" => "Light",
            "ha_media" => "Media Player",
            "ha_fan" => "Fan",
            "ha_cover" => "Cover",
            _ => domain.Replace("ha_", "")
        };

        if (!string.IsNullOrEmpty(entityId))
        {
            // Convert "light.office_lamp" → "Office Lamp"
            var name = entityId.Contains('.') ? entityId.Split('.', 2)[1] : entityId;
            name = name.Replace("_", " ");
            name = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);
            return name;
        }

        return $"Home Assistant ({domainName})";
    }

    /// <summary>The same names the Buttons page uses.</summary>
    private static string ActionName(string action) => action == "none" ? "None"
        : ActionPicker.ActionMeta.TryGetValue(action, out var meta) ? meta.Title
        : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(action.Replace("_", " "));

    private static string FormatAppName(string app) => AppPathPicker.NameFor(app);
}
