using System.Windows;
using System.Windows.Controls;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// CheckBox-compatible wrapper around <see cref="AmpUp.Controls.UiKit.Switch"/> for the Settings page:
/// exposes IsChecked + Checked/Unchecked so existing load/save logic keeps working. Renders as a
/// setting row ([label / description] ... [switch]), with an icon in front
/// if it has one, or only the switch when there is no text.
/// </summary>
public class SettingsSwitch : System.Windows.Controls.Border
{
    private bool _on;
    private Action<bool>? _setState;
    private MaterialIconKind? _icon;
    private readonly TextBlock _label = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _desc = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };

    public event RoutedEventHandler? Checked;
    public event RoutedEventHandler? Unchecked;

    public SettingsSwitch()
    {
        _desc.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        Build();
    }

    public string Text { get => _label.Text; set { _label.Text = value; Build(); } }
    public string Description
    {
        get => _desc.Text;
        set { _desc.Text = value; _desc.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; }
    }
    public MaterialIconKind? Icon { get => _icon; set { _icon = value; Build(); } }

    public bool? IsChecked
    {
        get => _on;
        set
        {
            bool v = value == true;
            if (v == _on) return;
            _on = v;
            _setState?.Invoke(v);
            Raise();
        }
    }

    /// <summary>Take over a new accent color.</summary>
    public void Repaint() => Build();

    private void Raise() => (_on ? Checked : Unchecked)?.Invoke(this, new RoutedEventArgs());

    private void Build()
    {
        var sw = AmpUp.Controls.UiKit.Switch(_on, v => { _on = v; Raise(); }, out var set, ToolTip as string);
        _setState = set;
        if (_label.Parent is Panel p1) p1.Children.Remove(_label);
        if (_desc.Parent is Panel p2) p2.Children.Remove(_desc);
        if (string.IsNullOrEmpty(_label.Text))
        {
            Child = sw;
            return;
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (_icon is { } kind)
        {
            var icon = new MaterialIcon { Kind = kind, Width = 18, Height = 18 };
            icon.SetResourceReference(MaterialIcon.ForegroundProperty, "AccentBrush");
            var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9.5), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center, Child = icon };
            tile.SetResourceReference(BackgroundProperty, "AccentBg30Brush");
            tile.SetResourceReference(BorderBrushProperty, "AccentBorder55Brush");
            grid.Children.Add(tile);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        text.Children.Add(_label);
        text.Children.Add(_desc);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(sw, 2);
        grid.Children.Add(sw);
        Child = grid;
    }
}
