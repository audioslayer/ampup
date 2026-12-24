using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>One choice in a <see cref="CatalogPanel"/>.</summary>
public sealed record CatalogItem(string Value, string Title, string? Description, MaterialIconKind? Kind, Color Color,
    string Category, string? Glyph = null, ImageSource? Image = null);

/// <summary>A category in the left column of a <see cref="CatalogPanel"/>.</summary>
public sealed record CatalogCategory(string Name, MaterialIconKind Kind, Color Color);

/// <summary>
/// Everything that can be picked, laid out to browse: categories down the left, icon tiles
/// with a name and one-line description on the right. The host owns the search box and
/// passes its text to <see cref="Filter"/>. Needs a fixed height; both columns scroll.
/// </summary>
public sealed class CatalogPanel : System.Windows.Controls.Border
{
    private const string All = "All";
    private const double MinTileWidth = 204;

    private readonly TextBlock _title;
    private readonly StackPanel _categoryList = new();
    private readonly StackPanel _results = new() { Margin = new Thickness(4, 0, 10, 8) };
    private readonly ScrollViewer _resultScroll;
    private readonly ScrollViewer _categoryScroll;

    private IReadOnlyList<CatalogItem> _items = Array.Empty<CatalogItem>();
    private IReadOnlyList<CatalogCategory> _categories = Array.Empty<CatalogCategory>();
    private string _selected = "";
    private string _category = All;
    private string _query = "";
    private int _columns = 3;

    public event Action<CatalogItem>? Chosen;
    public event Action? CloseRequested;

    public CatalogPanel()
    {
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(14, 12, 6, 6);
        SetResourceReference(BackgroundProperty, "CardBgBrush");
        SetResourceReference(BorderBrushProperty, "CardBorderBrush");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(184) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        Grid.SetColumnSpan(_title, 2);
        root.Children.Add(_title);

        var close = UiKit.IconButton(MaterialIconKind.Close, "Close", _ => CloseRequested?.Invoke());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(close, 1);
        root.Children.Add(close);

        _categoryScroll = new ScrollViewer { Content = _categoryList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 8, 6), Focusable = false };
        Grid.SetRow(_categoryScroll, 1);
        root.Children.Add(_categoryScroll);

        _resultScroll = new ScrollViewer { Content = _results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Grid.SetRow(_resultScroll, 1);
        Grid.SetColumn(_resultScroll, 1);
        root.Children.Add(_resultScroll);
        _resultScroll.SizeChanged += (_, e) =>
        {
            int columns = Math.Max(1, (int)((e.NewSize.Width - 24) / MinTileWidth));
            if (columns == _columns) return;
            _columns = columns;
            RebuildResults();
        };

        Child = root;
        // A click anywhere in the panel belongs to the panel, not to what's underneath.
        MouseLeftButtonUp += (_, e) => e.Handled = true;
    }

    public void Show(string title, IReadOnlyList<CatalogItem> items, IReadOnlyList<CatalogCategory> categories, string selected)
    {
        _title.Text = title;
        _items = items;
        _categories = categories.Where(c => items.Any(i => i.Category == c.Name)).ToList();
        _selected = selected;
        _category = All;
        _query = "";
        _resultScroll.ScrollToTop();
        _categoryScroll.ScrollToTop();
        RebuildCategories();
        RebuildResults();
    }

    /// <summary>Show only items matching every word of <paramref name="text"/>.</summary>
    public void Filter(string text)
    {
        if (_query == text.Trim()) return;
        _query = text.Trim();
        if (_query.Length > 0 && _category != All)
        {
            _category = All;
            RebuildCategories();
        }
        _resultScroll.ScrollToTop();
        RebuildResults();
    }

    /// <summary>What Enter picks: the first tile while searching, otherwise nothing.</summary>
    public CatalogItem? FirstMatch => _query.Length == 0 ? null : Match(_items, _query).FirstOrDefault();

