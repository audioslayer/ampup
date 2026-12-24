using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Services;
using Material.Icons;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace AmpUp.Views;

/// <summary>
/// The Overlays tab: a drawing of the chosen monitor with the real pop-up on it, a card per kind of
/// pop-up next to it, and the monitors below. A click on the screen moves the pop-up there.
/// </summary>
public partial class OsdView
{
    private enum Popup { Volume, Profile, Device }

    private sealed class PopupCard
    {
        public Border Card = null!;
        public StyledSlider Time = null!;
        public TextBlock TimeText = null!;
        public Grid TimeRow = null!;
        public Action<bool> SetSwitch = null!;
        public Func<OsdConfig, bool> IsOn = null!;
        public Func<OsdConfig, double> Seconds = null!;
    }

    private static readonly (OsdPosition Pos, string Label)[] OsdSpots =
    {
        (OsdPosition.TopLeft, "Top left"), (OsdPosition.TopCenter, "Top center"), (OsdPosition.TopRight, "Top right"),
        (OsdPosition.BottomLeft, "Bottom left"), (OsdPosition.BottomCenter, "Bottom center"), (OsdPosition.BottomRight, "Bottom right"),
    };

    private const double Bezel = 7, TaskbarShare = 0.045;

    private readonly RadialGradientBrush _overlayGlow = NewGlow();
    private readonly Canvas _screen = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Border _monitor = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(Bezel), Background = Brushes.Transparent };
    private readonly LinearGradientBrush _wallpaper = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
    private readonly Rectangle[] _spotHits = new Rectangle[6];
    private readonly Rectangle[] _spotMarks = new Rectangle[6];
    private readonly Border _fakeWindow = new() { CornerRadius = new CornerRadius(5), IsHitTestVisible = false };
    private readonly Border _taskbar = new() { IsHitTestVisible = false };
    private readonly OsdCard _demo = new();
    private readonly ScaleTransform _demoScale = new(1, 1);
    private readonly TranslateTransform _demoShift = new();
    private readonly Grid _demoHost = new() { Cursor = Cursors.Hand, ToolTip = "Click to see it for real on your screen" };
    private readonly TextBlock _spotText = Text("", 13, bold: true);

    private readonly PopupCard[] _popups = new PopupCard[3];
    private readonly StackPanel _popupColumn = new() { VerticalAlignment = VerticalAlignment.Center };
    private Action<bool> _setFullscreenSwitch = _ => { };
    private Action<bool> _setKeyboardSwitch = _ => { };
    private readonly Grid _keyboardRow = new() { Margin = new Thickness(2, 4, 0, 2) };
    private Border _overlayStage = null!, _screensCard = null!;
    private readonly UniformGrid _monitorTiles = TileGrid(250, 3);

    private Popup _popup, _shownPopup;
    private double _screenRatio = 16.0 / 9;
    private string? _deviceName; // read when it's first shown

    private readonly DispatcherTimer _playTimer = new();
    private Action? _playNext;
    private OsdOverlay? _realPopup;

    // ── Build ─────────────────────────────────────────────────────────

    private void BuildOverlaysTab()
    {
        _playTimer.Tick += (_, _) =>
        {
            _playTimer.Stop();
            var next = _playNext;
            _playNext = null;
            next?.Invoke();
        };

        var monitor = BuildMonitor();
        _popups[0] = BuildPopupCard(Popup.Volume, "Volume", "When the volume changes", MaterialIconKind.VolumeHigh, Color.FromRgb(0x42, 0xA5, 0xF5),
            "Shows the knob's name and new level while you turn it. Click it to open the volume of every app, like the tray mixer. It then stays until you click somewhere else.",
            o => o.ShowVolume, (o, on) => o.ShowVolume = on, o => o.VolumeDuration, (o, s) => o.VolumeDuration = s);
        AddKeyboardRow();
        _popups[1] = BuildPopupCard(Popup.Profile, "Profile", "When you switch profiles", MaterialIconKind.AccountSwitchOutline, Color.FromRgb(0xBA, 0x68, 0xC8),
            "Shows the new profile and what its knobs and buttons do, when you switch by button or automatically.",
            o => o.ShowProfileSwitch, (o, on) => o.ShowProfileSwitch = on, o => o.ProfileDuration, (o, s) => o.ProfileDuration = s);
        _popups[2] = BuildPopupCard(Popup.Device, "Audio device", "When a button changes it", MaterialIconKind.Speaker, Color.FromRgb(0xFF, 0xB3, 0x47),
            "Shows which speaker, headset or mic is now the default when a button cycles or selects a device.",
            o => o.ShowDeviceSwitch, (o, on) => o.ShowDeviceSwitch = on, o => o.DeviceDuration, (o, s) => o.DeviceDuration = s);

        var fullscreen = PopupHead("Hide over fullscreen apps", "Keeps games and videos clear", MaterialIconKind.Fullscreen, Color.FromRgb(0x4D, 0xB6, 0xAC),
            "Stops overlays from covering fullscreen games, videos and presentations. The knobs and buttons still work as normal.",
            UiKit.Switch(false, on =>
            {
                if (_config == null) return;
                _config.Osd.HideInFullscreen = on;
                QueueSave();
            }, out _setFullscreenSwitch, "Don't show overlays over fullscreen games or apps"));
        _popupColumn.Children.Add(Card(fullscreen, new Thickness(10, 8, 12, 8)));

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 20, 18, 18) };
        _popupColumn.Margin = new Thickness(26, 0, 0, 0);
        row.Children.Add(monitor);
        row.Children.Add(_popupColumn);
        var stage = new Grid();
        stage.Children.Add(new Rectangle { Fill = _overlayGlow, IsHitTestVisible = false });
        stage.Children.Add(row);
        _overlayStage = ButtonsView.NewBlueprintCard(stage);
        _overlaysTab.Children.Add(_overlayStage);

        var identify = ButtonsView.BuildV2BarButton(MaterialIconKind.MonitorEye, "Show numbers", filled: false, MonitorIdentifyOverlay.Show, out _);
        identify.ToolTip = "Show each screen's number on it";
        var screens = new StackPanel();
        screens.Children.Add(Section("Show overlays on", "The screen that overlays and Quick Wheels appear on. If it's not connected, the main one is used.", identify, top: 0));
        screens.Children.Add(_monitorTiles);
        _screensCard = Card(screens, new Thickness(12, 10, 12, 12), 16);
        _screensCard.Margin = new Thickness(0, 10, 0, 0);
        _overlaysTab.Children.Add(_screensCard);
        PaintOverlaysAccent();
    }

    private FrameworkElement BuildMonitor()
    {
        var plastic = new SolidColorBrush(Color.FromRgb(0x08, 0x09, 0x0B)); // the same black as the device drawings
        _monitor.BorderBrush = plastic;
        _screen.Children.Add(_fakeWindow);
        _screen.Children.Add(_taskbar);
        // Something that looks like an open app
        _fakeWindow.Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        var lights = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 0) };
        for (int i = 0; i < 3; i++)
            lights.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(2, 5, 2, 5), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) });
        _fakeWindow.Child = new Border { VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(5, 5, 0, 0), Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)), Child = lights };
        _taskbar.Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 5; i++)
            dots.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(2), Margin = new Thickness(3, 0, 3, 0), Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) });
        _taskbar.Child = dots;

        // A click zone and an outline for each of the six spots
        for (int i = 0; i < 6; i++)
        {
            int spot = i;
            var hit = _spotHits[i] = new Rectangle { Fill = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"Show overlays {OsdSpots[i].Label.ToLower()}" };
            hit.MouseEnter += (_, _) => PaintSpot(spot, true);
            hit.MouseLeave += (_, _) => PaintSpot(spot, false);
            hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetOsdPosition(OsdSpots[spot].Pos); };
            _screen.Children.Add(hit);
        }
        for (int i = 0; i < 6; i++)
        {
            _spotMarks[i] = new Rectangle { RadiusX = 7, RadiusY = 7, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false };
            _screen.Children.Add(_spotMarks[i]);
        }

        _demo.LayoutTransform = _demoScale;
        _demoHost.RenderTransform = _demoShift;
        _demoHost.Children.Add(_demo);
        _demoHost.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowRealPopup(); };
        _screen.Children.Add(_demoHost);
        _monitor.Child = _screen;
        _monitor.Background = _wallpaper;

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_monitor);
        stack.Children.Add(new Border { Width = 44, Height = 14, Background = plastic, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new Border { Width = 128, Height = 5, CornerRadius = new CornerRadius(2.5), Background = plastic, HorizontalAlignment = HorizontalAlignment.Center });

        var caption = new Grid { Margin = new Thickness(2, 12, 2, 0) };
        var where = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pin = UiKit.Icon(MaterialIconKind.CursorMove, 16, "AccentBrush");
        pin.Margin = new Thickness(0, 0, 7, 0);
        where.Children.Add(pin);
        where.Children.Add(_spotText);
        var hint = UiKit.MutedText("Click the screen to move it", 12);
        hint.Margin = new Thickness(10, 1, 2, 0);
        where.Children.Add(hint);
        where.Children.Add(UiKit.HelpTip("Hover the screen to see where the overlay would go, then click to move it there.\n\n" +
            "Windows draws its own volume popup near the top left or bottom center. Pick a different spot so the two don't overlap.", "Position"));
        caption.Children.Add(where);
        var real = ButtonsView.BuildV2BarButton(MaterialIconKind.Play, "Show for real", filled: false, ShowRealPopup, out _);
        real.HorizontalAlignment = HorizontalAlignment.Right;
        real.ToolTip = "See this overlay on your own screen";
        caption.Children.Add(real);
        stack.Children.Add(caption);
        return stack;
    }

    /// <summary>Icon, name with a "?" card, one line about it, and a switch.</summary>
    private static Grid PopupHead(string title, string description, MaterialIconKind icon, Color color, string help, Border toggle)
    {
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(UiKit.IconTile(color, icon));
        var name = new DockPanel { LastChildFill = false };
        name.Children.Add(Text(title, 12.5, bold: true));
        var tip = UiKit.HelpTip(help, title);
        tip.Margin = new Thickness(3, -2, 0, -2);
        name.Children.Add(tip);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
        text.Children.Add(name);
        var about = Text(description, 11, "TextDimBrush");
        about.Margin = new Thickness(0, 1, 0, 0);
        text.Children.Add(about);
        Grid.SetColumn(text, 1);
        head.Children.Add(text);
        Grid.SetColumn(toggle, 2);
        head.Children.Add(toggle);
        return head;
    }

    private PopupCard BuildPopupCard(Popup kind, string title, string description, MaterialIconKind icon, Color color, string help,
        Func<OsdConfig, bool> isOn, Action<OsdConfig, bool> setOn, Func<OsdConfig, double> seconds, Action<OsdConfig, double> setSeconds)
    {
        var p = new PopupCard { IsOn = isOn, Seconds = seconds };
        var toggle = UiKit.Switch(false, on =>
        {
            if (_config == null) return;
            setOn(_config.Osd, on);
            QueueSave();
            SelectPopup(kind);
        }, out p.SetSwitch, $"Show this overlay: {help}");

        p.Time = new StyledSlider { Minimum = 0.3, Maximum = 8, Step = 0.1, ShowLabel = false, Height = 22, ToolTip = "How long the overlay stays visible" };
        p.TimeText = Text("", 12, "AccentBrush", bold: true);
        p.TimeText.MinWidth = 32;
        p.TimeText.TextAlignment = TextAlignment.Right;
        p.Time.ValueChanged += (_, _) =>
        {
            p.TimeText.Text = $"{p.Time.Value:F1} s";
            if (_loading || _config == null) return;
            setSeconds(_config.Osd, Math.Round(p.Time.Value, 1));
            if (_popup != kind) SelectPopup(kind, play: false);
            QueueSave();
        };
        p.Time.MouseLeftButtonUp += (_, _) => PlayPopup(); // see the new time
        p.TimeRow = new Grid { Margin = new Thickness(2, 7, 0, 0) };
        p.TimeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        p.TimeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        p.TimeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stays = Text("Stays", 11.5, "TextSecBrush");
        stays.Margin = new Thickness(0, 0, 8, 0);
        p.TimeRow.Children.Add(stays);
        Grid.SetColumn(p.Time, 1);
        p.TimeRow.Children.Add(p.Time);
        Grid.SetColumn(p.TimeText, 2);
        p.TimeRow.Children.Add(p.TimeText);

        var body = new StackPanel();
        body.Children.Add(PopupHead(title, description, icon, color, help, toggle));
        body.Children.Add(p.TimeRow);
        p.Card = Card(body, new Thickness(10, 9, 12, 7));
        p.Card.Margin = new Thickness(0, 0, 0, 8);
        p.Card.Cursor = Cursors.Hand;
        p.Card.MouseEnter += (_, _) =>
        {
            PaintPopupCard(kind, true);
            if (kind != _shownPopup && !_playTimer.IsEnabled) ShowPopupAtRest(kind);
        };
        p.Card.MouseLeave += (_, _) =>
        {
            PaintPopupCard(kind, false);
            if (_shownPopup != _popup && !_playTimer.IsEnabled) ShowPopupAtRest(_popup);
        };
        p.Card.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectPopup(kind); };
        _popupColumn.Children.Add(p.Card);
        return p;
    }

    /// <summary>On the Volume card: also show it when a keyboard changes the volume.</summary>
    private void AddKeyboardRow()
    {
        var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(Text("Keyboard volume keys too", 11.5, "TextSecBrush"));
        name.Children.Add(UiKit.HelpTip("Also shows the overlay when the Windows volume is changed without Amp Up: keyboard keys, a headset or another app.\n\n" +
            "Amp Up then handles the volume keys itself, so the Windows volume popup stays away.", "Keyboard volume keys"));
        var toggle = UiKit.Switch(false, on =>
        {
            if (_config == null) return;
            _config.Osd.ShowVolumeFromKeyboard = on;
            QueueSave();
            SelectPopup(Popup.Volume);
        }, out _setKeyboardSwitch, "Show the volume overlay for keyboard volume keys");
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        _keyboardRow.Children.Add(name);
        _keyboardRow.Children.Add(toggle);
        ((StackPanel)_popups[0].Card.Child).Children.Add(_keyboardRow);
    }

    // ── Load ──────────────────────────────────────────────────────────

    private void LoadOverlays()
    {
        var osd = _config!.Osd;
        foreach (var p in _popups)
        {
            p.SetSwitch(p.IsOn(osd));
            p.Time.Value = p.Seconds(osd);
            p.TimeText.Text = $"{p.Seconds(osd):F1} s";
        }
        _setFullscreenSwitch(osd.HideInFullscreen);
        _setKeyboardSwitch(osd.ShowVolumeFromKeyboard);
        RefreshMonitors();
        RefreshPopupCards();
        RestPopup();
    }

    private static string DefaultOutputName()
    {
        string id = GetDefaultDeviceId(NAudio.CoreAudioApi.DataFlow.Render);
        return GetAudioDevices(NAudio.CoreAudioApi.DataFlow.Render).FirstOrDefault(d => d.id == id).name ?? "Speakers";
    }

    private void RefreshMonitors()
    {
        if (_config == null) return;
        var monitors = DisplayMonitorResolver.GetMonitors();
        int current = monitors.Any(m => m.Index == _config.Osd.MonitorIndex) ? _config.Osd.MonitorIndex : monitors.FirstOrDefault()?.Index ?? 0;
        var screens = System.Windows.Forms.Screen.AllScreens;
        _monitorTiles.Children.Clear();
        foreach (var m in monitors)
        {
            var size = m.Index >= 0 && m.Index < screens.Length ? screens[m.Index].Bounds.Size : m.WorkingArea.Size;
            if (m.Index == current && size.Height > 0) _screenRatio = Math.Clamp((double)size.Width / size.Height, 0.5, 3.6);
            var item = new CatalogItem("", m.DisplayName, $"Screen {m.Number}, {size.Width} \u00D7 {size.Height}{(m.IsPrimary ? ", main" : "")}", MaterialIconKind.Monitor, ThemeManager.Accent, "");
            _monitorTiles.Children.Add(CatalogPanel.BuildTile(item, m.Index == current, false, () => PickMonitor(m.Index)));
        }
        LayoutPage();
    }

    private void PickMonitor(int index)
    {
        if (_config == null) return;
        DisplayMonitorResolver.RememberOsdMonitor(_config.Osd, index);
        QueueSave();
        RefreshMonitors();
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>The screen takes the room the cards leave, in the shape of the chosen monitor.</summary>
    private void LayoutOverlays(double width, double height)
    {
        double cards = Math.Clamp(width * 0.23, 292, 370);
        _popupColumn.Width = cards;
        double maxWidth = Math.Clamp(Math.Min(width - cards - 26 - 40 - 2 * Bezel, width * 0.6), 240, 2000);
        double maxHeight = Math.Clamp(height - 330, Math.Min(270, maxWidth * 0.62), 900);
        double w = Math.Min(maxWidth, maxHeight * _screenRatio), h = w / _screenRatio;
        w = Math.Round(w);
        h = Math.Round(h);
        _monitor.Width = w + 2 * Bezel;
        _screen.Width = w;
        _screen.Height = h;

        double bar = Math.Max(12, h * TaskbarShare);
        Place(_taskbar, 0, h - bar, w, bar);
        Place(_fakeWindow, w * 0.27, h * 0.24, w * 0.46, h * 0.42);
        for (int i = 0; i < 6; i++) Place(_spotHits[i], i % 3 * w / 3, i / 3 * h / 2, w / 3, h / 2);
        // Bigger than life, or it couldn't be read; the three kinds keep their sizes relative to each other
        _demoScale.ScaleX = _demoScale.ScaleY = Math.Clamp(w * 0.3 / OsdCard.SmallWidth, 0.3, 1);
        double markW = OsdCard.SmallWidth * _demoScale.ScaleX, markH = 86 * _demoScale.ScaleX;
        for (int i = 0; i < 6; i++)
        {
            var at = SpotPoint(OsdSpots[i].Pos, new Size(markW, markH));
            Place(_spotMarks[i], at.X, at.Y, markW, markH);
        }
        // Fill the window: the light on the stage may use what's left
        _overlayStage.MinHeight = Math.Clamp(height - _screensCard.ActualHeight - 10, 0, 1300);
        PlacePopup(slide: false);
    }

    private static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        (e.Width, e.Height) = (w, h);
    }

    private Point SpotPoint(OsdPosition pos, Size size)
    {
        const double pad = 12;
        double w = _screen.Width, h = _screen.Height - _taskbar.Height;
        string p = pos.ToString();
        return new Point(
            p.EndsWith("Left") ? pad : p.EndsWith("Right") ? w - size.Width - pad : (w - size.Width) / 2,
            p.StartsWith("Top") ? pad : h - size.Height - pad);
    }

    /// <summary>Put the pop-up on its spot; <paramref name="slide"/> moves it over from the old one.</summary>
    private void PlacePopup(bool slide)
    {
        if (_config == null || double.IsNaN(_screen.Width)) return;
        _demo.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var at = SpotPoint(_config.Osd.Position, _demo.DesiredSize);
        double x = Canvas.GetLeft(_demoHost), y = Canvas.GetTop(_demoHost);
        Canvas.SetLeft(_demoHost, at.X);
        Canvas.SetTop(_demoHost, at.Y);
        if (!slide || double.IsNaN(x))
        {
            _demoHost.BeginAnimation(Canvas.LeftProperty, null);
            _demoHost.BeginAnimation(Canvas.TopProperty, null);
            return;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var time = TimeSpan.FromMilliseconds(280);
        _demoHost.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(x, at.X, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        _demoHost.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(y, at.Y, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void SetOsdPosition(OsdPosition pos)
    {
        if (_config == null) return;
        _config.Osd.Position = pos;
        QueueSave();
        StopPlaying();
        ShowPopupAtRest(_popup, slide: true);
        PaintSpots();
    }

    // ── The pop-up on the drawing ─────────────────────────────────────

    private void FillPopup(Popup kind, int percent = 75)
    {
        _shownPopup = kind;
        if (_config == null) return;
        if (kind == Popup.Volume) _demo.ShowVolume("Master volume", percent, "VolumeHigh");
        else if (kind == Popup.Profile) _demo.ShowProfile(_config.ActiveProfile, ActiveProfileIcon(), _config);
        else _demo.ShowDevice(_deviceName ??= DefaultOutputName(), true);
    }

    private ProfileIconConfig ActiveProfileIcon() =>
        _config!.ProfileIcons != null && _config.ProfileIcons.TryGetValue(_config.ActiveProfile, out var icon) ? icon : new ProfileIconConfig();

    /// <summary>Not playing, the pop-up just stands there, faint when it's switched off.</summary>
    private void ShowPopupAtRest(Popup kind, bool slide = false)
    {
        FillPopup(kind);
        PlacePopup(slide);
        _demoShift.BeginAnimation(TranslateTransform.YProperty, null);
        _demoHost.BeginAnimation(OpacityProperty, null);
        _demoHost.Opacity = _config == null || _popups[(int)kind].IsOn(_config.Osd) ? 1 : 0.3;
    }

    private void StopPlaying()
    {
        _playTimer.Stop();
        _playNext = null;
    }

    private void RestPopup()
    {
        StopPlaying();
        ShowPopupAtRest(_popup);
    }

    private void SelectPopup(Popup kind, bool play = true)
    {
        _popup = kind;
        RefreshPopupCards();
        if (play && _config != null && _popups[(int)kind].IsOn(_config.Osd)) PlayPopup();
        else RestPopup();
    }

    /// <summary>Show the selected pop-up the way it comes and goes, with the time it's set to.</summary>
    private void PlayPopup()
    {
        StopPlaying();
        if (_config == null || !IsVisible || !_popups[(int)_popup].IsOn(_config.Osd)) return;
        int level = _popup == Popup.Volume ? 35 : 75;
        FillPopup(_popup, level);
        PlacePopup(slide: false);
        Fade(0, 1, 16, 0, 200, EasingMode.EaseOut); // same as OsdOverlay.xaml

        void Then(double seconds, Action next)
        {
            _playNext = next;
            _playTimer.Interval = TimeSpan.FromSeconds(seconds);
            _playTimer.Start();
        }
        void Turn()
        {
            level = Math.Min(75, level + 4);
            FillPopup(Popup.Volume, level);
            if (level < 75) Then(0.05, Turn);
            else Hold();
        }
        void Hold() => Then(_popups[(int)_popup].Seconds(_config.Osd), () =>
        {
            Fade(1, 0, 0, 10, 300, EasingMode.EaseIn);
            Then(1, () =>
            {
                ShowPopupAtRest(_popup);
                _demoHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)) { FillBehavior = FillBehavior.Stop });
            });
        });
        if (_popup == Popup.Volume) Then(0.25, Turn);
        else Hold();
    }

    private void Fade(double from, double to, double fromY, double toY, int ms, EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        var time = TimeSpan.FromMilliseconds(ms);
        _demoHost.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, time) { EasingFunction = ease });
        _demoShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, toY, time) { EasingFunction = ease });
    }

    /// <summary>The selected pop-up on the user's own screen, as it's set up now.</summary>
    private void ShowRealPopup()
    {
        if (_config == null) return;
        var osd = _config.Osd;
        _realPopup ??= new OsdOverlay();
        _realPopup.SetPosition(osd.Position, DisplayMonitorResolver.ResolveOsdMonitorIndex(osd));
        _realPopup.Settings = _config;
        (_realPopup.VolumeDuration, _realPopup.ProfileDuration, _realPopup.DeviceDuration) = (osd.VolumeDuration, osd.ProfileDuration, osd.DeviceDuration);
        if (_popup == Popup.Volume) _realPopup.ShowVolume("Master volume", 75);
        else if (_popup == Popup.Profile) _realPopup.ShowProfileSwitch(_config.ActiveProfile, ActiveProfileIcon(), _config);
        else _realPopup.ShowDevice(_deviceName ??= DefaultOutputName(), true);
    }

    // ── Paint ─────────────────────────────────────────────────────────

    private void RefreshPopupCards()
    {
        if (_config == null) return;
        for (int i = 0; i < _popups.Length; i++)
        {
            bool on = _popups[i].IsOn(_config.Osd);
            _popups[i].TimeRow.Opacity = on ? 1 : 0.35;
            _popups[i].TimeRow.IsHitTestVisible = on;
            PaintPopupCard((Popup)i, _popups[i].Card.IsMouseOver);
        }
        _keyboardRow.Opacity = _popups[0].TimeRow.Opacity;
        _keyboardRow.IsHitTestVisible = _popups[0].TimeRow.IsHitTestVisible;
        PaintSpots();
    }

    private void PaintPopupCard(Popup kind, bool hover)
    {
        var card = _popups[(int)kind].Card;
        var a = ThemeManager.Accent;
        if (kind == _popup || hover) card.BorderBrush = new SolidColorBrush(kind == _popup ? a : ThemeManager.WithAlpha(a, 0x88));
        else card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
    }

    private void PaintSpots()
    {
        for (int i = 0; i < 6; i++) PaintSpot(i, _spotHits[i].IsMouseOver);
        if (_config != null) _spotText.Text = OsdSpots.First(s => s.Pos == _config.Osd.Position).Label;
    }

    private void PaintSpot(int i, bool hover)
    {
        var mark = _spotMarks[i];
        var a = ThemeManager.Accent;
        mark.Visibility = _config?.Osd.Position == OsdSpots[i].Pos ? Visibility.Hidden : Visibility.Visible;
        mark.Stroke = new SolidColorBrush(hover ? ThemeManager.WithAlpha(a, 0xCC) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        mark.Fill = hover ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x22)) : null;
    }

    private void PaintOverlaysAccent()
    {
        var a = ThemeManager.Accent;
        PaintGlow(_overlayGlow);
        // A dark wallpaper with a touch of the accent color
        var dark = Color.FromRgb(0x0B, 0x10, 0x18);
        _wallpaper.GradientStops = new GradientStopCollection { new(ThemeManager.Mix(dark, a, 0.26), 0), new(ThemeManager.Mix(dark, a, 0.08), 0.55), new(dark, 1) };
        foreach (var p in _popups) p.Time.AccentColor = a;
        if (_config != null)
        {
            // A switch only draws itself when it flips, so flip it back and forth (this saves nothing)
            foreach (var p in _popups) { bool on = p.IsOn(_config.Osd); p.SetSwitch(!on); p.SetSwitch(on); }
            _setFullscreenSwitch(!_config.Osd.HideInFullscreen);
            _setFullscreenSwitch(_config.Osd.HideInFullscreen);
            _setKeyboardSwitch(!_config.Osd.ShowVolumeFromKeyboard);
            _setKeyboardSwitch(_config.Osd.ShowVolumeFromKeyboard);
        }
        _demo.PaintAccent();
        RefreshPopupCards();
        RefreshMonitors();
        if (_config != null) RestPopup();
    }
}
