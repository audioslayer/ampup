using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// Map view of the N3 Buttons page: every Space as a small card with all its pages side by side, with a colored wire from
/// the key, side button or knob press that opens it (see <see cref="Services.SpaceMapLayout"/>). A Space nothing opens says so.
/// Clicking a key selects it (and shows its Space on the N3), so the command bar can rewire it.
/// </summary>
public partial class ButtonsView
{
    private const double MapKey = 58, MapGap = 6, MapPad = 14, MapHead = 40;
    private const double MapCardW = 3 * MapKey + 2 * MapGap + 2 * MapPad;
    private const double MapCardH = MapHead + 2 * MapKey + MapGap + MapPad;
    private const double MapPageStep = 3 * MapKey + 2 * MapGap + 22; // from one page to the next
    private const int MapMaxPages = 3; // more would shrink the whole map; the rest is only counted

    private static double MapWidthOf(int pages) => MapCardW + (Math.Min(pages, MapMaxPages) - 1) * MapPageStep;

    /// <summary>Top left corner of a key on its Space's card. Slots count on through the pages.</summary>
    private static Point MapKeyAt(int slot) =>
        new(MapPad + slot / StreamControllerKeysPerPage * MapPageStep + slot % 3 * (MapKey + MapGap), MapHead + slot % StreamControllerKeysPerPage / 3 * (MapKey + MapGap));

    private Border? _v2MapCard;
    private Grid? _v2MapHost;
    private Canvas? _v2MapCanvas;
    private bool _v2MapQueued;
    private readonly Dictionary<string, (string Hash, BitmapSource? Image)> _v2MapThumbs = new();

    private Border BuildV2MapCard()
    {
        _v2MapCanvas = new Canvas();
        _v2MapHost = new Grid();
        _v2MapHost.Children.Add(new Viewbox { Child = _v2MapCanvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(18) });
        _v2MapCard = NewBlueprintCard(_v2MapHost);
        _v2MapCard.Visibility = Visibility.Collapsed;
        _v2MapCard.MouseLeftButtonUp += (_, e) => { e.Handled = true; OnV2SheetBackgroundClick(); };
        return _v2MapCard;
    }

    private void SetV2MapView(bool map)
    {
        if (_v2MapView == map) return;
        _v2MapView = map;
        if (_v2ViewSwitch != null) _v2ViewSwitch.SelectedIndex = map ? 1 : 0;
        CloseV2Catalog();
        if (_v2SheetCard != null) _v2SheetCard.Visibility = map ? Visibility.Collapsed : Visibility.Visible;
        if (_v2MapCard != null) _v2MapCard.Visibility = map ? Visibility.Visible : Visibility.Collapsed;
        if (map) RebuildV2Map();
        else _v2MapCanvas?.Children.Clear();
    }

