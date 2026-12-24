using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Adds Home Assistant lights to Room > Devices: scans for light.* entities, then shows them as tiles
/// to tick, grouped by area, with a search. Lights that were added before are greyed out.
/// </summary>
public sealed class HALightPickerDialog : DialogFrame
{
    private static readonly Color HaColor = Color.FromRgb(0x82, 0xCF, 0xFF);
    private const double DialogWidth = 740;
    private const double MinTileWidth = 212;

    private readonly HAIntegration _ha;
    private readonly HashSet<string> _alreadyAdded;
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Action> _repaintTile = new(StringComparer.OrdinalIgnoreCase);
    private List<HALightInfo> _lights = new();
    private List<HALightInfo>? _result;
    private bool _loadingLights;

    private readonly ContentControl _body = new() { Focusable = false };
    private readonly DialogField _search = new("Search lights or areas", MaterialIconKind.Magnify);
    private readonly TextBlock _count = Text("", 12, "TextSecBrush");
    private readonly DialogButton _selectAll;
    private readonly DialogButton _refresh;
    private readonly DialogButton _add;

    /// <summary>Show the dialog. Returns the lights the user picked, or null when cancelled.</summary>
    public static List<HALightInfo>? Prompt(Window? owner, HAIntegration ha, IEnumerable<string> alreadyAddedEntityIds)
    {
        var dlg = new HALightPickerDialog(ha, alreadyAddedEntityIds);
        dlg.SetOwner(owner);
        dlg.ShowDialog();
        return dlg._result;
    }

    private HALightPickerDialog(HAIntegration ha, IEnumerable<string> alreadyAdded)
        : base("Add Home Assistant lights", "Pick the lights that join your room effects", MaterialIconKind.HomeAssistant, DialogWidth, 600, HaColor)
    {
        _ha = ha;
        _alreadyAdded = new HashSet<string>(alreadyAdded, StringComparer.OrdinalIgnoreCase);
        AddHeaderItem(UiKit.HelpTip("Home Assistant lights update a few times per second, so static colors and slow effects look best.", "Effects on these lights"));

        _refresh = new DialogButton("Scan again", () => _ = LoadAsync(), MaterialIconKind.Refresh) { Margin = new Thickness(8, 0, 0, 0) };
        _selectAll = new DialogButton("Select all", ToggleSelectAll, MaterialIconKind.CheckAll) { Margin = new Thickness(8, 0, 0, 0) };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_refresh, Dock.Right);
        DockPanel.SetDock(_selectAll, Dock.Right);
        DockPanel.SetDock(bar, Dock.Top);
        bar.Children.Add(_refresh);
        bar.Children.Add(_selectAll);
        bar.Children.Add(_search);
        var layout = new DockPanel();
        layout.Children.Add(bar);
        layout.Children.Add(_body);
        SetBody(layout, scroll: false);

        SetFooterLeft(_count);
        AddButton("Cancel", Cancel);
        _add = AddButton("Add", Accept, MaterialIconKind.Plus, DialogButton.Look.Main);

