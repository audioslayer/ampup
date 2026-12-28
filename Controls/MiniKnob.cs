using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AmpUp.Controls;

/// <summary>
/// A small knob with an icon on its cap and a ring that shows a level: the half ring of the Turn Up,
/// or the N3's ring, open at the bottom.
/// </summary>
public sealed class MiniKnob : Grid
{
    private const double Size = 64, Radius = 27;

    private static readonly Brush CapFill = Frozen(new LinearGradientBrush(Color.FromRgb(0x45, 0x49, 0x51), Color.FromRgb(0x17, 0x19, 0x1D), 90));
    private static readonly Pen CapEdge = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x5A, 0x5F, 0x6A))), 1));
    private static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 0xDF, 0xE4, 0xEC)));

    private readonly bool _half;
    private readonly Brush _light, _glow;
    private double? _level;

    /// <param name="half">The Turn Up's half ring.</param>
    public MiniKnob(UIElement icon, Color color, bool half)
    {
        _half = half;
        _light = Frozen(new SolidColorBrush(color));
        _glow = Frozen(new SolidColorBrush(ThemeManager.WithAlpha(color, 0x2C)));
        (Width, Height) = (Size, half ? Size - 6 : Size);
        IsHitTestVisible = false;
        Background = Brushes.Transparent;
        // On the middle of the cap; the half ring's box is cut off at the bottom
        Children.Add(new Grid { Width = Size, Height = Size, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, -10), Children = { icon } });
    }

    /// <summary>0 to 1, or null for something without a level.</summary>
    public double? Level
    {
        get => _level;
        set
        {
            double? level = value is { } v ? Math.Clamp(v, 0, 1) : null;
            if (level == _level || level is { } a && _level is { } b && Math.Abs(a - b) < 0.004) return;
            _level = level;
            InvalidateVisual();
        }
    }

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double from = _half ? -90 : -135, sweep = _half ? 180 : 270, thick = _half ? 7 : 4;
        var cap = _half ? PenLineCap.Flat : PenLineCap.Round;
        void Ring(Brush brush, double width, double degrees) =>
            dc.DrawGeometry(null, new Pen(brush, width) { StartLineCap = cap, EndLineCap = cap }, Arc(from, degrees));
        Ring(Track, thick, sweep);
        if (_level is > 0.004)
        {
            Ring(_glow, thick + 6, sweep * _level.Value);
            Ring(_light, thick, sweep * _level.Value);
        }
        dc.DrawEllipse(CapFill, CapEdge, new Point(Size / 2, Size / 2), 20.5, 20.5);
    }

    private static Geometry Arc(double from, double sweep)
    {
        static Point At(double degrees) => new(Size / 2 + Radius * Math.Sin(degrees * Math.PI / 180), Size / 2 - Radius * Math.Cos(degrees * Math.PI / 180));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(At(from), false, false);
            g.ArcTo(At(from + sweep), new Size(Radius, Radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        return Frozen(shape);
    }
}
