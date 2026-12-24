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
/// The main volume and every app that has a sound session as rows with a live level bar and a mute button.
/// The tray mixer and the opened volume overlay both show them.
/// </summary>
internal sealed class VolumeRows
{
    private const string SystemSounds = "System sounds";

    // Icon cache: avoids re-extracting icons from exe on every popup open.
    // ConcurrentDictionary because PreWarmIconCache writes from a background thread.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Windows.Media.Imaging.BitmapSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly StackPanel _list;
    private readonly System.Windows.Threading.DispatcherTimer _pollTimer;
    private MMDevice? _masterDevice;
    private readonly List<VolumeRow> _rows = new();
    private int _tick;
    private bool _updatingFromPoll; // a slider moved by polling must not set the volume again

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

    public VolumeRows(StackPanel list)
    {
        _list = list;
        _pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _pollTimer.Tick += PollVolumes;
    }

    /// <summary>Opens an app's menu (name, process). Without it the rows have none.</summary>
    public Action<string, string>? Menu { get; init; }

    /// <summary>The output device the rows belong to.</summary>
    public string? DeviceId => _masterDevice?.ID;

    /// <summary>Keep volumes and level bars moving.</summary>
    public void Start() => _pollTimer.Start();

    public void Stop() => _pollTimer.Stop();

    public void Clear()
    {
        foreach (var row in _rows)
            try { row.Session?.Dispose(); } catch { }
        _rows.Clear();
        try { _masterDevice?.Dispose(); } catch { }
        _masterDevice = null;
    }

    /// <summary>Fills the list: the main volume, the apps with sound (pinned ones first) and Windows' own sounds.</summary>
    /// <returns>Apps with sound that are hidden in the settings.</returns>
    public List<string> Load(AppConfig? config)
    {
        Clear();
        var hiddenRunning = new List<string>();
        try
        {
            _masterDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var device = _masterDevice;
            device.AudioEndpointVolume.NotificationGuid = AudioMixer.OwnVolumeChange; // no overlay for what's set here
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

            var hiddenApps = config?.HiddenTrayApps ?? new();
            var pinnedApps = config?.PinnedTrayApps ?? new();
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
                    PinOf(name) != int.MaxValue, Menu == null ? null : () => Menu(name, process));
            if (system != null)
                AddSessionRow(system, SystemSounds, GridPicker.BuildTile(MaterialIconKind.MicrosoftWindows, null, null, Color.FromRgb(0x29, 0xB6, 0xF6), 32), Color.FromRgb(0x29, 0xB6, 0xF6), false, null);

            if (apps.Count == 0) AddNote("No apps are playing sound right now.");
            LoadOtherDevices(device.ID);
        }
        catch (Exception ex)
        {
            Logger.Log($"App volumes error: {ex.Message}");
            AddNote("Windows sound isn't available right now.");
        }
        return hiddenRunning;
    }

    public void AddNote(string text)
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
        if (!_list.IsVisible) return;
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
            _list.Dispatcher.BeginInvoke(() =>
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

    // ── Icons ─────────────────────────────────────────────────────────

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
}
