using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;
using Material.Icons.WPF;
using NAudio.CoreAudioApi;

namespace AmpUp.Controls;

/// <summary>
/// The small mixer that opens from the tray icon: sound devices, the main volume and every app that has
/// a sound session, with the same level bars as the Mixer page.
/// </summary>
public class TrayMixerPopup : Window
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private const string SystemSounds = "System sounds";

    // Icon cache: avoids re-extracting icons from exe on every popup open.
    // ConcurrentDictionary because PreWarmIconCache writes from a background thread.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Windows.Media.Imaging.BitmapSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly System.Windows.Threading.DispatcherTimer _pollTimer;
    private MMDevice? _masterDevice;
    private readonly List<VolumeRow> _rows = new();
    private int _tick;
    private bool _updatingFromPoll; // a slider moved by polling must not set the volume again

    // Given by the app every time the popup opens
    private Action? _onOpen;
    private Action? _onExit;
    private Action? _onInstallUpdate;
    private AudioMixer? _mixer;
    private AppConfig? _config;
    private Action<AppConfig>? _onSave;
    private Action? _onRefresh;

    // What the header shows
    private bool _connected;
    private string? _connectedTo;
    private string? _updateTag;

    // Parts that are filled again while the popup is open
    private readonly Border _header = new();
    private readonly Border _banner = new();
    private readonly Border _deviceCard = new();
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;

    private bool _assigning;   // the list shows knob buttons instead of volumes
    private bool _showHidden;  // the "Hidden apps" part is open
    private bool _contextMenuOpen;
    private bool _isClosed;
    private System.Drawing.Rectangle? _placedBounds; // screen the popup was opened on

    // Sound devices, read in the background: asking Windows for their names can take seconds
    private sealed record DeviceList(List<(string Id, string Name)> All, string CurrentId);
    private DeviceList? _outputs, _inputs;
    private DataFlow? _openDevices; // which of the two lists is open
    private DeviceNotificationClient? _deviceNotificationClient;
    private System.Threading.Timer? _deviceRefreshDebounce;

    /// <summary>One line with a volume bar: the main volume, an app, or Windows' own sounds.</summary>
    private sealed class VolumeRow
    {
        public AudioSessionControl? Session; // null = main volume
        public uint Pid;
        public required Func<float> GetVolume;
        public required Action<float> SetVolume;
        public required Func<bool> GetMute;
        public required Action<bool> SetMute;
        public required Func<float> GetPeak;
        public StyledSlider Slider = null!;
        public TextBlock Percent = null!;
        public MaterialIcon MuteIcon = null!;
        public Border MuteButton = null!;
        public Border DeviceBadge = null!;
        public double Volume; // 0 to 100
        public bool? Muted;
    }

    public TrayMixerPopup()
    {
        AllowsTransparency = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        SetResourceReference(BackgroundProperty, "BgDarkBrush");
        FlyoutKit.RoundCorners(this);

        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _deviceCard.CornerRadius = new CornerRadius(10);
        _deviceCard.BorderThickness = new Thickness(1);
        _deviceCard.Padding = new Thickness(3);
        _deviceCard.Margin = new Thickness(0, 0, 0, 6);
        _deviceCard.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        _deviceCard.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        var root = new DockPanel();
        foreach (var part in new FrameworkElement[] { _header, _banner, _deviceCard })
        {
            DockPanel.SetDock(part, Dock.Top);
            root.Children.Add(part);
        }
        root.Children.Add(_scroll);
        Content = FlyoutKit.Frame(root, 8);

        Deactivated += (_, _) => { if (!_contextMenuOpen) Hide(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_assigning) ToggleAssign();
            else Hide();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Release(); };

        _pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _pollTimer.Tick += PollVolumes;

        _deviceNotificationClient = new DeviceNotificationClient(this);
        try { _enumerator.RegisterEndpointNotificationCallback(_deviceNotificationClient); }
        catch (Exception ex) { Logger.Log($"TrayMixerPopup device events unavailable: {ex.Message}"); }
        LoadDevices();
        BuildHeader();
        BuildBanner();
    }

    public void SetCallbacks(Action onOpen, Action onExit, Action onInstallUpdate,
        AudioMixer mixer, AppConfig config,
        Action<AppConfig> onSave, Action onRefresh)
    {
        _onOpen = onOpen;
        _onExit = onExit;
        _onInstallUpdate = onInstallUpdate;
        _mixer = mixer;
        _config = config;
        _onSave = onSave;
        _onRefresh = onRefresh;
    }

    public void UpdateStatus(bool connected, string? port)
    {
        _connected = connected;
        _connectedTo = port;
        BuildHeader();
    }

    public void ShowUpdateAvailable(string tag)
    {
        _updateTag = tag;
        BuildBanner();
    }

    /// <summary>
    /// Pre-warm the icon cache on a background thread so the first tray popup open is fast.
    /// Call once from App startup after a short delay.
    /// </summary>
    public static void PreWarmIconCache()
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                foreach (var proc in Process.GetProcesses())
                {
                    try
                    {
                        if (_iconCache.ContainsKey(proc.ProcessName)) continue;
                        var exePath = proc.MainModule?.FileName;
                        if (string.IsNullOrEmpty(exePath)) continue;
                        var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                        if (sysIcon != null)
                        {
                            var bmp = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                                sysIcon.Handle, Int32Rect.Empty,
                                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                            sysIcon.Dispose();
                            _iconCache[proc.ProcessName] = bmp;
                        }
                    }
                    catch { /* MainModule throws for elevated/UWP procs — skip */ }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
        });
    }

    public void ShowPopup()
    {
        try
        {
            BuildHeader(); // the accent may have changed since last time
            BuildBanner();
            BuildDevices();
            RefreshSessions();
            _scroll.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 220, 200, 500);
            // Show first (off-screen) so PresentationSource is available for DPI conversion,
            // then position correctly and activate
            Left = -10000;
            Top = -10000;
            Show();
            _placedBounds = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
            PositionNearTray();
            Activate();
            _pollTimer.Start();
        }
        catch (Exception ex)
        {
            Logger.Log($"TrayMixerPopup.ShowPopup error: {ex.Message}");
        }
    }

    private void Release()
    {
        _pollTimer.Stop();
        _placedBounds = null;
        _assigning = false;
        _showHidden = false;
        _openDevices = null;
        DisposeRows();
        _list.Children.Clear();
    }

    private void DisposeRows()
    {
        foreach (var row in _rows)
            try { row.Session?.Dispose(); } catch { }
        _rows.Clear();
        try { _masterDevice?.Dispose(); } catch { }
        _masterDevice = null;
    }

    // ── Header ────────────────────────────────────────────────────────

    private void BuildHeader()
    {
        var brand = TrayKit.Brand(_connected, _connectedTo);

        var open = TrayKit.TextButton(MaterialIconKind.OpenInApp, "Open", "Open the Amp Up window", () => { Hide(); _onOpen?.Invoke(); });
        var assign = TrayKit.TextButton(_assigning ? MaterialIconKind.Check : MaterialIconKind.Knob, _assigning ? "Done" : "Assign",
            _assigning ? "Back to the volumes" : "Choose which knob controls an app", ToggleAssign, active: _assigning);
        assign.Margin = new Thickness(5, 0, 0, 0);
        var quit = UiKit.IconButton(MaterialIconKind.Power, "Quit Amp Up", _ => { Hide(); _onExit?.Invoke(); }, danger: true);
        quit.Margin = new Thickness(3, 0, 0, 0);

        var row = new DockPanel { LastChildFill = false };
        foreach (var button in new[] { quit, assign, open })
        {
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        row.Children.Add(brand);
        _header.Child = row;
        _header.Margin = new Thickness(6, 2, 0, 8);
    }

    private void BuildBanner()
    {
        _banner.Visibility = _updateTag == null ? Visibility.Collapsed : Visibility.Visible;
        if (_updateTag == null) return;
        var yellow = ((SolidColorBrush)FindResource("WarnYellowBrush")).Color;
        var row = FlyoutKit.Row(GridPicker.BuildTile(MaterialIconKind.Download, null, null, yellow, 26), $"Amp Up {_updateTag} is ready", "Click to install it", false,
            () => { Hide(); _onInstallUpdate?.Invoke(); });
        row.Margin = new Thickness(0, 0, 0, 6);
        row.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(yellow, 0x66));
        _banner.Child = row;
    }

    // ── Sound devices ─────────────────────────────────────────────────

    private void LoadDevices() => Task.Run(() =>
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            DeviceList Read(DataFlow flow, Role role)
            {
                var all = new List<(string, string)>();
                foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                    using (device) all.Add((device.ID, device.FriendlyName));
                string current = "";
                try { using var now = enumerator.GetDefaultAudioEndpoint(flow, role); current = now.ID; }
                catch { } // no device at all
                return new DeviceList(all, current);
            }
            var outputs = Read(DataFlow.Render, Role.Multimedia);
            var inputs = Read(DataFlow.Capture, Role.Communications);
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosed) return;
                bool otherOutput = _outputs != null && _outputs.CurrentId != outputs.CurrentId;
                (_outputs, _inputs) = (outputs, inputs);
                if (!IsVisible) return;
                BuildDevices();
                // The main volume and the apps belong to the device that was just left
                if (otherOutput || _masterDevice?.ID != outputs.CurrentId) RefreshSessions();
                Reposition();
            });
        }
        catch (Exception ex) { Logger.Log($"TrayMixerPopup.LoadDevices error: {ex.Message}"); }
    });

    private void BuildDevices()
    {
        var panel = new StackPanel();
        AddDeviceRow(panel, DataFlow.Render, _outputs);
        AddDeviceRow(panel, DataFlow.Capture, _inputs);
        _deviceCard.Child = panel;
    }

    private void AddDeviceRow(StackPanel panel, DataFlow flow, DeviceList? devices)
    {
        bool output = flow == DataFlow.Render, open = _openDevices == flow;
        var color = output ? FlyoutKit.OutputColor : FlyoutKit.InputColor;
        string name = devices == null ? "Looking for devices…"
            : devices.All.FirstOrDefault(d => d.Id == devices.CurrentId).Name ?? "No device";
        var kind = FlyoutKit.DeviceKind(devices?.CurrentId, name) ?? (output ? MaterialIconKind.Speaker : MaterialIconKind.Microphone);

        void ToggleList()
        {
            _openDevices = open ? null : flow;
            BuildDevices();
            Reposition();
        }

        var cycle = CycleIds(flow, devices);
        // Clicking the name goes to the next device, so with nothing to go to it opens the list instead
        bool canCycle = devices != null && devices.All.Count(d => cycle.Contains(d.Id)) > 1;
        var chevron = UiKit.IconButton(open ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown, open ? "Close the list" : output ? "Choose where sound plays" : "Choose a microphone", _ => ToggleList(), size: 24);
        chevron.Margin = new Thickness(6, 0, 0, 0);
        var row = FlyoutKit.Row(GridPicker.BuildTile(kind, null, null, color, 24), name, null, false,
            devices == null ? null : canCycle ? () => SelectNextDevice(flow, devices, cycle) : ToggleList, chevron);
        row.Padding = new Thickness(6, 3, 4, 3);
        row.Margin = default;
        row.ToolTip = (output ? "Output: " : "Input: ") + name + (canCycle ? "\nClick to switch to the next device" : "");
        panel.Children.Add(row);
        if (!open || devices == null) return;

        var title = FlyoutKit.Section(output ? "Play sound on" : "Microphone", first: true);
        title.Margin = new Thickness(8, 4, 0, 4);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        var help = UiKit.HelpTip($"Click a device to use it. The switches choose which devices take part when you click the {(output ? "output" : "input")} above to go to the next one.");
        help.Margin = new Thickness(0, 2, 8, 0);
        help.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(new Grid { Children = { title, help } });

        foreach (var (id, deviceName) in devices.All)
        {
            Action<bool> setSwitch = _ => { };
            var take = UiKit.Switch(cycle.Contains(id), on =>
            {
                if (on) cycle.Add(id);
                else if (cycle.Count == 1 && cycle.Contains(id))
                {
                    Dispatcher.BeginInvoke(() => setSwitch(true)); // at least one stays on
                    return;
                }
                else cycle.Remove(id);
                SaveCycle(flow, cycle);
            }, out setSwitch, "Include when switching to the next device");
            take.Margin = new Thickness(10, 0, 0, 0);
            var item = FlyoutKit.Row(null, deviceName, null, id == devices.CurrentId, () => SelectDevice(flow, devices, id), take);
            item.ToolTip = deviceName;
            panel.Children.Add(item);
        }
    }

    private static string CycleKey(DataFlow flow) => flow == DataFlow.Render ? "output" : "input";

    /// <summary>Devices the user switches between. None chosen means all of them.</summary>
    private HashSet<string> CycleIds(DataFlow flow, DeviceList? devices)
    {
        if (_config?.CycleDeviceSubset != null && _config.CycleDeviceSubset.TryGetValue(CycleKey(flow), out var chosen) && chosen.Count > 0)
            return new HashSet<string>(chosen);
        return new HashSet<string>(devices?.All.Select(d => d.Id) ?? Array.Empty<string>());
    }

    private void SaveCycle(DataFlow flow, HashSet<string> ids)
    {
        if (_config == null) return;
        _config.CycleDeviceSubset[CycleKey(flow)] = new List<string>(ids);
        _onSave?.Invoke(_config);
    }

    private void SelectNextDevice(DataFlow flow, DeviceList devices, HashSet<string> cycle)
        => SelectDevice(flow, devices, NextDevice(devices.All.Select(d => d.Id).ToList(), devices.CurrentId, cycle));

    internal static string NextDevice(List<string> all, string current, HashSet<string> cycle)
    {
        var chosen = all.Where(cycle.Contains).ToList();
        return chosen.Count == 0 ? current : chosen[(chosen.IndexOf(current) + 1) % chosen.Count];
    }

    private void SelectDevice(DataFlow flow, DeviceList devices, string id)
    {
        try
        {
            ButtonHandler.SetDefaultAudioDevice(id);
            // Shown right away; Windows then reports the change and everything is read again
            var now = devices with { CurrentId = id };
            if (flow == DataFlow.Render) _outputs = now;
            else _inputs = now;
            _openDevices = null;
            BuildDevices();
            Reposition();
        }
        catch (Exception ex) { Logger.Log($"Device switch error: {ex.Message}"); }
    }

    // ── Volumes ───────────────────────────────────────────────────────

    private void RefreshSessions()
    {
        DisposeRows();
        _list.Children.Clear();
        if (_assigning)
        {
            BuildAssignList();
            return;
        }

        var hiddenRunning = new List<string>();
        try
        {
            _masterDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var device = _masterDevice;
            var master = BuildVolumeRow(new VolumeRow
            {
                GetVolume = () => device.AudioEndpointVolume.MasterVolumeLevelScalar,
                SetVolume = v => AudioMixer.SetRenderEndpointVolume(device.AudioEndpointVolume, v),
                GetMute = () => device.AudioEndpointVolume.Mute,
                SetMute = m => device.AudioEndpointVolume.Mute = m,
                GetPeak = () => device.AudioMeterInformation.MasterPeakValue,
            }, "Master", GridPicker.BuildTile(MaterialIconKind.VolumeHigh, null, null, ThemeManager.Accent, 32), ThemeManager.Accent, pinned: false, menu: null);
            master.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            master.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            master.CornerRadius = new CornerRadius(10);
            master.Margin = new Thickness(0, 0, 0, 5);
            _list.Children.Add(master);

            var hiddenApps = _config?.HiddenTrayApps ?? new();
            var pinnedApps = _config?.PinnedTrayApps ?? new();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var apps = new List<(string Name, string Process, AudioSessionControl Session)>();
            AudioSessionControl? system = null;

            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                bool keep = false;
                try
                {
                    int pid = (int)session.GetProcessID;
                    if (pid == 0) // Windows' own sounds
                    {
                        if (system != null) continue;
                        system = session;
                        keep = true;
                        continue;
                    }

                    using var process = Process.GetProcessById(pid);
                    string name = process.ProcessName, display = name;
                    // Store apps play through a helper process (AMPLibraryAgent), and only the session knows it is Apple Music
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(session.DisplayName)) display = session.DisplayName;
                    }
                    catch { }
                    if (display.Equals(name, StringComparison.OrdinalIgnoreCase)) display = name;

                    if (!seen.Add(display)) continue;
                    if (hiddenApps.Find(h => h.Equals(name, StringComparison.OrdinalIgnoreCase) || h.Equals(display, StringComparison.OrdinalIgnoreCase)) is { } hiddenAs)
                    {
                        hiddenRunning.Add(hiddenAs);
                        continue;
                    }
                    apps.Add((display, name, session));
                    keep = true;
                }
                catch { } // the app closed in the meantime
                finally
                {
                    if (!keep) try { session.Dispose(); } catch { }
                }
            }

            int PinOf(string app) => pinnedApps.FindIndex(p => p.Equals(app, StringComparison.OrdinalIgnoreCase)) is var at and >= 0 ? at : int.MaxValue;
            foreach (var (name, process, session) in apps.OrderBy(a => PinOf(a.Name)).ThenBy(a => TrayKit.NameOf(a.Name), StringComparer.OrdinalIgnoreCase))
                AddSessionRow(session, TrayKit.NameOf(name), TrayKit.AppTile(name, GetCachedIcon(session), 32), TrayKit.ColorOf(name),
                    PinOf(name) != int.MaxValue, () => ShowSessionContextMenu(name, process));
            if (system != null)
                AddSessionRow(system, SystemSounds, GridPicker.BuildTile(MaterialIconKind.MicrosoftWindows, null, null, Color.FromRgb(0x29, 0xB6, 0xF6), 32), Color.FromRgb(0x29, 0xB6, 0xF6), false, null);

            if (apps.Count == 0) AddNote("No apps are playing sound right now.");
            LoadOtherDevices(device.ID);
        }
        catch (Exception ex)
        {
            Logger.Log($"TrayMixerPopup.RefreshSessions error: {ex.Message}");
            AddNote("Windows sound isn't available right now.");
        }
        AddHiddenApps(hiddenRunning);
    }

    private void AddNote(string text)
    {
        var note = TrayKit.Text(text, 12, "TextSecBrush");
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Margin = new Thickness(0, 12, 0, 12);
        _list.Children.Add(note);
    }

    private void AddSessionRow(AudioSessionControl session, string name, FrameworkElement icon, Color color, bool pinned, Action? menu)
    {
        try
        {
            _list.Children.Add(BuildVolumeRow(new VolumeRow
            {
                Session = session,
                Pid = session.GetProcessID,
                GetVolume = () => session.SimpleAudioVolume.Volume,
                SetVolume = v => session.SimpleAudioVolume.Volume = v,
                GetMute = () => session.SimpleAudioVolume.Mute,
                SetMute = m => session.SimpleAudioVolume.Mute = m,
                GetPeak = () => session.AudioMeterInformation.MasterPeakValue,
            }, name, icon, color, pinned, menu));
        }
        catch
        {
            try { session.Dispose(); } catch { }
        }
    }

    /// <summary>[icon] [name … % / volume bar with the live sound inside] [mute]</summary>
    private Border BuildVolumeRow(VolumeRow ui, string name, FrameworkElement icon, Color color, bool pinned, Action? menu)
    {
        ui.Volume = ui.GetVolume() * 100; // throws when the session is gone, before anything is added

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 1) };
        ui.Percent = TrayKit.Text("", 12, "TextPrimaryBrush", FontWeights.SemiBold);
        DockPanel.SetDock(ui.Percent, Dock.Right);
        top.Children.Add(ui.Percent);
        Border? more = null;
        if (menu != null)
        {
            more = UiKit.IconButton(MaterialIconKind.DotsHorizontal, "More options", _ => menu(), size: 18);
            more.Margin = new Thickness(4, 0, 4, 0);
            more.Opacity = 0; // shown with the mouse on the row
            DockPanel.SetDock(more, Dock.Right);
            top.Children.Add(more);
        }
        var title = TrayKit.Text(name, 12.5, "TextPrimaryBrush", FontWeights.SemiBold);
        title.ToolTip = name;
        var titleRow = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(title);
        if (pinned)
        {
            var pin = UiKit.Icon(MaterialIconKind.Pin, 12, "AccentBrush");
            pin.Margin = new Thickness(5, 0, 0, 0);
            pin.ToolTip = "Pinned to the top";
            Grid.SetColumn(pin, 1);
            titleRow.Children.Add(pin);
        }
        ui.DeviceBadge = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(6, 0, 0, 0), MaxWidth = 90, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        ui.DeviceBadge.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        Grid.SetColumn(ui.DeviceBadge, 2);
        titleRow.Children.Add(ui.DeviceBadge);
        top.Children.Add(titleRow);

        // The bar keeps 8 px free at both ends for the thumb: line it up with the name
        ui.Slider = new StyledSlider { ShowLabel = false, Height = 18, AccentColor = color, Margin = new Thickness(-8, 0, -8, 0), Value = ui.Volume };
        ui.Slider.ValueChanged += (_, _) => { if (!_updatingFromPoll) SetVolume(ui, ui.Slider.Value); };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0), Children = { top, ui.Slider } };

        ui.MuteIcon = new MaterialIcon { Width = 17, Height = 17 };
        ui.MuteButton = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = ui.MuteIcon };
        ui.MuteButton.MouseEnter += (_, _) => ui.MuteButton.SetResourceReference(Border.BackgroundProperty, "InputBorderBrush");
        ui.MuteButton.MouseLeave += (_, _) => ui.MuteButton.Background = Brushes.Transparent;
        ui.MuteButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try
            {
                ui.SetMute(!ui.GetMute());
                ShowMute(ui, ui.GetMute());
            }
            catch { }
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(ui.MuteButton, 2);
        grid.Children.Add(icon);
        grid.Children.Add(middle);
        grid.Children.Add(ui.MuteButton);

        var row = FlyoutKit.RowShell(selected: menu == null && ui.Session == null, color);
        row.Cursor = Cursors.Arrow;
        row.Padding = new Thickness(8, 5, 6, 4);
        row.Child = grid;
        row.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            try { SetVolume(ui, Math.Clamp(ui.GetVolume() * 100 + (e.Delta > 0 ? 2 : -2), 0, 100)); }
            catch { }
        };
        if (menu != null)
        {
            row.MouseEnter += (_, _) => more!.Opacity = 1;
            row.MouseLeave += (_, _) => more!.Opacity = 0;
            row.MouseRightButtonUp += (_, e) => { e.Handled = true; menu(); };
        }

        ShowVolume(ui);
        ShowMute(ui, ui.GetMute());
        _rows.Add(ui);
        return row;
    }

    private void SetVolume(VolumeRow ui, double percent)
    {
        try
        {
            ui.SetVolume((float)(percent / 100.0));
            ui.Volume = percent;
            ShowVolume(ui);
            MoveSlider(ui, percent);
            ShowMute(ui, ui.GetMute()); // turning the main volume up can unmute it
        }
        catch { }
    }

    private void MoveSlider(VolumeRow ui, double percent)
    {
        _updatingFromPoll = true;
        try { ui.Slider.Value = percent; }
        finally { _updatingFromPoll = false; }
    }

    private static void ShowVolume(VolumeRow ui)
    {
        string text = $"{(int)Math.Round(ui.Volume)}%";
        if (ui.Percent.Text != text) ui.Percent.Text = text;
    }

    private static void ShowMute(VolumeRow ui, bool muted)
    {
        if (ui.Muted == muted) return;
        ui.Muted = muted;
        ui.MuteIcon.Kind = muted ? MaterialIconKind.VolumeOff : MaterialIconKind.VolumeHigh;
        ui.MuteIcon.SetResourceReference(MaterialIcon.ForegroundProperty, muted ? "DangerRedBrush" : "TextSecBrush");
        ui.MuteButton.ToolTip = muted ? "Unmute" : "Mute";
        ui.Slider.Opacity = ui.Percent.Opacity = muted ? 0.45 : 1;
    }

    private void PollVolumes(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        bool readVolumes = _tick++ % 4 == 0; // the sound moves all the time, volumes rarely do
        foreach (var ui in _rows)
        {
            try
            {
                if (readVolumes && !ui.Slider.IsDragging)
                {
                    ui.Volume = ui.GetVolume() * 100;
                    ShowVolume(ui);
                    ShowMute(ui, ui.GetMute());
                }
                if (!ui.Slider.IsDragging)
                {
                    // Glide to a volume that was changed with a knob or in another app
                    double gap = ui.Volume - ui.Slider.Value;
                    if (gap != 0) MoveSlider(ui, Math.Abs(gap) < 0.5 ? ui.Volume : ui.Slider.Value + gap * 0.5);
                }
                // Same boost and fall-off as the bars on the Mixer page
                double peak = ui.Muted == true ? 0 : Math.Min(ui.GetPeak() * 2.3, 1);
                ui.Slider.Level = Math.Max(peak, Math.Max(0, ui.Slider.Level - 0.07));
            }
            catch { } // the app closed
        }
    }

    /// <summary>Marks apps that also have sound open on another device than the main one.</summary>
    private void LoadOtherDevices(string defaultId) => Task.Run(() =>
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var map = new Dictionary<uint, string>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    if (device.ID == defaultId) continue;
                    string name = device.FriendlyName;
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        if (session.GetProcessID is var pid and not 0) map.TryAdd(pid, name);
                    }
                }
                catch { }
                finally { device.Dispose(); }
            }
            Dispatcher.BeginInvoke(() =>
            {
                foreach (var ui in _rows)
                {
                    if (ui.Session == null || !map.TryGetValue(ui.Pid, out var name)) continue;
                    ui.DeviceBadge.Child = TrayKit.Text(name, 10, "TextSecBrush");
                    ui.DeviceBadge.ToolTip = $"Also has sound open on {name}";
                    ui.DeviceBadge.Visibility = Visibility.Visible;
                }
            });
        }
        catch { }
    });

    // ── Assign apps to knobs ──────────────────────────────────────────

    private void ToggleAssign()
    {
        _assigning = !_assigning;
        BuildHeader();
        RefreshSessions();
        _scroll.ScrollToTop();
        Reposition();
    }

    private void BuildAssignList()
    {
        var title = FlyoutKit.Section("Which knob controls it", first: true);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        var help = UiKit.HelpTip("Click a number to control the app with that knob of the Turn Up. Click a lit number to take the app off the knob.");
        help.HorizontalAlignment = HorizontalAlignment.Right;
        _list.Children.Add(new Grid { Margin = new Thickness(4, 0, 6, 2), Children = { title, help } });

        List<string> apps;
        try { apps = _mixer?.GetRunningAudioApps() ?? new(); }
        catch { apps = new(); }
        var hidden = apps.Where(IsHidden).ToList();
        if (_config == null || apps.Count == hidden.Count) AddNote("No apps are playing sound right now.");
        else
            foreach (var app in apps.Except(hidden))
                _list.Children.Add(TrayKit.AssignRow(_config, app, (knob, current) => AssignAppToKnob(app, knob, current)));
        AddHiddenApps(hidden);
    }

    private void AssignAppToKnob(string app, int knob, bool isCurrent)
    {
        if (_config == null || !TrayKit.Assign(_config, app, knob, isCurrent)) return;
        _onSave?.Invoke(_config);
        _onRefresh?.Invoke();
        double at = _scroll.VerticalOffset;
        RefreshSessions();
        _scroll.ScrollToVerticalOffset(at);
    }

    // ── Hidden apps ───────────────────────────────────────────────────

    private bool IsHidden(string app) => _config?.HiddenTrayApps?.Any(h => h.Equals(app, StringComparison.OrdinalIgnoreCase)) == true;

    private void AddHiddenApps(List<string> apps)
    {
        if (apps.Count == 0) return;
        var header = FlyoutKit.MenuRow(MaterialIconKind.EyeOffOutline, $"Hidden apps ({apps.Count})", () =>
        {
            _showHidden = !_showHidden;
            RefreshSessions();
            Reposition();
        }, end: _showHidden ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown);
        header.Margin = new Thickness(0, 4, 0, 0);
        _list.Children.Add(header);
        if (!_showHidden) return;
        foreach (var app in apps)
        {
            var show = TrayKit.TextButton(MaterialIconKind.EyeOutline, "Show", $"Show {TrayKit.NameOf(app)} in this mixer again", () => SetHidden(app, false));
            show.Margin = new Thickness(10, 0, 0, 0);
            _list.Children.Add(FlyoutKit.Row(TrayKit.AppTile(app, AmpUp.Views.MixerView.GetAppIcon(app), 24), TrayKit.NameOf(app), null, false, null, show));
        }
    }

    private void SetHidden(string app, bool hide)
    {
        if (_config == null) return;
        _config.HiddenTrayApps.RemoveAll(h => h.Equals(app, StringComparison.OrdinalIgnoreCase));
        if (hide) _config.HiddenTrayApps.Add(app);
        SaveList();
    }

    private void SetPinned(string app, bool pin)
    {
        if (_config == null) return;
        _config.PinnedTrayApps.RemoveAll(p => p.Equals(app, StringComparison.OrdinalIgnoreCase));
        if (pin) _config.PinnedTrayApps.Add(app);
        SaveList();
    }

    private void SaveList()
    {
        _onSave?.Invoke(_config!);
        if (!IsVisible) return;
        RefreshSessions();
        Reposition();
    }

    // ── Menu of one app ───────────────────────────────────────────────

    /// <param name="app">Name the app goes by in the settings.</param>
    /// <param name="process">Process that plays its sound.</param>
    /// <param name="close">Closes the menu; every choice does.</param>
    private StackPanel BuildSessionMenu(string app, string process, Action close)
    {
        var menu = new StackPanel();
        if (_config == null) return menu;
        string name = TrayKit.NameOf(app);
        void Add(MaterialIconKind icon, string text, Action action) => menu.Children.Add(FlyoutKit.MenuRow(icon, text, () => { close(); action(); }));

        menu.Children.Add(FlyoutKit.Section("Control with knob", first: true));
        var knobs = TrayKit.KnobButtons(_config, app, (knob, current) => { close(); AssignAppToKnob(app, knob, current); });
        knobs.Margin = new Thickness(4, 0, 4, 4);
        menu.Children.Add(knobs);

        if (_outputs?.All.Count > 0)
        {
            // This is the PC's output, not only this app's, so it says so
            menu.Children.Add(FlyoutKit.Section("Play all sound on", first: false));
            foreach (var (id, deviceName) in _outputs.All)
            {
                var devices = _outputs;
                menu.Children.Add(FlyoutKit.MenuRow(FlyoutKit.DeviceKind(id, deviceName) ?? MaterialIconKind.Speaker, deviceName,
                    () => { close(); SelectDevice(DataFlow.Render, devices, id); }, isChecked: id == _outputs.CurrentId));
            }
        }

        menu.Children.Add(FlyoutKit.Separator());
        bool pinned = _config.PinnedTrayApps.Any(p => p.Equals(app, StringComparison.OrdinalIgnoreCase));
        Add(pinned ? MaterialIconKind.PinOff : MaterialIconKind.Pin, pinned ? $"Unpin {name}" : $"Pin {name} to the top", () => SetPinned(app, !pinned));
        Add(MaterialIconKind.EyeOffOutline, $"Hide {name} here", () => SetHidden(app, true));
        Add(MaterialIconKind.OpenInApp, $"Go to {name}", () => BringToFront(process));
        return menu;
    }

    private static void BringToFront(string process)
    {
        var processes = Array.Empty<Process>();
        try
        {
            processes = Process.GetProcessesByName(process);
            // Browsers and chat apps run many processes, and only one of them has the window
            var window = processes.Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
            if (window == IntPtr.Zero) return;
            const int restore = 9;
            if (NativeMethods.IsIconic(window)) NativeMethods.ShowWindow(window, restore);
            NativeMethods.SetForegroundWindow(window);
        }
        catch { }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    private void ShowSessionContextMenu(string app, string process)
    {
        if (_config == null || _contextMenuOpen) return;

        Window? window = null;
        bool closing = false;
        void Close()
        {
            if (closing) return;
            closing = true;
            window?.Close();
        }

        // A choice gives the focus back to the mixer first, so it stays open and shows the result
        var frame = FlyoutKit.Frame(BuildSessionMenu(app, process, () => { Activate(); Close(); }), 6);
        frame.MinWidth = 210;
        frame.MaxWidth = 360;
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // The mouse and the screen are in pixels, windows are placed in WPF units
        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var cursor = System.Windows.Forms.Cursor.Position;
        var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        var at = fromDevice.Transform(new Point(cursor.X, cursor.Y));
        var end = fromDevice.Transform(new Point(area.Right, area.Bottom));
        double left = Math.Min(at.X + 4, end.X - frame.DesiredSize.Width - 4), top = Math.Min(at.Y - 20, end.Y - frame.DesiredSize.Height - 4);

        window = FlyoutKit.CreateWindow(frame, left, top);
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        window.Deactivated += (_, _) => Close();
        window.Closed += (_, _) =>
        {
            _contextMenuOpen = false;
            // Nothing else hides the mixer when the click that closed the menu went to another window
            if (IsVisible && !IsActive) Hide();
        };
        _contextMenuOpen = true;
        window.Show();
        window.Activate();
    }

    // ── Icons ─────────────────────────────────────────────────────────

    private static System.Windows.Media.Imaging.BitmapSource? GetCachedIcon(AudioSessionControl session)
    {
        try
        {
            var pid = (int)session.GetProcessID;
            if (pid == 0) return null;

            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName;

            if (_iconCache.TryGetValue(name, out var cached))
                return cached; // may be null (= already tried, failed)

            System.Windows.Media.Imaging.BitmapSource? result = null;
            try
            {
                var exePath = proc.MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                    if (sysIcon != null)
                    {
                        result = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            sysIcon.Handle, Int32Rect.Empty,
                            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                        result.Freeze();
                        sysIcon.Dispose();
                    }
                }
            }
            catch { /* MainModule can throw for elevated/UWP procs */ }

            _iconCache[name] = result;
            return result;
        }
        catch
        {
            return null;
        }
    }

    // ── Placement ─────────────────────────────────────────────────────

    private void PositionNearTray()
    {
        // Use physical pixels for placement. WPF DIP window coordinates can drift
        // badly on mixed-DPI / offset-monitor desktops and leave the tray popup
        // partly off-screen.
        var cursorPos = System.Windows.Forms.Cursor.Position;
        var screen = _placedBounds is { } opened ? System.Windows.Forms.Screen.FromRectangle(opened) : System.Windows.Forms.Screen.FromPoint(cursorPos);
        var wa = screen.WorkingArea;
        var bounds = screen.Bounds;

        UpdateLayout();

        double scaleX = 1.0;
        double scaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            scaleX = source.CompositionTarget.TransformToDevice.M11;
            scaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        Measure(new Size(Width, double.PositiveInfinity));
        double dipWidth = ActualWidth > 1 ? ActualWidth : Width;
        double dipHeight = ActualHeight > 1 ? ActualHeight : (DesiredSize.Height > 0 ? DesiredSize.Height : 400);
        int popupWidth = Math.Max(1, (int)Math.Ceiling(dipWidth * scaleX));
        int popupHeight = Math.Max(1, (int)Math.Ceiling(dipHeight * scaleY));

        int x, y;
        if (wa.Right < bounds.Right - 10)
        {
            // Taskbar on the right — position flush against the left edge of the taskbar
            x = wa.Right - popupWidth - 12;
            y = wa.Bottom - popupHeight - 12;
        }
        else if (wa.Left > bounds.Left + 10)
        {
            // Taskbar on the left — position at left edge of work area
            x = wa.Left + 12;
            y = wa.Bottom - popupHeight - 12;
        }
        else if (wa.Top > bounds.Top + 10)
        {
            // Taskbar on top — position at top of work area
            x = wa.Right - popupWidth - 12;
            y = wa.Top + 12;
        }
        else
        {
            // Taskbar on bottom (default) — bottom-right corner
            x = wa.Right - popupWidth - 12;
            y = wa.Bottom - popupHeight - 12;
        }

        int minX = wa.Left + 4;
        int maxX = wa.Right - popupWidth - 4;
        int minY = wa.Top + 4;
        int maxY = wa.Bottom - popupHeight - 4;

        x = maxX < minX ? minX : Math.Max(minX, Math.Min(x, maxX));
        y = maxY < minY ? minY : Math.Max(minY, Math.Min(y, maxY));

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);

        if (source?.CompositionTarget != null)
        {
            var dipPoint = source.CompositionTarget.TransformFromDevice.Transform(new Point(x, y));
            Left = dipPoint.X;
            Top = dipPoint.Y;
        }
    }

    /// <summary>The list got longer or shorter: keep the popup in its corner.</summary>
    private void Reposition()
    {
        if (_placedBounds == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_placedBounds == null) return;
            UpdateLayout();
            PositionNearTray();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ── Device changes ────────────────────────────────────────────────

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        base.OnClosed(e);
        _pollTimer.Stop();
        try { _deviceRefreshDebounce?.Dispose(); } catch { }
        _deviceRefreshDebounce = null;
        if (_deviceNotificationClient != null)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(_deviceNotificationClient); } catch { }
            _deviceNotificationClient = null;
        }
        DisposeRows();
        try { _enumerator.Dispose(); } catch { }
    }

    /// <summary>
    /// Read the sound devices again (called when devices are added, removed or switched).
    /// Waits 300 ms, because Windows fires several events per plug or unplug.
    /// </summary>
    public void RefreshDeviceSwitcher()
    {
        if (_isClosed) return;
        _deviceRefreshDebounce?.Dispose();
        _deviceRefreshDebounce = new System.Threading.Timer(_ => { if (!_isClosed) LoadDevices(); }, null, 300, System.Threading.Timeout.Infinite);
    }

    /// <summary>NAudio IMMNotificationClient — fires when audio devices change.</summary>
    private class DeviceNotificationClient : NAudio.CoreAudioApi.Interfaces.IMMNotificationClient
    {
        private readonly TrayMixerPopup _popup;
        public DeviceNotificationClient(TrayMixerPopup popup) => _popup = popup;
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => _popup.RefreshDeviceSwitcher();
        public void OnDeviceAdded(string pwstrDeviceId) => _popup.RefreshDeviceSwitcher();
        public void OnDeviceRemoved(string deviceId) => _popup.RefreshDeviceSwitcher();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => _popup.RefreshDeviceSwitcher();
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { } // ignore property changes
    }
}