    /// <summary>Items containing every word of the query; matches in the name or category come first.</summary>
    public static IEnumerable<CatalogItem> Match(IEnumerable<CatalogItem> items, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string text) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
        return items
            .Where(i => Has($"{i.Title} {i.Category} {i.Description} {i.Value}"))
            .OrderBy(i => Has(i.Title) ? 0 : Has($"{i.Title} {i.Category}") ? 1 : 2);
    }

    // ── Left column ───────────────────────────────────────────────

    private void RebuildCategories()
    {
        _categoryList.Children.Clear();
        _categoryList.Children.Add(BuildCategoryRow(new CatalogCategory(All, MaterialIconKind.ViewGridOutline, ThemeManager.Accent), _items.Count));
        foreach (var c in _categories)
            _categoryList.Children.Add(BuildCategoryRow(c, _items.Count(i => i.Category == c.Name)));
    }

    private FrameworkElement BuildCategoryRow(CatalogCategory category, int count)
    {
        bool on = category.Name == _category;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(GridPicker.BuildTile(category.Kind, null, null, category.Color, 22));

        var name = new TextBlock
        {
            Text = category.Name, FontSize = 12.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, on ? "TextPrimaryBrush" : "TextSecBrush");
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        var number = UiKit.MutedText(count.ToString());
        number.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(number, 2);
        row.Children.Add(number);

        var idle = on ? new SolidColorBrush(ThemeManager.WithAlpha(category.Color, 0x26)) : Brushes.Transparent;
        var host = new System.Windows.Controls.Border
        {
            Padding = new Thickness(5, 3, 9, 3), Margin = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(9),
            Background = idle, Cursor = Cursors.Hand, Child = row,
        };
        host.MouseEnter += (_, _) => { if (!on) host.SetResourceReference(BackgroundProperty, "InputBgBrush"); };
        host.MouseLeave += (_, _) => host.Background = idle;
        host.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _category = category.Name;
            _resultScroll.ScrollToTop();
            RebuildCategories();
            RebuildResults();
        };
        return host;
    }

    // ── Tiles ─────────────────────────────────────────────────────

    private void RebuildResults()
    {
        _results.Children.Clear();
        if (_query.Length > 0)
        {
            var matches = Match(_category == All ? _items : _items.Where(i => i.Category == _category), _query).ToList();
            if (matches.Count == 0)
            {
                var none = UiKit.MutedText($"Nothing matches \u201C{_query}\u201D.", 13);
                none.Margin = new Thickness(6, 10, 0, 0);
                _results.Children.Add(none);
            }
            else AddTiles(matches, first: true);
            return;
        }

        foreach (var c in _categories.Where(c => _category == All || _category == c.Name))
        {
            var label = UiKit.SectionHeader(c.Name);
            label.Margin = new Thickness(6, _results.Children.Count == 0 ? 0 : 14, 0, 6);
            _results.Children.Add(label);
            AddTiles(_items.Where(i => i.Category == c.Name), first: false);
        }
    }

    private void AddTiles(IEnumerable<CatalogItem> items, bool first)
    {
        var grid = new UniformGrid { Columns = _columns };
        foreach (var item in items)
        {
            grid.Children.Add(BuildTile(item, item.Value == _selected, first, () => Chosen?.Invoke(item)));
            first = false;
        }
        _results.Children.Add(grid);
    }

    /// <summary>An icon tile with a name and one-line description.</summary>
    /// <param name="on">This is the current choice.</param>
    /// <param name="enterPicks">Outlined, because Enter picks it.</param>
    /// <param name="mark">Icon at the right end: opens a list, or a checkbox.</param>
    internal static FrameworkElement BuildTile(CatalogItem item, bool on, bool enterPicks, Action onClick, MaterialIconKind? mark = null)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = GridPicker.BuildTile(item.Kind, item.Glyph, item.Image, item.Color, 34);
        row.Children.Add(icon);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var name = new TextBlock { Text = item.Title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        if (on) name.Foreground = new SolidColorBrush(item.Color);
        else name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        text.Children.Add(name);
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            var sub = UiKit.MutedText(item.Description, 11);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Add(sub);
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (mark is { } kind)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var end = UiKit.Icon(kind, 16, on ? "AccentBrush" : "TextDimBrush");
            end.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(end, 2);
            row.Children.Add(end);
        }

        var tile = new System.Windows.Controls.Border
        {
            Margin = new Thickness(2), Padding = new Thickness(7, 5, 8, 5), CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = row,
            ToolTip = string.IsNullOrWhiteSpace(item.Description) ? item.Title : $"{item.Title}: {item.Description}",
        };
        ToolTipService.SetInitialShowDelay(tile, 700);

        void Paint(bool hover)
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(item.Color, 0x24));
            else tile.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "InputBgBrush");
            if (on || hover || enterPicks) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(item.Color, on || hover ? (byte)0xCC : (byte)0x66));
            else tile.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "CardBorderBrush");
            icon.Effect = on || hover ? new DropShadowEffect { Color = item.Color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.75 } : null;
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return tile;
    }
}
