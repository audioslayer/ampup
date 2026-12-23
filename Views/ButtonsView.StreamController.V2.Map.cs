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
/// Map view of the N3 Buttons page: every Space as a small 3x2 card, with a colored wire from
/// each key, side button or knob press to the Space it opens. A Space nothing opens says so.
/// Clicking a key selects it (and shows its Space on the N3), so the command bar can rewire it.
/// </summary>
public partial class ButtonsView
{
    private const double MapKey = 58, MapGap = 6, MapPad = 14, MapHead = 40;
    private const double MapCardW = 3 * MapKey + 2 * MapGap + 2 * MapPad;
    private const double MapCardH = MapHead + 2 * MapKey + MapGap + MapPad;
    private const double MapColGap = 74, MapRowGap = 34;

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

        // Home sits on the left, over the side buttons and knobs; the Spaces fill columns to its right.
        int count = n3.Folders.Count;
        int columns = Math.Max(1, count <= 4 ? 2 : count <= 9 ? 3 : 4);
        int rows = Math.Max(1, (int)Math.Ceiling(count / (double)columns));
        double homeX = 0, spacesX = MapCardW + MapColGap + 30;
        double leftH = MapCardH + 24 + 118;
        double gridH = rows * MapCardH + (rows - 1) * MapRowGap;
        double height = Math.Max(leftH, gridH);
        canvas.Width = count == 0 ? MapCardW + 420 : spacesX + columns * MapCardW + (columns - 1) * MapColGap;
        canvas.Height = height;

        var at = new Dictionary<string, Point> { [""] = new(homeX, (height - leftH) / 2) };
        for (int i = 0; i < count; i++)
            at[n3.Folders[i].Name] = new(spacesX + i % columns * (MapCardW + MapColGap), (height - gridH) / 2 + i / columns * (MapCardH + MapRowGap));

        // Side buttons and knobs reach every Space, so they get their own card under Home.
        var controls = new Point(homeX, at[""].Y + MapCardH + 24);
        Point ControlSpot(int i) => new(controls.X + MapPad + MapKey / 2 + i % 3 * (MapKey + MapGap), controls.Y + 28 + 20 + i / 3 * 44);

        // Collect the wires first: they also tell which Spaces can be reached.
        // Spot = the key itself, Card = the card it sits on.
        var wires = new List<(Point Spot, Rect Card, string To)>();
        Rect CardAt(Point p) => new(p.X, p.Y, MapCardW, MapCardH);
        foreach (var (space, buttons, backKey) in n3.Folders.Select(f => (f.Name, f.Buttons, f.BackKeyEnabled)).Prepend(("", n3.Buttons, false)))
        {
            int limit = (space.Length == 0 ? Math.Max(1, n3.PageCount) : Math.Max(1, n3.Folders.First(f => f.Name == space).PageCount)) * StreamControllerKeysPerPage;
            foreach (var b in buttons)
            {
                int key = b.Idx - StreamControllerDisplayKeyBase;
                if (key < 0 || key >= limit) continue;
                int slot = key + (backKey ? 1 : 0);
                foreach (var to in V2SpacesOpenedBy(b))
                {
                    var spot = slot < StreamControllerKeysPerPage
                        ? new Point(at[space].X + MapPad + MapKey / 2 + slot % 3 * (MapKey + MapGap), at[space].Y + MapHead + MapKey / 2 + slot / 3 * (MapKey + MapGap))
                        : new Point(at[space].X + MapCardW, at[space].Y + 20); // on a later page
                    wires.Add((spot, CardAt(at[space]), to));
                }
            }
        }
        for (int i = 0; i < 6; i++)
        {
            var b = n3.Buttons.FirstOrDefault(x => x.Idx == StreamControllerSideButtonBase + i);
            if (b == null) continue;
            foreach (var to in V2SpacesOpenedBy(b)) wires.Add((ControlSpot(i), new Rect(controls.X, controls.Y, MapCardW, 118), to));
        }
        // A knob that flips through the Spaces reaches all of them.
        bool knobReachesAll = Enumerable.Range(0, 3).Any(i => n3.Knobs.Any(k => k.Idx == i && k.Target == "sc_space_cycle"));
        var reached = wires.Select(w => w.To).ToHashSet();

        // Wires run behind the cards so they never cross key art; a dot on the key shows its wire's color.
        var links = wires.Where(w => w.To.Length > 0 && at.ContainsKey(w.To)).Distinct().ToList();
        foreach (var w in links) AddV2MapWire(canvas, w.Spot, w.Card, CardAt(at[w.To]), V2SpaceColor(w.To));

        canvas.Children.Add(BuildV2MapSpace("", at[""], Math.Max(1, n3.PageCount), n3.DisplayKeys, n3.Buttons, back: false, reachable: true));
        foreach (var f in n3.Folders)
            canvas.Children.Add(BuildV2MapSpace(f.Name, at[f.Name], Math.Max(1, f.PageCount), f.DisplayKeys, f.Buttons, f.BackKeyEnabled, reached.Contains(f.Name) || knobReachesAll));
        AddV2MapControls(canvas, controls, ControlSpot);

