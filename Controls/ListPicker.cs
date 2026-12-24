using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// Compact list picker: a field that opens a list of rows under it, or above when there's no room.
/// Long lists get a search box. Speakers and microphones get an icon of their own.
/// API-compatible with FlyoutPicker for easy swap.
/// </summary>
public class ListPicker : Border
{
    private const int SearchFrom = 9; // shorter lists are read faster than searched

    private readonly ContentControl _icon = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _label = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly MaterialIcon _chevron = UiKit.Icon(MaterialIconKind.ChevronDown, 16);
    private readonly StackPanel _itemsPanel = new();
    private readonly FlyoutKeys _keys = new();
    private Window? _flyout;
    private TextBox? _search;

    private int _selectedIndex = -1;
    private readonly List<(string Display, object? Tag, string? Icon, Color? IconColor)> _items = new();
    private bool _isOpen;
    private DateTime _lastClose = DateTime.MinValue;

    public event EventHandler? SelectionChanged;
    public event EventHandler? DropdownOpening;

    public Color AccentColor { get; set; } = ThemeManager.Accent;

    public void RefreshAccent()
    {
        AccentColor = ThemeManager.Accent;
        UpdateLabel();
        if (_isOpen) RebuildRows();
    }

    public ListPicker()
    {
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(10, 6, 8, 6);
        MinHeight = 32;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_icon);
        Grid.SetColumn(_label, 1);
        grid.Children.Add(_label);
        _chevron.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(_chevron, 2);
        grid.Children.Add(_chevron);
        Child = grid;
        UpdateLabel();
        PaintField(false);

