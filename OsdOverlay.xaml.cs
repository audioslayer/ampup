using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp;

/// <summary>
/// Shows an <see cref="OsdCard"/> over whatever is on the screen, then fades it out. A click on the volume card
/// opens every app's volume in it; then it stays until a click somewhere else.
/// </summary>
public partial class OsdOverlay : Window
{
    private readonly OsdCard _card = new();
    private readonly DispatcherTimer _dismissTimer;
    private readonly Storyboard _fadeOut;
    private bool _closing;
    private OsdPosition _position = OsdPosition.BottomRight;
    private int _monitorIndex; // 0 = primary

    // The opened volume card
    private readonly StackPanel _appList = new();
    private readonly ScrollViewer _appScroll;
    private readonly VolumeRows _volumes;
    private bool _open;
    private System.Drawing.Point _mouse; // where the mouse was, to tell a move from the card appearing under it

    /// <summary>Hidden and pinned apps come from here.</summary>
    public AppConfig? Settings { get; set; }

    // Configurable durations (seconds)
    public double VolumeDuration { get; set; } = 2.0;
    public double ProfileDuration { get; set; } = 3.5;
    public double DeviceDuration { get; set; } = 2.5;

    public OsdOverlay()
    {
        InitializeComponent();
        RootPanel.Children.Add(_card);
        _card.OpenClicked = () =>
        {
            if (_open) CloseApps();
            else OpenApps();
        };
        _volumes = new VolumeRows(_appList);
        _appScroll = new ScrollViewer
        {
            Content = _appList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        // Reaching for the card keeps it a little longer; a mouse that just happens to be there doesn't
        MouseMove += (_, _) =>
        {
            var at = System.Windows.Forms.Cursor.Position;
            if (at == _mouse) return;
            _mouse = at;
            if (_open || _closing) return;
            _dismissTimer!.Stop();
            _dismissTimer.Start();
        };
        Deactivated += (_, _) => { if (_open) Dismiss(); };
        PreviewKeyDown += (_, e) =>
        {
            if (!_open || e.Key != Key.Escape) return;
            e.Handled = true;
            Dismiss();
        };

        _fadeOut = (Storyboard)FindResource("FadeOut");
        _fadeOut.Completed += (_, _) =>
        {
            if (!_closing) return;
            Hide();
            RemoveApps();
        };

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _dismissTimer.Tick += (_, _) =>
        {
            _dismissTimer.Stop();
            AnimateOut();
        };

        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(_card.PaintAccent);

        // Remove Win11 DWM border
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            NativeMethods.RemoveDwmBorder(hwnd);
        };
    }

    public void SetPosition(OsdPosition position, int monitorIndex = 0)
    {
        _position = position;
        _monitorIndex = monitorIndex;
    }

    /// <summary>Volume change: name, percentage and a bar.</summary>
    public void ShowVolume(string label, int percent, string symbolName = "VolumeHigh")
        => Display(VolumeDuration, () => _card.ShowVolume(label, percent, symbolName), keepsOpen: true);

    /// <summary>Profile switch: icon and name, and with a config what its knobs and buttons do.</summary>
    public void ShowProfileSwitch(string profileName, ProfileIconConfig iconCfg, AppConfig? config = null)
        => Display(ProfileDuration, () => _card.ShowProfile(profileName, iconCfg, config));

    /// <summary>Device switch: device name and whether it's an output or input.</summary>
    public void ShowDevice(string deviceName, bool isOutput)
        => Display(DeviceDuration, () => _card.ShowDevice(deviceName, isOutput));

    /// <summary>Short notice in the same style, e.g. "Added to liked songs" / heart / track name.</summary>
    public void ShowNotice(string category, string title, string symbolName, string colorHex, double seconds)
        => Display(Math.Max(0.5, seconds), () => _card.ShowNotice(category, title, symbolName, colorHex));

    /// <summary>A room effect that was just picked, playing in a small room.</summary>
    public void ShowRoomEffect(string detail, string name, AmpUp.Core.Models.LightEffect effect)
        => Display(DeviceDuration, () => _card.ShowRoomEffect(detail, name, effect));

    private void Display(double seconds, Action fill, bool keepsOpen = false)
    {
        if (_open && keepsOpen)
        {
            fill();
            return;
        }
        _open = false;
        RemoveApps();
        _dismissTimer.Stop();
        _mouse = System.Windows.Forms.Cursor.Position;
        _card.OpenUp = _position is OsdPosition.BottomLeft or OsdPosition.BottomCenter or OsdPosition.BottomRight;
        fill();
        Width = _card.Width + 32; // the margin around the card, where its glow shows
        PositionAndShow();
        _dismissTimer.Interval = TimeSpan.FromSeconds(seconds);
        _dismissTimer.Start();
    }

    // ── App volumes ───────────────────────────────────────────────────

    /// <summary>Grows the card away from the screen edge, so the part under the mouse stays where it is.</summary>
    private void OpenApps()
    {
        _dismissTimer.Stop();
        _open = true;
        _volumes.Clear();
        _appList.Children.Clear();
        _volumes.Load(Settings);
        _appScroll.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height * 0.55, 200, 460);
        _card.ShowMore(_appScroll);
        PositionAndShow();
        Activate(); // so a click somewhere else closes it
        _volumes.Start();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform();
        _appScroll.RenderTransform = slide;
        _appScroll.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_card.OpenUp ? 18 : -18, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    /// <summary>Back to the small card, which then fades as usual.</summary>
    private void CloseApps()
    {
        _open = false;
        RemoveApps();
        PositionAndShow();
        _dismissTimer.Start();
    }

