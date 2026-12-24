using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// A list of icon tiles to tick, or to pick one from, with section chips and a search. Looks and works
/// like <see cref="TargetGallery"/>, for lists that don't belong to a knob: the Groups page and Smart mix.
/// </summary>
public sealed class TileList : System.Windows.Controls.Border
{
    /// <param name="Tiles">Everything there is, in order. The category of a tile is the section it's in.</param>
    /// <param name="Typed">A tile for text that matches nothing exactly.</param>
    /// <param name="Header">Shown above the tiles while not searching.</param>
    public sealed record Source(Func<string> Title, Func<List<GridPicker.Choice>> Tiles, Func<string, GridPicker.Choice?>? Typed = null,
        Func<FrameworkElement?>? Header = null, string SearchHint = "Search or type an app name", string Close = "Done");

    private const string All = "All";
    private const double MinTileWidth = 204;
    private const int MaxTiles = 60, MaxPerSection = 24; // a smart home can have hundreds of lights

    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly WrapPanel _tabs = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };
    private readonly TextBox _search = new() { FontSize = 12.5, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _placeholder = new() { FontSize = 12.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _results = new() { Margin = new Thickness(12, 0, 12, 12) };

    private Source? _source;
    private string _section = All;
    private int _columns = 4;
    private bool _oldAccent;
    private GridPicker.Choice? _first;

    /// <summary>Done, Cancel or Esc. The owner takes the list away.</summary>
    public event Action? CloseRequested;

    public TileList()
    {
        CornerRadius = new CornerRadius(16);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "CardBgBrush");
        SetResourceReference(BorderBrushProperty, "CardBorderBrush");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _search.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _search.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimaryBrush");
        _placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        var typing = new Grid();
        typing.Children.Add(_placeholder);
        typing.Children.Add(_search);
        var icon = UiKit.Icon(MaterialIconKind.Magnify, 15);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var inside = new DockPanel();
        inside.Children.Add(icon);
        inside.Children.Add(typing);
        var box = new System.Windows.Controls.Border { Width = 220, Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0), Child = inside, Cursor = Cursors.IBeam };
        box.SetResourceReference(BackgroundProperty, "InputBgBrush");
        box.SetResourceReference(BorderBrushProperty, "InputBorderBrush");
        box.MouseLeftButtonUp += (_, _) => _search.Focus();
        _search.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _search.Text.Trim().Length == 0 || _first == null) return;
            e.Handled = true;
            Pick(_first);
        };

        var head = new Grid { Margin = new Thickness(16, 12, 12, 8), MinHeight = 32 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (part, column) in new (UIElement, int)[] { (_title, 0), (_tabs, 1), (box, 2) })
        {
            Grid.SetColumn(part, column);
            head.Children.Add(part);
        }

        var layout = new StackPanel();
        layout.Children.Add(head);
        layout.Children.Add(_results);
        Child = layout;
        MouseLeftButtonUp += (_, e) => e.Handled = true; // not a click on the page, which closes the list
        SizeChanged += (_, e) =>
        {
            _title.MaxWidth = Math.Max(150, e.NewSize.Width * 0.36);
            int columns = Math.Max(1, (int)((e.NewSize.Width - 26) / MinTileWidth));
            if (columns == _columns) return;
            _columns = columns;
            Refresh();
        };

        // The accent is mostly changed in Settings, while this page is hidden.
        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(() =>
        {
            if (IsVisible) Refresh();
            else _oldAccent = true;
        });
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _oldAccent) Refresh();
        };
    }

    public void Show(Source source)
    {
        _source = null;
        _section = All;
        _search.Text = "";
        _placeholder.Text = source.SearchHint;
        _source = source;
        Refresh();
    }

    /// <summary>Esc clears the search first, then closes the list.</summary>
    public void Escape()
    {
        if (_search.Text.Length > 0) _search.Text = "";
        else CloseRequested?.Invoke();
    }

    public void Refresh()
    {
        if (_source == null) return;
        _oldAccent = false;
        string query = _search.Text.Trim();
        var tiles = _source.Tiles();
        var sections = tiles.Select(t => t.Category).Distinct().ToList();
        if (!sections.Contains(_section)) _section = All;

        List<GridPicker.Choice> list;
        if (query.Length > 0)
        {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Has(string text) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            list = tiles.Where(t => Has($"{t.Title} {t.Description} {t.Keywords} {t.Category}")).OrderBy(t => Has(t.Title) ? 0 : 1).ToList();
            if (_source.Typed?.Invoke(query) is { } typed) list.Add(typed);
        }
        else list = _section == All ? tiles : tiles.Where(t => t.Category == _section).ToList();
        _first = list.FirstOrDefault();

        _title.Text = _source.Title();
        _title.ToolTip = _title.Text;
        _tabs.Children.Clear();
        _tabs.Children.Add(TargetGallery.BuildChip(_source.Close, true, () => CloseRequested?.Invoke(), "Close this list (Esc)"));
        if (sections.Count > 1)
            foreach (string section in sections.Prepend(All))
                _tabs.Children.Add(TargetGallery.BuildChip(section, section == _section && query.Length == 0, () =>
                {
                    _section = section;
                    if (_search.Text.Length > 0) _search.Text = "";
                    else Refresh();
                }));

        _results.Children.Clear();
        if (query.Length == 0 && _source.Header?.Invoke() is { } header) _results.Children.Add(header);
        if (list.Count == 0)
        {
            var none = UiKit.MutedText(query.Length > 0 ? $"Nothing matches \u201C{query}\u201D." : "Nothing found.", 13);
            none.Margin = new Thickness(4, 4, 0, 6);
            _results.Children.Add(none);
        }
        else if (query.Length > 0) AddTiles(list, MaxTiles, searching: true);
        else
            foreach (var section in list.GroupBy(t => t.Category))
            {
                var label = UiKit.SectionHeader(section.Key);
                label.Margin = new Thickness(4, _results.Children.Count == 0 ? 0 : 10, 0, 5);
                _results.Children.Add(label);
                AddTiles(section.ToList(), _section == All && sections.Count > 1 ? MaxPerSection : MaxTiles, searching: false);
            }
    }

    private void AddTiles(List<GridPicker.Choice> tiles, int most, bool searching)
    {
        var grid = new UniformGrid { Columns = _columns };
        foreach (var t in tiles.Take(most))
        {
            MaterialIconKind? mark = !t.IsCheckbox ? null : t.Selected ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline;
            grid.Children.Add(CatalogPanel.BuildTile(new CatalogItem("", t.Title, t.Description, t.Kind, t.Color, t.Category, t.Glyph, t.Image),
                t.Selected, searching && t == _first, () => Pick(t), mark));
        }
        _results.Children.Add(grid);
        if (tiles.Count <= most) return;
        var more = UiKit.MutedText($"{tiles.Count - most} more. Type a name to find one.", 12);
        more.Margin = new Thickness(4, 8, 0, 0);
        _results.Children.Add(more);
    }

    private void Pick(GridPicker.Choice tile)
    {
        tile.Pick?.Invoke();
        if (_search.Text.Length > 0) _search.Text = "";
        else Refresh();
    }
}
