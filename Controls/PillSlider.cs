using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace AmpUp.Controls;

/// <summary>
/// What <see cref="StyledSlider"/> and <see cref="RangeSlider"/> share: the thick rounded bar, the white
/// thumbs, the small value under them and the maths between a value and its place on the bar.
/// </summary>
public abstract class PillSlider : FrameworkElement
{
    protected const double TrackHeight = 8.0;
    protected const double ThumbRadius = 7.0;
    private const double HaloRadius = 11.0;
    private const double TrackMargin = 8.0;
    private const double LabelTop = ThumbRadius + 4;

    private static readonly Brush s_live = Frozen(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)); // as on the Mixer cards

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(PillSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(PillSlider),
            new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentColorProperty =
        DependencyProperty.Register(nameof(AccentColor), typeof(Color), typeof(PillSlider),
            new FrameworkPropertyMetadata(ThemeManager.Accent, FrameworkPropertyMetadataOptions.AffectsRender));

    // Properties rather than lookups while drawing, so a new card theme repaints the slider by itself
    private static readonly DependencyProperty TrackBrushProperty = ThemeBrush("TrackBrush");
    private static readonly DependencyProperty TrackEdgeBrushProperty = ThemeBrush("TrackEdgeBrush");
    private static readonly DependencyProperty LabelBrushProperty = ThemeBrush("LabelBrush");

    private static DependencyProperty ThemeBrush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(PillSlider),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }

    protected PillSlider()
    {
        Cursor = Cursors.Hand;
        Focusable = true;
        SetResourceReference(TrackBrushProperty, "InputBgBrush");
        SetResourceReference(TrackEdgeBrushProperty, "InputBorderBrush");
        SetResourceReference(LabelBrushProperty, "TextSecBrush");
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    // ── Layout ──────────────────────────────────────────────────

    protected double TrackLeft => TrackMargin;
    protected double TrackWidth => Math.Max(0, ActualWidth - 2 * TrackMargin);
    protected virtual double TrackY => 14.0; // fixed: labels go below

    protected double ValueToX(double value)
    {
        double range = Maximum - Minimum;
        return range <= 0 ? TrackLeft : TrackLeft + Math.Clamp((value - Minimum) / range, 0, 1) * TrackWidth;
    }

    protected double XToValue(double x)
    {
        double ratio = TrackWidth <= 0 ? 0 : Math.Clamp((x - TrackLeft) / TrackWidth, 0, 1);
        return Minimum + ratio * (Maximum - Minimum);
    }

    /// <summary>False when the owner made the slider too low for the number under it.</summary>
    protected bool HasRoomForLabel => double.IsNaN(Height) || Height >= 34;

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 120 : availableSize.Width, 38); // track + labels

    // ── Drawing ─────────────────────────────────────────────────

    protected static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>The bar, filled between two places on it, with the live sound (0 to 1) inside the filled part.</summary>
    protected void DrawTrack(DrawingContext dc, double from, double to, double live = 0)
    {
        // Nothing drawn between the bar and the edges would let clicks fall through
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double top = TrackY - TrackHeight / 2;
        void Bar(Brush? fill, Pen? edge, double x, double width, double inset = 0)
        {
            double height = TrackHeight - 2 * inset;
            if (width > 0) dc.DrawRoundedRectangle(fill, edge, new Rect(x, top + inset, width, height), height / 2, height / 2);
        }

        if (!IsEnabled) dc.PushOpacity(0.45);
        // The bar and the card behind it are close in colour: a thin edge keeps the empty part visible
        Bar((Brush?)GetValue(TrackBrushProperty), new Pen((Brush?)GetValue(TrackEdgeBrushProperty), 1), TrackLeft + 0.5, TrackWidth - 1, 0.5);
        Bar(Frozen(AccentColor), null, from, to - from);
        Bar(s_live, null, from, (to - from) * Math.Clamp(live, 0, 1));
        if (!IsEnabled) dc.Pop();
    }

    protected void DrawThumb(DrawingContext dc, double x, bool halo)
    {
        var at = new Point(x, TrackY);
        if (halo) dc.DrawEllipse(Frozen(ThemeManager.WithAlpha(AccentColor, 0x55)), null, at, HaloRadius, HaloRadius);
        if (!IsEnabled) dc.PushOpacity(0.45);
        dc.DrawEllipse(Brushes.White, null, at, ThumbRadius, ThumbRadius);
        if (!IsEnabled) dc.Pop();
    }

    protected FormattedText Label(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        10.5, (Brush?)GetValue(LabelBrushProperty) ?? Brushes.Transparent, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Where a label centred on <paramref name="x"/> starts, kept inside the control.</summary>
    protected double LabelLeft(FormattedText text, double x) => Math.Clamp(x - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width));

    protected void DrawLabel(DrawingContext dc, FormattedText text, double left) => dc.DrawText(text, new Point(left, TrackY + LabelTop));

    // The thumb and its halo depend on these
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); InvalidateVisual(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
}
