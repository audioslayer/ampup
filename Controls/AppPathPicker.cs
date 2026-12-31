using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// GridPicker-style app chooser for button actions that target an app
/// (launch_exe / close_program / mute_program). The trigger looks exactly like
/// GridPicker's (icon tile + friendly name + muted description + rotating chevron);
/// clicking opens a borderless Window flyout with search, Running / Recently used /
/// Common apps sections, a Browse row and (process mode) a "Use “xyz”" fallback row.
/// The picker never touches config directly — it raises <see cref="ValuePicked"/>
/// with the exact string the caller stores (a launch path or a process name).
/// </summary>
public class AppPathPicker : System.Windows.Controls.Border
{
    public enum PickerMode { LaunchPath, ProcessName, Playlist }

    /// <summary>LaunchPath stores exe paths / commands; ProcessName stores bare process names.</summary>
    public PickerMode Mode
    {
        get => _mode;
        set { if (_mode == value) return; _mode = value; UpdateTrigger(); }
    }

    /// <summary>Values already used in the user's configs for this kind of action.</summary>
    public Func<PickerMode, IEnumerable<string>>? RecentProvider { get; set; }

    /// <summary>Extra running process names (e.g. apps with audio sessions for mute_program).</summary>
    public Func<IEnumerable<string>>? ExtraRunningProvider { get; set; }

    public event Action<string>? ValuePicked;

    /// <summary>For playlists: whether cover and name go on a key by default, or null when there is no key with a screen.</summary>
    public Func<bool?>? CoverForKey { get; set; }

    /// <summary>A playlist whose cover and name belong on the key. Comes after <see cref="ValuePicked"/>.</summary>
    public event Action<PlaylistPick>? CoverPicked;

    public string Value => _value;

    private PickerMode _mode = PickerMode.LaunchPath;
    private string _value = "";

    private readonly ContentControl _iconHost;
    private readonly TextBlock _label;
    private readonly TextBlock _sub;
    private readonly MaterialIcon _chevron;

    private Window? _flyout;
    private bool _isOpen;
    private DateTime _lastClose = DateTime.MinValue;

