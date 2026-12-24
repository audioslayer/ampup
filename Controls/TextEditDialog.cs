using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Small modal for editing one line of text (e.g. a Quick Wheel item's label), with an optional
/// live preview. Use <see cref="Prompt"/>.
/// </summary>
public sealed class TextEditDialog : DialogFrame
{
    private string? _result;

    /// <summary>
    /// Show the dialog. Returns the trimmed text on Save, or null when cancelled.
    /// <paramref name="preview"/> (optional) draws what the text will look like and is redrawn as the user types.
    /// </summary>
    public static string? Prompt(Window? owner, string title, string subtitle, string initial,
        MaterialIconKind icon = MaterialIconKind.PencilOutline, Func<string, FrameworkElement>? preview = null,
        int maxLength = 60)
    {
        var dlg = new TextEditDialog(title, subtitle, initial, icon, preview, maxLength);
        dlg.SetOwner(owner);
        dlg.ShowDialog();
        return dlg._result;
    }

    private TextEditDialog(string title, string subtitle, string initial, MaterialIconKind icon,
        Func<string, FrameworkElement>? preview, int maxLength) : base(title, subtitle, icon, 440)
    {
        var count = Text("", 11, "TextDimBrush");
        count.Margin = new Thickness(8, 0, 6, 0);
        count.VerticalAlignment = VerticalAlignment.Center;
        var field = FirstField = new DialogField("Type the text", text: initial, maxLength: maxLength, end: count);
        var body = new StackPanel();
        body.Children.Add(field);

        ContentControl? drawing = null;
        if (preview != null)
        {
            drawing = new ContentControl { HorizontalAlignment = HorizontalAlignment.Center, Focusable = false };
            var stage = new Border { Child = drawing, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(12), Margin = new Thickness(0, 10, 0, 0) };
            stage.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            stage.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            body.Children.Add(stage);
        }
        SetBody(body);

        void Refresh()
        {
            count.Text = $"{field.Value.Length} / {maxLength}";
            if (drawing != null) drawing.Content = preview!(field.Value.Trim());
        }
        field.Changed += Refresh;
        Refresh();
        AddButton("Cancel", Cancel);
        AddButton("Save", Accept, MaterialIconKind.Check, DialogButton.Look.Main);
    }

    protected override void Accept()
    {
        _result = FirstField!.Value.Trim();
        Close();
    }

    /// <summary>
    /// Preview of a Quick Wheel center card: the label the way the wheel shows it
    /// (two wrapped lines, ellipsis after that), scaled down.
    /// </summary>
    public static FrameworkElement WheelLabelPreview(string text, MaterialIconKind? icon, Color color)
    {
        var a = ThemeManager.Accent;
        var grid = new Grid { Width = 150, Height = 150 };
        grid.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(Color.FromArgb(0xEB, 0x0C, 0x0C, 0x0C)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x55, a.R, a.G, a.B)),
            StrokeThickness = 1,
        });
        var center = new StackPanel { Width = 118, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (icon is MaterialIconKind k)
            center.Children.Add(new Material.Icons.WPF.MaterialIcon
            {
                Kind = k, Width = 20, Height = 20, Foreground = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6),
            });
        center.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(text) ? "(no name)" : text,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8)),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 30, // two lines, like the wheel
        });
        grid.Children.Add(center);
        return grid;
    }
}
