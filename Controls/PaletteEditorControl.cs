using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Core.Models;

namespace AmpUp.Controls;

/// <summary>
/// Gradient bar + color chips palette editor. Shows the current palette as a smooth gradient
/// with draggable color stop chips below. Click chip to edit color, "+" to add, "x" to remove.
/// Preset palette row at the bottom for one-click palette selection.
/// </summary>
public class PaletteEditorControl : FrameworkElement
{
    // Layout constants
    private const double GradientBarHeight = 24;
    private const double ChipRadius = 8;
    private const double ChipY = GradientBarHeight + 14;
    private const double AddButtonSize = 16;
    private const double PresetRowY = GradientBarHeight + 34;
    private const double PresetSwatchW = 50;
    private const double PresetSwatchH = 20;
    private const double PresetGap = 4;
    private const double PresetLabelH = 12;
    private const double PresetRowH = PresetSwatchH + PresetLabelH + 2;

    // State
    private ColorPalette _palette = new("Custom",
        new ColorStop(0.0, 0x00, 0xE6, 0x76),
        new ColorStop(1.0, 0xFF, 0xFF, 0xFF));
    private int _selectedStop = -1;
    private int _dragStop = -1;
    private double _dragOffsetX;
    private bool _isDragging;
    // Click-vs-drag tracking — color picker only opens on mouseup without movement
    private Point _pressPos;
    private bool _hasDragged;
    private const double DragThreshold = 3.0;

    // Static frozen resources
    private static readonly Brush s_bgBrush;
    private static readonly Pen s_chipBorder;
    private static readonly Pen s_gradientBorder;
    private static readonly Pen s_hoverBorder;
    private static readonly Brush s_addBrush;
    private static readonly Pen s_addPen;
    private static readonly Typeface s_typeface;
    private static readonly Brush s_labelBrush;
    private static readonly Brush s_hoverLabelBrush;
    private static readonly Brush s_activeLabelBrush;
    private static readonly Brush s_presetBorder;

    // Hover tracking for presets
    private int _hoverPresetIdx = -1;

