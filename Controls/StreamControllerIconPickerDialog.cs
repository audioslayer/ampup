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
/// Picks an icon for an N3 key: the built-in icons and packs as tiles by category, plus icons from every free
/// online set (api.iconify.design) for a search or category, or an image file of your own. Any of them can be
/// given another color.
/// </summary>
public class StreamControllerIconPickerDialog : DialogFrame
{
    private const int Columns = 6;

    private static readonly HttpClient _http = CreateHttpClient();
    // Sets whose icons go first; the rest keep the order the search gives them
    private static readonly string[] BestSets =
    {
        "logos", "thesvg-color", "selfhst", "skill-icons", "devicon", "streamline-color", "fluent-color", "fluent-emoji-flat", "twemoji",
        "simple-icons", "material-symbols", "mdi", "ph", "tabler", "lucide",
    };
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

    // Online: what to look up when a category is opened without a search
    private static readonly (string Name, string Tag, MaterialIconKind Icon, string[] Online)[] Categories =
    {
        ("All icons", "All", MaterialIconKind.ViewGridOutline, Array.Empty<string>()),
        ("Media", "Media", MaterialIconKind.PlayCircleOutline, new[] { "play", "music", "podcast" }),
        ("Audio", "Audio", MaterialIconKind.VolumeHigh, new[] { "volume", "microphone", "headphones" }),
        ("Apps", "Apps", MaterialIconKind.Apps, new[] { "browser", "chat", "game" }),
        ("System", "System", MaterialIconKind.CogOutline, new[] { "settings", "power", "computer" }),
        ("Creative", "Creative", MaterialIconKind.PaletteOutline, new[] { "palette", "light bulb", "camera" }),
        ("Streaming", "Streaming", MaterialIconKind.Broadcast, new[] { "live", "record", "webcam" }),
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
    private readonly WrapPanel _colors = new() { Margin = new Thickness(5, 8, 0, 0) };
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
    private readonly bool _bakeColor;
    private readonly Dictionary<Image, BitmapSource> _pictures = new(); // tiles that show a picture, and how it looks without a color
    private CancellationTokenSource? _searchCts;

    public string? SelectedIconKind { get; private set; }
    public string? SelectedDownloadedImagePath { get; private set; }

    /// <summary>The color to give the icon as #RRGGBB, or empty for its own colors.</summary>
    public string SelectedColor { get; private set; } = "";

    /// <summary>
    /// The picked icon's color, for the key's glow, so it matches what was shown here.
    /// </summary>
    public Color? SelectedAccent { get; private set; }

    private sealed record IconPresetEntry(string Label, string Kind, string Category, Color Accent);
    private sealed record OnlineIconEntry(string IconId, string Prefix, string Name, string Label, bool Palette, FrameworkElement Card, Image Preview);
    private sealed record IconSet(string Name, bool Palette, string License);

    /// <param name="color">The color to start with, empty for the icons' own.</param>
    /// <param name="bakeColor">Save pictures in the chosen color, for places that can't color them on their own.</param>
    public StreamControllerIconPickerDialog(string? color = "", bool bakeColor = false)
        : base("Choose an icon", "Built-in packs and thousands of free icons and logos online, in any color", MaterialIconKind.ImageMultipleOutline, 880, 660)
    {
        SelectedColor = color ?? "";
        _bakeColor = bakeColor;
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
        DockPanel.SetDock(_colors, Dock.Top);
        layout.Children.Add(_rail);
        layout.Children.Add(_search);
        layout.Children.Add(_colors);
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
            _ = SearchOnlineAsync(OnlineQueries);
        };
        Closed += (_, _) =>
        {
            _searchDebounce.Stop();
            _searchCts?.Cancel();
        };
        ShowColors();
        ShowLocal();
    }

    private string Query => _search.Value.Trim();

    private string[] OnlineQueries => Query.Length > 0 ? new[] { Query } : Categories.First(c => c.Tag == _category).Online;

