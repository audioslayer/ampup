using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Core.Models;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Finds out how many separate colors a light can show: it lights one section at a time, or all in
/// different colors, and the user picks the number that works. Govee doesn't tell the number.
/// </summary>
public sealed class TestSectionsDialog : DialogFrame
{
    private static readonly Color[] Stripes = { Color.FromRgb(255, 0, 0), Color.FromRgb(0, 255, 0), Color.FromRgb(0, 0, 255) };
    private const int MaxSections = 60;

    private readonly GoveeDeviceConfig _light;
    private readonly Action<DreamSyncController.TestColor> _show;
    private readonly bool _paired;
    private readonly int _usual;
    private readonly StackPanel _picture = new() { Margin = new Thickness(0, 12, 0, 6) };
    private readonly SegmentedControl _mode = new() { SizeToText = true, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _hint = Text("", 12.5, "TextPrimaryBrush");
    private readonly TextBlock _position = Text("", 12, "TextSecBrush");
    private readonly TextBlock _countText = Text("", 15, "TextPrimaryBrush", semibold: true);
    private readonly StackPanel _walk = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private int _count, _at;

    private bool OneByOne => _mode.SelectedIndex != 1;

    public TestSectionsDialog(Window? owner, GoveeDeviceConfig light, string name, Action<DreamSyncController.TestColor> show)
        : base("Test sections", name, MaterialIconKind.LedStripVariant, 560)
    {
        SetOwner(owner);
        _light = light;
        _show = show;
        _paired = AmbienceSync.IsPairedDevice(light.Sku);
        _usual = AmbienceSync.GetUsualSegmentCount(light);
        _count = AmbienceSync.GetSegmentCount(light);

        AddHeaderItem(UiKit.HelpTip("A section is a part of the light that can have its own color. More sections give more colors at once, "
            + "but only as many as the light really has.\n\nIf you pick too many, some do nothing or share a spot.", "Sections"));
        _mode.AccentColor = ThemeManager.Accent;
        _mode.AddSegment("One by one");
        _mode.AddSegment("All colors");
        _mode.SelectedIndex = 0;
        _mode.SelectionChanged += (_, _) => Refresh();

        _walk.Children.Add(UiKit.IconButton(MaterialIconKind.ChevronLeft, "Previous section", _ => Walk(-1)));
        _position.TextAlignment = TextAlignment.Center;
        _position.Width = 120;
        _position.VerticalAlignment = VerticalAlignment.Center;
        _walk.Children.Add(_position);
        _walk.Children.Add(UiKit.IconButton(MaterialIconKind.ChevronRight, "Next section", _ => Walk(1)));

        var count = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var label = Text("Sections", 12, "TextSecBrush");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 8, 0);
        _countText.Width = 34;
        _countText.TextAlignment = TextAlignment.Center;
        _countText.VerticalAlignment = VerticalAlignment.Center;
        count.Children.Add(label);
        count.Children.Add(UiKit.IconButton(MaterialIconKind.Minus, "Fewer", _ => SetCount(_count - Step)));
        count.Children.Add(_countText);
        count.Children.Add(UiKit.IconButton(MaterialIconKind.Plus, "More", _ => SetCount(_count + Step)));

        var controls = new DockPanel { Margin = new Thickness(0, 6, 0, 0), MinHeight = 34 };
        DockPanel.SetDock(count, Dock.Right);
        controls.Children.Add(count);
        _walk.HorizontalAlignment = HorizontalAlignment.Left;
        controls.Children.Add(_walk);

        _hint.MinHeight = 54;
        var body = new StackPanel();
        body.Children.Add(_mode);
        body.Children.Add(_picture);
        body.Children.Add(controls);
        _hint.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(_hint);
        SetBody(body);

        SetFooterLeft(UiKit.LinkRow(MaterialIconKind.Restore, $"Back to {_usual}", false, () => SetCount(_usual), "What Amp Up normally uses for this model"));
        AddButton("Cancel", Cancel);
        AddButton("Save", Accept, null, DialogButton.Look.Main);
        Refresh();
    }

    /// <summary>Lights that come as a pair have the same number on both sides.</summary>
    private int Step => _paired ? 2 : 1;

    private void SetCount(int count)
    {
        _count = Math.Clamp(count, _paired ? 2 : 1, MaxSections);
        _at = Math.Min(_at, _count - 1);
        Refresh();
    }

    private void Walk(int by)
    {
        _at = (_at + by + _count) % _count;
        Refresh();
    }

    protected override void Accept()
    {
        _light.Sections = _count == _usual ? 0 : _count;
        CloseWith(true);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (OneByOne && e.Key is (Key.Left or Key.Right))
        {
            Walk(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Each side starts with the first color again, so both are counted the same way.</summary>
    private Color ColorOf(int section)
    {
        if (OneByOne) return section == _at ? Colors.White : Colors.Black;
        int side = _paired ? _count / 2 : _count;
        return Stripes[section % side % Stripes.Length];
    }

    private void Refresh()
    {
        _walk.Visibility = OneByOne ? Visibility.Visible : Visibility.Hidden;
        _position.Text = $"Section {_at + 1} of {_count}";
        _countText.Text = $"{_count}";
        _hint.Text = OneByOne
            ? "Click through the sections and watch the light. Does every click light a new spot? Then try more. "
                + "If nothing lights up, or the same spot stays on, try fewer."
            : "Look for clear red, green and blue parts that repeat. If colors are missing or mixed together, try fewer sections.";

        _picture.Children.Clear();
        int side = _paired ? _count / 2 : _count;
        for (int start = 0; start < _count; start += side)
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 30, Margin = new Thickness(0, 0, 0, 6) };
            for (int i = start; i < start + side; i++)
            {
                int section = i;
                var color = ColorOf(i);
                var cell = new Border
                {
                    CornerRadius = new CornerRadius(4), Margin = new Thickness(1, 0, 1, 0), BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand, ToolTip = $"Section {i + 1}",
                };
                if (color == Colors.Black) cell.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                else cell.Background = new SolidColorBrush(color);
                cell.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
                cell.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    _at = section;
                    _mode.SelectedIndex = 0;
                    Refresh();
                };
                row.Children.Add(cell);
            }
            _picture.Children.Add(row);
        }

        var colors = new (byte R, byte G, byte B)[_count];
        for (int i = 0; i < _count; i++)
        {
            var c = ColorOf(i);
            colors[i] = (c.R, c.G, c.B);
        }
        _show(new DreamSyncController.TestColor(default, _light.Ip) { Sections = colors });
    }
}
