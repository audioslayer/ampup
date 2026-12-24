using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AmpUp.Controls;

/// <summary>A slider with one thumb, which shows while the mouse is over it.</summary>
public class StyledSlider : PillSlider
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(StyledSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(nameof(Level), typeof(double), typeof(StyledSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>What is playing right now (0 to 1), drawn inside the filled part like on the Mixer cards.</summary>
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    public string Suffix { get; set; } = "%";
    public bool ShowLabel { get; set; } = true;
    /// <summary>Rounding step for values. 1.0 = integer snap (default), 0.1 = one decimal, 0 = continuous.</summary>
    public double Step { get; set; } = 1.0;
    /// <summary>Format string for the label. Default "F0" (integer). Use "F1" for one decimal.</summary>
    public string LabelFormat { get; set; } = "F0";

    public event EventHandler? ValueChanged;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((StyledSlider)d).ValueChanged?.Invoke(d, EventArgs.Empty);

    private bool _dragging;
    /// <summary>The user is holding the thumb.</summary>
    public bool IsDragging => _dragging;

    // Without a label the bar can sit in the middle of whatever height it was given
    protected override double TrackY => ShowLabel || double.IsNaN(Height) ? base.TrackY : Height / 2;

    private double SnapValue(double v)
    {
        v = Math.Clamp(v, Minimum, Maximum);
        if (Step > 0) v = Math.Round(v / Step) * Step;
        return Math.Clamp(v, Minimum, Maximum);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double x = ValueToX(Value);
        DrawTrack(dc, TrackLeft, x, Level);
        if (IsMouseOver || _dragging || IsKeyboardFocused) DrawThumb(dc, x, halo: true);
        if (!ShowLabel || !HasRoomForLabel) return;
        var text = Label($"{Value.ToString(LabelFormat)}{Suffix}");
        DrawLabel(dc, text, LabelLeft(text, x));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = Step > 0 ? Step : (Maximum - Minimum) / 100.0;
        double big = Math.Max(step, (Maximum - Minimum) / 10.0);
        double? v = e.Key switch
        {
            Key.Right or Key.Up => Value + step,
            Key.Left or Key.Down => Value - step,
            Key.PageUp => Value + big,
            Key.PageDown => Value - big,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (v == null) return;
        Value = SnapValue(v.Value);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragging = true;
        Value = SnapValue(XToValue(e.GetPosition(this).X));
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) Value = SnapValue(XToValue(e.GetPosition(this).X));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false; // e.g. Alt+Tab in the middle of a drag
        base.OnLostMouseCapture(e);
    }
}
