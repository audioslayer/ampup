using System.Windows;
using System.Windows.Controls;

namespace AmpUp.Controls;

/// <summary>
/// Cards side by side in as many equal columns as fit. Each row is only as tall as its tallest
/// card, so opening one card doesn't stretch the others (a UniformGrid would).
/// </summary>
public sealed class FlowColumns : Panel
{
    public double MinColumnWidth { get; init; } = 360;
    public double MaxColumnWidth { get; init; } = 560;
    public int MaxColumns { get; init; } = int.MaxValue;
    public double Gap { get; init; } = 10;

    private double _column;
    private int _columns = 1;

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? MinColumnWidth * 2 : available.Width;
        _columns = Math.Clamp((int)((width + Gap) / (MinColumnWidth + Gap)), 1, MaxColumns);
        _column = Math.Min(MaxColumnWidth, Math.Max(0, (width - Gap * (_columns - 1)) / _columns));
        foreach (UIElement child in InternalChildren) child.Measure(new Size(_column, double.PositiveInfinity));
        return new Size(width, Place(null));
    }

    protected override Size ArrangeOverride(Size final)
    {
        Place((child, spot) => child.Arrange(spot));
        return final;
    }

    /// <summary>Walks the rows and returns the total height.</summary>
    private double Place(Action<UIElement, Rect>? arrange)
    {
        var shown = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        double y = 0;
        for (int start = 0; start < shown.Count; start += _columns)
        {
            var row = shown.Skip(start).Take(_columns).ToList();
            double height = row.Max(c => c.DesiredSize.Height);
            for (int i = 0; i < row.Count; i++) arrange?.Invoke(row[i], new Rect(i * (_column + Gap), y, _column, height));
            y += height + Gap;
        }
        return Math.Max(0, y - Gap);
    }
}
