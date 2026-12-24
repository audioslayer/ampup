using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AmpUp.Controls;

/// <summary>The volume of the other apps before, during and after someone talks, drawn to scale.</summary>
public sealed class DuckCurve : FrameworkElement
{
    private const double Before = 600, Talking = 1800, After = 700; // ms, besides the fades

    private string _voice = "";
    private double _lowerBy, _fadeOut, _fadeIn;
    private Color _color;

    public DuckCurve()
    {
        // Drawn with theme brushes, so draw again when they change
        SetResourceReference(BackProperty, "InputBgBrush");
        SetResourceReference(TextProperty, "TextSecBrush");
        ClipToBounds = true;
    }

    private static readonly DependencyProperty BackProperty = DependencyProperty.Register("Back", typeof(Brush), typeof(DuckCurve),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(Brush), typeof(DuckCurve),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public void Show(string voice, double lowerBy, double fadeOut, double fadeIn, Color color)
    {
        (_voice, _lowerBy, _fadeOut, _fadeIn, _color) = (voice, lowerBy, fadeOut, fadeIn, color);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 40) return;
        var text = (Brush)GetValue(TextProperty);
        dc.DrawRoundedRectangle((Brush)GetValue(BackProperty), null, new Rect(0, 0, w, h), 10, 10);

        // Talking lasts at least until the volume is all the way down
        double talk = Math.Max(Talking, _fadeOut + 500), total = Before + talk + _fadeIn + After;
        double X(double ms) => ms / total * w;
        double start = X(Before), stop = X(Before + talk);
        const double top = 30;
        double bottom = h - 8;
        double low = top + (bottom - top) * _lowerBy / 100;

        // While the voice app plays
        dc.DrawRectangle(new SolidColorBrush(ThemeManager.WithAlpha(_color, 0x16)), null, new Rect(start, 0, stop - start, h));
        dc.DrawText(Text(_voice, new SolidColorBrush(_color), Math.Max(20, stop - start - 14)), new Point(start + 8, 6));

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        var points = new[] { new Point(start, top), new Point(start + X(_fadeOut), low), new Point(stop, low), new Point(stop + X(_fadeIn), top), new Point(w, top) };
        using (var c = line.Open())
        {
            c.BeginFigure(new Point(0, top), false, false);
            c.PolyLineTo(points, true, true);
        }
        using (var c = area.Open())
        {
            c.BeginFigure(new Point(0, h), true, true);
            c.LineTo(new Point(0, top), true, false);
            c.PolyLineTo(points, true, true);
            c.LineTo(new Point(w, h), true, false);
        }
        var accent = ThemeManager.Accent;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 10, 10));
        dc.DrawGeometry(new LinearGradientBrush(ThemeManager.WithAlpha(accent, 0x50), ThemeManager.WithAlpha(accent, 0x08), 90), null, area);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 2) { LineJoin = PenLineJoin.Round }, line);
        dc.Pop();

        var level = Text(_lowerBy >= 100 ? "Silent" : $"{100 - (int)_lowerBy}% of the volume", text, Math.Max(20, stop - start - X(_fadeOut) - 12));
        dc.DrawText(level, new Point(start + X(_fadeOut) + 8, low + 3 + level.Height < h ? low + 3 : low - level.Height - 3));
    }

    private FormattedText Text(string text, Brush brush, double width) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
}
