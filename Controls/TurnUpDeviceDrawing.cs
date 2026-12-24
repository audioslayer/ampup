using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Core.Models;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// The Turn Up as it looks on the desk: five knobs under a half ring of light, a button below each.
/// Lights and knob positions follow the device while it's on screen. Used by Buttons, Mixer and Overview;
/// put it in a Viewbox to size it.
/// </summary>
public sealed class TurnUpDeviceDrawing : Canvas
{
    public const double DrawingWidth = 1200, DrawingHeight = 326, ColumnWidth = DrawingWidth / 5;

    private const double KnobY = 112, RingRadius = 62, CapSize = 92, KeySize = 64, KeyY = 198;

    public sealed class Column
    {
        public Rectangle Key = null!, Wire = null!;
        public MaterialIcon KeyIcon = null!;
        /// <summary>Knob half and button half; both can be clicked and hovered.</summary>
        public Rectangle KnobHit = null!, KeyHit = null!;
        internal Ellipse Cap = null!;
        internal Path Ring = null!;
        internal GradientStop[] Light = null!;
        internal RotateTransform Pointer = null!;
    }

    private static readonly Brush CapFill = Gradient(Color.FromRgb(0x3A, 0x3E, 0x46), Color.FromRgb(0x17, 0x19, 0x1D));

