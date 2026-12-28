using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// What the selected knob can control, as small knobs under the device, like the effects on the Lights
/// page. Their rings show how loud each choice is right now. Shows the choices of a <see cref="GridPicker"/>, which keeps holding the selection. A choice
/// with a list of its own (a speaker, a smart light…) opens that list in the same place.
/// </summary>
public sealed class TargetGallery : System.Windows.Controls.Border
{
    private const string All = "All";
    private const double MinTileWidth = 204;
    private const int MaxTiles = 60; // a smart home can have hundreds of lights

    private readonly System.Windows.Controls.Border _back;
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly WrapPanel _tabs = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };
    private readonly TextBox _search = new() { FontSize = 12.5, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _placeholder = new() { FontSize = 12.5, Text = "Search apps, devices…", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
    private readonly StackPanel _results = new() { Margin = new Thickness(12, 0, 12, 12) };

    private GridPicker? _picker;
    private string _name = "", _category = All, _shown = "";
    private string? _open; // the choice whose own list is showing
    private int _columns = 4;
    private GridPicker.Choice? _first;

    // The small knobs on screen, to keep their levels up to date
    private readonly List<(GridPicker.Choice Choice, MiniKnob Knob, TextBlock Note)> _knobs = new();
    private readonly System.Windows.Threading.DispatcherTimer _levels = new() { Interval = TimeSpan.FromSeconds(1) };
    private Func<GridPicker.Choice, double?>? _levelOf;
    private bool _half;

    public TargetGallery()
    {
        _levels.Tick += (_, _) => ShowLevels();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _levels.Start();
            else _levels.Stop();
        };
        CornerRadius = new CornerRadius(16);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "CardBgBrush");
        SetResourceReference(BorderBrushProperty, "CardBorderBrush");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _search.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _search.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimaryBrush");
        _placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        _back = UiKit.IconButton(MaterialIconKind.ArrowLeft, "Back to all choices", _ => OpenList(null));
        _back.Margin = new Thickness(0, 0, 8, 0);

        var typing = new Grid();
        typing.Children.Add(_placeholder);
        typing.Children.Add(_search);
        var icon = UiKit.Icon(MaterialIconKind.Magnify, 15);
        icon.Margin = new Thickness(0, 0, 8, 0);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(icon);
        Grid.SetColumn(typing, 1);
        row.Children.Add(typing);
        var box = new System.Windows.Controls.Border { Width = 220, Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0), Child = row, Cursor = Cursors.IBeam };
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
            if (e.Key == Key.Enter && _search.Text.Trim().Length > 0 && _first != null) Pick(_first);
            else if (e.Key == Key.Escape && _search.Text.Length > 0) _search.Text = "";
            else return;
            e.Handled = true;
        };

        var head = new Grid { Margin = new Thickness(16, 12, 12, 8), MinHeight = 32 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (part, column) in new (UIElement, int)[] { (_back, 0), (_title, 1), (_tabs, 2), (box, 3) })
        {
            Grid.SetColumn(part, column);
            head.Children.Add(part);
        }

        var layout = new StackPanel();
        layout.Children.Add(head);
        layout.Children.Add(_results);
        Child = layout;
        MouseLeftButtonUp += (_, e) => e.Handled = true; // missing a tile isn't a click on the background
        SizeChanged += (_, e) =>
        {
            _title.MaxWidth = Math.Max(150, e.NewSize.Width * 0.32);
            int columns = Math.Max(1, (int)((e.NewSize.Width - 26) / MinTileWidth));
            if (columns == _columns) return;
            _columns = columns;
            Refresh();
        };
    }

    /// <summary>Show the choices of a knob. The same knob again only updates what changed.</summary>
    /// <param name="half">Draw them with the Turn Up's half ring instead of the N3's.</param>
    /// <param name="levelOf">How loud or bright a choice is now, 0 to 1; null = it has no level.</param>
    public void Show(GridPicker picker, string name, bool half, Func<GridPicker.Choice, double?> levelOf)
    {
        _name = name;
        _half = half;
        _levelOf = levelOf;
        if (picker != _picker)
        {
            _picker = picker;
            _open = null;
            _search.Text = "";
        }
        Refresh();
    }

    /// <param name="force">Draw again even if nothing changed, for new theme colors.</param>
    public void Refresh(bool force = false)
    {
        if (_picker == null) return;
        string query = _search.Text.Trim();
        var choices = _open != null ? _picker.GetChoices(_open) : _picker.GetChoices();
        var parent = _open == null ? null : _picker.GetChoices().FirstOrDefault(c => c.Opens == _open);
        if (_open != null && parent == null) // switched off in the settings
        {
            _open = null;
            choices = _picker.GetChoices();
        }
        var own = _open == null ? null : _picker.GetList(_open);
        var categories = _open != null ? new List<string>() : choices.Select(c => c.Category).Distinct().ToList();
        if (_category != All && !categories.Contains(_category) && _open == null) _category = All;

        List<GridPicker.Choice> list;
        if (query.Length > 0)
        {
            // Also find a speaker or light by its own name
            var all = _open != null ? choices : choices.Concat(choices.Where(c => c.Opens != null && _picker.GetList(c.Opens) == null).SelectMany(c => _picker.GetChoices(c.Opens!)
                .Where(s => !s.IsCheckbox).Select(s => s with { Description = s.Description ?? c.Title }))).ToList();
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Has(string text) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            list = all.Where(c => Has($"{c.Title} {c.Description} {c.Keywords} {c.Category}")).OrderBy(c => Has(c.Title) ? 0 : 1).ToList();
            if (own?.Typed(query) is { } typed) list.Add(typed);
        }
        else list = _open != null || _category == All ? choices : choices.Where(c => c.Category == _category).ToList();
        _first = list.FirstOrDefault();

        string title = own != null ? own.Title() : parent != null ? $"{parent.Title}: choose {(choices.Any(c => c.IsCheckbox) ? "one or more" : "one")}" : $"What should {_name} control?";
        string now = string.Join("\n", list.Select(c => $"{c.Title}|{c.Description}|{c.Color}|{c.Selected}").Append($"{title}|{_category}|{query}|{_columns}|{_half}|{string.Join(",", categories)}|{own?.HeaderState()}"));
        if (!force && now == _shown)
        {
            ShowLevels();
            return;
        }
        _shown = now;

        _title.Text = title;
        _title.ToolTip = title;
        _back.Visibility = _open != null ? Visibility.Visible : Visibility.Collapsed;
        _tabs.Children.Clear();
        if (_open == null)
            foreach (string category in categories.Prepend(All)) _tabs.Children.Add(BuildTab(category));
        else if (choices.Any(c => c.IsCheckbox))
            _tabs.Children.Add(BuildChip("Done", true, () => OpenList(null), "Back to all choices"));
        _placeholder.Text = own != null ? "Search or type an app name" : "Search apps, devices\u2026";

        _knobs.Clear();
        _results.Children.Clear();
        if (own != null && query.Length == 0 && own.Header() is { } header) _results.Children.Add(header);
        if (list.Count == 0)
        {
            var none = UiKit.MutedText(query.Length > 0 ? $"Nothing matches \u201C{query}\u201D." : "Nothing found. Check that it's connected and turned on.", 13);
            none.Margin = new Thickness(4, 4, 0, 6);
            _results.Children.Add(none);
        }
        else if (query.Length > 0 || _open != null && own == null) AddTiles(list, query.Length > 0);
        else
            foreach (var section in list.GroupBy(c => c.Category))
            {
                var label = UiKit.SectionHeader(section.Key);
                label.Margin = new Thickness(4, _results.Children.Count == 0 ? 0 : 10, 0, 5);
                _results.Children.Add(label);
                if (_open != null)
                {
                    AddTiles(section.ToList(), searching: false);
                    continue;
                }
                var knobs = new FlowColumns { MinColumnWidth = 124, MaxColumnWidth = 165, Gap = 4 };
                foreach (var choice in section) knobs.Children.Add(BuildKnob(choice));
                _results.Children.Add(knobs);
            }
    }

    private FrameworkElement BuildKnob(GridPicker.Choice c)
    {
        var icon = GridPicker.BuildIcon(c.Kind, c.Glyph, c.Image, c.Color, 38);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var knob = new MiniKnob(icon, c.Color, _half) { HorizontalAlignment = HorizontalAlignment.Center };
        var name = new TextBlock { Text = c.Title, FontSize = 12, FontWeight = c.Selected ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var note = UiKit.MutedText("", 11);
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = new StackPanel();
        stack.Children.Add(knob);
        stack.Children.Add(name);
        stack.Children.Add(note);
        var content = new Grid();
        content.Children.Add(stack);
        if (c.Opens != null)
        {
            var more = UiKit.Icon(MaterialIconKind.ChevronRight, 15);
            more.HorizontalAlignment = HorizontalAlignment.Right;
            more.VerticalAlignment = VerticalAlignment.Top;
            content.Children.Add(more);
        }
        var tile = new System.Windows.Controls.Border
        {
            Padding = new Thickness(6, 6, 6, 7), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = content,
            ToolTip = string.IsNullOrWhiteSpace(c.Description) ? c.Title : $"{c.Title}: {c.Description}",
        };
        ToolTipService.SetInitialShowDelay(tile, 700);
        void Paint(bool hover)
        {
            if (c.Selected) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2E));
            else if (hover) tile.SetResourceReference(BackgroundProperty, "InputBgBrush");
            else tile.Background = Brushes.Transparent;
            if (c.Selected) tile.SetResourceReference(BorderBrushProperty, "AccentBrush");
            else if (hover) tile.SetResourceReference(BorderBrushProperty, "InputBorderBrush");
            else tile.BorderBrush = Brushes.Transparent;
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Pick(c);
        };
        _knobs.Add((c, knob, note));
        ShowLevel(_knobs[^1]);
        return tile;
    }

    private void ShowLevels()
    {
        if (Window.GetWindow(this) is not { WindowState: not WindowState.Minimized }) return;
        foreach (var knob in _knobs) ShowLevel(knob);
    }

    private void ShowLevel((GridPicker.Choice Choice, MiniKnob Knob, TextBlock Note) item)
    {
        item.Knob.Level = _levelOf?.Invoke(item.Choice);
        var c = item.Choice;
        // What's chosen inside a choice (a speaker, the apps of a group) says more than its level.
        // Descriptions don't fit here; they're in the tooltip.
        string note = c is { Selected: true, Opens: not null } ? c.Description ?? ""
            : item.Knob.Level is { } level ? $"{level * 100:0}%"
            : c is { Category: "Apps", Opens: null, Tag: not ("active_window" or "any") } ? "Not playing" : "";
        if (item.Note.Text != note) item.Note.Text = note;
    }

    private void AddTiles(List<GridPicker.Choice> choices, bool searching)
    {
        var grid = new UniformGrid { Columns = _columns };
        foreach (var c in choices.Take(MaxTiles))
        {
            var item = new CatalogItem("", c.Title, c.Description, c.Kind, c.Color, c.Category, c.Glyph, c.Image);
            var mark = c.IsCheckbox ? c.Selected ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline
                : c.Opens != null ? MaterialIconKind.ChevronRight : (MaterialIconKind?)null;
            grid.Children.Add(CatalogPanel.BuildTile(item, c.Selected, searching && c == _first, () => Pick(c), mark));
        }
        _results.Children.Add(grid);
        if (choices.Count <= MaxTiles) return;
        var more = UiKit.MutedText($"{choices.Count - MaxTiles} more. Type a name to find one.", 12);
        more.Margin = new Thickness(4, 8, 0, 0);
        _results.Children.Add(more);
    }

    private void Pick(GridPicker.Choice choice)
    {
        if (choice.Opens != null)
        {
            OpenList(choice.Opens);
            return;
        }
        if (!choice.IsCheckbox && !choice.StaysOpen) _open = null;
        choice.Pick!();
        if (_search.Text.Length > 0) _search.Text = "";
        Refresh();
    }

    /// <summary>Show the list behind a choice, or all choices with null.</summary>
    public void OpenList(string? key)
    {
        _open = key;
        _picker?.ForgetLists();
        if (key != null) _picker?.GetList(key)?.Opening();
        _search.Text = "";
        Refresh();
    }

    private FrameworkElement BuildTab(string name) => BuildChip(name, name == _category, () =>
    {
        _category = name;
        if (_search.Text.Length > 0) _search.Text = "";
        Refresh();
    });

    /// <summary>Small round button, tinted when it's the current one.</summary>
    internal static FrameworkElement BuildChip(string name, bool on, Action onClick, string? tooltip = null)
    {
        var text = new TextBlock { Text = name, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
        text.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextSecBrush");
        var chip = new System.Windows.Controls.Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(0, 2, 6, 2), Cursor = Cursors.Hand, Child = text, ToolTip = tooltip };
        if (on) chip.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2E));
        else chip.SetResourceReference(BackgroundProperty, "InputBgBrush");
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return chip;
    }

}
