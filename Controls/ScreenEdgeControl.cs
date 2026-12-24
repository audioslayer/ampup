using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AmpUp.Core.Models;

namespace AmpUp.Controls;

/// <summary>
/// Front-view monitor visualization with draggable content crop lines, live zone color preview,
/// and device edge indicators. Embedded in Room tab's Screen Sync settings.
/// </summary>
public class ScreenEdgeControl : Canvas
{
    // ── Layout constants ──────────────────────────────────────────────
    private const double ControlPadding = 20;
    private const double DefaultHeight = 200;
    private const double StandHeight = 26;
    private const double HandleWidth = 6;
    private const double HandleLength = 20;
    private const double CropLineThickness = 1.5;
    private const double MinCropPct = 0.0;
    private const double MaxCropPct = 0.5;
    private const double ZoneCellCornerRadius = 2;
    private const double ZoneCellPadding = 1;

    // The picture is of a screen, so it stays dark in every theme
    private static readonly SolidColorBrush s_screenFill = new(Color.FromRgb(0x10, 0x10, 0x12));
    private static readonly SolidColorBrush s_blackBarFill = new(Color.FromArgb(0xC8, 0x06, 0x06, 0x06));
    private static readonly SolidColorBrush s_zoneFallback = new(Color.FromRgb(0x1C, 0x1C, 0x20));
    private static readonly SolidColorBrush s_transparent = Brushes.Transparent;

    static ScreenEdgeControl()
    {
        s_screenFill.Freeze(); s_blackBarFill.Freeze(); s_zoneFallback.Freeze();
    }

    // ── State ─────────────────────────────────────────────────────────
    private ContentBounds _bounds = new();
    private bool _isAutoDetected = true;
    private double _aspect = 16.0 / 9.0;
    private Rect? _highlight;

    // Calculated screen rect (in canvas coordinates)
    private double _screenX, _screenY, _screenW, _screenH;

