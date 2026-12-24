using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Pick an app: the ones open now, the ones in the Start menu, or a file. Icon tiles with a search,
/// like the lists in the Mixer. Returns the launch path and the process name.
/// </summary>
public sealed class AppPickerDialog : Window
{
    // Common apps with their typical install paths
    internal static readonly (string Name, string Path, string ProcessName, MaterialIconKind Icon)[] CommonApps =
    {
        ("Discord", @"%LocalAppData%\Discord\Update.exe --processStart Discord.exe", "Discord", MaterialIconKind.Chat),
        ("Spotify", @"%AppData%\Spotify\Spotify.exe", "Spotify", MaterialIconKind.Music),
        ("Steam", @"C:\Program Files (x86)\Steam\steam.exe", "steam", MaterialIconKind.Steam),
        ("Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "chrome", MaterialIconKind.GoogleChrome),
        ("Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", "firefox", MaterialIconKind.Firefox),
        ("Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "msedge", MaterialIconKind.MicrosoftEdge),
        ("OBS Studio", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe", "obs64", MaterialIconKind.Video),
        ("VLC", @"C:\Program Files\VideoLAN\VLC\vlc.exe", "vlc", MaterialIconKind.Play),
        ("Notepad++", @"C:\Program Files\Notepad++\notepad++.exe", "notepad++", MaterialIconKind.NoteEdit),
        ("VS Code", @"%LocalAppData%\Programs\Microsoft VS Code\Code.exe", "Code", MaterialIconKind.MicrosoftVisualStudioCode),
        ("File Explorer", @"explorer.exe", "explorer", MaterialIconKind.Folder),
        ("Task Manager", @"taskmgr.exe", "Taskmgr", MaterialIconKind.ChartBar),
        ("Calculator", @"calc.exe", "CalculatorApp", MaterialIconKind.Calculator),
        ("Slack", @"%LocalAppData%\slack\slack.exe", "slack", MaterialIconKind.Slack),
        ("Teams", @"%LocalAppData%\Microsoft\Teams\Update.exe --processStart ms-teams.exe", "ms-teams", MaterialIconKind.MicrosoftTeams),
    };
    private sealed record AppEntry(string Name, string Path, string ProcessName, ImageSource? Icon, MaterialIconKind Kind = MaterialIconKind.Application);

    private const double MinTileWidth = 200;

    private readonly HashSet<string> _hidden;
    private readonly TextBox _search = new() { FontSize = 13, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel _results = new() { Margin = new Thickness(18, 0, 12, 16) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private List<AppEntry> _open = new();
    private List<AppEntry>? _installed; // null while they're being read
    private AppEntry? _first;
    private bool _done;

    public string? SelectedPath { get; private set; }
    public string? SelectedProcessName { get; private set; }
    public string? SelectedName { get; private set; }

    /// <param name="hide">Process names to leave out, because they're chosen already.</param>
    public AppPickerDialog(Window? owner, IEnumerable<string>? hide = null)
    {
        Owner = owner;
        _hidden = new HashSet<string>(hide ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        Title = "Pick an app";
        Width = 700;
        Height = Math.Clamp((owner?.ActualHeight ?? 700) - 80, 380, 580);
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None; // no AllowsTransparency: layered windows break hit-testing on Win11
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "BgDarkBrush");
        BuildUi();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _search.Text.Length > 0) _search.Text = "";
            else if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter && _search.Text.Trim().Length > 0 && _first != null) Choose(_first);
            else return;
            e.Handled = true;
        };
        Closed += (_, _) => _done = true;
        Loaded += (_, _) => _search.Focus();

        _open = OpenApps();
        ShowApps();
        // Shortcuts are read by the Windows shell, which wants a thread of this kind
        var reader = new Thread(() =>
        {
            var found = StartMenuApps();
            Dispatcher.BeginInvoke(() =>
            {
                if (_done) return;
                _installed = found;
                // The Start menu has the name people know; the file often has a long description
                _open = _open.Select(a => found.Find(f => f.ProcessName.Equals(a.ProcessName, StringComparison.OrdinalIgnoreCase)) is { } known ? a with { Name = known.Name } : a)
                    .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
                ShowApps();
            });
        }) { IsBackground = true, Name = "Start menu apps" };
        reader.SetApartmentState(ApartmentState.STA);
        reader.Start();
    }

    /// <summary>Ask for an app. Returns its process name in lower case, without .exe.</summary>
    internal static string? PickProcessName(Window? owner, IEnumerable<string>? hide = null)
    {
        var picker = new AppPickerDialog(owner, hide);
        return picker.ShowDialog() == true ? picker.SelectedProcessName!.ToLowerInvariant() : null;
    }

    /// <summary>Process names of well-known apps that play sound and are installed here.</summary>
    internal static List<string> InstalledSoundApps() => CommonApps
        .Where(a => a.ProcessName is not ("notepad++" or "Code" or "explorer" or "Taskmgr" or "CalculatorApp")
            && File.Exists(ExtractExecutablePath(Environment.ExpandEnvironmentVariables(a.Path))))
        .Select(a => a.ProcessName).ToList();

    // ── Layout ────────────────────────────────────────────────────────

    private void BuildUi()
    {
        var accent = ThemeManager.Accent;
        var head = new Grid { Margin = new Thickness(20, 16, 16, 14), Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = UiKit.IconTile(accent, MaterialIconKind.Apps, 38);
        tile.Margin = new Thickness(0, 0, 12, 0);
        tile.Effect = new DropShadowEffect { Color = accent, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.35 };
        head.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = "Pick an app", FontSize = 15, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        titles.Children.Add(title);
        var sub = UiKit.MutedText("Open now, or installed on this PC", 12);
        sub.Margin = new Thickness(0, 2, 0, 0);
        titles.Children.Add(sub);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        var close = UiKit.IconButton(MaterialIconKind.Close, "Cancel (Esc)", _ => Close());
        close.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(close, 2);
        head.Children.Add(close);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not (Grid or TextBlock or StackPanel)) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        };

        _search.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _search.CaretBrush = new SolidColorBrush(accent);
        var placeholder = new TextBlock { Text = "Search apps", FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowApps();
            _scroll.ScrollToTop();
        };
        var typing = new Grid();
        typing.Children.Add(placeholder);
        typing.Children.Add(_search);
        var icon = UiKit.Icon(MaterialIconKind.Magnify, 17);
        icon.Margin = new Thickness(0, 0, 9, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var inside = new DockPanel();
        inside.Children.Add(icon);
        inside.Children.Add(typing);
        var box = new Border { Height = 38, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 0, 12, 0), Child = inside, Cursor = Cursors.IBeam };
        box.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        box.MouseLeftButtonUp += (_, _) => _search.Focus();
        _search.GotKeyboardFocus += (_, _) => box.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x88));
        _search.LostKeyboardFocus += (_, _) => box.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");

