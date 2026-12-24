using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// Modal app picker dialog — shows running apps + common presets.
/// Returns the selected app's launch path plus its process name.
/// </summary>
public class AppPickerDialog : Window
{
    private string? _selectedPath;
    private string? _selectedProcessName;
    private string? _selectedName;
    private TextBox? _searchBox;
    private StackPanel? _resultsPanel;
    private readonly List<AppEntry> _allEntries = new();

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

    private record AppEntry(string Name, string Path, string ProcessName, ImageSource? Icon, bool IsRunning, MaterialIconKind? MaterialIcon = null);

    public string? SelectedPath => _selectedPath;
    public string? SelectedProcessName => _selectedProcessName;
    public string? SelectedName => _selectedName;

    public AppPickerDialog()
    {
        Title = "Pick an App";
        Width = 400;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        Background = (System.Windows.Media.Brush)Application.Current.FindResource("BgDarkBrush");

        BuildUI();
        LoadApps();
    }

    private void BuildUI()
    {
        var root = new Border
        {
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("BgDarkBrush"),
            BorderBrush = (System.Windows.Media.Brush)Application.Current.FindResource("InputBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
        };

        var mainPanel = new StackPanel { Margin = new Thickness(16) };

        // Header row with title + close button
        var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var title = new TextBlock
        {
            Text = "PICK AN APP",
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(ThemeManager.Accent),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var closeBtn = new TextBlock
        {
            Text = "✕",
            FontSize = 16,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66)),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        closeBtn.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            DialogResult = false;
            Close();
        };
        DockPanel.SetDock(closeBtn, Dock.Right);
        headerRow.Children.Add(closeBtn);
        headerRow.Children.Add(title);
        mainPanel.Children.Add(headerRow);

        // Search box
        var searchBorder = new Border
        {
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("CardBgBrush"),
            BorderBrush = (System.Windows.Media.Brush)Application.Current.FindResource("InputBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 0, 10),
        };
        _searchBox = new TextBox
        {
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0xE8, 0xE8)),
            FontSize = 12,
            Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        // Placeholder
        var placeholder = new TextBlock
        {
            Text = "Search apps...",
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8A, 0x8A)),
            FontSize = 12,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        };
        var searchGrid = new Grid();
        searchGrid.Children.Add(_searchBox);
        searchGrid.Children.Add(placeholder);
        _searchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = string.IsNullOrEmpty(_searchBox.Text)
                ? Visibility.Visible : Visibility.Collapsed;
            FilterApps(_searchBox.Text);
        };
        searchBorder.Child = searchGrid;
        mainPanel.Children.Add(searchBorder);

        // Scrollable results
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 400,
        };
        _resultsPanel = new StackPanel();
        scroll.Content = _resultsPanel;
        mainPanel.Children.Add(scroll);

        root.Child = mainPanel;
        Content = root;

        // Drag to move
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled || e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        };

        // Escape to close
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; Close(); } };
    }

    private void LoadApps()
    {
        _allEntries.Clear();

        // Get running processes with their exe paths
        var runningApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.MainWindowHandle == IntPtr.Zero) continue;
                var name = proc.ProcessName;
                if (string.Equals(name, "AmpUp", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase)) continue;
                if (runningApps.ContainsKey(name)) continue;

                string? exePath = null;
                try { exePath = proc.MainModule?.FileName; } catch { }
                runningApps[name] = exePath ?? name;
            }
            catch { }
            finally { proc.Dispose(); }
        }

        // Add running apps
        foreach (var (name, path) in runningApps.OrderBy(kv => kv.Key))
        {
            ImageSource? icon = null;
            try
            {
                if (File.Exists(path))
                {
                    using var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (sysIcon != null)
                        icon = Imaging.CreateBitmapSourceFromHIcon(sysIcon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }

            _allEntries.Add(new AppEntry(name, path, name, icon, true));
        }

        // Add common apps (only if they exist and aren't already in running list)
        foreach (var (name, rawPath, processName, matIcon) in CommonApps)
        {
            var expandedPath = Environment.ExpandEnvironmentVariables(rawPath);
            var exePath = ExtractExecutablePath(expandedPath);

            // Skip if already shown as running
            if (runningApps.Keys.Any(k => ProcessNameMatches(k, processName) || ProcessNameMatches(k, name)))
                continue;

            if (File.Exists(exePath) || exePath == "explorer.exe" || exePath == "taskmgr.exe" || exePath == "calc.exe")
            {
                _allEntries.Add(new AppEntry(name, rawPath, processName, null, false, matIcon));
            }
        }

        RenderEntries(_allEntries);
    }

    /// <summary>Process names of well-known apps that play sound and are installed here.</summary>
    internal static List<string> InstalledSoundApps() => CommonApps
        .Where(a => a.ProcessName is not ("notepad++" or "Code" or "explorer" or "Taskmgr" or "CalculatorApp")
            && File.Exists(ExtractExecutablePath(Environment.ExpandEnvironmentVariables(a.Path))))
        .Select(a => a.ProcessName).ToList();

    /// <summary>Ask for an app. Returns its process name in lower case, without .exe.</summary>
    internal static string? PickProcessName(Window? owner)
    {
        var picker = new AppPickerDialog { Owner = owner };
        if (picker.ShowDialog() != true) return null;
        string? name = picker.SelectedProcessName;
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(picker.SelectedPath))
        {
            try { name = Path.GetFileNameWithoutExtension(Environment.ExpandEnvironmentVariables(picker.SelectedPath.Trim().Trim('"'))); }
            catch { return null; }
        }
        name = name?.Trim().ToLowerInvariant() ?? "";
        if (name.EndsWith(".exe")) name = name[..^4];
        return name.Length > 0 ? name : null;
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

    private static bool ProcessNameMatches(string processName, string configuredName)
    {
        var needle = (configuredName ?? "").Trim();
        if (needle.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            needle = needle[..^4];
        if (needle.Length == 0) return false;

        var compactNeedle = needle.Replace(" ", "");
        var compactProcessName = processName.Replace(" ", "");
        return compactProcessName.Contains(compactNeedle, StringComparison.OrdinalIgnoreCase)
            || compactNeedle.Contains(compactProcessName, StringComparison.OrdinalIgnoreCase);
    }

    private void FilterApps(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            RenderEntries(_allEntries);
            return;
        }

        var filtered = _allEntries
            .Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                     || e.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        RenderEntries(filtered);
    }

    private void RenderEntries(List<AppEntry> entries)
    {
        if (_resultsPanel == null) return;
        _resultsPanel.Children.Clear();

        var runningApps = entries.Where(e => e.IsRunning).ToList();
        var commonApps = entries.Where(e => !e.IsRunning).ToList();

        if (runningApps.Count > 0)
        {
            _resultsPanel.Children.Add(MakeCategoryHeader("RUNNING"));
            foreach (var entry in runningApps)
                _resultsPanel.Children.Add(MakeAppRow(entry));
        }

        if (commonApps.Count > 0)
        {
            _resultsPanel.Children.Add(MakeCategoryHeader("COMMON APPS"));
            foreach (var entry in commonApps)
                _resultsPanel.Children.Add(MakeAppRow(entry));
        }

        if (entries.Count == 0)
        {
            _resultsPanel.Children.Add(new TextBlock
            {
                Text = "No apps found",
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8A, 0x8A)),
                FontSize = 12,
                Margin = new Thickness(4, 20, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
    }

    private static TextBlock MakeCategoryHeader(string text) => new()
    {
        Text = text,
        FontSize = 9,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8A, 0x8A)),
        Margin = new Thickness(4, 10, 0, 4),
    };

    private Border MakeAppRow(AppEntry entry)
    {
        var row = new Border
        {
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("CardBgBrush"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand,
        };

        var content = new DockPanel();

        // Icon (extracted exe icon or material icon)
        FrameworkElement iconElement;
        if (entry.Icon != null)
        {
            iconElement = new System.Windows.Controls.Image
            {
                Source = entry.Icon,
                Width = 24, Height = 24,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            };
        }
        else if (entry.MaterialIcon.HasValue)
        {
            iconElement = new MaterialIcon
            {
                Kind = entry.MaterialIcon.Value,
                Width = 24, Height = 24,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(ThemeManager.Accent),
                Margin = new Thickness(0, 0, 10, 0),
            };
        }
        else
        {
            iconElement = new MaterialIcon
            {
                Kind = MaterialIconKind.Application,
                Width = 24, Height = 24,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66)),
                Margin = new Thickness(0, 0, 10, 0),
            };
        }
        DockPanel.SetDock(iconElement, Dock.Left);
        content.Children.Add(iconElement);

        // Name + path
        var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textPanel.Children.Add(new TextBlock
        {
            Text = entry.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0xE8, 0xE8)),
        });

        // Show abbreviated path
        var displayPath = entry.Path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"%LocalAppData%")
                                    .Replace(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"%AppData%");
        textPanel.Children.Add(new TextBlock
        {
            Text = displayPath,
            FontSize = 9,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8A, 0x8A)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        content.Children.Add(textPanel);

        row.Child = content;

        // Hover effect
        row.MouseEnter += (_, _) =>
        {
            row.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x30,
                ThemeManager.Accent.R, ThemeManager.Accent.G, ThemeManager.Accent.B));
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = (System.Windows.Media.Brush)Application.Current.FindResource("CardBgBrush");
        };

        // Click to select
        row.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            // Use unexpanded path with env vars for portability
            _selectedPath = entry.Path;
            _selectedProcessName = entry.ProcessName;
            _selectedName = entry.Name;
            DialogResult = true;
            Close();
        };

        return row;
    }
}