    // Visual elements
    private readonly Rectangle _outerRect = new();
    private readonly Rectangle _blackBarLeft = new();
    private readonly Rectangle _blackBarRight = new();
    private readonly Rectangle _blackBarTop = new();
    private readonly Rectangle _blackBarBottom = new();
    private readonly Rectangle _contentRect = new();
    private readonly Rectangle _highlightRect = new() { StrokeThickness = 2, RadiusX = 4, RadiusY = 4, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Rectangle _neck = new(), _foot = new() { RadiusX = 3, RadiusY = 3 };
    private readonly List<Rectangle> _zoneCells = new();
    private int _zoneCols, _zoneRows;

    // Crop lines: 0=Left, 1=Right, 2=Top, 3=Bottom
    private readonly Line[] _cropLines = new Line[4];
    private readonly Rectangle[] _cropHandles = new Rectangle[4];
    private int _draggingIndex = -1;

    // ── Events ────────────────────────────────────────────────────────
    public event Action<ContentBounds>? ContentBoundsChanged;

    // ── Constructor ───────────────────────────────────────────────────
    public ScreenEdgeControl()
    {
        Background = s_transparent;
        ClipToBounds = true;
        Height = DefaultHeight;

        BuildVisuals();
        SizeChanged += (_, _) => Rebuild();
    }

    // ── Public API ────────────────────────────────────────────────────

    /// <summary>Width / height of the screen it stands for.</summary>
    public double ScreenAspect
    {
        get => _aspect;
        set
        {
            _aspect = Math.Clamp(value, 0.3, 6);
            Rebuild();
        }
    }

    /// <summary>Light up a part of the screen (0 to 1 in both directions), or null for none.</summary>
    public void Highlight(Rect? part)
    {
        _highlight = part;
        PlaceHighlight();
    }

    /// <summary>Update crop bounds from config.</summary>
    public void SetContentBounds(ContentBounds bounds)
    {
        _bounds = bounds;
        _isAutoDetected = bounds.AutoDetect;
        Rebuild();
    }

    /// <summary>Update live zone colors from DreamSyncController.</summary>
    public void UpdateZoneColors((byte R, byte G, byte B)[,] grid, int cols, int rows)
    {
        if (cols != _zoneCols || rows != _zoneRows)
        {
            _zoneCols = cols;
            _zoneRows = rows;
            RebuildZoneCells();
        }

        int idx = 0;
        for (int r = 0; r < rows && r < grid.GetLength(0); r++)
        {
            for (int c = 0; c < cols && c < grid.GetLength(1); c++)
            {
                if (idx < _zoneCells.Count)
                {
                    var color = grid[r, c];
                    var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
                    brush.Freeze();
                    _zoneCells[idx].Fill = brush;
                }
                idx++;
            }
        }
    }

    /// <summary>Toggle auto-detected appearance (dim lines when auto).</summary>
    public void SetAutoDetected(bool isAuto)
    {
        _isAutoDetected = isAuto;
        UpdateCropLineAppearance();
        UpdateContentBorder();
    }

    // ── Visual construction ───────────────────────────────────────────

    private void BuildVisuals()
    {
        // Outer screen rectangle
        foreach (var part in new[] { _neck, _foot })
        {
            part.SetResourceReference(Shape.FillProperty, "InputBorderBrush");
            part.IsHitTestVisible = false;
            Children.Add(part);
        }
        _outerRect.Fill = s_screenFill;
        _outerRect.SetResourceReference(Shape.StrokeProperty, "InputBorderBrush");
        _outerRect.StrokeThickness = 3;
        _outerRect.RadiusX = 4;
        _outerRect.RadiusY = 4;
        Children.Add(_outerRect);

        // Black bar regions (letterbox/pillarbox)
        foreach (var bar in new[] { _blackBarLeft, _blackBarRight, _blackBarTop, _blackBarBottom })
        {
            bar.Fill = s_blackBarFill;
            bar.IsHitTestVisible = false;
            Children.Add(bar);
        }

        // Content area border
        _contentRect.Fill = s_transparent;
        _contentRect.StrokeThickness = 1.5;
        _contentRect.IsHitTestVisible = false;
        Children.Add(_contentRect);
        _highlightRect.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        _highlightRect.SetResourceReference(Shape.FillProperty, "AccentBg30Brush");
        Children.Add(_highlightRect);

        // Crop lines and handles
        for (int i = 0; i < 4; i++)
        {
            _cropLines[i] = new Line
            {
                StrokeThickness = CropLineThickness,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false
            };
            Children.Add(_cropLines[i]);

            _cropHandles[i] = new Rectangle
            {
                RadiusX = 2,
                RadiusY = 2,
                Cursor = i < 2 ? Cursors.SizeWE : Cursors.SizeNS
            };
            int capturedIndex = i;
            _cropHandles[i].MouseLeftButtonDown += (_, e) => OnHandleMouseDown(capturedIndex, e);
            Children.Add(_cropHandles[i]);
        }

        // Global mouse handlers for drag
        MouseMove += OnCanvasMouseMove;
        MouseLeftButtonUp += OnCanvasMouseUp;
    }

    // ── Layout rebuild ────────────────────────────────────────────────

    private void Rebuild()
    {
        double canvasW = ActualWidth;
        double canvasH = ActualHeight;
        if (canvasW <= 0 || canvasH <= 0) return;

        // Calculate screen rect within padding, keeping the shape of the real one
        double availW = canvasW - ControlPadding * 2;
        double availH = canvasH - ControlPadding * 2 - StandHeight + 8;
        if (availW <= 0 || availH <= 0) return;

        double fitW = availW;
        double fitH = fitW / _aspect;
        if (fitH > availH)
        {
            fitH = availH;
            fitW = fitH * _aspect;
        }

        _screenX = ControlPadding + (availW - fitW) / 2;
        _screenY = ControlPadding + (availH - fitH) / 2;
        _screenW = fitW;
        _screenH = fitH;

        // Position outer rectangle
        SetLeft(_outerRect, _screenX);
        SetTop(_outerRect, _screenY);
        _outerRect.Width = _screenW;
        _outerRect.Height = _screenH;
        PlaceStand();

        // Calculate content area
        double cLeft = _bounds.LeftPct * _screenW;
        double cRight = _bounds.RightPct * _screenW;
        double cTop = _bounds.TopPct * _screenH;
        double cBottom = _bounds.BottomPct * _screenH;

        double contentX = _screenX + cLeft;
        double contentY = _screenY + cTop;
        double contentW = _screenW - cLeft - cRight;
        double contentH = _screenH - cTop - cBottom;

        if (contentW < 2) contentW = 2;
        if (contentH < 2) contentH = 2;

        // Position content rectangle
        SetLeft(_contentRect, contentX);
        SetTop(_contentRect, contentY);
        _contentRect.Width = contentW;
        _contentRect.Height = contentH;

        // Position black bars
        PositionBlackBar(_blackBarLeft, _screenX, _screenY, cLeft, _screenH);
        PositionBlackBar(_blackBarRight, _screenX + _screenW - cRight, _screenY, cRight, _screenH);
        PositionBlackBar(_blackBarTop, _screenX + cLeft, _screenY, contentW, cTop);
        PositionBlackBar(_blackBarBottom, _screenX + cLeft, _screenY + _screenH - cBottom, contentW, cBottom);

        // Position crop lines and handles
        PositionCropLine(0, contentX, _screenY, contentX, _screenY + _screenH, true);           // Left
        PositionCropLine(1, contentX + contentW, _screenY, contentX + contentW, _screenY + _screenH, true); // Right
        PositionCropLine(2, _screenX, contentY, _screenX + _screenW, contentY, false);           // Top
        PositionCropLine(3, _screenX, contentY + contentH, _screenX + _screenW, contentY + contentH, false); // Bottom

        UpdateCropLineAppearance();
        UpdateContentBorder();
        RebuildZoneCells();
        PlaceHighlight();
    }

    private void PlaceStand()
    {
        double middle = _screenX + _screenW / 2, bottom = _screenY + _screenH;
        _neck.Width = 34;
        _neck.Height = StandHeight - 8;
        _foot.Width = Math.Min(130, _screenW * 0.4);
        _foot.Height = 5;
        SetLeft(_neck, middle - _neck.Width / 2);
        SetTop(_neck, bottom);
        SetLeft(_foot, middle - _foot.Width / 2);
        SetTop(_foot, bottom + _neck.Height - 1);
    }

    private void PlaceHighlight()
    {
        _highlightRect.Visibility = _highlight != null && _screenW > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_highlight is not { } part || _screenW <= 0) return;
        SetLeft(_highlightRect, _screenX + part.X * _screenW);
        SetTop(_highlightRect, _screenY + part.Y * _screenH);
        _highlightRect.Width = part.Width * _screenW;
        _highlightRect.Height = part.Height * _screenH;
    }