        var browse = BuildBrowseButton();
        DockPanel.SetDock(browse, Dock.Right);
        var bar = new DockPanel { Margin = new Thickness(20, 0, 20, 10) };
        bar.Children.Add(browse);
        bar.Children.Add(box);

        _scroll.Content = _results;
        var layout = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(head);
        layout.Children.Add(bar);
        layout.Children.Add(_scroll);
        var root = new Border { BorderThickness = new Thickness(1), Child = layout };
        root.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        root.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        Content = root;
    }

    private Border BuildBrowseButton()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = UiKit.Icon(MaterialIconKind.FolderOpenOutline, 16, "TextSecBrush");
        icon.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(icon);
        var text = new TextBlock { Text = "Browse\u2026", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        row.Children.Add(text);
        var button = new Border { Height = 38, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, Child = row, ToolTip = "Find the app's .exe file yourself" };
        button.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        button.MouseEnter += (_, _) => button.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xCC));
        button.MouseLeave += (_, _) => button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var file = new Microsoft.Win32.OpenFileDialog { Title = "Pick an app", Filter = "Apps (*.exe)|*.exe", CheckFileExists = true };
            if (file.ShowDialog(this) != true) return;
            string process = Path.GetFileNameWithoutExtension(file.FileName);
            Choose(new AppEntry(AppPathPicker.FriendlyName(file.FileName, process), file.FileName, process, null));
        };
        return button;
    }

    private void ShowApps()
    {
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<AppEntry> Match(IEnumerable<AppEntry> apps) => apps.Where(a => !_hidden.Contains(a.ProcessName)
            && words.All(w => $"{a.Name} {a.ProcessName}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        var open = Match(_open);
        var running = _open.Select(a => a.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installed = Match((_installed ?? new()).Where(a => !running.Contains(a.ProcessName)));
        _first = open.Concat(installed).FirstOrDefault();

        _results.Children.Clear();
        AddSection("Open now", open);
        AddSection("Installed", installed);
        string? note = _installed == null ? "Looking for installed apps\u2026"
            : _first != null ? null
            : words.Length > 0 ? $"Nothing matches \u201C{_search.Text.Trim()}\u201D. Use Browse to find the app's file." : "No apps found. Use Browse to find the app's file.";
        if (note == null) return;
        var text = UiKit.MutedText(note, 13);
        text.Margin = new Thickness(4, 10, 0, 0);
        _results.Children.Add(text);
    }

    private void AddSection(string name, List<AppEntry> apps)
    {
        if (apps.Count == 0) return;
        var label = UiKit.SectionHeader(name);
        label.Margin = new Thickness(4, _results.Children.Count == 0 ? 0 : 12, 0, 5);
        _results.Children.Add(label);
        var grid = new UniformGrid { Columns = (int)((Width - 40) / MinTileWidth) };
        foreach (var app in apps)
            grid.Children.Add(CatalogPanel.BuildTile(new CatalogItem("", app.Name, app.ProcessName + ".exe", app.Kind, ThemeManager.Accent, "", null, app.Icon),
                on: false, enterPicks: app == _first && _search.Text.Trim().Length > 0, () => Choose(app)));
        _results.Children.Add(grid);
    }

    private void Choose(AppEntry app)
    {
        SelectedPath = app.Path;
        SelectedProcessName = app.ProcessName;
        SelectedName = app.Name;
        DialogResult = true;
    }

    // ── Apps ──────────────────────────────────────────────────────────

    private static List<AppEntry> OpenApps()
    {
        var apps = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                string name = process.ProcessName;
                if (process.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(process.MainWindowTitle)
                    || AppPathPicker.SystemHosts.Contains(name) || apps.ContainsKey(name)) continue;
                string? path = null;
                try { path = process.MainModule?.FileName; } catch { } // runs as administrator
                apps[name] = new AppEntry(DisplayName(name, path), path ?? name, name, path != null ? IconOf(path) : null);
            }
            catch { } // it just closed
            finally { process.Dispose(); }
        }
        return apps.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The well-known name, else what the app calls itself.</summary>
    private static string DisplayName(string process, string? path)
    {
        foreach (var known in CommonApps)
            if (known.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase)) return known.Name;
        return path != null ? AppPathPicker.FriendlyName(path, process) : AppPathPicker.NameFor(process);
    }

    /// <summary>Apps with a Start menu shortcut, and the well-known ones that are installed.</summary>
    private static List<AppEntry> StartMenuApps()
    {
        var apps = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path, process, kind) in CommonApps)
        {
            string exe = ExtractExecutablePath(Environment.ExpandEnvironmentVariables(path));
            if (!File.Exists(exe)) exe = Path.Combine(Environment.SystemDirectory, exe); // Task Manager, Calculator
            if (!File.Exists(exe) && process == "explorer") exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (File.Exists(exe)) apps[process] = new AppEntry(name, path, process, IconOf(exe), kind);
        }

        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var menu in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                string folder = Environment.GetFolderPath(menu);
                if (!Directory.Exists(folder)) continue;
                foreach (string shortcut in Directory.EnumerateFiles(folder, "*.lnk", all))
                {
                    try
                    {
                        dynamic link = shell.CreateShortcut(shortcut);
                        AddShortcut(apps, Path.GetFileNameWithoutExtension(shortcut), (string)link.TargetPath, (string)link.Arguments);
                    }
                    catch { } // a broken shortcut
                }
            }
        }
        catch (Exception ex) { Logger.Log($"Start menu apps: {ex.Message}"); }
        return apps.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddShortcut(Dictionary<string, AppEntry> apps, string name, string target, string arguments)
    {
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) return;
        // Tools that come with Windows, and what installers add next to the app
        if (target.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return;
        string process = Path.GetFileNameWithoutExtension(target), command = target;
        if (new[] { "uninst", "setup", "unins0" }.Any(w => process.Contains(w, StringComparison.OrdinalIgnoreCase) || name.Contains(w, StringComparison.OrdinalIgnoreCase))) return;

        // Discord and the like start through an updater
        const string start = "--processStart ";
        int at = arguments.IndexOf(start, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            process = Path.GetFileNameWithoutExtension(arguments[(at + start.Length)..].Trim().Split(' ')[0].Trim('"'));
            command = $"{target} {arguments}";
        }
        if (process.Length == 0 || AppPathPicker.SystemHosts.Contains(process) || apps.ContainsKey(process)) return;
        apps[process] = new AppEntry(name, command, process, IconOf(target));
    }

    private static ImageSource? IconOf(string exe)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            if (icon == null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze(); // read on another thread
            return image;
        }
        catch { return null; }
    }

    private static string ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return command;

        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int closingQuote = command.IndexOf('"', 1);
            if (closingQuote > 1)
                return command[1..closingQuote];
        }

        int exeEnd = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeEnd >= 0)
            return command[..(exeEnd + 4)];

        return command.Split(' ', 2)[0];
    }
}