        MouseEnter += (_, _) => PaintField(true);
        MouseLeave += (_, _) => PaintField(_isOpen);
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_isOpen) { CloseFlyout(); return; }
            // The press that got here already closed the list, by taking the focus away from it
            if ((DateTime.UtcNow - _lastClose).TotalMilliseconds <= 250) return;
            DropdownOpening?.Invoke(this, EventArgs.Empty);
            OpenFlyout();
        };
    }

    private void PaintField(bool hot)
    {
        if (hot)
        {
            BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(AccentColor, 0xAA));
            Background = new SolidColorBrush(ThemeManager.WithAlpha(AccentColor, 0x14));
            _chevron.Foreground = new SolidColorBrush(AccentColor);
        }
        else
        {
            SetResourceReference(BorderBrushProperty, "InputBorderBrush");
            SetResourceReference(BackgroundProperty, "InputBgBrush");
            _chevron.SetResourceReference(MaterialIcon.ForegroundProperty, "TextDimBrush");
        }
    }

    // ── Item management ─────────────────────────────────────────

    public void AddItem(string display, object? tag = null)
        => AddItem(display, tag, null, null);

    // OpenFlyout builds the rows, so filling a closed list costs nothing.
    public void AddItem(string display, object? tag, string? icon, Color? iconColor)
    {
        _items.Add((display, tag, icon, iconColor));
        if (_isOpen) RebuildRows();
    }

    public void ClearItems()
    {
        _items.Clear();
        _selectedIndex = -1;
        UpdateLabel();
        if (_isOpen) RebuildRows();
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            _selectedIndex = value >= 0 && value < _items.Count ? value : -1;
            UpdateLabel();
            if (_isOpen) RebuildRows();
        }
    }

    public object? SelectedTag => GetTagAt(_selectedIndex);

    public string SelectedDisplay => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex].Display : "";

    public int ItemCount => _items.Count;

    public object? GetTagAt(int index) => index >= 0 && index < _items.Count ? _items[index].Tag : null;

    private FrameworkElement? BuildIcon(int index, double size)
    {
        var (display, tag, icon, color) = _items[index];
        if (!string.IsNullOrEmpty(icon)) return GridPicker.BuildTile(null, icon, null, color ?? AccentColor, size);
        var kind = FlyoutKit.DeviceKind(tag as string, display);
        return kind == null ? null : GridPicker.BuildTile(kind, null, null, kind == MaterialIconKind.Microphone ? FlyoutKit.InputColor : FlyoutKit.OutputColor, size);
    }

    private void UpdateLabel()
    {
        bool any = _selectedIndex >= 0 && _selectedIndex < _items.Count;
        _label.Text = any ? _items[_selectedIndex].Display : "Select\u2026";
        _label.SetResourceReference(TextBlock.ForegroundProperty, any ? "TextPrimaryBrush" : "TextDimBrush");
        _icon.Content = any ? BuildIcon(_selectedIndex, 20) : null;
        _icon.Visibility = _icon.Content != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── Flyout window ────────────────────────────────────────────

    private void OpenFlyout()
    {
        _itemsPanel.Children.Clear();
        if (_itemsPanel.Parent is ScrollViewer old) old.Content = null;
        var scroll = new ScrollViewer { Content = _itemsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        Border frame;
        _search = null;
        if (_items.Count >= SearchFrom)
        {
            var box = FlyoutKit.SearchBox("Search\u2026", out _search);
            _search.TextChanged += (_, _) => { RebuildRows(); scroll.ScrollToTop(); };
            frame = FlyoutKit.Frame(FlyoutKit.SearchLayout(box, scroll));
        }
        else frame = FlyoutKit.Frame(scroll, 6);
        RebuildRows();

        // As wide as the longest name, and at least as wide as the field
        frame.MinWidth = Math.Max(ActualWidth, _search != null ? 280 : 120);
        frame.MaxWidth = Math.Max(frame.MinWidth, 460);
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double wanted = Math.Min(frame.DesiredSize.Height, 360);
        var spot = FlyoutKit.Place(this, frame.DesiredSize.Width, wanted, Math.Min(wanted, 120), wanted, gap: 3);
        // Fixed, so searching doesn't change it. A longer list needs room for the scroll bar
        frame.Width = frame.DesiredSize.Width + (frame.DesiredSize.Height > spot.Height ? 12 : 0);
        frame.Height = spot.Height;

        _flyout = FlyoutKit.CreateWindow(frame, spot.Left, spot.Top);
        _flyout.Deactivated += (_, _) => CloseFlyout();
        _flyout.PreviewKeyDown += (_, e) => _keys.Handle(e, _search, CloseFlyout);
        _flyout.Show();
        _isOpen = true;
        _flyout.Activate();
        _search?.Focus();
        FlyoutKit.AnimateIn(frame, spot.Up);
        PaintField(true);
        if (_selectedIndex >= 0 && _selectedIndex < _itemsPanel.Children.Count)
            ((FrameworkElement)_itemsPanel.Children[_selectedIndex]).BringIntoView();
    }

    private void CloseFlyout()
    {
        if (!_isOpen) return;
        _isOpen = false;
        _lastClose = DateTime.UtcNow;
        _keys.Clear();
        var flyout = _flyout;
        _flyout = null;
        flyout?.Close();
        PaintField(IsMouseOver);
    }

    private void RebuildRows()
    {
        _itemsPanel.Children.Clear();
        _keys.Clear();
        string query = _search?.Text.Trim() ?? "";
        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            if (!_items[i].Display.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            void Pick()
            {
                _selectedIndex = index;
                UpdateLabel();
                CloseFlyout();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            var row = FlyoutKit.Row(BuildIcon(i, 24), _items[i].Display, null, i == _selectedIndex, Pick, color: AccentColor);
            if (i == _selectedIndex) _keys.StartAt(_keys.Count);
            _itemsPanel.Children.Add(row);
            _keys.Add(row, Pick);
        }
        if (query.Length > 0 && _keys.Count > 0) _keys.Set(0);
        if (_itemsPanel.Children.Count > 0) return;
        var none = UiKit.MutedText(query.Length > 0 ? $"Nothing matches \u201C{query}\u201D." : "Nothing to choose from.", 12);
        none.Margin = new Thickness(8, 6, 8, 6);
        _itemsPanel.Children.Add(none);
    }
}