    /// <summary>Rebuild once after a burst of changes; does nothing while the sheet is shown.</summary>
    private void QueueV2MapRefresh()
    {
        if (!_v2MapView || _v2MapQueued) return;
        _v2MapQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _v2MapQueued = false;
            if (_v2MapView) RebuildV2Map();
        });
    }

    /// <summary>Every gesture on a control that opens a Space ("" = Home).</summary>
    private static IEnumerable<string> V2SpacesOpenedBy(ButtonConfig b)
    {
        if (b.Action == "open_folder") yield return b.FolderName ?? "";
        if (b.DoublePressAction == "open_folder") yield return string.IsNullOrEmpty(b.DoublePressFolderName) ? b.FolderName ?? "" : b.DoublePressFolderName;
        if (b.HoldAction == "open_folder") yield return string.IsNullOrEmpty(b.HoldFolderName) ? b.FolderName ?? "" : b.HoldFolderName;
    }

    private void RebuildV2Map()
    {
        if (_v2MapCanvas == null || _config == null) return;
        var canvas = _v2MapCanvas;
        canvas.Children.Clear();
        var n3 = _config.N3;

        // Home sits on the left, over the side buttons and knobs; the Spaces it opens follow in columns to its right.
        int count = n3.Folders.Count;
        var pagesOf = new Dictionary<string, int> { [""] = Math.Max(1, n3.PageCount) };
        foreach (var f in n3.Folders) pagesOf[f.Name] = Math.Max(1, f.PageCount);
        double controlsY = MapCardH + 24; // side buttons and knobs reach every Space, so they get their own card under Home
        static Point ControlOffset(int i) => new(MapPad + MapKey / 2 + i % 3 * (MapKey + MapGap), 28 + 20 + i / 3 * 44);

        // Everything that opens a Space, and where it sits on its card
        var openers = new List<(string From, Point? Key, double Y, string To)>();
        // Keys in one row leave the card a few pixels apart so their wires stay separate
        static double Spread(double x) => (x - MapCardW / 2) / (MapKey + MapGap) * 7;
        foreach (var (space, buttons, backKey) in n3.Folders.Select(f => (f.Name, f.Buttons, f.BackKeyEnabled)).Prepend(("", n3.Buttons, false)))
        {
            int limit = pagesOf[space] * StreamControllerKeysPerPage;
            foreach (var b in buttons.OrderBy(b => b.Idx))
            {
                int key = b.Idx - StreamControllerDisplayKeyBase;
                if (key < 0 || key >= limit) continue;
                if (backKey && key == StreamControllerKeysPerPage - 1) continue; // the Back key pushed it off the first page
                int slot = key + (backKey && key < StreamControllerKeysPerPage ? 1 : 0);
                foreach (var to in V2SpacesOpenedBy(b).Distinct())
                {
                    if (slot >= StreamControllerKeysPerPage * MapMaxPages) openers.Add((space, null, MapHead - 10, to)); // on a page that isn't drawn
                    else
                    {
                        var center = MapKeyAt(slot) + new Vector(MapKey / 2, MapKey / 2);
                        openers.Add((space, center, center.Y + Spread(center.X), to));
                    }
                }
            }
        }
        for (int i = 0; i < 6; i++)
        {
            var b = n3.Buttons.FirstOrDefault(x => x.Idx == StreamControllerSideButtonBase + i);
            if (b == null) continue;
            var center = ControlOffset(i) + new Vector(0, controlsY);
            foreach (var to in V2SpacesOpenedBy(b).Distinct()) openers.Add(("", center, center.Y + Spread(center.X), to));
        }
        openers.RemoveAll(o => o.To.Length == 0 || o.To == o.From || !pagesOf.ContainsKey(o.To));
        // A knob that flips through the Spaces reaches all of them.
        bool knobReachesAll = Enumerable.Range(0, 3).Any(i => n3.Knobs.Any(k => k.Idx == i && k.Target == "sc_space_cycle"));

        var map = new Services.SpaceMapLayout(n3.Folders.Select(f => (f.Name, new Size(MapWidthOf(pagesOf[f.Name]), MapCardH))).DistinctBy(f => f.Name).ToList(),
            new Size(MapWidthOf(pagesOf[""]), controlsY + 118), openers.Select(o => new Services.SpaceMapLayout.Link(o.From, o.To, o.Y)).ToList());
        var (at, reached) = (map.At, map.Reached);
        canvas.Width = count == 0 ? MapWidthOf(pagesOf[""]) + 420 : map.Width;
        canvas.Height = map.Height;
        var controls = at[""] + new Vector(0, controlsY);
        Point ControlSpot(int i) => controls + (Vector)ControlOffset(i);

        foreach (var wire in map.Wires) AddV2MapWire(canvas, wire.Points, V2SpaceColor(wire.Link.To));

        canvas.Children.Add(BuildV2MapSpace("", at[""], pagesOf[""], n3.DisplayKeys, n3.Buttons, back: false, reachable: true));
        foreach (var f in n3.Folders)
            canvas.Children.Add(BuildV2MapSpace(f.Name, at[f.Name], pagesOf[f.Name], f.DisplayKeys, f.Buttons, f.BackKeyEnabled, reached.Contains(f.Name) || knobReachesAll));
        AddV2MapControls(canvas, controls, ControlSpot);

        if (count == 0)
        {
            var hint = UiKit.MutedText("Spaces you create show up here, wired to the keys that open them.", 14);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Width = 300;
            At(hint, MapWidthOf(pagesOf[""]) + 60, map.Height / 2 - 24);
            canvas.Children.Add(hint);
        }

        // The color of a key's dot says which Space it opens, also for a second way into one that has its wire elsewhere
        foreach (var group in openers.Where(o => o.Key != null).GroupBy(o => (o.From, o.Key)))
        {
            int n = 0;
            foreach (var o in group)
                AddV2MapDot(canvas, at[o.From] + (Vector)o.Key!.Value + new Vector(19 - 13 * n++, -19), 12, V2SpaceColor(o.To));
        }
    }

    private static void AddV2MapDot(Canvas canvas, Point p, double d, Color color)
    {
        var dot = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(color), Stroke = new SolidColorBrush(Color.FromRgb(0x08, 0x0F, 0x18)), StrokeThickness = 2, IsHitTestVisible = false };
        At(dot, p.X - d / 2, p.Y - d / 2);
        Panel.SetZIndex(dot, 1);
        canvas.Children.Add(dot);
    }

    /// <summary>Straight pieces with round corners.</summary>
    private static void AddV2MapWire(Canvas canvas, IReadOnlyList<Point> points, Color color)
    {
        var figure = new PathFigure { StartPoint = points[0] };
        for (int i = 1; i < points.Count - 1; i++)
        {
            Vector back = points[i - 1] - points[i], on = points[i + 1] - points[i];
            if (back.Length < 0.1 || on.Length < 0.1) continue;
            double r = Math.Min(12, Math.Min(back.Length, on.Length) / 2);
            back.Normalize();
            on.Normalize();
            figure.Segments.Add(new LineSegment(points[i] + back * r, true));
            figure.Segments.Add(new QuadraticBezierSegment(points[i], points[i] + on * r, true));
        }
        figure.Segments.Add(new LineSegment(points[^1], true));
        canvas.Children.Add(new Path
        {
            Data = new PathGeometry { Figures = { figure } }, Stroke = new SolidColorBrush(color), StrokeThickness = 2.2, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = color, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.55 },
        });
        AddV2MapDot(canvas, points[0], 9, color);
        AddV2MapDot(canvas, points[^1], 12, color);
    }

    private FrameworkElement BuildV2MapSpace(string space, Point at, int pages, List<StreamControllerDisplayKeyConfig> keys, List<ButtonConfig> buttons, bool back, bool reachable)
    {
        bool current = (_scActiveFolder ?? "") == space;
        var color = V2SpaceColor(space);
        var body = new Canvas();

        var head = new DockPanel { Width = MapCardW - 2 * MapPad + 8, Height = 28, LastChildFill = true, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Show it on the device" };
        var icon = new MaterialIcon { Kind = V2SpaceIcon(space), Width = 17, Height = 17, Foreground = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(icon);
        string note = !reachable ? "No way in" : pages > MapMaxPages ? $"{pages} pages" : "";
        if (note.Length > 0)
        {
            var tag = new TextBlock { Text = note, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            if (reachable) tag.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            else
            {
                tag.Foreground = new SolidColorBrush(V2SelectColor);
                tag.ToolTip = "Nothing leads here from Home. Pick a key and choose this Space to connect it.";
            }
            DockPanel.SetDock(tag, Dock.Right);
            head.Children.Add(tag);
        }
        var name = new TextBlock
        {
            Text = space.Length == 0 ? "Home" : space, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        head.Children.Add(name);
        head.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            NavigateToFolderInEditor(space);
            SetV2MapView(false);
        };
        At(head, MapPad, 6);
        body.Children.Add(head);

        int shown = Math.Min(pages, MapMaxPages);
        for (int page = 1; page < shown; page++) body.Children.Add(BuildV2MapPageLine(space, page, current && _scCurrentPage == page, color));
        for (int slot = 0; slot < shown * StreamControllerKeysPerPage; slot++)
        {
            bool isBack = back && slot == 0;
            int idx = slot - (back && slot < StreamControllerKeysPerPage ? 1 : 0); // Back only takes a place on the first page
            var cell = BuildV2MapKey(space, slot, isBack,
                isBack ? null : keys.FirstOrDefault(k => k.Idx == idx),
                isBack ? null : buttons.FirstOrDefault(b => b.Idx == StreamControllerDisplayKeyBase + idx), current);
            At(cell, MapKeyAt(slot).X, MapKeyAt(slot).Y);
            body.Children.Add(cell);
        }

        var card = new Border
        {
            Width = MapWidthOf(pages), Height = MapCardH, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(current ? 2 : 1),
            BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, current ? (byte)0xEE : (byte)0x66)),
            Child = body,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        At(card, at.X, at.Y);
        return card;
    }

    /// <summary>"Page 2" above that page's keys, and a thin line between it and the page before. A click shows the page on the device.</summary>
    private FrameworkElement BuildV2MapPageLine(string space, int page, bool current, Color color)
    {
        var part = new Canvas();
        var label = new TextBlock { Text = $"Page {page + 1}", FontSize = 11, Padding = new Thickness(2, 6, 12, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Show this page on the device" };
        if (current) label.Foreground = new SolidColorBrush(color);
        else label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        label.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            NavigateToFolderInEditor(space);
            if (_scCurrentPage != page) NavigateStreamControllerPage(page - _scCurrentPage);
            SetV2MapView(false);
        };
        At(label, 0, 6);
        part.Children.Add(label);
        var line = new Border { Width = 1, Height = 2 * MapKey + MapGap - 12, Background = new SolidColorBrush(ThemeManager.WithAlpha(color, 0x55)) };
        At(line, -11.5, MapHead + 6);
        part.Children.Add(line);
        At(part, MapPad + page * MapPageStep, 0);
        return part;
    }

    /// <param name="slot">Counts on through the pages.</param>
    private Border BuildV2MapKey(string space, int slot, bool isBack, StreamControllerDisplayKeyConfig? key, ButtonConfig? button, bool current)
    {
        int page = slot / StreamControllerKeysPerPage;
        bool selected = current && !isBack && _scCurrentPage == page && _v2SelectionKind == V2SelectionKind.LcdKey
                        && _scSelectedButtonIdx == button?.Idx;
        var image = new Image { Source = V2MapThumb(space, slot, isBack ? App.BuildBackKeyDisplay() : key), Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        image.Clip = new RectangleGeometry(new Rect(0, 0, MapKey - 4, MapKey - 4), 8, 8);
        string does = isBack ? "Back to Home" : V2ActionText(button, V2Gesture.Tap);
        var cell = new Border
        {
            Width = MapKey, Height = MapKey, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), Child = image,
            Background = new SolidColorBrush(Color.FromRgb(0x05, 0x09, 0x0E)), Cursor = isBack ? Cursors.Arrow : Cursors.Hand,
            BorderBrush = selected ? Brushes.White : Brushes.Transparent,
            ToolTip = string.IsNullOrWhiteSpace(key?.Title) || isBack ? does : $"{key.Title.Replace('\n', ' ')}: {does}",
        };
        if (isBack) return cell;
        cell.MouseEnter += (_, _) => { if (!selected) cell.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xAA)); };
        cell.MouseLeave += (_, _) => { if (!selected) cell.BorderBrush = Brushes.Transparent; };
        cell.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseV2Catalog();
            NavigateToFolderInEditor(space);
            if (_scCurrentPage != page) NavigateStreamControllerPage(page - _scCurrentPage);
            OnV2KeyTileClick(slot % StreamControllerKeysPerPage);
            if (_v2OpenPanelTimer?.IsEnabled == true) OpenV2SidePanel();
        };
        return cell;
    }

    /// <summary>Small picture of a key. <paramref name="live"/> redraws clocks and meters instead of reusing their last picture.</summary>
    private BitmapSource? V2MapThumb(string space, int slot, StreamControllerDisplayKeyConfig? key, bool live = true)
    {
        if (key == null) return null;
        string id = $"{space}|{slot}";
        string hash = Newtonsoft.Json.JsonConvert.SerializeObject(key);
        // A key that is on or off only needs a new picture when that changes; the map can show hundreds of them
        if (key.DisplayType == DisplayKeyType.DynamicState && DynamicKeyStateProvider.HasSource(key.DynamicStateSource))
            hash += StreamControllerDisplayRenderer.DynamicStateResolver?.Invoke(key.DynamicStateSource) == true ? "|on" : "|off";
        live &= key.DisplayType is not (DisplayKeyType.Normal or DisplayKeyType.Solid or DisplayKeyType.DynamicState);
        if (!live && _v2MapThumbs.TryGetValue(id, out var cached) && cached.Hash == hash) return cached.Image;
        var image = StreamControllerDisplayRenderer.CreateEditorPreview(key, 120);
        _v2MapThumbs[id] = (hash, image);
        return image;
    }

    private void AddV2MapControls(Canvas canvas, Point at, Func<int, Point> spot)
    {
        var frame = new Border
        {
            Width = MapCardW, Height = 118, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        At(frame, at.X, at.Y);
        canvas.Children.Add(frame);
        var label = UiKit.MutedText("Buttons and knobs", 11.5);
        label.Margin = new Thickness(0);
        At(label, at.X + MapPad, at.Y + 7);
        canvas.Children.Add(label);

        for (int i = 0; i < 6; i++)
        {
            var ctl = _v2HwControls.FirstOrDefault(c => c.ButtonIdx == StreamControllerSideButtonBase + i);
            if (ctl == null) continue;
            var button = _config!.N3.Buttons.FirstOrDefault(b => b.Idx == ctl.ButtonIdx);
            string? target = ctl.EncoderIdx < 0 ? null : GetEffectiveEditorEncoderBinding(ctl.EncoderIdx)?.Target;
            var (kind, color) = ctl.EncoderIdx < 0 ? V2ActionLook(button?.Action, button?.FolderName ?? "") : V2TargetLook(target);
            bool selected = IsV2ControlSelected(ctl);
            var circle = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(selected ? 2 : 1.2), Cursor = Cursors.Hand,
                BorderBrush = selected ? Brushes.White : new SolidColorBrush(BpLine(0x30)), Background = V2CapFill,
                Child = new MaterialIcon { Kind = kind ?? MaterialIconKind.Plus, Width = 18, Height = 18, Foreground = new SolidColorBrush(kind == null ? BpLine(0x66) : color) },
                ToolTip = ctl.EncoderIdx < 0 ? $"{ctl.Name}: {V2ActionText(button, V2Gesture.Tap)}" : $"{ctl.Name}: {V2TargetTitle(target)}",
            };
            circle.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                CloseV2Catalog();
                SelectV2Control(ctl);
            };
            var p = spot(i);
            At(circle, p.X - 18, p.Y - 18);
            canvas.Children.Add(circle);
        }
    }
}