    private static void PositionBlackBar(Rectangle bar, double x, double y, double w, double h)
    {
        if (w < 0.5 || h < 0.5)
        {
            bar.Visibility = Visibility.Collapsed;
            return;
        }
        bar.Visibility = Visibility.Visible;
        SetLeft(bar, x);
        SetTop(bar, y);
        bar.Width = w;
        bar.Height = h;
    }

    private void PositionCropLine(int idx, double x1, double y1, double x2, double y2, bool isVertical)
    {
        var line = _cropLines[idx];
        line.X1 = x1; line.Y1 = y1;
        line.X2 = x2; line.Y2 = y2;

        var handle = _cropHandles[idx];
        if (isVertical)
        {
            handle.Width = HandleWidth;
            handle.Height = HandleLength;
            SetLeft(handle, x1 - HandleWidth / 2);
            SetTop(handle, (y1 + y2) / 2 - HandleLength / 2);
        }
        else
        {
            handle.Width = HandleLength;
            handle.Height = HandleWidth;
            SetLeft(handle, (x1 + x2) / 2 - HandleLength / 2);
            SetTop(handle, y1 - HandleWidth / 2);
        }
    }

    private void UpdateCropLineAppearance()
    {
        string brush = _isAutoDetected ? "TextDimBrush" : "AccentBrush";
        for (int i = 0; i < 4; i++)
        {
            _cropLines[i].SetResourceReference(Shape.StrokeProperty, brush);
            _cropHandles[i].SetResourceReference(Shape.FillProperty, brush);
        }
    }

