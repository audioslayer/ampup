using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AmpUp.Controls
{
    public class CurvePickerControl : Border
    {
        // ── Events ───────────────────────────────────────────────────────
        public event EventHandler? SelectionChanged;

        // ── Public properties ────────────────────────────────────────────
        private Color _accentColor = ThemeManager.Accent;
        public Color AccentColor
        {
            get => _accentColor;
            set
            {
                _accentColor = value;
                UpdateAllVisuals();
            }
        }

        private int _selectedIndex = -1;
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (value < -1 || value >= _cards.Count) return;
                if (_selectedIndex == value) return;
                _selectedIndex = value;
                UpdateAllVisuals();
                // Don't fire event from setter — only from user clicks
            }
        }

        public object? SelectedTag => _selectedIndex >= 0 && _selectedIndex < _cards.Count
            ? _cards[_selectedIndex].Curve
            : null;

        public int SegmentCount => _cards.Count;

        public object? GetTagAt(int index) =>
            index >= 0 && index < _cards.Count ? (object)_cards[index].Curve : null;

        // ── Internals ────────────────────────────────────────────────────
        private readonly Grid _grid;
        private readonly List<CurveCard> _cards = new();

        private class CurveCard
        {
            public Border Container = null!;
            public Canvas CurveCanvas = null!;
            public Polyline CurveLine = null!;
            public Polygon Area = null!;
            public TextBlock Label = null!;
            public ResponseCurve Curve;
            public bool IsHovered;
        }

        // Curve definitions
        private static readonly (ResponseCurve Curve, string Label, string? Tooltip)[] CurveDefs =
        {
            (ResponseCurve.Linear,       "Linear",  "Even all the way: half a turn is half the volume"),
            (ResponseCurve.Logarithmic,  "Log",     "Gets loud quickly, then finer steps near the top"),
            (ResponseCurve.Exponential,  "Exp",     "Finer steps while quiet, then gets loud quickly"),
            (ResponseCurve.Exponential2, "Exp²",    "Like Exp, with even finer steps while quiet"),
        };

        // ── Constructor ──────────────────────────────────────────────────
        public CurvePickerControl()
        {
            Background = Brushes.Transparent;
            BorderThickness = new Thickness(0);
            SnapsToDevicePixels = true;

            _grid = new Grid();
            Child = _grid;

            foreach (var (curve, label, tooltip) in CurveDefs)
                AddCard(curve, label, tooltip);
        }

        // ── Card builder ─────────────────────────────────────────────────
        private void AddCard(ResponseCurve curve, string labelText, string? tooltip = null)
        {
            var info = new CurveCard { Curve = curve };

            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Canvas for curve drawing (60×40 logical)
            var canvas = new Canvas
            {
                Width = 60,
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                SnapsToDevicePixels = true,
                ClipToBounds = true,
            };
            info.CurveCanvas = canvas;

            // Grid dots at 25%, 50%, 75% intersections — 2×2 grid = 4 dots
            double[] dotPositions = { 0.25, 0.75 };
            foreach (var dx in dotPositions)
            {
                foreach (var dy in dotPositions)
                {
                    var dot = new Ellipse
                    {
                        Width = 2,
                        Height = 2,
                        SnapsToDevicePixels = true,
                    };
                    dot.SetResourceReference(Shape.FillProperty, "InputBorderBrush");
                    Canvas.SetLeft(dot, dx * 60 - 1);
                    Canvas.SetTop(dot, (1.0 - dy) * 40 - 1);
                    canvas.Children.Add(dot);
                }
            }

            // Curve polyline
            var polyline = new Polyline
            {
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                SnapsToDevicePixels = true,
            };
            info.CurveLine = polyline;
            DrawCurvePoints(polyline, curve, 60, 40);
            // The part under the curve, shown when it is selected
            info.Area = new Polygon { Points = new PointCollection(polyline.Points) { new Point(57, 37), new Point(3, 37) }, Visibility = Visibility.Collapsed };
            canvas.Children.Add(info.Area);
            canvas.Children.Add(polyline);

            // Label
            var label = new TextBlock
            {
                Text = labelText,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
            };
            info.Label = label;

            // Card layout: canvas on top, label below
            var cardContent = new StackPanel();
            cardContent.Children.Add(canvas);
            cardContent.Children.Add(label);

            // Card border
            var container = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(4, 4, 4, 2),
                Margin = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Child = cardContent,
                SnapsToDevicePixels = true,
                ClipToBounds = true,
            };
            container.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            container.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            info.Container = container;
            if (tooltip != null)
                container.ToolTip = tooltip;

            int index = _cards.Count;
            _cards.Add(info);
            Grid.SetColumn(container, index);
            _grid.Children.Add(container);

            // Mouse handlers
            container.MouseLeftButtonUp += (_, _) =>
            {
                int idx = _cards.IndexOf(info);
                if (idx >= 0 && idx != _selectedIndex)
                {
                    _selectedIndex = idx;
                    UpdateAllVisuals();
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            };

            container.MouseEnter += (_, _) =>
            {
                info.IsHovered = true;
                int idx = _cards.IndexOf(info);
                if (idx != _selectedIndex)
                    ApplyHoverVisual(info);
            };

            container.MouseLeave += (_, _) =>
            {
                info.IsHovered = false;
                int idx = _cards.IndexOf(info);
                if (idx != _selectedIndex)
                    ApplyNormalVisual(info);
            };

            ApplyNormalVisual(info);
        }

        // ── Curve point computation ───────────────────────────────────────
        private static void DrawCurvePoints(Polyline polyline, ResponseCurve curve, double canvasW, double canvasH)
        {
            const int Points = 32;
            const double Pad = 3.0; // inset from edges

            double drawW = canvasW - Pad * 2;
            double drawH = canvasH - Pad * 2;

            var pts = new PointCollection(Points);
            for (int i = 0; i < Points; i++)
            {
                double t = i / (double)(Points - 1); // 0..1

                double y = curve switch
                {
                    ResponseCurve.Linear       => t,
                    ResponseCurve.Logarithmic  => Math.Log10(1.0 + t * 9.0) / Math.Log10(10.0),
                    ResponseCurve.Exponential  => t * t,
                    ResponseCurve.Exponential2 => t * t * t,
                    _                          => t,
                };

                double px = Pad + t * drawW;
                double py = Pad + (1.0 - y) * drawH; // flip Y: bottom=0, top=1

                pts.Add(new Point(px, py));
            }

            polyline.Points = pts;
        }

        // ── Visual state helpers ─────────────────────────────────────────
        private void UpdateAllVisuals()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (i == _selectedIndex)
                    ApplySelectedVisual(_cards[i]);
                else if (_cards[i].IsHovered)
                    ApplyHoverVisual(_cards[i]);
                else
                    ApplyNormalVisual(_cards[i]);
            }
        }

        private void ApplyNormalVisual(CurveCard info)
        {
            info.Container.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            info.Container.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            info.CurveLine.SetResourceReference(Shape.StrokeProperty, "TextDimBrush");
            info.Area.Visibility = Visibility.Collapsed;
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            info.Label.FontWeight = FontWeights.Normal;
        }

        private void ApplyHoverVisual(CurveCard info)
        {
            info.Container.Background = new SolidColorBrush(ThemeManager.WithAlpha(_accentColor, 0x14));
            info.Container.BorderBrush = new SolidColorBrush(
                Color.FromArgb(0x80, _accentColor.R, _accentColor.G, _accentColor.B));
            info.CurveLine.SetResourceReference(Shape.StrokeProperty, "TextSecBrush");
            info.Area.Visibility = Visibility.Collapsed;
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            info.Label.FontWeight = FontWeights.Normal;
        }

        private void ApplySelectedVisual(CurveCard info)
        {
            info.Container.Background = new SolidColorBrush(
                Color.FromArgb(0x22, _accentColor.R, _accentColor.G, _accentColor.B));
            info.Container.BorderBrush = new SolidColorBrush(
                Color.FromArgb(0xA0, _accentColor.R, _accentColor.G, _accentColor.B));
            info.CurveLine.Stroke = new SolidColorBrush(_accentColor);
            info.Area.Fill = new SolidColorBrush(ThemeManager.WithAlpha(_accentColor, 0x33));
            info.Area.Visibility = Visibility.Visible;
            info.Label.Foreground = new SolidColorBrush(_accentColor);
            info.Label.FontWeight = FontWeights.SemiBold;
        }
    }
}