    static PaletteEditorControl()
    {
        var bg = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));
        bg.Freeze();
        s_bgBrush = bg;

        var chipBorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        chipBorderBrush.Freeze();
        s_chipBorder = new Pen(chipBorderBrush, 1.5);
        s_chipBorder.Freeze();

        var gradBorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A));
        gradBorderBrush.Freeze();
        s_gradientBorder = new Pen(gradBorderBrush, 1);
        s_gradientBorder.Freeze();

        var hoverBorderBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        hoverBorderBrush.Freeze();
        s_hoverBorder = new Pen(hoverBorderBrush, 1.2);
        s_hoverBorder.Freeze();

        var addBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
        addBrush.Freeze();
        s_addBrush = addBrush;
        s_addPen = new Pen(addBrush, 1.5);
        s_addPen.Freeze();

        s_typeface = new Typeface("Segoe UI");

        var labelBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        labelBrush.Freeze();
        s_labelBrush = labelBrush;

        var hoverLabelBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xBB, 0xBB));
        hoverLabelBrush.Freeze();
        s_hoverLabelBrush = hoverLabelBrush;

        var activeLabelBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8));
        activeLabelBrush.Freeze();
        s_activeLabelBrush = activeLabelBrush;

        var presetBorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));
        presetBorderBrush.Freeze();
        s_presetBorder = presetBorderBrush;
    }

    /// <summary>Fired whenever stops are added, removed, moved, or recolored.</summary>
    public event Action<ColorPalette>? PaletteChanged;

    /// <summary>Fired when user clicks a stop chip (for external color picker binding).</summary>
    public event Action<int, Color>? StopClicked;

    public PaletteEditorControl()
    {
        Cursor = Cursors.Arrow;
        // Theme-aware drawing: repaint when the accent or card theme changes.
        Action repaint = () => Dispatcher.BeginInvoke(new Action(InvalidateVisual));
        Loaded += (_, _) => { ThemeManager.OnAccentChanged += repaint; ThemeManager.OnCardThemeChanged += repaint; };
        Unloaded += (_, _) => { ThemeManager.OnAccentChanged -= repaint; ThemeManager.OnCardThemeChanged -= repaint; };
        ToolTip = "Click a stop to change its color. Drag to move. Right-click to delete.";
    }

    /// <summary>Get or set the current palette. Setting triggers a redraw.</summary>
    public ColorPalette Palette
    {
        get => _palette;
        set
        {
            _palette = value ?? new ColorPalette("Custom",
                new ColorStop(0.0, 0, 0, 0), new ColorStop(1.0, 255, 255, 255));
            _selectedStop = -1;
            InvalidateVisual();
        }
    }

    /// <summary>Update the color of the currently selected stop (called from external color picker).</summary>
    public void UpdateSelectedStopColor(Color color)
    {
        if (_selectedStop < 0 || _selectedStop >= _palette.Stops.Count) return;
        var stop = _palette.Stops[_selectedStop];
        stop.R = color.R;
        stop.G = color.G;
        stop.B = color.B;
        InvalidateVisual();
        PaletteChanged?.Invoke(_palette);
    }

    /// <summary>Clear the selected stop (deselect). Call after external dialog closes.</summary>
    public void ClearSelection()
    {
        _selectedStop = -1;
        InvalidateVisual();
    }

    /// <summary>Get the sorted stops for palette position calculations.</summary>
    private List<ColorStop> SortedStops => _palette.Stops.OrderBy(s => s.Position).ToList();

    // Reserve right margin for the Add button
    private double BarWidth => Math.Max(10, ActualWidth - AddButtonSize - 12);
    private double StopToX(double position) => position * (BarWidth - 2) + 1;
    private double XToStop(double x) => Math.Clamp((x - 1) / (BarWidth - 2), 0, 1);

    private static Brush Res(string key, Brush fallback)
        => Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private static Pen MakePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 20) return;

        // Resolve theme colours per render (card theme / accent can change at runtime)
        var accent = ThemeManager.Accent;
        var selectedPen = MakePen(new SolidColorBrush(accent), 2);
        var chipPen = MakePen(Res("InputBorderBrush", s_chipBorder.Brush), 1.5);
        var gradientPen = MakePen(Res("CardBorderBrush", s_gradientBorder.Brush), 1);
        var hoverPen = MakePen(Res("TextDimBrush", s_hoverBorder.Brush), 1.2);
        var activeTint = new SolidColorBrush(ThemeManager.WithAlpha(accent, 0x18));
        activeTint.Freeze();
        var labelBrush = Res("TextDimBrush", s_labelBrush);
        var hoverLabelBrush = Res("TextSecBrush", s_hoverLabelBrush);
        var activeLabelBrush = Res("TextPrimaryBrush", s_activeLabelBrush);

        // 1. Gradient bar — reserves space on right for Add button
        var gradBrush = BuildGradientBrush();
        var gradRect = new Rect(0, 0, BarWidth, GradientBarHeight);
        dc.DrawRoundedRectangle(gradBrush, gradientPen, gradRect, 4, 4);

        // 2. Color stop chips
        var sorted = SortedStops;
        for (int i = 0; i < _palette.Stops.Count; i++)
        {
            var stop = _palette.Stops[i];
            double x = StopToX(stop.Position);

            // Chip triangle pointer + circle
            var chipColor = Color.FromRgb(stop.R, stop.G, stop.B);
            var chipBrush = new SolidColorBrush(chipColor);
            chipBrush.Freeze();

            // Draw connecting line from bar to chip
            dc.DrawLine(chipPen, new Point(x, GradientBarHeight), new Point(x, ChipY - ChipRadius));

            // Draw chip circle (selected gets accent border)
            var pen = i == _selectedStop ? selectedPen : chipPen;
            dc.DrawEllipse(chipBrush, pen, new Point(x, ChipY), ChipRadius, ChipRadius);
        }

        // 3. "Add stop" button — filled dark circle with plus, positioned right of the bar
        if (_palette.Stops.Count < 8)
        {
            double addCx = BarWidth + 6 + AddButtonSize / 2;
            double addCy = GradientBarHeight / 2; // align with center of gradient bar
            var addBg = Res("InputBgBrush", s_bgBrush);
            var addBorder = MakePen(Res("InputBorderBrush", s_presetBorder), 1);
            dc.DrawEllipse(addBg, addBorder, new Point(addCx, addCy), AddButtonSize / 2, AddButtonSize / 2);
            // Clean plus sign — thin, centered
            var plusPen = MakePen(Res("TextSecBrush", s_addBrush), 1.5);
            dc.DrawLine(plusPen, new Point(addCx - 3.5, addCy), new Point(addCx + 3.5, addCy));
            dc.DrawLine(plusPen, new Point(addCx, addCy - 3.5), new Point(addCx, addCy + 3.5));
        }

        // 4. Preset palette swatches — wrapping grid with labels
        double px = 0;
        double py = PresetRowY;
        int hoverIdx = _hoverPresetIdx;
        for (int pi = 0; pi < BuiltInPalettes.All.Length; pi++)
        {
            var preset = BuiltInPalettes.All[pi];
            if (px + PresetSwatchW > ActualWidth)
            {
                px = 0;
                py += PresetRowH;
                if (py + PresetSwatchH > ActualHeight) break;
            }

            var presetBrush = BuildPresetBrush(preset);
            var rect = new Rect(px, py, PresetSwatchW, PresetSwatchH);

            bool isActive = string.Equals(_palette.Name, preset.Name, StringComparison.OrdinalIgnoreCase);
            bool isHovered = pi == hoverIdx;

            // Active: accent border; Hovered: lighter border; Default: subtle
            Pen borderPen;
            if (isActive) borderPen = selectedPen;
            else if (isHovered) borderPen = hoverPen;
            else borderPen = gradientPen;

            // Active background tint
            if (isActive)
            {
                var tintRect = new Rect(px - 2, py - 2, PresetSwatchW + 4, PresetRowH + 2);
                dc.DrawRoundedRectangle(activeTint, null, tintRect, 5, 5);
            }

            dc.DrawRoundedRectangle(presetBrush, borderPen, rect, 4, 4);

            // Label below swatch
            var labelText = new FormattedText(
                preset.Name, System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, s_typeface, 8.5,
                isActive ? activeLabelBrush : (isHovered ? hoverLabelBrush : labelBrush),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            labelText.MaxTextWidth = PresetSwatchW;
            labelText.TextAlignment = TextAlignment.Center;
            labelText.MaxLineCount = 1;
            dc.DrawText(labelText, new Point(px, py + PresetSwatchH + 1));

            px += PresetSwatchW + PresetGap;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);

        // Check preset row click (multi-row)
        if (pos.Y >= PresetRowY)
        {
            int hitIdx = HitTestPreset(pos);
            if (hitIdx >= 0 && hitIdx < BuiltInPalettes.All.Length)
            {
                // Clone the preset so edits don't modify the built-in
                var preset = BuiltInPalettes.All[hitIdx];
                _palette = new ColorPalette(preset.Name,
                    preset.Stops.Select(s => new ColorStop(s.Position, s.R, s.G, s.B)).ToArray());
                _selectedStop = -1;
                InvalidateVisual();
                PaletteChanged?.Invoke(_palette);
            }
            return;
        }

        // Check "+" button
        double addCx = BarWidth + 6 + AddButtonSize / 2;
        double addCy = GradientBarHeight / 2;
        double dxAdd = pos.X - addCx;
        double dyAdd = pos.Y - addCy;
        if (dxAdd * dxAdd + dyAdd * dyAdd < AddButtonSize * AddButtonSize && _palette.Stops.Count < 8)
        {
            AddStopAtGap();
            return;
        }

        // Check chip click — select + begin potential drag.
        // Color picker opens on MouseUp only if no drag happened (click-vs-drag disambiguation).
        for (int i = 0; i < _palette.Stops.Count; i++)
        {
            double chipX = StopToX(_palette.Stops[i].Position);
            if (Math.Abs(pos.X - chipX) <= ChipRadius + 2 && Math.Abs(pos.Y - ChipY) <= ChipRadius + 2)
            {
                _selectedStop = i;
                _dragStop = i;
                _isDragging = true;
                _hasDragged = false;
                _pressPos = pos;
                _dragOffsetX = pos.X - chipX;
                CaptureMouse();
                InvalidateVisual();
                return;
            }
        }

        // Click on gradient bar = add stop at that position
        if (pos.Y >= 0 && pos.Y <= GradientBarHeight + 4 && _palette.Stops.Count < 8)
        {
            double t = XToStop(pos.X);
            var (r, g, b) = _palette.Sample((float)t);
            var newStop = new ColorStop(t, (byte)r, (byte)g, (byte)b);
            _palette.Stops.Add(newStop);
            _selectedStop = _palette.Stops.Count - 1;
            InvalidateVisual();
            PaletteChanged?.Invoke(_palette);
            return;
        }

        // Click anywhere else in the chip row (below gradient, above presets) = deselect
        if (_selectedStop >= 0)
        {
            _selectedStop = -1;
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);

        // Handle chip dragging
        if (_isDragging && _dragStop >= 0)
        {
            // Promote to "dragged" once movement exceeds threshold
            if (!_hasDragged &&
                (Math.Abs(pos.X - _pressPos.X) > DragThreshold ||
                 Math.Abs(pos.Y - _pressPos.Y) > DragThreshold))
            {
                _hasDragged = true;
            }

            if (_hasDragged)
            {
                double newPos = XToStop(pos.X - _dragOffsetX);
                _palette.Stops[_dragStop].Position = newPos;
                InvalidateVisual();
                PaletteChanged?.Invoke(_palette);
            }
            return;
        }

        // Handle preset hover
        int newHover = pos.Y >= PresetRowY ? HitTestPreset(pos) : -1;
        if (newHover != _hoverPresetIdx)
        {
            _hoverPresetIdx = newHover;
            Cursor = newHover >= 0 ? Cursors.Hand : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hoverPresetIdx >= 0)
        {
            _hoverPresetIdx = -1;
            InvalidateVisual();
        }
        base.OnMouseLeave(e);
    }

    /// <summary>Hit test which preset index the mouse is over, or -1 if none.</summary>
    private int HitTestPreset(Point pos)
    {
        double px = 0;
        double py = PresetRowY;
        for (int pi = 0; pi < BuiltInPalettes.All.Length; pi++)
        {
            if (px + PresetSwatchW > ActualWidth)
            {
                px = 0;
                py += PresetRowH;
            }
            if (pos.X >= px && pos.X <= px + PresetSwatchW &&
                pos.Y >= py && pos.Y <= py + PresetRowH)
            {
                return pi;
            }
            px += PresetSwatchW + PresetGap;
        }
        return -1;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            bool wasClick = !_hasDragged;
            int clickedStop = _dragStop;

            // Release capture + drag state BEFORE showing modal dialog —
            // otherwise the dialog eats the mouseup and leaves capture stuck.
            _isDragging = false;
            _dragStop = -1;
            _hasDragged = false;
            ReleaseMouseCapture();

            // If this was a click (no drag), open the color picker for the stop
            if (wasClick && clickedStop >= 0 && clickedStop < _palette.Stops.Count)
            {
                var stop = _palette.Stops[clickedStop];
                StopClicked?.Invoke(clickedStop, Color.FromRgb(stop.R, stop.G, stop.B));
            }
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);

        // Right-click on a chip = delete it (if more than 2 stops remain)
        for (int i = 0; i < _palette.Stops.Count; i++)
        {
            double chipX = StopToX(_palette.Stops[i].Position);
            if (Math.Abs(pos.X - chipX) <= ChipRadius + 2 && Math.Abs(pos.Y - ChipY) <= ChipRadius + 2)
            {
                if (_palette.Stops.Count > 2)
                {
                    _palette.Stops.RemoveAt(i);
                    _selectedStop = -1;
                    InvalidateVisual();
                    PaletteChanged?.Invoke(_palette);
                }
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>Add a new stop in the largest gap between existing stops.</summary>
    private void AddStopAtGap()
    {
        var sorted = SortedStops;
        double maxGap = 0;
        int gapIdx = 0;
        for (int i = 0; i < sorted.Count - 1; i++)
        {
            double gap = sorted[i + 1].Position - sorted[i].Position;
            if (gap > maxGap) { maxGap = gap; gapIdx = i; }
        }
        double mid = (sorted[gapIdx].Position + sorted[gapIdx + 1].Position) / 2;
        var (r, g, b) = _palette.Sample((float)mid);
        _palette.Stops.Add(new ColorStop(mid, (byte)r, (byte)g, (byte)b));
        _selectedStop = _palette.Stops.Count - 1;
        InvalidateVisual();
        PaletteChanged?.Invoke(_palette);
    }

    private LinearGradientBrush BuildGradientBrush()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        foreach (var stop in SortedStops)
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(stop.R, stop.G, stop.B), stop.Position));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush BuildPresetBrush(ColorPalette palette)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        foreach (var stop in palette.Stops.OrderBy(s => s.Position))
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(stop.R, stop.G, stop.B), stop.Position));
        brush.Freeze();
        return brush;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // As many rows as it takes to show every preset at this width
        double width = double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width;
        int perRow = Math.Max(1, (int)((width + PresetGap) / (PresetSwatchW + PresetGap)));
        int rows = (BuiltInPalettes.All.Length + perRow - 1) / perRow;
        return new Size(width, PresetRowY + PresetRowH * rows + 4);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        return finalSize;
    }
}