    private void UpdateContentBorder()
    {
        _contentRect.SetResourceReference(Shape.StrokeProperty, _isAutoDetected ? "TextDimBrush" : "AccentBrush");
    }

    // ── Zone cells ────────────────────────────────────────────────────

    private void RebuildZoneCells()
    {
        // Remove old zone cells
        foreach (var cell in _zoneCells)
            Children.Remove(cell);
        _zoneCells.Clear();

        if (_zoneCols <= 0 || _zoneRows <= 0) return;
        if (_screenW <= 0 || _screenH <= 0) return;

        // Zone cells fill the FULL screen area (not just content area).
        // The black bar overlays draw on top to visually chop off cropped regions,
        // so the user sees zones being cut off rather than resized.
        double cellW = _screenW / _zoneCols;
        double cellH = _screenH / _zoneRows;

        for (int r = 0; r < _zoneRows; r++)
        {
            for (int c = 0; c < _zoneCols; c++)
            {
                var cell = new Rectangle
                {
                    Width = Math.Max(1, cellW - ZoneCellPadding * 2),
                    Height = Math.Max(1, cellH - ZoneCellPadding * 2),
                    RadiusX = ZoneCellCornerRadius,
                    RadiusY = ZoneCellCornerRadius,
                    Fill = s_zoneFallback,
                    IsHitTestVisible = false,
                    Opacity = 0.7
                };

                SetLeft(cell, _screenX + c * cellW + ZoneCellPadding);
                SetTop(cell, _screenY + r * cellH + ZoneCellPadding);

                // Insert before black bars so bars draw on top and chop the cells
                int insertIdx = Children.IndexOf(_blackBarLeft);
                if (insertIdx >= 0)
                    Children.Insert(insertIdx, cell);
                else
                    Children.Add(cell);

                _zoneCells.Add(cell);
            }
        }
    }

    // ── Drag handling ─────────────────────────────────────────────────

    private void OnHandleMouseDown(int index, MouseButtonEventArgs e)
    {
        _draggingIndex = index;
        _cropHandles[index].CaptureMouse();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingIndex < 0) return;

        var pos = e.GetPosition(this);

        switch (_draggingIndex)
        {
            case 0: // Left
            {
                double pct = (pos.X - _screenX) / _screenW;
                _bounds.LeftPct = Clamp(pct, MinCropPct, MaxCropPct);
                break;
            }
            case 1: // Right
            {
                double pct = (_screenX + _screenW - pos.X) / _screenW;
                _bounds.RightPct = Clamp(pct, MinCropPct, MaxCropPct);
                break;
            }
            case 2: // Top
            {
                double pct = (pos.Y - _screenY) / _screenH;
                _bounds.TopPct = Clamp(pct, MinCropPct, MaxCropPct);
                break;
            }
            case 3: // Bottom
            {
                double pct = (_screenY + _screenH - pos.Y) / _screenH;
                _bounds.BottomPct = Clamp(pct, MinCropPct, MaxCropPct);
                break;
            }
        }

        // User dragged manually — disable auto-detect
        _bounds.AutoDetect = false;
        _isAutoDetected = false;

        Rebuild();
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingIndex < 0) return;

        _cropHandles[_draggingIndex].ReleaseMouseCapture();
        _draggingIndex = -1;

        // Fire event with a copy of bounds
        ContentBoundsChanged?.Invoke(new ContentBounds
        {
            LeftPct = _bounds.LeftPct,
            RightPct = _bounds.RightPct,
            TopPct = _bounds.TopPct,
            BottomPct = _bounds.BottomPct,
            AutoDetect = _bounds.AutoDetect
        });
    }

    // ── Utility ───────────────────────────────────────────────────────

    private static double Clamp(double value, double min, double max)
        => value < min ? min : value > max ? max : value;
}