        if (count == 0)
        {
            var hint = UiKit.MutedText("Spaces you create show up here, wired to the keys that open them.", 14);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Width = 300;
            At(hint, MapCardW + 60, height / 2 - 24);
            canvas.Children.Add(hint);
        }

        foreach (var group in links.GroupBy(w => w.Spot))
        {
            int n = 0;
            foreach (var w in group)
            {
                if (w.Spot.X >= w.Card.Right) continue; // a later page: the wire leaves from the header
                AddV2MapDot(canvas, new Point(w.Spot.X + 19 - 13 * n++, w.Spot.Y - 19), 12, V2SpaceColor(w.To));
            }
        }
    }

    private static void AddV2MapDot(Canvas canvas, Point p, double d, Color color)
    {
        var dot = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(color), Stroke = new SolidColorBrush(Color.FromRgb(0x08, 0x0F, 0x18)), StrokeThickness = 2, IsHitTestVisible = false };
        At(dot, p.X - d / 2, p.Y - d / 2);
        Panel.SetZIndex(dot, 1);
        canvas.Children.Add(dot);
    }

    private static void AddV2MapWire(Canvas canvas, Point spot, Rect source, Rect target, Color color)
    {
        // Leave on the side facing the target; Spaces in the same column connect on their left.
        bool right = target.Left > source.Right;
        bool enterRight = target.Right < source.Left;
        // Keys in one row leave the card a few pixels apart so their wires stay separate.
        double lane = (spot.X - (source.Left + source.Width / 2)) / (MapKey + MapGap) * 9;
        var from = new Point(right ? source.Right : source.Left, spot.X >= source.Right ? spot.Y : spot.Y + lane);
        var to = new Point(enterRight ? target.Right : target.Left, target.Top + 20);
        double reach = Math.Max(36, Math.Abs(to.X - from.X) * 0.45);
        double bendOut = right ? reach : -reach, bendIn = enterRight ? reach : -reach;
        var figure = new PathFigure { StartPoint = from };
        figure.Segments.Add(new BezierSegment(new Point(from.X + bendOut, from.Y), new Point(to.X + bendIn, to.Y), to, true));
        var brush = new SolidColorBrush(color);
        canvas.Children.Add(new Path
        {
            Data = new PathGeometry { Figures = { figure } }, Stroke = brush, StrokeThickness = 2.4, Opacity = 0.9, IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = color, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.7 },
        });
        AddV2MapDot(canvas, from, 9, color);
        AddV2MapDot(canvas, to, 12, color);
    }

    private FrameworkElement BuildV2MapSpace(string space, Point at, int pages, List<StreamControllerDisplayKeyConfig> keys, List<ButtonConfig> buttons, bool back, bool reachable)
    {
        bool current = (_scActiveFolder ?? "") == space;
        var color = V2SpaceColor(space);
        var body = new Canvas();

        var head = new DockPanel { Width = MapCardW - 2 * MapPad + 8, Height = 28, LastChildFill = true, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Show it on the device" };
        var icon = new MaterialIcon { Kind = V2SpaceIcon(space), Width = 17, Height = 17, Foreground = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(icon);
        string note = !reachable ? "No way in" : pages > 1 ? $"{pages} pages" : "";
        if (note.Length > 0)
        {
            var tag = new TextBlock { Text = note, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            if (reachable) tag.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            else
            {
                tag.Foreground = new SolidColorBrush(V2SelectColor);
                tag.ToolTip = "No key, button or knob opens this Space. Pick a key and choose this Space to connect it.";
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

        for (int slot = 0; slot < StreamControllerKeysPerPage; slot++)
        {
            bool isBack = back && slot == 0;
            int idx = slot - (back ? 1 : 0);
            var cell = BuildV2MapKey(space, slot, isBack,
                isBack ? null : keys.FirstOrDefault(k => k.Idx == idx),
                isBack ? null : buttons.FirstOrDefault(b => b.Idx == StreamControllerDisplayKeyBase + idx), current);
            At(cell, MapPad + slot % 3 * (MapKey + MapGap), MapHead + slot / 3 * (MapKey + MapGap));
            body.Children.Add(cell);
        }

        var card = new Border
        {
            Width = MapCardW, Height = MapCardH, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(current ? 2 : 1),
            BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, current ? (byte)0xEE : (byte)0x66)),
            Child = body,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        At(card, at.X, at.Y);
        return card;
    }

    private Border BuildV2MapKey(string space, int slot, bool isBack, StreamControllerDisplayKeyConfig? key, ButtonConfig? button, bool current)
    {
        bool selected = current && !isBack && _scCurrentPage == 0 && _v2SelectionKind == V2SelectionKind.LcdKey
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
            if (_scCurrentPage != 0) NavigateStreamControllerPage(-_scCurrentPage);
            OnV2KeyTileClick(slot);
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
        live &= key.DisplayType is not (DisplayKeyType.Normal or DisplayKeyType.Solid);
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
