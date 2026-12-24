using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>The menu of the tray icon (right click).</summary>
public class TrayContextMenu : Window
{
    private readonly Action _onOpen;
    private readonly Action _onExit;
    private readonly AudioMixer _mixer;
    private readonly AppConfig _config;
    private readonly Action<AppConfig> _onSave;
    private readonly Action _onRefresh;

    private readonly Border _header = new() { Margin = new Thickness(8, 6, 8, 6) };
    private readonly StackPanel _menu = new();
    private bool _assignExpanded;
    private (double Right, double Bottom)? _corner; // the menu grows up and to the left from here

    public TrayContextMenu(
        Action onOpen,
        Action onExit,
        AudioMixer mixer,
        AppConfig config,
        Action<AppConfig> onSave,
        Action onRefresh)
    {
        _onOpen = onOpen;
        _onExit = onExit;
        _mixer = mixer;
        _config = config;
        _onSave = onSave;
        _onRefresh = onRefresh;

        AllowsTransparency = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 300;
        SizeToContent = SizeToContent.Height;
        SetResourceReference(BackgroundProperty, "BgDarkBrush");
        FlyoutKit.RoundCorners(this);

        Deactivated += (_, _) => Hide();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        SizeChanged += (_, _) => KeepOnScreen();

        _header.Child = TrayKit.Brand(false, null);
        BuildMenu();
        Content = FlyoutKit.Frame(new StackPanel { Children = { _header, FlyoutKit.Separator(), _menu } }, 6);
    }

    /// <summary>Open above and to the left of a point on the screen, in pixels.</summary>
    public void ShowAt(double screenX, double screenY)
    {
        _assignExpanded = false;
        BuildMenu();
        Left = -10000; // the scale of the screen is only known once the window exists
        Top = -10000;
        Show();
        UpdateLayout();
        _corner = (screenX, screenY - 4);
        KeepOnScreen();
        Activate();
    }

    private void KeepOnScreen()
    {
        if (_corner is not { } corner) return;
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)corner.Right, (int)corner.Bottom));
        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var (left, top) = Place(corner, screen.WorkingArea, fromDevice, ActualWidth, ActualHeight);
        Left = left;
        Top = top;
    }

    /// <summary>Where the window goes, in WPF units. The corner and the screen are in pixels.</summary>
    internal static (double Left, double Top) Place((double Right, double Bottom) corner, System.Drawing.Rectangle area, Matrix fromDevice, double width, double height)
    {
        var at = fromDevice.Transform(new Point(corner.Right, corner.Bottom));
        var start = fromDevice.Transform(new Point(area.Left, area.Top));
        var end = fromDevice.Transform(new Point(area.Right, area.Bottom));
        return (Math.Max(start.X + 4, Math.Min(at.X, end.X - 4) - width), Math.Max(start.Y + 4, Math.Min(at.Y, end.Y - 4) - height));
    }

    public void UpdateStatus(bool connected, string? port) => _header.Child = TrayKit.Brand(connected, port);

    private void BuildMenu()
    {
        _menu.Children.Clear();
        _menu.Children.Add(FlyoutKit.MenuRow(MaterialIconKind.OpenInApp, "Open Amp Up", () => { Hide(); _onOpen(); }));
        _menu.Children.Add(FlyoutKit.MenuRow(MaterialIconKind.Knob, "Assign apps to knobs", () =>
        {
            _assignExpanded = !_assignExpanded;
            BuildMenu();
        }, end: _assignExpanded ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown));
        if (_assignExpanded) _menu.Children.Add(BuildAssignList());
        _menu.Children.Add(FlyoutKit.Separator());
        _menu.Children.Add(FlyoutKit.MenuRow(MaterialIconKind.Power, "Quit Amp Up", () => { Hide(); _onExit(); }, danger: true));
    }

    private FrameworkElement BuildAssignList()
    {
        List<string> apps;
        try { apps = _mixer.GetRunningAudioApps(); }
        catch { apps = new List<string>(); }

        var list = new StackPanel();
        foreach (var app in apps)
            list.Children.Add(TrayKit.AssignRow(_config, app, (knob, current) =>
            {
                if (!TrayKit.Assign(_config, app, knob, current)) return;
                _onSave(_config);
                _onRefresh();
                Hide();
            }));
        if (apps.Count == 0)
        {
            var none = TrayKit.Text("No apps are playing sound right now.", 11.5, "TextSecBrush");
            none.Margin = new Thickness(34, 4, 8, 6);
            list.Children.Add(none);
        }
        return new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 220, 160, 420),
        };
    }
}