    internal static readonly HashSet<string> SystemHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost", "svchost", "TextInputHost", "SystemSettings", "ShellExperienceHost",
        "SearchHost", "SearchApp", "StartMenuExperienceHost", "explorer", "LockApp", "dwm", "csrss",
        "sihost", "ctfmon", "RuntimeBroker", "SecurityHealthSystray", "SecHealthUI", "TabTip",
        "WidgetBoard", "Widgets", "PhoneExperienceHost", "CrossDeviceResume", "NVIDIA Share",
        "NVIDIA Overlay", "GameBar", "GameBarFTServer", "XboxGameBarWidgets", "conhost",
        "WindowsTerminal_Host", "smartscreen", "UserOOBEBroker", "ShellHost", "Taskmgr_Host",
        "MicrosoftEdgeUpdate", "AmpUp",
    };

    public AppPathPicker()
    {
        this.SetResourceReference(BorderBrushProperty, "InputBorderBrush");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(8, 7, 12, 7);
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        MinHeight = 50;
        this.SetResourceReference(BackgroundProperty, "InputBgBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _iconHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Focusable = false };
        grid.Children.Add(_iconHost);

        _label = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _sub = new TextBlock { FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _sub.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(_label);
        labels.Children.Add(_sub);
        Grid.SetColumn(labels, 1);
        grid.Children.Add(labels);

        _chevron = new MaterialIcon
        {
            Kind = MaterialIconKind.ChevronDown, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(0),
        };
        _chevron.SetResourceReference(MaterialIcon.ForegroundProperty, "TextDimBrush");
        Grid.SetColumn(_chevron, 2);
        grid.Children.Add(_chevron);

        Child = grid;
        UpdateTrigger();

        MouseEnter += (_, _) => ApplyHotChrome();
        MouseLeave += (_, _) => { if (!_isOpen) ResetChrome(); };
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_isOpen) CloseFlyout();
            else if (_mode == PickerMode.Playlist) PickPlaylist();
            else if ((DateTime.UtcNow - _lastClose).TotalMilliseconds > 250) OpenFlyout();
        };
    }

    /// <summary>Update the displayed value (does not raise ValuePicked).</summary>
    public void SetValue(string? value)
    {
        value ??= "";
        if (value == _value) return;
        _value = value;
        UpdateTrigger();
    }

    // ── Trigger ───────────────────────────────────────────────────

    private void ApplyHotChrome()
    {
        var a = ThemeManager.Accent;
        BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0xAA));
        Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x14));
        _chevron.Foreground = new SolidColorBrush(a);
    }

    private void ResetChrome()
    {
        this.SetResourceReference(BorderBrushProperty, "InputBorderBrush");
        this.SetResourceReference(BackgroundProperty, "InputBgBrush");
        _chevron.SetResourceReference(MaterialIcon.ForegroundProperty, "TextDimBrush");
    }

    private void RotateChevron(double angle)
        => ((RotateTransform)_chevron.RenderTransform).BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(angle, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

    internal void PickPlaylist()
    {
        if (PlaylistPickerDialog.Prompt(Window.GetWindow(this), _value, CoverForKey?.Invoke()) is not { } pick) return;
        string value = AmpUp.Core.Services.SpotifyLink.Store(pick.Playlist.Name, pick.Playlist.Uri);
        SetValue(value);
        UpdateTrigger(); // the same playlist may have a new cover
        ValuePicked?.Invoke(value);
        if (pick.ForKey) CoverPicked?.Invoke(pick);
    }

    private void UpdatePlaylistTrigger()
    {
        bool chosen = AmpUp.Core.Services.SpotifyLink.TryParse(_value, out _, out var uri);
        _label.Text = chosen ? AmpUp.Core.Services.SpotifyLink.NameOf(_value) : "Choose a playlist\u2026";
        _label.SetResourceReference(TextBlock.ForegroundProperty, chosen ? "TextPrimaryBrush" : "TextDimBrush");
        _sub.Text = chosen ? "Click to choose another one" : "From your Spotify, or a link";
        var cover = chosen ? AmpUp.Services.SpotifyCovers.Saved(uri) : null;
        _iconHost.Content = cover != null
            ? new System.Windows.Controls.Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(7), Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill } }
            : GridPicker.BuildTile(MaterialIconKind.Spotify, null, null, PlaylistPickerDialog.Green, 32);
        ToolTip = null;
    }

    private void UpdateTrigger()
    {
        _chevron.Kind = _mode == PickerMode.Playlist ? MaterialIconKind.ChevronRight : MaterialIconKind.ChevronDown;
        if (_mode == PickerMode.Playlist)
        {
            UpdatePlaylistTrigger();
            return;
        }
        if (string.IsNullOrWhiteSpace(_value))
        {
            _label.Text = "Choose an app…";
            _label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            _sub.Text = _mode == PickerMode.ProcessName ? "Pick a running app or type a process name" : "Pick an app to launch";
            _iconHost.Content = GridPicker.BuildTile(MaterialIconKind.Application, null, null, Color.FromRgb(0x88, 0x88, 0x88), 32);
            ToolTip = null;
            return;
        }

        var info = Describe(_value, _mode);
        _label.Text = info.Title;
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _sub.Text = info.Description;
        _iconHost.Content = GridPicker.BuildTile(MaterialIconKind.Application, null, info.Icon, ThemeManager.Accent, 32);
        ToolTip = _value;
    }

    // ── App metadata helpers ──────────────────────────────────────

    private sealed record AppInfo(string Title, string Description, ImageSource? Icon);

    private sealed record Row(string Value, string Title, string Description, ImageSource? Icon, MaterialIconKind? Kind);

    private static AppInfo Describe(string value, PickerMode mode)
    {
        if (mode == PickerMode.ProcessName)
        {
            var name = StripExe(value.Trim());
            var running = FindRunningExe(name);
            string title = running != null ? FriendlyName(running, name) : CommonTitleFor(name) ?? name;
            string desc = running != null ? $"Running · {Path.GetFileName(running)}" : $"Process name · {name}";
            ImageSource? icon = running != null ? ExtractIcon(running) : null;
            icon ??= SafeMixerIcon(name);
            return new AppInfo(title, desc, icon);
        }
        else
        {
            var exe = ExtractExecutablePath(Environment.ExpandEnvironmentVariables(value));
            var procName = Path.GetFileNameWithoutExtension(exe);
            string title = File.Exists(exe) ? FriendlyName(exe, procName) : CommonTitleForPath(value) ?? procName;
            bool isRunning = !string.IsNullOrEmpty(procName) && IsProcessRunning(procName);
            string desc = isRunning ? $"Running · {Path.GetFileName(exe)}" : ShortenPath(value);
            var icon = ExtractIcon(exe) ?? SafeMixerIcon(procName);
            return new AppInfo(title, desc, icon);
        }
    }

    private static string StripExe(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;

    /// <summary>Readable name for a process or exe path: "obs64" is "OBS Studio".</summary>
    internal static string NameFor(string app)
    {
        if (string.IsNullOrWhiteSpace(app)) return app;
        string name = StripExe(Path.GetFileName(app.Trim()));
        return CommonTitleForPath(app.Trim()) ?? CommonTitleFor(name) ?? (name.Length == 0 ? app : char.ToUpperInvariant(name[0]) + name[1..]);
    }

    private static string? CommonTitleFor(string processName)
    {
        foreach (var c in AppPickerDialog.CommonApps)
            if (c.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase)) return c.Name;
        return null;
    }

    private static string? CommonTitleForPath(string path)
    {
        foreach (var c in AppPickerDialog.CommonApps)
            if (c.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) return c.Name;
        return null;
    }

    private static ImageSource? SafeMixerIcon(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        try { return AmpUp.Views.MixerView.GetAppIcon(processName); } catch { return null; }
    }

    private static bool IsProcessRunning(string name)
    {
        var procs = Process.GetProcessesByName(name);
        try { return procs.Length > 0; }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    private static string? FindRunningExe(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var procs = Process.GetProcessesByName(name);
        try
        {
            foreach (var p in procs)
            {
                try { var f = p.MainModule?.FileName; if (!string.IsNullOrEmpty(f)) return f; } catch { }
            }
            return null;
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    internal static string FriendlyName(string exePath, string fallback)
    {
        try
        {
            if (File.Exists(exePath))
            {
                var fvi = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(fvi.FileDescription)) return fvi.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(fvi.ProductName)) return fvi.ProductName.Trim();
            }
        }
        catch { }
        return string.IsNullOrWhiteSpace(fallback) ? Path.GetFileNameWithoutExtension(exePath) : fallback;
    }

    internal static ImageSource? ExtractIcon(string? exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon == null) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    internal static string ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return command ?? "";
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int closing = command.IndexOf('"', 1);
            if (closing > 1) return command[1..closing];
        }
        int exeEnd = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeEnd >= 0) return command[..(exeEnd + 4)];
        return command.Split(' ', 2)[0];
    }

    internal static string ShortenPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var map = new List<(string Dir, string Token)>
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LocalAppData%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%AppData%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "%ProgramFiles(x86)%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "%ProgramFiles%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%UserProfile%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.Windows), "%WinDir%"),
        };
        foreach (var (dir, token) in map.Where(m => !string.IsNullOrEmpty(m.Dir)).OrderByDescending(m => m.Dir.Length))
        {
            if (path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
                return token + path[dir.Length..];
        }
        return path;
    }

    // ── Data ──────────────────────────────────────────────────────

    private List<Row> BuildRunning()
    {
        var rows = new List<Row>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == self) continue;
                if (proc.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(proc.MainWindowTitle)) continue;
                var name = proc.ProcessName;
                if (SystemHosts.Contains(name) || !seen.Add(name)) continue;
                string? exe = null;
                try { exe = proc.MainModule?.FileName; } catch { }
                rows.Add(MakeRunningRow(name, exe));
            }
            catch { }
            finally { proc.Dispose(); }
        }

        if (ExtraRunningProvider != null)
        {
            try
            {
                foreach (var name in ExtraRunningProvider())
                {
                    if (string.IsNullOrWhiteSpace(name) || SystemHosts.Contains(name) || !seen.Add(name)) continue;
                    rows.Add(MakeRunningRow(name, FindRunningExe(name)));
                }
            }
            catch { }
        }

        // Launch mode needs a real path to store; drop entries we couldn't resolve.
        if (_mode == PickerMode.LaunchPath)
            rows = rows.Where(r => r.Value.Contains('\\')).ToList();
        return rows.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private Row MakeRunningRow(string name, string? exe)
    {
        string title = exe != null ? FriendlyName(exe, name) : name;
        string desc = $"Running · {(exe != null ? Path.GetFileName(exe) : name + ".exe")}";
        var icon = ExtractIcon(exe) ?? SafeMixerIcon(name);
        string value = _mode == PickerMode.ProcessName ? name : (exe ?? name);
        return new Row(value, title, desc, icon, null);
    }

    private List<Row> BuildRecent()
    {
        var rows = new List<Row>();
        if (RecentProvider == null) return rows;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var v in RecentProvider(_mode))
            {
                if (string.IsNullOrWhiteSpace(v) || !seen.Add(v.Trim())) continue;
                var info = Describe(v.Trim(), _mode);
                rows.Add(new Row(v.Trim(), info.Title, info.Description, info.Icon, MaterialIconKind.History));
            }
        }
        catch { }
        return rows;
    }

    private List<Row> BuildCommon()
    {
        var rows = new List<Row>();
        foreach (var (name, rawPath, processName, kind) in AppPickerDialog.CommonApps)
        {
            var exe = ExtractExecutablePath(Environment.ExpandEnvironmentVariables(rawPath));
            bool builtin = exe is "explorer.exe" or "taskmgr.exe" or "calc.exe";
            if (!builtin && !File.Exists(exe)) continue;
            string value = _mode == PickerMode.ProcessName ? processName : rawPath;
            string desc = _mode == PickerMode.ProcessName ? $"Process name · {processName}" : ShortenPath(rawPath);
            rows.Add(new Row(value, name, desc, builtin ? null : ExtractIcon(exe), kind));
        }
        return rows;
    }

    // ── Flyout ────────────────────────────────────────────────────

    private void CloseFlyout()
    {
        if (!_isOpen) return;
        _isOpen = false;
        _lastClose = DateTime.UtcNow;
        var f = _flyout;
        _flyout = null;
        f?.Close();
        RotateChevron(0);
        if (!IsMouseOver) ResetChrome();
    }

    private void Commit(string value)
    {
        CloseFlyout();
        value = value.Trim();
        if (value.Length == 0) return;
        SetValue(value);
        ValuePicked?.Invoke(value);
    }

    private void BrowseForFile()
    {
        CloseFlyout();
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pick an app",
            Filter = "Executables (*.exe)|*.exe|Batch Files (*.bat)|*.bat|All Files (*.*)|*.*",
            FilterIndex = 1,
        };
        var current = _mode == PickerMode.LaunchPath ? ExtractExecutablePath(Environment.ExpandEnvironmentVariables(_value)) : "";
        if (!string.IsNullOrEmpty(current) && Path.GetDirectoryName(current) is string dir && Directory.Exists(dir))
            dlg.InitialDirectory = dir;
        else
            dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            var v = _mode == PickerMode.ProcessName ? Path.GetFileNameWithoutExtension(dlg.FileName) : dlg.FileName;
            SetValue(v);
            ValuePicked?.Invoke(v);
        }
    }

    private void OpenFlyout()
    {
        var running = BuildRunning();
        var recent = BuildRecent();
        var common = BuildCommon();

        bool byName = _mode == PickerMode.ProcessName;
        var keys = new FlyoutKeys();
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var searchBorder = FlyoutKit.SearchBox(byName ? "Search apps or type a process name…" : "Search apps…", out var search);
        var frame = FlyoutKit.Frame(FlyoutKit.SearchLayout(searchBorder, scroll));
        System.Windows.Controls.Border? currentRow = null;

        void AddRow(ImageSource? icon, MaterialIconKind? kind, string title, string description, bool selected, Action pick)
        {
            var row = FlyoutKit.Row(GridPicker.BuildTile(kind ?? MaterialIconKind.Application, null, icon, ThemeManager.Accent, 32), title, description, selected, pick);
            if (selected)
            {
                currentRow = row;
                keys.StartAt(keys.Count);
            }
            list.Children.Add(row);
            keys.Add(row, pick);
        }

        bool IsCurrent(string v) => !string.IsNullOrWhiteSpace(_value) && v.Equals(_value.Trim(), StringComparison.OrdinalIgnoreCase);

        void Rebuild()
        {
            list.Children.Clear();
            keys.Clear();
            currentRow = null;
            string q = search.Text.Trim();
            var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Match(Row r) => terms.All(t => (r.Title + " " + r.Value + " " + r.Description).Contains(t, StringComparison.OrdinalIgnoreCase));

            var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Section(string header, IEnumerable<Row> source)
            {
                var items = source.Where(Match).Where(r => !shown.Contains(r.Value)).ToList();
                if (items.Count == 0) return;
                list.Children.Add(FlyoutKit.Section(header, first: list.Children.Count == 0));
                foreach (var r in items)
                {
                    shown.Add(r.Value);
                    AddRow(r.Icon, r.Kind, r.Title, r.Description, IsCurrent(r.Value), () => Commit(r.Value));
                }
            }

            Section("Open now", running);
            Section("Recently used", recent);
            Section("Common apps", common);

            if (keys.Count == 0 && q.Length > 0)
            {
                var none = UiKit.MutedText($"Nothing matches “{q}”.", 12);
                none.Margin = new Thickness(6, 4, 6, 4);
                list.Children.Add(none);
            }

            list.Children.Add(FlyoutKit.Section("Something else", first: false));
            bool looksLikePath = q.Contains('\\') || q.Contains('/') || q.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            if (q.Length > 0 && (byName || looksLikePath) && !shown.Contains(q))
                AddRow(null, MaterialIconKind.FormTextbox, $"Use “{q}”", byName ? "Match any process whose name contains this text" : "Launch this path or command", false, () => Commit(q));
            else if (byName && q.Length == 0)
                AddRow(null, MaterialIconKind.FormTextbox, "Type a process name…", "Start typing above (e.g. discord, game.exe) to target an app that isn't running", false,
                    () => { search.Focus(); Keyboard.Focus(search); });
            AddRow(null, MaterialIconKind.FolderOpenOutline, "Browse for a file…", byName ? "Pick an .exe and its process name is used" : "Choose an .exe or .bat on disk", false, BrowseForFile);

            if (keys.Count > 0 && q.Length > 0) keys.Set(0);
        }

        search.TextChanged += (_, _) =>
        {
            Rebuild();
            scroll.ScrollToTop();
        };

        double width = Math.Max(ActualWidth, 380);
        var spot = FlyoutKit.Place(this, width, wanted: 480, min: 240, flipBelow: 380);
        frame.Width = width;
        frame.Height = spot.Height;
        _flyout = FlyoutKit.CreateWindow(frame, spot.Left, spot.Top);
        _flyout.Deactivated += (_, _) => CloseFlyout();
        _flyout.PreviewKeyDown += (_, e) => keys.Handle(e, search, CloseFlyout);

        _isOpen = true;
        ApplyHotChrome();
        RotateChevron(180);
        Rebuild();
        _flyout.Show();
        _flyout.Activate();
        search.Focus();
        Keyboard.Focus(search);
        currentRow?.BringIntoView();
        FlyoutKit.AnimateIn(frame, spot.Up);
    }
}
