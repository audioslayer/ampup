using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// The same field and list as <see cref="ListPicker"/>, but any number of rows can be ticked and the list
/// stays open. Used to choose which devices a button cycles through.
/// </summary>
public class CheckListPicker : Border
{
    private readonly TextBlock _label = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly MaterialIcon _chevron = UiKit.Icon(MaterialIconKind.ChevronDown, 16);
    private readonly StackPanel _itemsPanel = new();
    private readonly FlyoutKeys _keys = new();
    private Window? _flyout;
    private bool _isOpen;
    private DateTime _lastClose = DateTime.MinValue;

    private readonly List<(string Display, string Id, bool Checked)> _items = new();

    public event EventHandler? SelectionChanged;

    private Color? _accentOverride;
    /// <summary>Follows ThemeManager.Accent live unless a caller sets an explicit colour.</summary>
    public Color AccentColor { get => _accentOverride ?? ThemeManager.Accent; set => _accentOverride = value; }

    public CheckListPicker()
    {
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(10, 6, 8, 6);
        MinHeight = 32;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_label);
        _chevron.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(_chevron, 1);
        grid.Children.Add(_chevron);
        Child = grid;
        UpdateLabel();
        PaintField(false);

        MouseEnter += (_, _) => PaintField(true);
        MouseLeave += (_, _) => PaintField(_isOpen);
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_isOpen) CloseFlyout();
            // The press that got here already closed the list, by taking the focus away from it
            else if ((DateTime.UtcNow - _lastClose).TotalMilliseconds > 250) OpenFlyout();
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

    public void AddItem(string display, string id, bool isChecked = false)
    {
        _items.Add((display, id, isChecked));
        ItemsChanged();
    }

    public void ClearItems()
    {
        _items.Clear();
        ItemsChanged();
    }

    /// <summary>Returns device IDs of all checked items. Empty list = cycle all.</summary>
    public List<string> GetCheckedIds() => _items.Where(item => item.Checked).Select(item => item.Id).ToList();

    /// <summary>
    /// Sets checked state by matching IDs. Selected devices that are currently
    /// disconnected remain visible as unavailable entries so saving another
    /// setting does not silently remove them from the cycle subset.
    /// </summary>
    public void SetCheckedIds(List<string> ids)
    {
        var idSet = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        var availableIds = new HashSet<string>(
            _items.Select(item => item.Id),
            StringComparer.OrdinalIgnoreCase);

        foreach (var id in idSet)
        {
            if (string.IsNullOrWhiteSpace(id) || availableIds.Contains(id)) continue;
            string suffix = id.Length > 8 ? id[^8..] : id;
            _items.Add(($"Unavailable device (…{suffix})", id, true));
        }

        for (int i = 0; i < _items.Count; i++)
        {
            var (display, id, _) = _items[i];
            _items[i] = (display, id, idSet.Contains(id));
        }
        ItemsChanged();
    }

    private void ToggleItem(int idx)
    {
        var (display, id, ch) = _items[idx];
        _items[idx] = (display, id, !ch);
        ItemsChanged();
        if (_isOpen) _keys.Set(idx);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // OpenFlyout builds the rows, so filling a closed list costs nothing.
    private void ItemsChanged()
    {
        UpdateLabel();
        if (_isOpen) RebuildRows();
    }

    private void UpdateLabel()
    {
        var on = _items.Where(item => item.Checked).ToList();
        _label.Text = on.Count switch { 0 => "All devices", 1 => on[0].Display, _ => $"{on.Count} devices" };
        _label.ToolTip = on.Count > 1 ? string.Join("\n", on.Select(item => item.Display)) : null;
        _label.SetResourceReference(TextBlock.ForegroundProperty, on.Count == 0 ? "TextSecBrush" : "TextPrimaryBrush");
    }

    // ── Flyout window ────────────────────────────────────────────

    private void OpenFlyout()
    {
        if (_itemsPanel.Parent is ScrollViewer old) old.Content = null;
        RebuildRows();
        var scroll = new ScrollViewer { Content = _itemsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var frame = FlyoutKit.Frame(scroll, 6);
        frame.MinWidth = Math.Max(ActualWidth, 160);
        frame.MaxWidth = Math.Max(frame.MinWidth, 460);
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double wanted = Math.Min(frame.DesiredSize.Height, 360);
        var spot = FlyoutKit.Place(this, frame.DesiredSize.Width, wanted, Math.Min(wanted, 120), wanted, gap: 3);
        frame.Width = frame.DesiredSize.Width + (frame.DesiredSize.Height > spot.Height ? 12 : 0);
        frame.Height = spot.Height;

        _flyout = FlyoutKit.CreateWindow(frame, spot.Left, spot.Top);
        _flyout.Deactivated += (_, _) => CloseFlyout();
        _flyout.PreviewKeyDown += (_, e) => _keys.Handle(e, null, CloseFlyout);
        _flyout.Show();
        _isOpen = true;
        _flyout.Activate();
        FlyoutKit.AnimateIn(frame, spot.Up);
        PaintField(true);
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
        for (int i = 0; i < _items.Count; i++)
        {
            int idx = i;
            var (display, id, on) = _items[i];
            var kind = FlyoutKit.DeviceKind(id, display);
            var icon = kind == null ? null : GridPicker.BuildTile(kind, null, null, kind == MaterialIconKind.Microphone ? FlyoutKit.InputColor : FlyoutKit.OutputColor, 24);
            var box = UiKit.Icon(on ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline, 17);
            if (on) box.Foreground = new SolidColorBrush(AccentColor);
            box.Margin = new Thickness(10, 0, 0, 0);
            var row = FlyoutKit.Row(icon, display, null, on, () => ToggleItem(idx), box, AccentColor);
            _itemsPanel.Children.Add(row);
            _keys.Add(row, () => ToggleItem(idx));
        }
        if (_items.Count > 0) return;
        var none = UiKit.MutedText("No devices found.", 12);
        none.Margin = new Thickness(8, 6, 8, 6);
        _itemsPanel.Children.Add(none);
    }
}
