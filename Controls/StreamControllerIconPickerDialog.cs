using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Material.Icons;
using Material.Icons.WPF;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using Svg.Skia;

namespace AmpUp.Controls;

/// <summary>
/// Picks an icon for an N3 key: the built-in icons and packs as tiles by category, plus free online
/// sets (api.iconify.design) while searching, or an image file of your own.
/// </summary>
public class StreamControllerIconPickerDialog : DialogFrame
{
    private const int Columns = 6;

    private static readonly HttpClient _http = CreateHttpClient();
    private static readonly OnlinePackDefinition[] OnlinePacks =
    {
        new("streamline-color", "Streamline", "general colorful UI", "https://icon-sets.iconify.design/streamline-color/", 0),
        new("fluent-color", "Fluent Color", "Windows-style apps and system glyphs", "https://icon-sets.iconify.design/fluent-color/", 1),
        new("logos", "Logos", "brand marks and app logos", "https://icon-sets.iconify.design/logos/", 2),
        new("skill-icons", "Skill Icons", "developer tools and services", "https://icon-sets.iconify.design/skill-icons/", 3),
        new("devicon", "Devicon", "languages, frameworks, IDEs", "https://icon-sets.iconify.design/devicon/", 4),
        new("vscode-icons", "VS Code Icons", "files, folders, editors", "https://icon-sets.iconify.design/vscode-icons/", 5),
        new("catppuccin", "Catppuccin", "soft pastel app icons", "https://icon-sets.iconify.design/catppuccin/", 6),
        new("simple-icons", "Simple Icons", "huge open brand catalog", "https://icon-sets.iconify.design/simple-icons/", 7),
        new("twemoji", "Twemoji", "friendly emoji set", "https://icon-sets.iconify.design/twemoji/", 8),
        new("fluent-emoji-flat", "Fluent Emoji", "flat emoji and symbols", "https://icon-sets.iconify.design/fluent-emoji-flat/", 9),
        new("streamline-plump-color", "Streamline Plump", "chunky playful controls", "https://icon-sets.iconify.design/streamline-plump-color/", 10),
        new("streamline-cyber-color", "Streamline Cyber", "futuristic colorful controls", "https://icon-sets.iconify.design/streamline-cyber-color/", 11),
        new("streamline-flex-color", "Streamline Flex", "rounded modern essentials", "https://icon-sets.iconify.design/streamline-flex-color/", 12),
        new("streamline-freehand-color", "Streamline Freehand", "hand-drawn colorful icons", "https://icon-sets.iconify.design/streamline-freehand-color/", 13),
        new("streamline-kameleon-color", "Streamline Kameleon", "bold gradient illustrations", "https://icon-sets.iconify.design/streamline-kameleon-color/", 14),
        new("streamline-sharp-color", "Streamline Sharp", "angular colorful icons", "https://icon-sets.iconify.design/streamline-sharp-color/", 15),
        new("streamline-stickies-color", "Streamline Stickies", "sticker-like accents", "https://icon-sets.iconify.design/streamline-stickies-color/", 16),
        new("streamline-ultimate-color", "Streamline Ultimate", "large mixed colorful library", "https://icon-sets.iconify.design/streamline-ultimate-color/", 17),
        new("cryptocurrency-color", "Crypto Color", "coin and token marks", "https://icon-sets.iconify.design/cryptocurrency-color/", 18),
        new("token-branded", "Token Branded", "web3 token logos", "https://icon-sets.iconify.design/token-branded/", 19)
    };
    private static readonly string[] OnlinePrefixes = OnlinePacks.Select(pack => pack.Prefix).ToArray();
    private static readonly Dictionary<string, OnlinePackDefinition> OnlinePackMap = OnlinePacks.ToDictionary(pack => pack.Prefix, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> CustomIconAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["neon_play"] = "play_button_neon.jpg",
        ["neon_pause"] = "pause_button_neon.jpg",
        ["neon_next"] = "next_track_neon.jpg",
        ["neon_spotify"] = "spotify_neon.jpg",
        ["neon_discord"] = "discord_neon.jpg",
        ["neon_mic"] = "mic_active_neon.jpg",
        ["neon_mic_mute"] = "mic_mute_neon.jpg",
        ["neon_volume"] = "speaker_volume_neon.jpg",
        ["neon_panels"] = "light_panel_white_cyan.jpg",
        ["neon_geometric"] = "light_geometric_cyan_purple.jpg"
    };

    private static readonly (string Name, string Tag, MaterialIconKind Icon)[] Categories =
    {
        ("All icons", "All", MaterialIconKind.ViewGridOutline),
        ("Media", "Media", MaterialIconKind.PlayCircleOutline),
        ("Audio", "Audio", MaterialIconKind.VolumeHigh),
        ("Apps", "Apps", MaterialIconKind.Apps),
        ("System", "System", MaterialIconKind.CogOutline),
        ("Creative", "Creative", MaterialIconKind.PaletteOutline),
        ("Streaming", "Streaming", MaterialIconKind.Broadcast),
    };

    // What the kinds of a pack start with; built-in is everything else
    private static readonly (string Name, string Tag, string[] Prefixes)[] Packs =
    {
        ("All packs", "All", Array.Empty<string>()),
        ("Neon", "Neon", new[] { "neon_", "synthwave_", "cyber_", "fx_" }),
        ("3D Material", "Material3D", new[] { "material_" }),
        ("8-bit retro", "Retro", new[] { "retro_" }),
        ("Built-in", "BuiltIn", Array.Empty<string>()),
    };

    private readonly List<IconPresetEntry> _entries = BuildEntries();
    private readonly Dictionary<string, string> _onlineSvgCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource?> _images = new(StringComparer.OrdinalIgnoreCase);