    protected override void Accept() => _enter?.Invoke();

    protected override void Cancel() => CloseWith(false);

    // ── Filters ──────────────────────────────────────────────────────

    private void OnSearchChanged()
    {
        _searchDebounce.Stop();
        _searchCts?.Cancel();
        _online.Children.Clear();
        ShowLocal();
        if (OnlineQueries.Length > 0) _searchDebounce.Start();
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
        foreach (var (name, tag, icon, _) in Categories)
            _rail.Children.Add(BuildCategory(name, tag, icon, found.Count(e => tag == "All" || e.Category == tag)));

        var shown = found.Where(e => _category == "All" || e.Category == _category).ToList();
        _localCount = shown.Count;
        _enter = query.Length > 0 && shown.Count > 0 ? () => PickLocal(shown[0]) : null;
        _local.Children.Clear();
        foreach (var (name, tag, _, _) in Categories)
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

    private string? _onlineStatus;

    private void ShowStatus(string? online = null)
    {
        _onlineStatus = online;
        if (_localCount == 0 && online != null && Query.Length > 0)
        {
            _status.Text = online;
            return;
        }
        string icons = _localCount == 1 ? "1 icon" : $"{_localCount} icons";
        _status.Text = OnlineQueries.Length == 0 ? $"{icons} here. Search for thousands more online." : $"{icons}. {online ?? "Searching online\u2026"}";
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
            if (_category == tag) return;
            _category = tag;
            if (Query.Length == 0) OnSearchChanged(); // each category has its own online icons
            else ShowLocal();
        };
        return row;
    }

    // ── Color ────────────────────────────────────────────────────────

    /// <summary>The swatch for "leave the icon's colors alone".</summary>
    internal static Border BuildOriginalSwatch(bool selected)
    {
        var icon = UiKit.Icon(MaterialIconKind.WaterOffOutline, 14, "TextSecBrush");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var swatch = BuildSwatch(Brushes.Transparent, selected, "Original colors", icon);
        swatch.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        return swatch;
    }

    private static Border BuildSwatch(Brush fill, bool selected, string name, UIElement? child = null) => new()
    {
        Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = fill, BorderThickness = new Thickness(2),
        BorderBrush = selected ? Brushes.White : Brushes.Transparent, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, ToolTip = name, Child = child,
    };