        FirstField = SearchField = _search;
        _search.Changed += () => { if (!_loadingLights) ShowLights(); };
        Loaded += (_, _) => _ = LoadAsync();
        UpdateFooter();
    }

    protected override void Accept()
    {
        if (_selected.Count == 0) return;
        _result = _lights.Where(l => _selected.Contains(l.EntityId) && !_alreadyAdded.Contains(l.EntityId)).ToList();
        Close();
    }

    // ── Loading ──────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        if (_loadingLights) return;
        _loadingLights = true;
        _refresh.IsEnabled = false;
        _body.Content = BuildScanning();
        UpdateFooter();
        var started = DateTime.UtcNow;

        List<HALightInfo> lights;
        try { lights = await _ha.GetLightDetailsAsync(); }
        catch { lights = new List<HALightInfo>(); }

        // Keep the scan visible briefly so a fast LAN reply doesn't just flash.
        var elapsed = DateTime.UtcNow - started;
        if (elapsed < TimeSpan.FromMilliseconds(700))
            await Task.Delay(TimeSpan.FromMilliseconds(700) - elapsed);
        if (IsClosed) return;

        _lights = lights;
        _selected.RemoveWhere(id => !_lights.Any(l => string.Equals(l.EntityId, id, StringComparison.OrdinalIgnoreCase)));
        _loadingLights = false;
        _refresh.IsEnabled = true;
        ShowLights();
    }

    private FrameworkElement BuildScanning()
    {
        // Radar: three expanding rings behind a pulsing HA tile.
        var radar = new Grid { Width = 140, Height = 140, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 3; i++)
        {
            var ring = new System.Windows.Shapes.Ellipse
            {
                Width = 140, Height = 140,
                Stroke = new SolidColorBrush(HaColor), StrokeThickness = 2,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.3, 0.3),
                Opacity = 0,
            };
            radar.Children.Add(ring);
            var begin = TimeSpan.FromMilliseconds(i * 600);
            var dur = new Duration(TimeSpan.FromMilliseconds(1800));
            var scale = new DoubleAnimation(0.3, 1.0, dur) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(0.8, 0.0, dur) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever };
            ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, scale);
            ring.BeginAnimation(OpacityProperty, fade);
        }
        var tile = UiKit.IconTile(HaColor, MaterialIconKind.HomeAssistant, 48);
        tile.HorizontalAlignment = HorizontalAlignment.Center;
        tile.Effect = new DropShadowEffect { Color = HaColor, BlurRadius = 24, ShadowDepth = 0, Opacity = 0.5 };
        tile.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.55, new Duration(TimeSpan.FromMilliseconds(900)))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
        });
        radar.Children.Add(tile);

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(radar);
        var label = new TextBlock { Text = "Scanning Home Assistant for lights\u2026", FontSize = 13, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        sp.Children.Add(label);
        return sp;
    }

    // ── Tiles ────────────────────────────────────────────────────────

    private List<HALightInfo> FilteredLights()
    {
        var words = _search.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _lights.Where(l => words.All(w => $"{l.FriendlyName} {l.EntityId} {l.Area}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void ShowLights()
    {
        _repaintTile.Clear();
        var visible = FilteredLights();
        if (visible.Count == 0)
        {
            var empty = _lights.Count == 0
                ? UiKit.EmptyState(MaterialIconKind.LightbulbOutline, "No lights found",
                    "Home Assistant didn't return any lights. Check the URL and token in Settings > Integrations > Home Assistant, then scan again.")
                : UiKit.EmptyState(MaterialIconKind.Magnify, "No matches", $"Nothing matches \u201C{_search.Value.Trim()}\u201D.");
            empty.VerticalAlignment = VerticalAlignment.Top;
            _body.Content = empty;
            UpdateFooter();
            return;
        }

        var stack = new StackPanel { Margin = new Thickness(-2, 0, 10, 4) };
        bool anyArea = visible.Any(l => l.Area.Length > 0);
        var groups = visible
            .GroupBy(l => l.Area.Length > 0 ? l.Area : (anyArea ? "Other" : "Lights"))
            .OrderBy(g => g.Key == "Other" ? 1 : 0)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var label = UiKit.SectionHeader(group.Key, group.Count().ToString());
            label.Margin = new Thickness(4, stack.Children.Count == 0 ? 0 : 12, 0, 5);
            stack.Children.Add(label);
            var grid = new UniformGrid { Columns = (int)((DialogWidth - 2 * Side) / MinTileWidth) };
            foreach (var light in group.OrderBy(l => l.FriendlyName, StringComparer.OrdinalIgnoreCase))
                grid.Children.Add(BuildLightTile(light));
            stack.Children.Add(grid);
        }
        _body.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = stack,
        };
        UpdateFooter();
    }

    private FrameworkElement BuildLightTile(HALightInfo light)
    {
        bool added = _alreadyAdded.Contains(light.EntityId);
        // The light's own color while it's on, else what it can do
        Color color = light.Rgb is { } rgb && light.IsOn ? Readable(Color.FromRgb(rgb.R, rgb.G, rgb.B))
            : light.SupportsColor ? Color.FromRgb(0xB3, 0x88, 0xFF)
            : light.SupportsColorTemp ? Color.FromRgb(0xFF, 0xC1, 0x07)
            : HaColor;
        var icon = light.IsUnavailable ? MaterialIconKind.LightbulbOffOutline
            : light.IsOn ? MaterialIconKind.LightbulbOn : MaterialIconKind.LightbulbOutline;

        var state = new List<string> { light.IsUnavailable ? "Unavailable" : light.IsOn ? "On" : light.State.Length > 0 ? "Off" : "Unknown" };
        if (light.IsOn && light.Brightness is int brightness) state.Add($"{brightness * 100 / 255}%");
        state.Add(light.SupportsColor ? "Color" : light.SupportsColorTemp ? "White tones" : light.SupportsBrightness ? "Dimmable" : "On/off");
        string detail = string.Join(" \u00B7 ", state);
        // Two lights with one name: the entity id tells them apart
        bool twin = _lights.Any(l => l != light && l.Area == light.Area && l.FriendlyName.Equals(light.FriendlyName, StringComparison.OrdinalIgnoreCase));
        var item = new CatalogItem(light.EntityId, light.FriendlyName, added ? "Already added" : twin ? light.EntityId : detail, icon, color, light.Area);

        var host = new ContentControl { Focusable = false, Opacity = added ? 0.45 : 1 };
        void Paint()
        {
            bool on = _selected.Contains(light.EntityId);
            var tile = CatalogPanel.BuildTile(item, on, enterPicks: false, () =>
            {
                if (added) return;
                if (!_selected.Remove(light.EntityId)) _selected.Add(light.EntityId);
                Paint();
                UpdateFooter();
            }, added ? MaterialIconKind.Check : on ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline);
            tile.ToolTip = $"{light.FriendlyName}{(light.Area.Length > 0 ? $" ({light.Area})" : "")}\n{light.EntityId}\n{(added ? "Already in Room > Devices" : detail)}";
            tile.IsHitTestVisible = !added;
            host.Content = tile;
        }
        _repaintTile[light.EntityId] = Paint;
        Paint();
        return host;
    }

    /// <summary>The same hue, bright enough to read on a dark tile.</summary>
    private static Color Readable(Color c)
    {
        double top = Math.Max((byte)1, Math.Max(c.R, Math.Max(c.G, c.B)));
        var full = Color.FromRgb((byte)(c.R * 255 / top), (byte)(c.G * 255 / top), (byte)(c.B * 255 / top));
        double light = (0.299 * full.R + 0.587 * full.G + 0.114 * full.B) / 255;
        return light < 0.45 ? ThemeManager.Mix(full, Colors.White, 0.45 - light) : full;
    }

    // ── Selection ────────────────────────────────────────────────────

    private List<HALightInfo> SelectableVisible()
        => FilteredLights().Where(l => !_alreadyAdded.Contains(l.EntityId)).ToList();

    private void ToggleSelectAll()
    {
        if (_loadingLights) return;
        var selectable = SelectableVisible();
        bool allSelected = selectable.All(l => _selected.Contains(l.EntityId));
        foreach (var l in selectable)
        {
            if (allSelected) _selected.Remove(l.EntityId);
            else _selected.Add(l.EntityId);
            if (_repaintTile.TryGetValue(l.EntityId, out var paint)) paint();
        }
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        int total = _lights.Count, sel = _selected.Count;
        int added = _lights.Count(l => _alreadyAdded.Contains(l.EntityId));
        _count.Text = _loadingLights || total == 0 ? ""
            : sel > 0 ? $"{sel} selected"
            : added > 0 ? $"{total} lights \u00B7 {added} already added"
            : total == 1 ? "1 light found" : $"{total} lights found";
        _count.SetResourceReference(TextBlock.ForegroundProperty, sel > 0 ? "AccentBrush" : "TextSecBrush");

        var selectable = _loadingLights ? new List<HALightInfo>() : SelectableVisible();
        _selectAll.IsEnabled = selectable.Count > 0;
        _selectAll.Label = selectable.Count > 0 && selectable.All(l => _selected.Contains(l.EntityId)) ? "Select none" : "Select all";

        _add.IsEnabled = sel > 0;
        _add.Label = sel > 1 ? $"Add {sel} lights" : sel == 1 ? "Add 1 light" : "Add";
    }
}