    private readonly DialogField _search = new("Search icons, apps and logos", MaterialIconKind.Magnify);
    private readonly StackPanel _rail = new() { Width = 168, Margin = new Thickness(-8, 0, 14, 0) };
    private readonly WrapPanel _packChips = new() { Margin = new Thickness(0, 8, 0, 2) };
    private readonly StackPanel _local = new();
    private readonly StackPanel _online = new(); // on its own, so changing the category keeps the results
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _status = Text("", 12, "TextSecBrush");
    private readonly DispatcherTimer _searchDebounce = new() { Interval = TimeSpan.FromMilliseconds(320) };

    private string _category = "All";
    private string _pack = "All";
    private int _localCount;
    private Action? _enter; // picks the first match
    private bool _saving;
    private CancellationTokenSource? _searchCts;

    public string? SelectedIconKind { get; private set; }
    public string? SelectedDownloadedImagePath { get; private set; }

    /// <summary>
    /// The picked icon's color, for the key's glow, so it matches what was shown here.
    /// </summary>
    public Color? SelectedAccent { get; private set; }

    private sealed record IconPresetEntry(string Label, string Kind, string Category, Color Accent);
    private sealed record OnlinePackDefinition(string Prefix, string Name, string Description, string Url, int Priority);
    private sealed record OnlineIconEntry(string IconId, string Prefix, string Name, string Label, bool Palette, FrameworkElement Card, Image Preview);

    public StreamControllerIconPickerDialog()
        : base("Choose an icon", "Built-in packs, or search free online sets and logos", MaterialIconKind.ImageMultipleOutline, 880, 660)
    {
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = new StackPanel { Margin = new Thickness(-3, 0, 10, 4), Children = { _local, _online } },
        };
        var layout = new DockPanel();
        DockPanel.SetDock(_rail, Dock.Left);
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(_packChips, Dock.Top);
        layout.Children.Add(_rail);
        layout.Children.Add(_search);
        layout.Children.Add(_packChips);
        layout.Children.Add(_scroll);
        SetBody(layout, scroll: false);

        SetFooterLeft(_status);
        AddButton("Cancel", Cancel);
        AddButton("Use my own image\u2026", UploadCustomImage, MaterialIconKind.FolderOpenOutline);

