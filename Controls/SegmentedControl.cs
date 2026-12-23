using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AmpUp.Controls
{
    public class SegmentedControl : Border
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
                UpdateAllSegmentVisuals();
            }
        }

        private int _selectedIndex = -1;
        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (value < -1 || value >= _segments.Count) return;
                if (_selectedIndex == value) return;
                _selectedIndex = value;
                UpdateAllSegmentVisuals();
                // Don't fire event from setter — only from user clicks
            }
        }

        public object? SelectedTag => _selectedIndex >= 0 && _selectedIndex < _segments.Count
            ? _segments[_selectedIndex].Tag
            : null;

        /// <summary>Select a segment as if the user clicked it (raises SelectionChanged).</summary>
        public void SelectAndNotify(int index)
        {
            if (index < 0 || index >= _segments.Count || index == _selectedIndex) return;
            _selectedIndex = index;
            UpdateAllSegmentVisuals();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Give each segment the room its label needs instead of equal widths, with slimmer padding.
        /// For pickers with many options in a narrow panel. Set before adding segments.
        /// </summary>
        public bool SizeToText { get; set; }

        public int SegmentCount => _segments.Count;

        public object? GetTagAt(int index) =>
            index >= 0 && index < _segments.Count ? _segments[index].Tag : null;

        // ── Internals ────────────────────────────────────────────────────
        private readonly Grid _grid;
        private readonly List<SegmentInfo> _segments = new();

        private class SegmentInfo
        {
            public Border Container = null!;
            public TextBlock Label = null!;
            public object? Tag;
            public bool IsHovered;
        }

        // ── Constructor ──────────────────────────────────────────────────
        public SegmentedControl()
        {
            // Outer border styling
            // Soft pill track (matches GridPicker / StyledSlider language)
            SetResourceReference(BackgroundProperty, "InputBgBrush");
            SetResourceReference(BorderBrushProperty, "InputBorderBrush");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(2);
            SnapsToDevicePixels = true;

            _grid = new Grid();
            Child = _grid;
        }

        // ── Public API ───────────────────────────────────────────────────
        public void AddSegment(string display, object? tag = null)
        {
            var info = new SegmentInfo { Tag = tag };

            // Label
            var textBlock = new TextBlock
            {
                Text = display,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };
            info.Label = textBlock;

            // Add column
            double padX = SizeToText ? 6 : 10;
            double weight = 1;
            if (SizeToText)
            {
                textBlock.FontWeight = FontWeights.SemiBold; // the selected look is the widest
                textBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                weight = textBlock.DesiredSize.Width + 2 * padX + 2;
            }
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });

            // Segment border
            var border = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(padX, 5, padX, 5),
                Cursor = Cursors.Hand,
                Child = textBlock,
                SnapsToDevicePixels = true,
            };
            info.Container = border;

            int index = _segments.Count;
            _segments.Add(info);
            Grid.SetColumn(border, index);
            _grid.Children.Add(border);

            // Mouse handlers
            border.MouseLeftButtonUp += (_, _) =>
            {
                int idx = _segments.IndexOf(info);
                if (idx >= 0 && idx != _selectedIndex)
                {
                    _selectedIndex = idx;
                    UpdateAllSegmentVisuals();
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            };

            border.MouseEnter += (_, _) =>
            {
                info.IsHovered = true;
                int idx = _segments.IndexOf(info);
                if (idx != _selectedIndex)
                    ApplyHoverVisual(info);
            };

            border.MouseLeave += (_, _) =>
            {
                info.IsHovered = false;
                int idx = _segments.IndexOf(info);
                if (idx != _selectedIndex)
                    ApplyNormalVisual(info);
            };

            // Apply initial state
            if (_selectedIndex == index)
                ApplySelectedVisual(info);
            else
                ApplyNormalVisual(info);
        }

        public void ClearSegments()
        {
            _segments.Clear();
            _grid.Children.Clear();
            _grid.ColumnDefinitions.Clear();
            _selectedIndex = -1;
        }

        // ── Visual state helpers ─────────────────────────────────────────
        private void UpdateAllSegmentVisuals()
        {
            for (int i = 0; i < _segments.Count; i++)
            {
                if (i == _selectedIndex)
                    ApplySelectedVisual(_segments[i]);
                else if (_segments[i].IsHovered)
                    ApplyHoverVisual(_segments[i]);
                else
                    ApplyNormalVisual(_segments[i]);
            }
        }

        private void ApplyNormalVisual(SegmentInfo info)
        {
            info.Container.Background = Brushes.Transparent;
            info.Container.BorderBrush = Brushes.Transparent;
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            info.Label.FontWeight = FontWeights.Normal;
        }

        private void ApplyHoverVisual(SegmentInfo info)
        {
            info.Container.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            info.Container.BorderBrush = Brushes.Transparent;
            info.Label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            info.Label.FontWeight = FontWeights.Normal;
        }

        private void ApplySelectedVisual(SegmentInfo info)
        {
            // Background: accent at 25% opacity
            info.Container.Background = new SolidColorBrush(
                Color.FromArgb(0x40, _accentColor.R, _accentColor.G, _accentColor.B));
            // Border: accent at 40% opacity
            info.Container.BorderBrush = new SolidColorBrush(
                Color.FromArgb(0x66, _accentColor.R, _accentColor.G, _accentColor.B));
            // Text: full accent color
            info.Label.Foreground = new SolidColorBrush(_accentColor);
            info.Label.FontWeight = FontWeights.SemiBold;
        }
    }
}