    private static readonly Brush CapEdge = Gradient(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    private readonly DispatcherTimer _timer;
    private volatile byte[]? _frame; // latest light colors, written by the RGB thread

    public Column[] Columns { get; } = new Column[5];

    /// <summary>Supplies the light colors until the first live frame arrives.</summary>
    public AppConfig? Config { get; set; }

    public TurnUpDeviceDrawing()
    {
        Width = DrawingWidth;
        Height = DrawingHeight;
        // Metal edge, then the glossy front plate.
        Add(new Rectangle
        {
            Width = DrawingWidth - 12, Height = 296, RadiusX = 22, RadiusY = 22, StrokeThickness = 1.4,
            Stroke = Gradient(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Fill = Gradient(Color.FromRgb(0x2B, 0x2E, 0x34), Color.FromRgb(0x10, 0x12, 0x15)),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 44, ShadowDepth = 14, Direction = 270, Opacity = 0.6 },
        }, 6, 6);
        Add(new Rectangle
        {
            Width = DrawingWidth - 36, Height = 272, RadiusX = 13, RadiusY = 13, StrokeThickness = 1,
            Stroke = new SolidColorBrush(Line(0x16)),
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x1C, 0x1F, 0x27), 0), new(Color.FromRgb(0x0A, 0x0B, 0x0F), 0.5), new(Color.FromRgb(0x05, 0x06, 0x08), 1),
            }, new Point(0, 0), new Point(1, 1)),
        }, 18, 18);
        for (int i = 0; i < 5; i++) Columns[i] = BuildColumn(i);

        Action<byte[]> onFrame = frame => { if (frame.Length >= 45 && App.Rgb is { } rgb) _frame = rgb.GetShownColors(); };
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) =>
        {
            if (Window.GetWindow(this)?.WindowState != WindowState.Minimized) PaintLive();
        };
        Loaded += (_, _) =>
        {
            if (App.Rgb == null) return;
            App.Rgb.OnFrameReady -= onFrame;
            App.Rgb.OnFrameReady += onFrame;
        };
        Unloaded += (_, _) => { if (App.Rgb != null) App.Rgb.OnFrameReady -= onFrame; };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _timer.Start();
            else _timer.Stop();
        };
    }

    private static Color Line(byte alpha) => Color.FromArgb(alpha, 0xDF, 0xE4, 0xEC);

    private static Brush Gradient(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    private void Add(UIElement e, double x, double y)
    {
        SetLeft(e, x);
        SetTop(e, y);
        Children.Add(e);
    }

    private Column BuildColumn(int i)
    {
        var ui = new Column();
        double cx = ColumnWidth * i + ColumnWidth / 2;

        // The light: a half ring over the knob, left, middle and right LED blended together.
        ui.Light = new GradientStop[] { new(Colors.Black, 0), new(Colors.Black, 0.5), new(Colors.Black, 1) };
        var ring = new PathFigure { StartPoint = new Point(cx - RingRadius, KnobY + 6), IsFilled = false };
        ring.Segments.Add(new ArcSegment(new Point(cx + RingRadius, KnobY + 6), new Size(RingRadius, RingRadius), 0, true, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(ring);
        ui.Ring = new Path
        {
            Data = geometry, StrokeThickness = 24, IsHitTestVisible = false,
            Stroke = new LinearGradientBrush(new GradientStopCollection(ui.Light), 0),
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 26, Opacity = 0.75 },
        };
        Children.Add(ui.Ring);

        ui.Cap = new Ellipse
        {
            Width = CapSize, Height = CapSize, Fill = CapFill, StrokeThickness = 1.6, IsHitTestVisible = false,
            Stroke = CapEdge,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 7, Direction = 270, Opacity = 0.85 },
        };
        Add(ui.Cap, cx - CapSize / 2, KnobY - CapSize / 2);
        ui.Pointer = new RotateTransform(-135);
        var pointer = new Grid { Width = CapSize, Height = CapSize, RenderTransform = ui.Pointer, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
        pointer.Children.Add(new Border
        {
            Width = 3.4, Height = 21, CornerRadius = new CornerRadius(1.7), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, Background = new SolidColorBrush(Line(0xEE)),
        });
        Add(pointer, cx - CapSize / 2, KnobY - CapSize / 2);

        ui.Wire = new Rectangle { Width = 2.4, Height = DrawingHeight - KeyY - KeySize, IsHitTestVisible = false };
        Add(ui.Wire, cx - 1.2, KeyY + KeySize);
        ui.Key = new Rectangle
        {
            Width = KeySize, Height = KeySize, RadiusX = 9, RadiusY = 9, Fill = CapFill, IsHitTestVisible = false,
            Stroke = new SolidColorBrush(Line(0x2C)), StrokeThickness = 1.2,
        };
        Add(ui.Key, cx - KeySize / 2, KeyY);
        ui.KeyIcon = new MaterialIcon { Width = 30, Height = 30, IsHitTestVisible = false };
        Add(ui.KeyIcon, cx - 15, KeyY + KeySize / 2 - 15);

        // Generous targets, so clicking doesn't take aim.
        ui.KnobHit = new Rectangle { Width = ColumnWidth - 12, Height = KeyY - 20, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
        Add(ui.KnobHit, ColumnWidth * i + 6, 12);
        ui.KeyHit = new Rectangle { Width = ColumnWidth - 12, Height = 296 - KeyY + 8, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
        Add(ui.KeyHit, ColumnWidth * i + 6, KeyY - 8);
        return ui;
    }

    /// <summary>Mark a button as selected, hovered or neither.</summary>
    public void PaintKey(int i, bool selected, bool hover)
    {
        var ui = Columns[i];
        var a = ThemeManager.Accent;
        bool lit = selected || hover;
        ui.Key.Stroke = new SolidColorBrush(!lit ? Line(0x2C) : selected ? a : ThemeManager.WithAlpha(a, 0x99));
        ui.Key.StrokeThickness = lit ? 2.4 : 1.2;
        ui.Key.Effect = selected ? new DropShadowEffect { Color = a, ShadowDepth = 0, BlurRadius = 22, Opacity = 0.7 } : null;
    }

    /// <summary>Mark a knob as selected, hovered or neither, with its wire to the card below.</summary>
    public void PaintKnob(int i, bool selected, bool hover)
    {
        PaintCap(i, selected, hover);
        Columns[i].Wire.Fill = selected || hover ? Columns[i].Cap.Stroke : Brushes.Transparent;
    }

    private void PaintCap(int i, bool selected, bool hover)
    {
        var ui = Columns[i];
        var lit = new SolidColorBrush(selected ? ThemeManager.Accent : ThemeManager.WithAlpha(ThemeManager.Accent, 0x99));
        ui.Cap.Stroke = selected || hover ? lit : CapEdge;
        ui.Cap.StrokeThickness = selected || hover ? 3 : 1.6;
    }

    /// <summary>Start the wires at the knobs instead of the buttons; they run behind the buttons.</summary>
    public void WireFromKnobs()
    {
        double top = KnobY + CapSize / 2;
        foreach (var ui in Columns)
        {
            SetTop(ui.Wire, top);
            ui.Wire.Height = DrawingHeight - top;
        }
    }

    /// <summary>Make the buttons light up on hover and call <paramref name="onEdit"/> on click.</summary>
    public void HookButtons(Action<int> onEdit)
    {
        for (int i = 0; i < 5; i++)
        {
            int button = i;
            var hit = Columns[i].KeyHit;
            hit.MouseEnter += (_, _) => PaintKey(button, false, true);
            hit.MouseLeave += (_, _) => PaintKey(button, false, false);
            hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; onEdit(button); };
        }
    }

    /// <summary>Make the knobs light up on hover and call <paramref name="onEdit"/> on click.</summary>
    public void HookKnobs(Action<int> onEdit)
    {
        for (int i = 0; i < 5; i++)
        {
            int knob = i;
            var hit = Columns[i].KnobHit;
            hit.MouseEnter += (_, _) => PaintCap(knob, false, true);
            hit.MouseLeave += (_, _) => PaintCap(knob, false, false);
            hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; onEdit(knob); };
        }
    }

    /// <summary>Tell what each knob controls, on pages where a click opens it in Mixer.</summary>
    public void ShowKnobTips(AppConfig? config)
    {
        for (int i = 0; i < 5; i++)
        {
            var knob = config?.Knobs.FirstOrDefault(k => k.Idx == i);
            string label = string.IsNullOrEmpty(knob?.Label) || knob.Label == "None" ? $"Knob {i + 1}" : knob.Label;
            Columns[i].KnobHit.ToolTip = $"{label}: {(knob == null ? "not set" : AmpUp.Views.BindingsView.FormatTarget(knob))}\nClick to edit in Mixer";
        }
    }

    /// <summary>What each button does, as on the Buttons page.</summary>
    public void ShowButtons(AppConfig? config)
    {
        for (int i = 0; i < 5; i++)
        {
            var button = config?.Buttons.FirstOrDefault(b => b.Idx == i);
            SetKeyIcon(i, AmpUp.Views.ButtonsView.BlueprintActionIcon(button?.Action));
            Columns[i].KeyHit.ToolTip = AmpUp.Views.BindingsView.ButtonTip(button);
        }
    }

    /// <summary>Show what a button does; null = nothing set.</summary>
    public void SetKeyIcon(int i, MaterialIconKind? kind)
    {
        Columns[i].KeyIcon.Kind = kind ?? MaterialIconKind.Plus;
        Columns[i].KeyIcon.Foreground = new SolidColorBrush(Line(kind != null ? (byte)0xFF : (byte)0x55));
    }

    /// <summary>Move the knob pointers and lights to where the device is now.</summary>
    public void PaintLive()
    {
        // With no Turn Up connected there are no live frames, so play the effects here.
        if (App.Rgb?.RenderOffline(App.KnobPositions) is { } offline) _frame = offline;
        var frame = _frame;
        for (int k = 0; k < 5; k++)
        {
            var ui = Columns[k];
            double angle = -135 + 270 * Math.Clamp(App.KnobPositions[k], 0f, 1f);
            if (Math.Abs(ui.Pointer.Angle - angle) > 0.3) ui.Pointer.Angle = angle;

            var light = frame == null ? Config?.Lights.FirstOrDefault(l => l.Idx == k) : null;
            for (int led = 0; led < 3; led++)
            {
                int at = k * 9 + led * 3;
                var color = frame != null ? Color.FromRgb(frame[at], frame[at + 1], frame[at + 2])
                    : light == null || light.Effect == LightEffect.Off ? Colors.Black : Color.FromRgb((byte)light.R, (byte)light.G, (byte)light.B);
                // An LED that's off looks like dark glass, not a hole.
                color = Color.FromRgb(Math.Max(color.R, (byte)0x1A), Math.Max(color.G, (byte)0x1C), Math.Max(color.B, (byte)0x22));
                if (ui.Light[led].Color != color) ui.Light[led].Color = color;
            }
            if (ui.Ring.Effect is DropShadowEffect glow && glow.Color != ui.Light[1].Color) glow.Color = ui.Light[1].Color;
        }
    }
}