        FirstField = SearchField = _search;
        _search.Changed += OnSearchChanged;
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            _ = SearchOnlineAsync(Query);
        };
        Closed += (_, _) =>
        {
            _searchDebounce.Stop();
            _searchCts?.Cancel();
        };
        ShowLocal();
    }

    private string Query => _search.Value.Trim();

    protected override void Accept() => _enter?.Invoke();

    protected override void Cancel() => CloseWith(false);

    // ── Filters ──────────────────────────────────────────────────────

    private void OnSearchChanged()
    {
        _searchDebounce.Stop();
        _searchCts?.Cancel();
        _online.Children.Clear();
        ShowLocal();
        if (Query.Length > 0) _searchDebounce.Start();
    }

    private static bool InPack(IconPresetEntry entry, string tag) => tag switch
    {
        "All" => true,
        "BuiltIn" => !Packs.Any(p => p.Prefixes.Any(entry.Kind.StartsWith)),
        _ => Packs.First(p => p.Tag == tag).Prefixes.Any(entry.Kind.StartsWith),
    };

    private void ShowLocal()
    {
        string query = Query;
        var found = _entries.Where(e => query.Length == 0
            || e.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || e.Kind.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        _packChips.Children.Clear();
        foreach (var (name, tag, _) in Packs)
        {
            // A pack without icons isn't worth a chip
            if (tag != "All" && !_entries.Any(e => InPack(e, tag))) continue;
            _packChips.Children.Add(TargetGallery.BuildChip(name, _pack == tag, () =>
            {
                _pack = tag;
                ShowLocal();
            }));
        }

        found = found.Where(e => InPack(e, _pack)).ToList();
        _rail.Children.Clear();
        foreach (var (name, tag, icon) in Categories)
            _rail.Children.Add(BuildCategory(name, tag, icon, found.Count(e => tag == "All" || e.Category == tag)));

        var shown = found.Where(e => _category == "All" || e.Category == _category).ToList();
        _localCount = shown.Count;
        _enter = query.Length > 0 && shown.Count > 0 ? () => PickLocal(shown[0]) : null;
        _local.Children.Clear();
        foreach (var (name, tag, _) in Categories)
        {
            var group = shown.Where(e => e.Category == tag).ToList();
            if (group.Count == 0) continue;
            _local.Children.Add(Heading(name, group.Count, _local.Children.Count == 0));
            var grid = new UniformGrid { Columns = Columns };
            foreach (var entry in group) grid.Children.Add(BuildLocalTile(entry, enterPicks: query.Length > 0 && entry == shown[0]));
            _local.Children.Add(grid);
        }
        if (shown.Count == 0 && query.Length == 0)
            _local.Children.Add(UiKit.EmptyState(MaterialIconKind.ImageOffOutline, "Nothing here", "This pack has no icons in this category."));
        _scroll.ScrollToTop();
        ShowStatus();
    }

    private void ShowStatus(string? online = null)
    {
        string icons = _localCount == 1 ? "1 icon" : $"{_localCount} icons";
        _status.Text = Query.Length == 0 ? $"{icons}. Search to add online results." : $"{icons}. {online ?? "Searching online\u2026"}";
    }

    private static FrameworkElement Heading(string text, int count, bool first)
    {
        var label = UiKit.SectionHeader(text, count.ToString());
        label.Margin = new Thickness(5, first ? 4 : 12, 0, 5);
        return label;
    }

    private Border BuildCategory(string name, string tag, MaterialIconKind kind, int count)
    {
        bool on = _category == tag;
        var icon = UiKit.Icon(kind, 17, on ? "AccentBrush" : "TextDimBrush");
        icon.Margin = new Thickness(0, 0, 10, 0);
        var number = Text(count.ToString(), 11, "TextDimBrush");
        number.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        var label = Text(name, 12.5, on ? "TextPrimaryBrush" : "TextSecBrush", semibold: on);
        label.VerticalAlignment = VerticalAlignment.Center;
        Brush idle = on ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x1E)) : Brushes.Transparent;
        var row = new Border
        {
            Child = new DockPanel { Children = { icon, number, label } },
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(10),
            Background = idle, Cursor = Cursors.Hand,
        };
        row.MouseEnter += (_, _) => { if (!on) row.SetResourceReference(Border.BackgroundProperty, "InputBgBrush"); };
        row.MouseLeave += (_, _) => row.Background = idle;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _category = tag;
            ShowLocal();
        };
        return row;
    }

    // ── Tiles ────────────────────────────────────────────────────────

    private FrameworkElement BuildLocalTile(IconPresetEntry entry, bool enterPicks)
    {
        FrameworkElement picture;
        if (Enum.TryParse<MaterialIconKind>(entry.Kind, out var kind)) picture = UiKit.IconTile(entry.Accent, kind, 48);
        else if (LoadPackImage(entry.Kind) is { } image)
            picture = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(12), Background = new ImageBrush(image) { Stretch = Stretch.Uniform } };
        else picture = UiKit.IconTile(entry.Accent, MaterialIconKind.ImageOffOutline, 48);
        return BuildTile(picture, entry.Label, null, entry.Accent, enterPicks, () => PickLocal(entry));
    }

    /// <summary>Picture over name, and where it's from for online icons.</summary>
    private static Border BuildTile(FrameworkElement picture, string label, string? source, Color color, bool enterPicks, Action pick)
    {
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(picture);
        var name = Text(label, 11.5, "TextPrimaryBrush");
        name.TextAlignment = TextAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.MaxHeight = 32; // two lines
        name.Margin = new Thickness(0, 7, 0, 0);
        stack.Children.Add(name);
        if (source != null)
        {
            var from = Text(source, 10, "TextDimBrush");
            from.TextAlignment = TextAlignment.Center;
            from.TextWrapping = TextWrapping.NoWrap;
            from.TextTrimming = TextTrimming.CharacterEllipsis;
            from.Margin = new Thickness(0, 1, 0, 0);
            stack.Children.Add(from);
        }

        var tile = new Border
        {
            Child = stack, Height = source == null ? 104 : 118, Margin = new Thickness(3), Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = label,
        };
        void Paint(bool hover)
        {
            if (hover) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(color, 0x18));
            else tile.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (hover || enterPicks) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            pick();
        };
        return tile;
    }

    private void PickLocal(IconPresetEntry entry)
    {
        SelectedDownloadedImagePath = ResolveCustomIconPath(entry.Kind);
        SelectedIconKind = SelectedDownloadedImagePath == null ? entry.Kind : null;
        SelectedAccent = entry.Accent;
        CloseWith(true);
    }

    private void UploadCustomImage()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*",
            Title = "Choose an image",
        };
        if (dialog.ShowDialog(this) != true) return;
        SelectedDownloadedImagePath = dialog.FileName;
        SelectedIconKind = null;
        CloseWith(true);
    }

    private ImageSource? LoadPackImage(string kind)
    {
        if (_images.TryGetValue(kind, out var known)) return known;
        ImageSource? image = null;
        if (ResolveCustomIconPath(kind) is { } path)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 96; // shown at 48; avoid full-res decode
                bmp.EndInit();
                bmp.Freeze();
                image = bmp;
            }
            catch (Exception ex) { Logger.Log($"Icon {kind} could not be read: {ex.Message}"); }
        }
        return _images[kind] = image;
    }

    // ── Online search ────────────────────────────────────────────────

    private async Task SearchOnlineAsync(string query)
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;

        try
        {
            string prefixes = string.Join(",", OnlinePrefixes);
            string url = $"https://api.iconify.design/search?query={Uri.EscapeDataString(query)}&limit=120&prefixes={Uri.EscapeDataString(prefixes)}";
            using var response = await _http.GetAsync(url, token);
            response.EnsureSuccessStatusCode();

            var json = JObject.Parse(await response.Content.ReadAsStringAsync(token));
            var icons = json["icons"]?.Values<string?>().Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList() ?? new List<string>();
            var paletteMap = BuildPaletteMap(json["collections"] as JObject);
            if (token.IsCancellationRequested) return;

            var entries = icons
                .Select(iconId => BuildOnlineEntry(iconId, paletteMap))
                .OfType<OnlineIconEntry>()
                .OrderByDescending(e => e.Palette)
                .ThenBy(e => GetPrefixPriority(e.Prefix))
                .ThenBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();
            ShowOnline(entries);
            await LoadOnlinePreviewMarkupAsync(entries, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Logger.Log($"Icon search failed: {ex.Message}");
            ShowStatus("The online search didn't work. Check your connection.");
        }
    }

    private void ShowOnline(List<OnlineIconEntry> entries)
    {
        _online.Children.Clear();
        if (entries.Count > 0)
        {
            _online.Children.Add(Heading("Online", entries.Count, _localCount == 0));
            var grid = new UniformGrid { Columns = Columns };
            foreach (var entry in entries) grid.Children.Add(entry.Card);
            _online.Children.Add(grid);
        }
        else if (_localCount == 0)
            _online.Children.Add(UiKit.EmptyState(MaterialIconKind.Magnify, "No icons found", "Try a broader word, like play, camera, game or browser."));
        ShowStatus(entries.Count == 0 ? "Nothing more online." : $"{entries.Count} more online.");
    }

    private OnlineIconEntry? BuildOnlineEntry(string iconId, IReadOnlyDictionary<string, bool> paletteMap)
    {
        var parts = iconId.Split(':');
        if (parts.Length != 2) return null;

        var preview = new Image { Width = 34, Height = 34, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        var picture = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), Child = preview };
        picture.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        picture.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        OnlinePackMap.TryGetValue(parts[0], out var pack);
        string label = ToLabel(parts[1]);
        var card = BuildTile(picture, label, pack?.Name ?? parts[0], ThemeManager.Accent, enterPicks: false, () => _ = SelectOnlineIconAsync(iconId));
        if (pack != null) card.ToolTip = $"{label}\n{pack.Name}: {pack.Description}\n{pack.Url}";
        return new OnlineIconEntry(iconId, parts[0], parts[1], label, paletteMap.TryGetValue(parts[0], out var palette) && palette, card, preview);
    }

    private async Task LoadOnlinePreviewMarkupAsync(List<OnlineIconEntry> entries, CancellationToken token)
    {
        foreach (var group in entries.GroupBy(e => e.Prefix))
        {
            if (token.IsCancellationRequested)
                return;

            try
            {
                string names = string.Join(",", group.Select(e => e.Name));
                string url = $"https://api.iconify.design/{Uri.EscapeDataString(group.Key)}.json?icons={Uri.EscapeDataString(names)}";
                using var response = await _http.GetAsync(url, token);
                response.EnsureSuccessStatusCode();

                var json = JObject.Parse(await response.Content.ReadAsStringAsync(token));
                var iconsObject = json["icons"] as JObject;
                if (iconsObject == null)
                    continue;

                int defaultWidth = (int?)json["width"] ?? 24;
                int defaultHeight = (int?)json["height"] ?? 24;

                foreach (var entry in group)
                {
                    if (token.IsCancellationRequested)
                        return;

                    if (iconsObject[entry.Name] is not JObject iconData)
                        continue;

                    string svgMarkup = BuildSvgMarkup(iconData, defaultWidth, defaultHeight, entry.Palette);
                    _onlineSvgCache[entry.IconId] = svgMarkup;

                    var source = await Task.Run(() => RenderSvgToBitmapSource(svgMarkup, 72), token);
                    if (source == null || token.IsCancellationRequested)
                        continue;

                    await Dispatcher.InvokeAsync(() => entry.Preview.Source = source, DispatcherPriority.Background, token);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.Log($"Icon previews of {group.Key} failed: {ex.Message}");
            }
        }
    }

    private async Task SelectOnlineIconAsync(string iconId)
    {
        if (_saving) return;
        _saving = true;
        try
        {
            if (!_onlineSvgCache.TryGetValue(iconId, out var svgMarkup))
            {
                _status.Text = "Downloading the icon\u2026";
                svgMarkup = await FetchSingleSvgMarkupAsync(iconId, CancellationToken.None);
                if (string.IsNullOrWhiteSpace(svgMarkup))
                {
                    _status.Text = "That icon couldn't be loaded.";
                    return;
                }
                _onlineSvgCache[iconId] = svgMarkup;
            }
            SelectedDownloadedImagePath = await Task.Run(() => CacheSelectedIcon(iconId, svgMarkup));
            SelectedIconKind = null;
            CloseWith(true);
        }
        catch (Exception ex)
        {
            Logger.Log($"Icon {iconId} failed: {ex.Message}");
            _status.Text = "That icon couldn't be downloaded or saved.";
        }
        finally { _saving = false; }
    }

    private static string CacheSelectedIcon(string iconId, string svgMarkup)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AmpUp",
            "IconCache");
        Directory.CreateDirectory(folder);

        string fileName = SanitizeFileName(iconId.Replace(':', '_')) + ".png";
        string filePath = Path.Combine(folder, fileName);
        byte[] pngBytes = RenderSvgToPngBytes(svgMarkup, 512);
        File.WriteAllBytes(filePath, pngBytes);
        return filePath;
    }

    private static string BuildSvgMarkup(JObject iconData, int defaultWidth, int defaultHeight, bool preservePalette)
    {
        int left = (int?)iconData["left"] ?? 0;
        int top = (int?)iconData["top"] ?? 0;
        int width = (int?)iconData["width"] ?? defaultWidth;
        int height = (int?)iconData["height"] ?? defaultHeight;
        string body = (string?)iconData["body"] ?? "";
        string colorAttribute = preservePalette ? "" : " color=\"#F5F5F5\"";

        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="{left} {top} {width} {height}"{colorAttribute}>
            {body}
            </svg>
            """;
    }

    private async Task<string> FetchSingleSvgMarkupAsync(string iconId, CancellationToken token)
    {
        var parts = iconId.Split(':');
        if (parts.Length != 2)
            return "";

        string url = $"https://api.iconify.design/{Uri.EscapeDataString(parts[0])}.json?icons={Uri.EscapeDataString(parts[1])}";
        using var response = await _http.GetAsync(url, token);
        response.EnsureSuccessStatusCode();

        var json = JObject.Parse(await response.Content.ReadAsStringAsync(token));
        var iconData = json["icons"]?[parts[1]] as JObject;
        if (iconData == null)
            return "";

        int defaultWidth = (int?)json["width"] ?? 24;
        int defaultHeight = (int?)json["height"] ?? 24;
        bool preservePalette = IsLikelyPalettePrefix(parts[0]);
        return BuildSvgMarkup(iconData, defaultWidth, defaultHeight, preservePalette);
    }

    private static BitmapSource? RenderSvgToBitmapSource(string svgMarkup, int size)
    {
        byte[] pngBytes = RenderSvgToPngBytes(svgMarkup, size);
        using var stream = new MemoryStream(pngBytes);

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static byte[] RenderSvgToPngBytes(string svgMarkup, int size)
    {
        using var svg = new SKSvg();
        using var svgStream = new MemoryStream(Encoding.UTF8.GetBytes(svgMarkup));
        var picture = svg.Load(svgStream);
        if (picture == null)
            return Array.Empty<byte>();

        var bounds = picture.CullRect;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            bounds = new SKRect(0, 0, 24, 24);

        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        float scale = Math.Min(size / bounds.Width, size / bounds.Height) * 0.86f;
        float dx = ((size - bounds.Width * scale) * 0.5f) - bounds.Left * scale;
        float dy = ((size - bounds.Height * scale) * 0.5f) - bounds.Top * scale;

        canvas.Translate(dx, dy);
        canvas.Scale(scale);
        canvas.DrawPicture(picture);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray() ?? Array.Empty<byte>();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AmpUp/0.9.9-alpha");
        return client;
    }

    private static string ToLabel(string slug)
    {
        return string.Join(" ",
            slug.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Length > 0
                    ? char.ToUpperInvariant(part[0]) + part[1..]
                    : part));
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (char ch in name)
            builder.Append(invalid.Contains(ch) ? '_' : ch);
        return builder.ToString();
    }

    private static Dictionary<string, bool> BuildPaletteMap(JObject? collections)
    {
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (collections == null)
            return map;

        foreach (var property in collections.Properties())
            map[property.Name] = property.Value["palette"]?.Value<bool>() ?? false;

        return map;
    }

    private static int GetPrefixPriority(string prefix)
    {
        return OnlinePackMap.TryGetValue(prefix, out var pack) ? pack.Priority : 20;
    }

    private static string? ResolveCustomIconPath(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return null;

        string iconsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Icons");
        if (CustomIconAliases.TryGetValue(kind, out string? alias))
        {
            string aliasedPath = Path.Combine(iconsDir, alias);
            if (File.Exists(aliasedPath))
                return aliasedPath;
        }

        foreach (string extension in new[] { ".jpg", ".png", ".gif", ".webp", ".jpeg" })
        {
            string candidate = Path.Combine(iconsDir, kind + extension);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static bool IsLikelyPalettePrefix(string prefix)
    {
        return prefix switch
        {
            "logos" => true,
            "simple-icons" => true,
            "skill-icons" => true,
            "devicon" => true,
            "vscode-icons" => true,
            "catppuccin" => true,
            "streamline-color" => true,
            "streamline-plump-color" => true,
            "streamline-cyber-color" => true,
            "streamline-flex-color" => true,
            "streamline-freehand-color" => true,
            "streamline-kameleon-color" => true,
            "streamline-sharp-color" => true,
            "streamline-stickies-color" => true,
            "streamline-ultimate-color" => true,
            "fluent-color" => true,
            "fluent-emoji-flat" => true,
            "twemoji" => true,
            "emojione" => true,
            "noto" => true,
            "cryptocurrency-color" => true,
            "token-branded" => true,
            "unjs" => true,
            _ => false
        };
    }

    private static List<IconPresetEntry> BuildEntries()
    {
        return new()
        {
            // Custom Neon Pack
            new("Neon Play", "neon_play", "Media", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Pause", "neon_pause", "Media", Color.FromRgb(0x00, 0xC8, 0xFF)),
            new("Neon Next", "neon_next", "Media", Color.FromRgb(0x73, 0xA5, 0xFF)),
            new("Neon Spotify", "neon_spotify", "Apps", Color.FromRgb(0x1D, 0xB9, 0x54)),
            new("Neon Discord", "neon_discord", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Neon Discord Mute", "neon_discord_mute", "Apps", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Chrome", "neon_chrome", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon OBS", "neon_obs", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon YouTube", "neon_youtube", "Apps", Color.FromRgb(0xFF, 0x3D, 0x3D)),
            new("Neon Folder", "neon_folder", "Apps", Color.FromRgb(0xFF, 0xC1, 0x07)),
            new("Neon Twitch", "neon_twitch", "Apps", Color.FromRgb(0x91, 0x46, 0xFF)),
            new("Neon Fast Forward", "neon_fastforward", "Media", Color.FromRgb(0x73, 0xA5, 0xFF)),
            new("Neon Rewind", "neon_rewind", "Media", Color.FromRgb(0x73, 0xA5, 0xFF)),
            new("Neon Shuffle", "neon_shuffle", "Media", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Repeat", "neon_repeat", "Media", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Record", "neon_record", "Media", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Stop", "neon_stop", "Media", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Eject", "neon_eject", "Media", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Mic", "neon_mic", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Mic Mute", "neon_mic_mute", "Audio", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Game Mute", "neon_game_mute", "Audio", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Volume", "neon_volume", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Vol Up", "neon_volume_up", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Vol Down", "neon_volume_down", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Panels", "neon_panels", "Creative", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon Geometric", "neon_geometric", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Triangles", "neon_triangles", "Creative", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon Wall Light ON", "neon_wall_light_on", "Creative", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon Wall Light OFF", "neon_wall_light_off", "Creative", Color.FromRgb(0x55, 0x55, 0x55)),
            new("Neon Case Light ON", "neon_case_light_on", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Case Light OFF", "neon_case_light_off", "Creative", Color.FromRgb(0x55, 0x55, 0x55)),
            new("Neon Lightbulb ON", "neon_bulb_on", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Lightbulb OFF", "neon_bulb_off", "Creative", Color.FromRgb(0x55, 0x55, 0x55)),
            new("Neon Desk Lamp", "neon_desk_lamp", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Floor Lamp", "neon_floor_lamp", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Light Bars", "neon_light_bars", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Sconces", "neon_sconces", "Creative", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon Table Lamp", "neon_table_lamp", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon PC Fan", "neon_pc_fan", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Lava Lamp", "neon_lava_lamp", "Creative", Color.FromRgb(0xFF, 0x5A, 0xA5)),
            new("Neon Ring Light", "neon_ring_light", "Creative", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon TV Backlight", "neon_tv_backlight", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Sign", "neon_neon_sign", "Creative", Color.FromRgb(0xFF, 0x5A, 0xA5)),
            new("Neon LED Strip", "neon_led_strip", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Light Group", "neon_light_group", "Creative", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Neon Ceiling Fan", "neon_ceiling_fan", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Lock", "neon_lock", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Sleep", "neon_sleep", "System", Color.FromRgb(0x7A, 0x87, 0xFF)),
            new("Neon Task Manager", "neon_taskmgr", "System", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon Terminal", "neon_terminal", "System", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Neon Calculator", "neon_calculator", "System", Color.FromRgb(0x00, 0xB4, 0xD8)),
            new("Neon Restart", "neon_restart", "System", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Neon Network", "neon_network", "System", Color.FromRgb(0x26, 0xC6, 0xDA)),
            new("Neon Bluetooth", "neon_bluetooth", "System", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Synthwave Play", "synthwave_play", "Media", Color.FromRgb(0xFF, 0x00, 0x7A)),
            new("Synthwave Pause", "synthwave_pause", "Media", Color.FromRgb(0xFF, 0x00, 0x7A)),
            new("Cyber Play", "cyber_play", "Media", Color.FromRgb(0x00, 0xFF, 0x00)),
            new("Cyber Pause", "cyber_pause", "Media", Color.FromRgb(0x00, 0xFF, 0x00)),
            new("Retro Play", "retro_play", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Pause", "retro_pause", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Gamepad", "retro_gamepad", "Creative", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Retro Home", "retro_home", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Volume", "retro_volume", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Mic", "retro_mic", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Monitor", "retro_monitor", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Lightbulb", "retro_lightbulb", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Next", "retro_next", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Prev", "retro_prev", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Stop", "retro_stop", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Power", "retro_power", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Settings", "retro_settings", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Folder", "retro_folder", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Lock", "retro_lock", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Sleep", "retro_sleep", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Wi-Fi", "retro_wifi", "System", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro VPN", "retro_vpn", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Headphones", "retro_headphones", "Audio", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Retro Restore", "retro_restore", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Twitch", "retro_twitch", "Apps", Color.FromRgb(0x91, 0x46, 0xFF)),
            new("Retro Discord", "retro_discord", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Retro Spotify", "retro_spotify", "Apps", Color.FromRgb(0x1D, 0xB9, 0x54)),
            new("Retro Brightness Up", "retro_brightness_up", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("SNES Coin (animated)", "retro_snes_coin", "Creative", Color.FromRgb(0xFF, 0xC8, 0x28)),
            new("Neon Office", "neon_room_office", "Creative", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Neon Bedroom", "neon_room_bedroom", "Creative", Color.FromRgb(0x9B, 0x8C, 0xFF)),
            new("Neon Living Room", "neon_room_living", "Creative", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Kitchen", "neon_room_kitchen", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Arcade", "neon_room_arcade", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon Bathroom", "neon_room_bathroom", "Creative", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon Exterior", "neon_room_exterior", "Creative", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Neon Monitor", "neon_monitor", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Neon Power", "neon_power", "System", Color.FromRgb(0xFF, 0x7B, 0x39)),

            // Custom Material 3D Pack

            new("Neon Brightness Down", "neon_brightness_down", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Brightness Down", "retro_brightness_down", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Camera", "neon_camera", "Streaming", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Camera", "retro_camera", "Streaming", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Copy", "neon_copy", "System", Color.FromRgb(0xFF, 0xC1, 0x07)),
            new("Neon Paste", "neon_paste", "System", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Paste", "retro_paste", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Mixer Sliders", "neon_mixer", "Audio", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Mixer Sliders", "retro_mixer", "Audio", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Clapperboard", "neon_clapper", "Streaming", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Clapperboard", "retro_clapper", "Streaming", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Photoshop", "neon_photoshop", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Photoshop", "retro_photoshop", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Steam", "neon_steam", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Steam", "retro_steam", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Premiere Pro", "neon_premiere", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro Premiere Pro", "retro_premiere", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Chrome", "retro_chrome", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Camera OFF", "neon_camera_off", "Streaming", Color.FromRgb(0xFF, 0x17, 0x44)),
            new("Retro Camera OFF", "retro_camera_off", "Streaming", Color.FromRgb(0xFF, 0x17, 0x44)),
            new("Retro Copy", "retro_copy", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),

            new("Retro Volume Mute", "retro_volume_mute", "Audio", Color.FromRgb(0xFF, 0x6E, 0x6E)),
            new("Retro Browser", "retro_browser", "Apps", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Mail", "retro_mail", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Edit", "retro_edit", "Creative", Color.FromRgb(0xFF, 0xC1, 0x07)),
            new("Retro Cut", "retro_cut", "Creative", Color.FromRgb(0xFF, 0x8A, 0x65)),
            new("Retro Undo", "retro_undo", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Redo", "retro_redo", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Save", "retro_save", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Search", "retro_search", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Fullscreen", "retro_fullscreen", "System", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Minimize", "retro_minimize", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Maximize", "retro_maximize", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Logout", "retro_logout", "System", Color.FromRgb(0xFF, 0x8A, 0x65)),
            new("Retro Shutdown", "retro_shutdown", "System", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Retro Reboot", "retro_reboot", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Folder Open", "retro_folder_open", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro File", "retro_file", "Apps", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Terminal", "retro_terminal", "System", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Retro Chat", "retro_chat", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Retro Teams", "retro_teams", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Retro Zoom", "retro_zoom", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro VLC", "retro_vlc", "Apps", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Retro Netflix", "retro_netflix", "Apps", Color.FromRgb(0xFF, 0x44, 0x44)),
            new("Retro Screenshot", "retro_screenshot", "Streaming", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro Stream Start", "retro_stream_start", "Streaming", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Neon Browser", "neon_browser", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon Mail", "neon_mail", "Apps", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Neon Save", "neon_save", "System", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon Search", "neon_search", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Volume Mute", "neon_volume_mute", "Audio", Color.FromRgb(0xFF, 0x6E, 0x6E)),
            new("Neon Terminal Chat", "neon_chat", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Neon Terminal Window", "neon_terminal_window", "System", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Neon Teams", "neon_teams", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Neon Zoom", "neon_zoom", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon Slack", "neon_slack", "Apps", Color.FromRgb(0xFF, 0x66, 0xC4)),
            new("Retro Slack", "retro_slack", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Gmail", "neon_gmail", "Apps", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Retro Gmail", "retro_gmail", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon Outlook", "neon_outlook", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro Outlook", "retro_outlook", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon VS Code", "neon_vscode", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro VS Code", "retro_vscode", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon GitHub", "neon_github", "Apps", Color.FromRgb(0xD6, 0xDA, 0xFF)),
            new("Retro GitHub", "retro_github", "Apps", Color.FromRgb(0xD6, 0xDA, 0xFF)),
            new("Neon Notion", "neon_notion", "Apps", Color.FromRgb(0xF5, 0xF7, 0xFF)),
            new("Neon Obsidian", "neon_obsidian", "Apps", Color.FromRgb(0xB8, 0x74, 0xFF)),
            new("Neon Meet", "neon_meet", "Apps", Color.FromRgb(0x50, 0xFF, 0x78)),
            new("Neon Edge", "neon_edge", "Apps", Color.FromRgb(0x3C, 0xFF, 0xD2)),
            new("Neon Firefox", "neon_firefox", "Apps", Color.FromRgb(0xFF, 0x78, 0x3C)),
            new("Neon Brave", "neon_brave", "Apps", Color.FromRgb(0xFF, 0x78, 0x3C)),
            new("Neon Files", "neon_files", "Apps", Color.FromRgb(0xFF, 0xD2, 0x50)),
            new("Retro Files", "retro_files", "Apps", Color.FromRgb(0xFF, 0xD2, 0x50)),
            new("Neon VLC", "neon_vlc", "Apps", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Neon Netflix", "neon_netflix", "Apps", Color.FromRgb(0xFF, 0x44, 0x44)),
            new("Neon Screenshot", "neon_screenshot", "Streaming", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Neon Playnite", "neon_playnite", "Apps", Color.FromRgb(0x7B, 0x5C, 0xFF)),
            new("Retro Playnite", "retro_playnite", "Apps", Color.FromRgb(0x7B, 0x5C, 0xFF)),
            new("Neon Gemini", "neon_gemini", "Apps", Color.FromRgb(0x8A, 0x7C, 0xFF)),
            new("Retro Gemini", "retro_gemini", "Apps", Color.FromRgb(0x8A, 0x7C, 0xFF)),
            new("Neon File Explorer", "neon_explorer", "Apps", Color.FromRgb(0xFF, 0xC2, 0x47)),
            new("Retro File Explorer", "retro_explorer", "Apps", Color.FromRgb(0xFF, 0xC2, 0x47)),
            new("Neon Phone Link", "neon_phone_link", "Apps", Color.FromRgb(0x38, 0xD3, 0xFF)),
            new("Retro Phone Link", "retro_phone_link", "Apps", Color.FromRgb(0x38, 0xD3, 0xFF)),
            new("Neon The Dude", "neon_dude", "Apps", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Retro The Dude", "retro_dude", "Apps", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Neon WolfDen", "neon_wolfden", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro WolfDen", "retro_wolfden", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Neon WolfByte", "neon_wolfbyte", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Retro WolfByte", "retro_wolfbyte", "Apps", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Neon WolfVault", "neon_wolfvault", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro WolfVault", "retro_wolfvault", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Neon WolfHome", "neon_wolfhome", "Apps", Color.FromRgb(0xFF, 0x9F, 0x43)),
            new("Retro WolfHome", "retro_wolfhome", "Apps", Color.FromRgb(0xFF, 0x9F, 0x43)),
            new("Neon Mission Control", "neon_mission_control", "Apps", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Retro Mission Control", "retro_mission_control", "Apps", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Neon NanoArcade", "neon_nanoarcade", "Apps", Color.FromRgb(0xFF, 0x44, 0xAA)),
            new("Retro NanoArcade", "retro_nanoarcade", "Apps", Color.FromRgb(0xFF, 0x44, 0xAA)),
            new("Neon ChurchPortals", "neon_churchportals", "Apps", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Retro ChurchPortals", "retro_churchportals", "Apps", Color.FromRgb(0x69, 0xF0, 0xAE)),

            // FX Pack, room-effect neon icons (PNG)
            new("FX Aurora", "fx_aurora", "Creative", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("FX Ocean", "fx_ocean", "Creative", Color.FromRgb(0x29, 0xB6, 0xF6)),
            new("FX Starfield", "fx_starfield", "Creative", Color.FromRgb(0xB0, 0xBE, 0xC5)),
            new("FX Plasma", "fx_plasma", "Creative", Color.FromRgb(0xE0, 0x40, 0xFB)),
            new("FX Nebula Drift", "fx_nebuladrift", "Creative", Color.FromRgb(0x7C, 0x4D, 0xFF)),
            new("FX Breathing Sync", "fx_breathingsync", "Creative", Color.FromRgb(0x90, 0xA4, 0xAE)),
            new("FX Fire", "fx_fire", "Creative", Color.FromRgb(0xFF, 0x57, 0x22)),
            new("FX Lava", "fx_lava", "Creative", Color.FromRgb(0xFF, 0x6B, 0x35)),
            new("FX Lightning", "fx_lightning", "Creative", Color.FromRgb(0xFF, 0xEB, 0x3B)),
            new("FX Police", "fx_police", "Creative", Color.FromRgb(0xF4, 0x43, 0x36)),
            new("FX Scanner", "fx_scanner", "Creative", Color.FromRgb(0xF4, 0x43, 0x36)),
            new("FX Matrix", "fx_matrix", "Creative", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("FX Color Wave", "fx_colorwave", "Creative", Color.FromRgb(0x00, 0xAC, 0xC1)),
            new("FX Rainfall", "fx_rainfall", "Creative", Color.FromRgb(0x4F, 0xC3, 0xF7)),
            new("FX Waterfall", "fx_waterfall", "Creative", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("FX Rainbow", "fx_rainbow", "Creative", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("FX Meteor", "fx_meteor", "Creative", Color.FromRgb(0xFF, 0x98, 0x00)),
            new("FX Heartbeat", "fx_heartbeat", "Creative", Color.FromRgb(0xE9, 0x1E, 0x63)),

            new("Retro Play/Pause", "retro_play_pause", "Media", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Wall Lights", "retro_wall_lights", "Creative", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro Groove Bars", "retro_groove_bars", "Audio", Color.FromRgb(0xFF, 0x66, 0xC4)),
            new("Retro Groove Ring", "retro_groove_ring", "Audio", Color.FromRgb(0x8A, 0x7C, 0xFF)),
            new("Retro Groove Wave", "retro_groove_wave", "Audio", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Retro YouTube", "retro_youtube", "Apps", Color.FromRgb(0xFF, 0x44, 0x44)),
            new("Retro OBS", "retro_obs", "Apps", Color.FromRgb(0xD6, 0xDA, 0xFF)),
            new("Retro Firefox", "retro_firefox", "Apps", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Retro Edge", "retro_edge", "Apps", Color.FromRgb(0x3C, 0xFF, 0xD2)),
            new("Retro WhatsApp", "retro_whatsapp", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro Reddit", "retro_reddit", "Apps", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Retro X", "retro_x", "Apps", Color.FromRgb(0xD6, 0xDA, 0xFF)),
            new("Retro Instagram", "retro_instagram", "Apps", Color.FromRgb(0xFF, 0x66, 0xC4)),
            new("Retro TikTok", "retro_tiktok", "Apps", Color.FromRgb(0x38, 0xD3, 0xFF)),
            new("Retro Figma", "retro_figma", "Apps", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Retro Blender", "retro_blender", "Apps", Color.FromRgb(0xFF, 0x9A, 0x3D)),
            new("Retro DaVinci Resolve", "retro_davinci", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro After Effects", "retro_after_effects", "Apps", Color.FromRgb(0x9B, 0x8C, 0xFF)),
            new("Retro Illustrator", "retro_illustrator", "Apps", Color.FromRgb(0xFF, 0xB3, 0x5C)),
            new("Retro Word", "retro_word", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro Excel", "retro_excel", "Apps", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Retro PowerPoint", "retro_powerpoint", "Apps", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Retro Notepad", "retro_notepad", "Apps", Color.FromRgb(0xD6, 0xDA, 0xFF)),
            new("Retro Calculator", "retro_calculator", "Apps", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Retro Signal", "retro_signal", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro Telegram", "retro_telegram", "Apps", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Retro ChatGPT", "retro_chatgpt", "Apps", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Retro Claude", "retro_claude", "Apps", Color.FromRgb(0xFF, 0xA3, 0x73)),
            new("Retro LinkedIn", "retro_linkedin", "Apps", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("Play", "Play", "Media", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Pause", "Pause", "Media", Color.FromRgb(0x00, 0xC8, 0xFF)),
            new("Stop", "Stop", "Media", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Next", "SkipNext", "Media", Color.FromRgb(0x73, 0xA5, 0xFF)),
            new("Previous", "SkipPrevious", "Media", Color.FromRgb(0x73, 0xA5, 0xFF)),
            new("Playlist", "PlaylistPlay", "Media", Color.FromRgb(0x9B, 0x8C, 0xFF)),
            new("Record", "RecordCircle", "Streaming", Color.FromRgb(0xFF, 0x44, 0x44)),
            new("Live", "Video", "Streaming", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Camera", "Camera", "Streaming", Color.FromRgb(0x00, 0xD0, 0xFF)),
            new("Video", "Video", "Streaming", Color.FromRgb(0x7C, 0x8C, 0xFF)),
            new("Mic", "Microphone", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Mic Off", "MicrophoneOff", "Audio", Color.FromRgb(0xFF, 0x5C, 0x5C)),
            new("Volume", "VolumeHigh", "Audio", Color.FromRgb(0x00, 0xE6, 0x76)),
            new("Muted", "VolumeOff", "Audio", Color.FromRgb(0xFF, 0x6E, 0x6E)),
            new("Music", "Music", "Audio", Color.FromRgb(0xFF, 0x4D, 0xB0)),
            new("Equalizer", "ChartBar", "Audio", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Voice Chat", "MicrophoneMessage", "Apps", Color.FromRgb(0x72, 0x89, 0xDA)),
            new("Spotify", "Spotify", "Apps", Color.FromRgb(0x1D, 0xB9, 0x54)),
            new("Twitch", "Twitch", "Apps", Color.FromRgb(0x91, 0x44, 0xFF)),
            new("YouTube", "Youtube", "Apps", Color.FromRgb(0xFF, 0x3D, 0x3D)),
            new("Chrome", "GoogleChrome", "Apps", Color.FromRgb(0x57, 0xC8, 0x4D)),
            new("Folder", "Folder", "Apps", Color.FromRgb(0xFF, 0xC1, 0x07)),
            new("App", "Application", "Apps", Color.FromRgb(0x66, 0xBB, 0xFF)),
            new("Keyboard", "Keyboard", "System", Color.FromRgb(0x7C, 0x8C, 0xF8)),
            new("Mouse", "Mouse", "System", Color.FromRgb(0x00, 0xD0, 0xC8)),
            new("Monitor", "Monitor", "System", Color.FromRgb(0x00, 0xB4, 0xD8)),
            new("Power", "Power", "System", Color.FromRgb(0xFF, 0x7B, 0x39)),
            new("Lock", "Lock", "System", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Sleep", "Sleep", "System", Color.FromRgb(0x7A, 0x87, 0xFF)),
            new("Web", "Web", "System", Color.FromRgb(0x26, 0xC6, 0xDA)),
            new("Rocket", "RocketLaunch", "System", Color.FromRgb(0xFF, 0x8A, 0x3D)),
            new("Palette", "Palette", "Creative", Color.FromRgb(0xFF, 0x5A, 0xA5)),
            new("Brush", "Brush", "Creative", Color.FromRgb(0xFF, 0x8A, 0x65)),
            new("Image", "ImageLock", "Creative", Color.FromRgb(0x66, 0xBB, 0xFF)),
            new("Light", "Lightbulb", "Creative", Color.FromRgb(0xFF, 0xD7, 0x40)),
            new("Gamepad", "Gamepad", "Creative", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("Scene Swap", "SwitchVideo", "Streaming", Color.FromRgb(0xC5, 0x5D, 0xFF)),
            new("Webcam", "Webcam", "Streaming", Color.FromRgb(0x5C, 0xD7, 0xFF)),
            new("Screen", "MonitorScreenshot", "Streaming", Color.FromRgb(0x4D, 0xD0, 0xE1)),
        };
    }
}