    private void Dismiss()
    {
        _open = false;
        AnimateOut(); // the apps go once it's gone
    }

    private void RemoveApps()
    {
        _volumes.Stop();
        _volumes.Clear();
        _card.ShowMore(null);
        _appList.Children.Clear();
    }

    internal static MaterialIconKind? GetTargetIcon(string target) => target switch
    {
        "master" => MaterialIconKind.VolumeHigh,
        "system" => MaterialIconKind.BellRing,
        "active_window" => MaterialIconKind.CursorDefaultClick,
        "any" => MaterialIconKind.AutoFix,
        "spotify" => MaterialIconKind.Music,
        "mic" => MaterialIconKind.Microphone,
        "input_device" => MaterialIconKind.MicrophoneVariant,
        "output_device" => MaterialIconKind.Speaker,
        "monitor" => MaterialIconKind.MonitorShimmer,
        "discord" or "discord_output_volume" => MaterialIconKind.Headset,
        "discord_input_volume" => MaterialIconKind.Microphone,
        "chrome" => MaterialIconKind.Web,
        "apps" => MaterialIconKind.Apps,
        _ when target.StartsWith("ha_") => MaterialIconKind.HomeAssistant,
        _ when target.StartsWith("govee") => MaterialIconKind.LedStripVariant,
        "led_brightness" => MaterialIconKind.Brightness6,
        "room_lights" => MaterialIconKind.HomeLightbulbOutline,
        _ when AmpUp.Services.RoomKnobs.Find(target) is { } room => room.Icon,
        _ when AmpUp.Services.FanKnobs.Find(target) is { } fans => fans.Icon,
        "none" or "" => null,
        _ => MaterialIconKind.Application
    };

    private void PositionAndShow()
    {
        // Use selected monitor's work area (0 = primary)
        var screens = System.Windows.Forms.Screen.AllScreens;
        var screen = (_monitorIndex >= 0 && _monitorIndex < screens.Length)
            ? screens[_monitorIndex]
            : System.Windows.Forms.Screen.PrimaryScreen ?? screens[0];
        var wa = screen.WorkingArea; // physical pixel coords

        // Convert physical pixel coords to WPF DIPs (required for multi-monitor with mixed DPI)
        // PresentationSource may be null before first Show(), so show off-screen first
        bool wasOffScreen = false;
        double dpiScale;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            dpiScale = source.CompositionTarget.TransformFromDevice.M11;
        }
        else
        {
            // Window not yet shown — position off-screen, show briefly to get PresentationSource
            wasOffScreen = true;
            Left = -10000;
            Top = -10000;
            Show();
            source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
                dpiScale = source.CompositionTarget.TransformFromDevice.M11;
            else
            {
                using var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
                dpiScale = 96.0 / g.DpiX;
            }
        }

        var workArea = new Rect(wa.X * dpiScale, wa.Y * dpiScale, wa.Width * dpiScale, wa.Height * dpiScale);
        const double margin = 20;
        double w = Width;
        // The height the card is about to get, so it stands the same distance from the bottom whatever it shows
        _card.Measure(new Size(_card.Width, double.PositiveInfinity));
        double h = _card.DesiredSize.Height + 32;

        switch (_position)
        {
            case OsdPosition.TopLeft:
                Left = workArea.Left + margin;
                Top = workArea.Top + margin;
                break;
            case OsdPosition.TopCenter:
                Left = workArea.Left + (workArea.Width - w) / 2;
                Top = workArea.Top + margin;
                break;
            case OsdPosition.TopRight:
                Left = workArea.Right - w - margin;
                Top = workArea.Top + margin;
                break;
            case OsdPosition.BottomLeft:
                Left = workArea.Left + margin;
                Top = workArea.Bottom - h - margin;
                break;
            case OsdPosition.BottomCenter:
                Left = workArea.Left + (workArea.Width - w) / 2;
                Top = workArea.Bottom - h - margin;
                break;
            case OsdPosition.BottomRight:
            default:
                Left = workArea.Right - w - margin;
                Top = workArea.Bottom - h - margin;
                break;
        }

        bool alreadyVisible = IsVisible && !_closing && !wasOffScreen;

        // Stop any in-progress fade-out
        if (_closing)
        {
            _fadeOut.Stop(this);
            _closing = false;
        }

        Show();

        // Only animate fade-in if not already showing
        if (!alreadyVisible)
        {
            var fadeIn = (Storyboard)FindResource("FadeIn");
            fadeIn.Begin(this);
        }
        else
        {
            // Ensure fully opaque (in case fade-out was mid-animation)
            RootPanel.Opacity = 1;
            RootPanel.Margin = new Thickness(16);
        }
    }

    private void AnimateOut()
    {
        if (_closing) return;
        _closing = true;
        _fadeOut.Begin(this, isControllable: true); // so a new event can stop it
    }
}