    private void ShowColors()
    {
        _colors.Children.Clear();
        var label = Text("Color", 12, "TextSecBrush");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 10, 0);
        _colors.Children.Add(label);
        void Add(Border swatch, Action pick)
        {
            swatch.MouseLeftButtonUp += (_, e) => { e.Handled = true; pick(); };
            _colors.Children.Add(swatch);
        }
        Add(BuildOriginalSwatch(SelectedColor.Length == 0), () => SetColor(""));
        bool known = SelectedColor.Length == 0;
        foreach (var (name, hex) in Views.ButtonsView.TextColorPresets)
        {
            bool on = hex.Equals(SelectedColor, StringComparison.OrdinalIgnoreCase);
            known |= on;
            Add(BuildSwatch(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), on, name), () => SetColor(hex));
        }
        var rainbow = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Red, 0), new(Colors.Yellow, 0.17), new(Colors.Lime, 0.33), new(Colors.Cyan, 0.5), new(Colors.Blue, 0.67), new(Colors.Magenta, 0.83), new(Colors.Red, 1),
        }, new Point(0, 0), new Point(1, 1));
        Add(BuildSwatch(rainbow, !known, "Any color\u2026"), () =>
        {
            var dialog = new AmpUp.Views.ColorPickerDialog(ChosenColor ?? Colors.Red) { Owner = this };
            dialog.ShowDialog();
            SetColor($"#{dialog.SelectedColor.R:X2}{dialog.SelectedColor.G:X2}{dialog.SelectedColor.B:X2}");
        });
    }

    private Color? ChosenColor
    {
        get
        {
            if (SelectedColor.Length == 0) return null;
            try { return (Color)ColorConverter.ConvertFromString(SelectedColor); }
            catch (FormatException) { return null; }
        }
    }

    private void SetColor(string hex)
    {
        SelectedColor = hex;
        ShowColors();
        string? status = _onlineStatus;
        double at = _scroll.VerticalOffset;
        ShowLocal();
        ShowStatus(status);
        _scroll.ScrollToVerticalOffset(at);
        foreach (var image in _online.Children.OfType<UniformGrid>().SelectMany(g => g.Children.OfType<Border>()).Select(c => c.Tag).OfType<Image>()) PaintPicture(image);
    }

    private void PaintPicture(Image image)
    {
        if (_pictures.TryGetValue(image, out var picture)) image.Source = ChosenColor is { } color ? Services.IconTint.Apply(picture, color) : picture;
    }

    // ── Tiles ────────────────────────────────────────────────────────

    private FrameworkElement BuildLocalTile(IconPresetEntry entry, bool enterPicks)
    {
        FrameworkElement picture;
        if (Enum.TryParse<MaterialIconKind>(entry.Kind, out var kind)) picture = UiKit.IconTile(ChosenColor ?? entry.Accent, kind, 48);
        else if (LoadPackImage(entry.Kind) is { } image)
            picture = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(12), Background = new ImageBrush(ChosenColor is { } color && image is BitmapSource plain ? Services.IconTint.Apply(plain, color) : image) { Stretch = Stretch.Uniform } };
        else picture = UiKit.IconTile(entry.Accent, MaterialIconKind.ImageOffOutline, 48);
        return BuildTile(picture, entry.Label, null, ChosenColor ?? entry.Accent, enterPicks, () => PickLocal(entry));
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
        SelectedDownloadedImagePath = Colored(ResolveCustomIconPath(entry.Kind));
        SelectedIconKind = SelectedDownloadedImagePath == null ? entry.Kind : null;
        SelectedAccent = ChosenColor ?? entry.Accent;
        CloseWith(true);
    }

    /// <summary>The picture to use: itself, or a copy in the chosen color when the caller can't color it.</summary>
    private string? Colored(string? path)
    {
        if (path == null || !_bakeColor || ChosenColor is not { } color) return path;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 512;
            image.EndInit();
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Services.IconTint.Apply(image, color)));
            Directory.CreateDirectory(CacheFolder);
            string copy = Path.Combine(CacheFolder, $"{Path.GetFileNameWithoutExtension(path)}_{color.R:X2}{color.G:X2}{color.B:X2}.png");
            using (var file = File.Create(copy)) png.Save(file);
            return copy;
        }
        catch (Exception ex)
        {
            Logger.Log($"Icon could not be colored: {ex.Message}");
            return path;
        }
    }

    private void UploadCustomImage()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*",
            Title = "Choose an image",
        };
        if (dialog.ShowDialog(this) != true) return;
        SelectedDownloadedImagePath = Colored(dialog.FileName);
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

    private async Task SearchOnlineAsync(string[] queries)
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;

        try
        {
            // One answer has 128 icons at most, so ask for the colorful and the one-color ones apart
            var answers = await Task.WhenAll(queries.SelectMany(q => new[] { $"{q} palette:true", $"{q} palette:false" })
                .Select(q => SearchOnceAsync(q, queries.Length > 1 ? 48 : 128, token)));
            if (token.IsCancellationRequested) return;

            var sets = new Dictionary<string, IconSet>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in answers.Select(a => a["collections"]).OfType<JObject>().SelectMany(c => c.Properties()))
                sets[property.Name] = new IconSet((string?)property.Value["name"] ?? property.Name, (bool?)property.Value["palette"] ?? false,
                    (string?)property.Value["license"]?["title"] ?? "");

            string wanted = Plain(Query);
            var entries = answers.SelectMany(a => a["icons"]?.Values<string?>() ?? Enumerable.Empty<string?>())
                .OfType<string>().Distinct()
                .Select(id => BuildOnlineEntry(id, sets))
                .OfType<OnlineIconEntry>()
                .OrderByDescending(e => Plain(e.Name) == wanted)
                .ThenBy(e => Array.IndexOf(BestSets, e.Prefix) is var place && place >= 0 ? place : BestSets.Length)
                .ToList();
            ShowOnline(entries);
            await LoadPreviewsAsync(entries, token);
            if (!token.IsCancellationRequested) ShowOnlineCount(entries);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Logger.Log($"Icon search failed: {ex.Message}");
            ShowStatus("The online search didn't work. Check your connection.");
        }
    }

    private static string Plain(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static async Task<JObject> SearchOnceAsync(string query, int limit, CancellationToken token)
    {
        using var response = await _http.GetAsync($"https://api.iconify.design/search?query={Uri.EscapeDataString(query)}&limit={limit}", token);
        response.EnsureSuccessStatusCode();
        return JObject.Parse(await response.Content.ReadAsStringAsync(token));
    }

    private void ShowOnline(List<OnlineIconEntry> entries)
    {
        _online.Children.Clear();
        _pictures.Clear();
        foreach (var (name, group) in new[] { ("Online, full color", entries.Where(e => e.Palette)), ("Online, one color", entries.Where(e => !e.Palette)) })
        {
            var grid = new UniformGrid { Columns = Columns };
            foreach (var entry in group) grid.Children.Add(entry.Card);
            if (grid.Children.Count == 0) continue;
            _online.Children.Add(Heading(name, grid.Children.Count, _localCount == 0 && _online.Children.Count == 0));
            _online.Children.Add(grid);
        }
        if (entries.Count == 0 && _localCount == 0)
            _online.Children.Add(UiKit.EmptyState(MaterialIconKind.Magnify, "No icons found", "Try a broader word, like play, camera, game or browser."));
        ShowOnlineCount(entries);
    }

    private void ShowOnlineCount(List<OnlineIconEntry> entries)
    {
        int shown = entries.Count(e => e.Card.Visibility == Visibility.Visible);
        ShowStatus(shown == 0 ? "Nothing more online." : _localCount == 0 ? $"{shown} icons online." : $"{shown} more online.");
    }

    private OnlineIconEntry? BuildOnlineEntry(string iconId, IReadOnlyDictionary<string, IconSet> sets)
    {
        var parts = iconId.Split(':');
        if (parts.Length != 2) return null;

        var preview = new Image { Width = 34, Height = 34, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        var picture = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), Child = preview };
        picture.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        picture.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        var set = sets.TryGetValue(parts[0], out var known) ? known : new IconSet(parts[0], false, "");
        string label = ToLabel(parts[1]);
        var card = BuildTile(picture, label, set.Name, ThemeManager.Accent, enterPicks: false, () => _ = SelectOnlineIconAsync(iconId));
        card.ToolTip = $"{label}\n{set.Name}" + (set.License.Length > 0 ? $" ({set.License})" : "");
        card.Tag = preview;
        return new OnlineIconEntry(iconId, parts[0], parts[1], label, set.Palette, card, preview);
    }

    private async Task LoadPreviewsAsync(List<OnlineIconEntry> entries, CancellationToken token)
    {
        // In the order they're shown, a few sets at a time
        using var turns = new SemaphoreSlim(6);
        await Task.WhenAll(entries.OrderByDescending(e => e.Palette).GroupBy(e => e.Prefix).Select(async group =>
        {
            await turns.WaitAsync(token);
            try { await LoadSetPreviewsAsync(group.Key, group.ToList(), token); }
            catch (Exception ex) when (!token.IsCancellationRequested) { Logger.Log($"Icon previews of {group.Key} failed: {ex.Message}"); }
            finally { turns.Release(); }
        }));
    }

    private async Task LoadSetPreviewsAsync(string prefix, List<OnlineIconEntry> entries, CancellationToken token)
    {
        string url = $"https://api.iconify.design/{Uri.EscapeDataString(prefix)}.json?icons={Uri.EscapeDataString(string.Join(",", entries.Select(e => e.Name)))}";
        using var response = await _http.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        var json = JObject.Parse(await response.Content.ReadAsStringAsync(token));
        foreach (var entry in entries)
        {
            string svg = BuildSvgMarkup(json, entry.Name);
            var picture = svg.Length == 0 ? null : await Task.Run(() => RenderSvgToBitmapSource(svg, 72), token);
            token.ThrowIfCancellationRequested();
            if (picture == null || IsBlank(picture))
            {
                entry.Card.Visibility = Visibility.Collapsed; // animated from nothing, or not drawable here
                continue;
            }
            _onlineSvgCache[entry.IconId] = svg;
            _pictures[entry.Preview] = picture;
            PaintPicture(entry.Preview);
        }
    }

    private static bool IsBlank(BitmapSource image)
    {
        var pixels = new byte[image.PixelWidth * 4 * image.PixelHeight];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, image.PixelWidth * 4, 0);
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] > 40) return false;
        return true;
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
            SelectedDownloadedImagePath = Colored(await Task.Run(() => CacheSelectedIcon(iconId, svgMarkup)));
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

    private static string CacheFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmpUp", "IconCache");

    private static string CacheSelectedIcon(string iconId, string svgMarkup)
    {
        Directory.CreateDirectory(CacheFolder);

        string fileName = SanitizeFileName(iconId.Replace(':', '_')) + ".png";
        string filePath = Path.Combine(CacheFolder, fileName);
        byte[] pngBytes = RenderSvgToPngBytes(svgMarkup, 512);
        File.WriteAllBytes(filePath, pngBytes);
        return filePath;
    }

    /// <summary>One icon of a set's answer as an SVG, or empty when it isn't in there. One-color icons come out white.</summary>
    private static string BuildSvgMarkup(JObject set, string name)
    {
        if (set["icons"]?[name] is not JObject iconData) return "";
        int left = (int?)iconData["left"] ?? 0;
        int top = (int?)iconData["top"] ?? 0;
        int width = (int?)iconData["width"] ?? (int?)set["width"] ?? 16;
        int height = (int?)iconData["height"] ?? (int?)set["height"] ?? 16;
        // Filled in here: the SVG library never returns from a color="currentColor"
        string body = ((string?)iconData["body"] ?? "").Replace("currentColor", "#F5F5F5", StringComparison.OrdinalIgnoreCase);

        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="{left} {top} {width} {height}">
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

        return BuildSvgMarkup(JObject.Parse(await response.Content.ReadAsStringAsync(token)), parts[1]);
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
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AmpUp");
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
            new("FX Synthwave", "fx_synthwave", "Creative", Color.FromRgb(0xFF, 0x2D, 0x95)),
            new("FX Hologram", "fx_hologram", "Creative", Color.FromRgb(0xB1, 0x6C, 0xFF)),
            new("FX Glow Tide", "fx_glowtide", "Creative", Color.FromRgb(0x00, 0xE5, 0xD0)),
            new("FX Ink Drop", "fx_inkdrop", "Creative", Color.FromRgb(0xFF, 0x3D, 0x7A)),
            new("FX Molten Gold", "fx_moltengold", "Creative", Color.FromRgb(0xFF, 0xB4, 0x28)),
            new("FX Storm Front", "fx_stormfront", "Creative", Color.FromRgb(0x5C, 0x7C, 0xFF)),
            new("FX Neon City", "fx_neoncity", "Creative", Color.FromRgb(0x00, 0xDC, 0xFF)),
            new("FX Fusion Core", "fx_fusioncore", "Creative", Color.FromRgb(0x2E, 0x9B, 0xFF)),
            new("FX Neon Rain", "fx_neonrain", "Creative", Color.FromRgb(0xA0, 0x46, 0xFF)),
            new("FX Crystal Cave", "fx_crystalcave", "Creative", Color.FromRgb(0x64, 0xF0, 0xFF)),
            new("FX Sakura", "fx_sakura", "Creative", Color.FromRgb(0xFF, 0x96, 0xBE)),
            new("FX Circuit", "fx_circuit", "Creative", Color.FromRgb(0x00, 0xD7, 0xFF)),
            new("FX Clash", "fx_clash", "Creative", Color.FromRgb(0xFF, 0x1E, 0x28)),
            new("FX Night Drive", "fx_midnightdrive", "Creative", Color.FromRgb(0x46, 0x78, 0xFF)),
            new("FX Jellyfish", "fx_jellyfish", "Creative", Color.FromRgb(0xFF, 0x78, 0xDC)),
            new("FX Toxic", "fx_toxic", "Creative", Color.FromRgb(0x8C, 0xFF, 0x1E)),
            new("FX Cool White", "fx_coolwhite", "Creative", Color.FromRgb(0x96, 0xDC, 0xFF)),
            new("FX Warm White", "fx_warmwhite", "Creative", Color.FromRgb(0xFF, 0xAA, 0x46)),
            new("FX All Lights", "fx_alllights", "Creative", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("FX Screen Sync", "fx_screensync", "Creative", Color.FromRgb(0x8C, 0x46, 0xFF)),
            new("FX Screen Sound", "fx_screensound", "Creative", Color.FromRgb(0x7C, 0x8C, 0xFF)),
            new("FX Game Mode", "fx_gamemode", "Creative", Color.FromRgb(0xFF, 0x6B, 0x35)),
            new("FX Fans", "fx_fans", "Creative", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("FX Fans Auto", "fx_fanauto", "Creative", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("FX Fans Quiet", "fx_fanquiet", "Creative", Color.FromRgb(0x5C, 0x9C, 0xFF)),
            new("FX Fans Balanced", "fx_fanbalanced", "Creative", Color.FromRgb(0x4D, 0xD0, 0xE1)),
            new("FX Fans Full", "fx_fanfull", "Creative", Color.FromRgb(0xFF, 0x5A, 0x3C)),
            new("FX Effects", "fx_effects", "Creative", Color.FromRgb(0xE0, 0x40, 0xFB)),
            new("FX Color Drop", "fx_colordrop", "Creative", Color.FromRgb(0xFF, 0x3C, 0x82)),
            new("FX Ping Pong", "fx_musicpingpong", "Creative", Color.FromRgb(0x00, 0xD2, 0xFF)),
            new("FX Comets", "fx_musiccomets", "Creative", Color.FromRgb(0xFF, 0x7A, 0x3C)),
            new("FX Energy", "fx_musicenergy", "Creative", Color.FromRgb(0xFF, 0xB4, 0x1E)),
            new("FX Bass Flash", "fx_bassflash", "Creative", Color.FromRgb(0xFF, 0x28, 0x78)),
            new("FX Groove", "fx_groove", "Creative", Color.FromRgb(0xB4, 0x3C, 0xFF)),
            new("FX Waves", "fx_waves", "Creative", Color.FromRgb(0x00, 0xC8, 0xFF)),
            new("FX Voice Glow", "fx_voiceglow", "Creative", Color.FromRgb(0xFF, 0x28, 0x8C)),
            new("FX Mirror EQ", "fx_mirroreq", "Creative", Color.FromRgb(0x8C, 0x46, 0xFF)),
            new("FX Beat Rain", "fx_beatrain", "Creative", Color.FromRgb(0x50, 0x82, 0xFF)),
            new("FX Bass Bloom", "fx_bassbloom", "Creative", Color.FromRgb(0xFF, 0x46, 0xA0)),
            new("FX Prism EQ", "fx_prismeq", "Creative", Color.FromRgb(0x28, 0xFF, 0x78)),
            new("FX Gravity Meter", "fx_gravimeter", "Creative", Color.FromRgb(0x00, 0xFF, 0x8C)),
            new("FX Sound River", "fx_soundriver", "Creative", Color.FromRgb(0x00, 0xC8, 0xFF)),
            new("FX Head-On", "fx_headon", "Creative", Color.FromRgb(0xFF, 0x1E, 0x50)),
            new("FX Beat Pads", "fx_beatpads", "Creative", Color.FromRgb(0x78, 0x46, 0xFF)),
            new("FX Ripples", "fx_ripples", "Creative", Color.FromRgb(0x00, 0xE6, 0xFF)),
            new("FX Aurora", "fx_aurora", "Creative", Color.FromRgb(0x69, 0xF0, 0xAE)),
            new("FX Black Hole", "fx_blackhole", "Creative", Color.FromRgb(0x7C, 0x4D, 0xFF)),
            new("FX Bubbles", "fx_bubbles", "Creative", Color.FromRgb(0x64, 0xE6, 0xFF)),
            new("FX Chroma", "fx_chromaticspring", "Creative", Color.FromRgb(0x00, 0xFF, 0xD2)),
            new("FX Clouds", "fx_colorclouds", "Creative", Color.FromRgb(0xAA, 0x8C, 0xFF)),
            new("FX Juggle", "fx_colorjuggle", "Creative", Color.FromRgb(0xFF, 0x3C, 0xC8)),
            new("FX Shadows", "fx_dancingshadows", "Creative", Color.FromRgb(0x8C, 0x46, 0xFF)),
            new("FX Fireflies", "fx_fireflygarden", "Creative", Color.FromRgb(0xDC, 0xFF, 0x50)),
            new("FX Fractal", "fx_fractalmotion", "Creative", Color.FromRgb(0xFF, 0x78, 0xF0)),
            new("FX Hyperdrive", "fx_hyperdrive", "Creative", Color.FromRgb(0x00, 0xE5, 0xFF)),
            new("FX Lasers", "fx_lasergrid", "Creative", Color.FromRgb(0xFF, 0x2D, 0x95)),
            new("FX Lava Lamp", "fx_lavalamp", "Creative", Color.FromRgb(0xFF, 0x5A, 0x28)),
            new("FX Panes", "fx_movingpanes", "Creative", Color.FromRgb(0xFF, 0xC8, 0x3C)),
            new("FX Noise Map", "fx_noisemap", "Creative", Color.FromRgb(0x00, 0xFF, 0xD2)),
            new("FX Nova Burst", "fx_novaburst", "Creative", Color.FromRgb(0xFF, 0x5A, 0xD2)),
            new("FX Prism Pulse", "fx_prismpulse", "Creative", Color.FromRgb(0x96, 0xAA, 0xFF)),
            new("FX Overdrive", "fx_rgboverdrive", "Creative", Color.FromRgb(0xFF, 0x1E, 0x78)),
            new("FX Shimmer", "fx_shimmer", "Creative", Color.FromRgb(0xFF, 0xD2, 0x50)),
            new("FX Sparkler", "fx_sparkler", "Creative", Color.FromRgb(0xFF, 0xC8, 0x3C)),
            new("FX Surge", "fx_spectrumsurge", "Creative", Color.FromRgb(0x50, 0x78, 0xFF)),
            new("FX Spots", "fx_spotsfade", "Creative", Color.FromRgb(0x50, 0xFF, 0xAA)),
            new("FX Dual Stream", "fx_streamdual", "Creative", Color.FromRgb(0x1E, 0xB4, 0xFF)),
            new("FX Sunrise", "fx_sunrise", "Creative", Color.FromRgb(0xFF, 0x78, 0x28)),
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

