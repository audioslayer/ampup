using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AmpUp.Controls;

/// <summary>A slider with two thumbs, for the lowest and highest volume.</summary>
public class RangeSlider : PillSlider
{
    public static readonly DependencyProperty LowerValueProperty =
        DependencyProperty.Register(nameof(LowerValue), typeof(double), typeof(RangeSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));
    public static readonly DependencyProperty UpperValueProperty =
        DependencyProperty.Register(nameof(UpperValue), typeof(double), typeof(RangeSlider),
            new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public double LowerValue { get => (double)GetValue(LowerValueProperty); set => SetValue(LowerValueProperty, value); }
    public double UpperValue { get => (double)GetValue(UpperValueProperty); set => SetValue(UpperValueProperty, value); }

    public event EventHandler? LowerValueChanged;
    public event EventHandler? UpperValueChanged;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var slider = (RangeSlider)d;
        if (e.Property == LowerValueProperty)
            slider.LowerValueChanged?.Invoke(slider, EventArgs.Empty);
        else
            slider.UpperValueChanged?.Invoke(slider, EventArgs.Empty);
    }

    private enum DragTarget { None, Lower, Upper }
    private DragTarget _dragging = DragTarget.None;

    protected override void OnRender(DrawingContext dc)
    {
        double lx = ValueToX(LowerValue), ux = ValueToX(UpperValue);
        DrawTrack(dc, lx, ux);
        // Both ends matter, so these thumbs always show
        bool halo = IsMouseOver || IsMouseCaptured;
        DrawThumb(dc, lx, halo);
        DrawThumb(dc, ux, halo);
        if (!HasRoomForLabel) return;

        var lower = Label($"{(int)LowerValue}%");
        var upper = Label($"{(int)UpperValue}%");
        double left = LabelLeft(lower, lx), right = LabelLeft(upper, ux);
        // Thumbs close together: move the numbers apart instead of on top of each other
        double overlap = left + lower.Width + 6 - right;
        if (overlap > 0)
        {
            left = Math.Max(0, left - overlap / 2);
            right = Math.Min(ActualWidth - upper.Width, left + lower.Width + 6);
            left = Math.Max(0, right - lower.Width - 6);
        }
        DrawLabel(dc, lower, left);
        DrawLabel(dc, upper, right);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        double lx = ValueToX(LowerValue);
        double ux = ValueToX(UpperValue);

        double distLower = Math.Abs(pos.X - lx);
        double distUpper = Math.Abs(pos.X - ux);

        if (distLower <= distUpper && distLower < ThumbRadius + 8)
            _dragging = DragTarget.Lower;
        else if (distUpper < ThumbRadius + 8)
            _dragging = DragTarget.Upper;
        else
        {
            double val = XToValue(pos.X);
            if (distLower <= distUpper)
            {
                LowerValue = Math.Min(Math.Round(val), UpperValue);
                _dragging = DragTarget.Lower;
            }
            else
            {
                UpperValue = Math.Max(Math.Round(val), LowerValue);
                _dragging = DragTarget.Upper;
            }
        }

        if (_dragging != DragTarget.None)
            CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging == DragTarget.None) return;

        var pos = e.GetPosition(this);
        double val = Math.Round(XToValue(pos.X));

        if (_dragging == DragTarget.Lower)
            LowerValue = Math.Clamp(val, Minimum, UpperValue);
        else
            UpperValue = Math.Clamp(val, LowerValue, Maximum);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragging = DragTarget.None;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = DragTarget.None;
        base.OnLostMouseCapture(e);
    }
}
