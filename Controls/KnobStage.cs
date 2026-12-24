using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AmpUp.Views;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// A lit stage with a device on it, a card per knob, and a settings panel that slides in when a knob
/// is clicked. Used by Mixer and Lights.
/// </summary>
public sealed class KnobStage
{
    private const double PanelWidth = 404, PanelScale = 0.9;
    private const double ShrinkMinWidth = 1000; // below this the panel covers the device instead of moving it over

    /// <summary>For settings that still need a choice before they do anything.</summary>
    public static readonly Color MissingColor = Color.FromRgb(0xFF, 0x9E, 0x55);

    private readonly RadialGradientBrush _glow = new() { RadiusX = 0.55, RadiusY = 0.75, Center = new Point(0.5, 0.35), GradientOrigin = new Point(0.5, 0.35) };
    private readonly Action _refresh;
    private readonly Action<bool> _layout;
    private readonly Action<int, bool, bool> _paintDevice;
    private readonly bool[] _hover;
    private FrameworkElement _moved = null!; // gives way to the panel

    public Grid Root { get; }
    public Border StageCard { get; private set; } = null!;
    public Border[] Cards { get; }
    /// <summary>The part whose width follows the room that's left.</summary>
    public FrameworkElement Sized { get; }

    public Border Panel { get; private set; } = null!;
    public StackPanel PanelBody { get; } = new() { Margin = new Thickness(16, 4, 12, 4) };
    public TextBlock PanelTag { get; } = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private ScrollViewer _panelScroll = null!;

    /// <summary>Knob being edited; -1 = all of them.</summary>
    public int Selected { get; set; }
    public bool Open { get; private set; }
    /// <summary>Keep the selected knob lit while the panel is closed.</summary>
    public bool KeepSelection { get; set; }
    /// <summary>Handles a click on a knob or card; selects it by default.</summary>
    public Action<int> Clicked { get; set; }
    /// <summary>Runs before a knob is selected.</summary>
    public Action? Selecting { get; set; }

    /// <param name="refresh">Bring cards and panel in line with the settings.</param>
    /// <param name="layout">Size the stage; true = animate.</param>
    /// <param name="paintDevice">Highlight a knob on the drawing: index, selected, hovered.</param>
    public KnobStage(Grid root, int knobs, FrameworkElement sized, Action refresh, Action<bool> layout, Action<int, bool, bool> paintDevice)
    {
        (Root, Sized, _refresh, _layout, _paintDevice) = (root, sized, refresh, layout, paintDevice);
        Cards = new Border[knobs];
        _hover = new bool[knobs];
        Clicked = Select;
    }

    /// <summary>Put the device on the stage, once every card exists. <paramref name="below"/> shares the panel's height.</summary>
    public void Show(UIElement content, FrameworkElement? below = null)
    {
        var area = new Grid();
        area.Children.Add(new Rectangle { Fill = _glow, IsHitTestVisible = false });
        area.Children.Add(content);
        StageCard = ButtonsView.NewBlueprintCard(area);
        if (below == null)
        {
            _moved = area;
            Root.Children.Add(StageCard);
        }
        else
        {
            var rows = new Grid();
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rows.Children.Add(StageCard);
            Grid.SetRow(below, 1);
            rows.Children.Add(below);
            _moved = rows;
            Root.Children.Add(rows);
        }
        BuildPanel();
        Root.Children.Add(Panel);
        Root.SizeChanged += (_, e) => { if (e.WidthChanged) _layout(false); };
        PaintAccent();
    }

    /// <summary>Click an empty spot on the page or press Esc to put the panels away.</summary>
    public static void HookPage(UserControl view, ScrollViewer page, IReadOnlyList<KnobStage> stages)
    {
        bool Close()
        {
            bool any = false;
            foreach (var stage in stages)
            {
                any |= stage.Open;
                stage.Close();
            }
            return any;
        }
        page.Background ??= Brushes.Transparent;
        page.MouseLeftButtonUp += (_, _) => Close();
        page.SizeChanged += (_, _) => { foreach (var stage in stages) stage._layout(false); };
        view.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Close()) e.Handled = true; };
    }

    /// <summary>For a card below the stage: picking something isn't a click on the background, so the panel stays open.</summary>
    public static void KeepOpenOnPick(Border card) => card.MouseLeftButtonUp += (_, e) =>
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != card; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { Cursor: not null } or StyledSlider or Control { IsTabStop: true } and not ScrollViewer) { e.Handled = true; return; }
    };

    /// <summary>Hovering or clicking a knob on the drawing acts on its card, and the other way around.</summary>
    public void Hook(int idx, UIElement hit)
    {
        hit.MouseEnter += (_, _) => { _hover[idx] = true; Paint(idx); };
        hit.MouseLeave += (_, _) => { _hover[idx] = false; Paint(idx); };
        hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked(idx); };
    }

    /// <summary>Card for a knob, lit together with it.</summary>
    public Border AddCard(int idx, UIElement content)
    {
        var card = Cards[idx] = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(6, 9, 6, 7),
            Margin = new Thickness(5, 0, 5, 0), Child = content, Cursor = Cursors.Hand,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        Hook(idx, card);
        return card;
    }

    private void BuildPanel()
    {
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8) };
        PanelTag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        head.Children.Add(PanelTag);
        var done = ButtonsView.BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, Close, out _);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.ToolTip = "Close this panel. Changes are already saved.";
        head.Children.Add(done);

        _panelScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = PanelBody, Margin = new Thickness(0, 0, 4, 8) };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(_panelScroll, 1);
        layout.Children.Add(_panelScroll);
        Panel = new Border
        {
            Width = PanelWidth, LayoutTransform = new ScaleTransform(PanelScale, PanelScale), HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Child = layout, Visibility = Visibility.Collapsed,
            RenderTransform = new TranslateTransform(),
        };
        Panel.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        Panel.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        Panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>Room the open panel takes from the rest.</summary>
    public double PanelRoom => Open && Root.ActualWidth >= ShrinkMinWidth ? PanelWidth * PanelScale + 8 : 0;

    public void Resize(double width, bool animate)
    {
        double from = Sized.ActualWidth;
        var margin = new Thickness(0, 0, PanelRoom, 0);
        var fromMargin = _moved.Margin;
        Sized.BeginAnimation(FrameworkElement.WidthProperty, null);
        _moved.BeginAnimation(FrameworkElement.MarginProperty, null);
        Sized.Width = width;
        _moved.Margin = margin;
        if (!animate || from < 1) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(200);
        Sized.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(from, width, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        _moved.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(fromMargin, margin, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // ── Selection and panel ───────────────────────────────────────────

    /// <summary>Select a knob (-1 = all) and open its settings.</summary>
    public void Select(int idx)
    {
        Keyboard.ClearFocus(); // saves a name still being typed
        Selecting?.Invoke();
        bool changed = idx != Selected, opening = !Open;
        Selected = idx;
        Open = true;
        _refresh();
        if (opening)
        {
            Panel.Visibility = Visibility.Visible;
            Panel.IsHitTestVisible = true;
            _panelScroll.ScrollToTop();
            Slide(70, 0, 0, 1, 180, EasingMode.EaseOut);
            _layout(true);
        }
        else if (changed)
        {
            _panelScroll.ScrollToTop();
            _panelScroll.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(160)));
        }
    }

    public void Close()
    {
        if (!Open) return;
        Keyboard.ClearFocus();
        Open = false;
        Panel.IsHitTestVisible = false;
        Slide(0, 50, 1, 0, 130, EasingMode.EaseIn).Completed += (_, _) => { if (!Open) Panel.Visibility = Visibility.Collapsed; };
        _layout(true);
        _refresh();
    }

    private AnimationClock Slide(double fromX, double toX, double from, double to, int ms, EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        var time = TimeSpan.FromMilliseconds(ms);
        ((TranslateTransform)Panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, toX, time) { EasingFunction = ease });
        var fade = new DoubleAnimation(from, to, time) { EasingFunction = ease }.CreateClock();
        Panel.ApplyAnimationClock(UIElement.OpacityProperty, fade);
        return fade;
    }

    // ── Paint ─────────────────────────────────────────────────────────

    public void Refresh() => _refresh();

    public void Paint(int idx)
    {
        var a = ThemeManager.Accent;
        bool selected = (Open || KeepSelection) && (idx == Selected || Selected < 0);
        if (selected || _hover[idx]) Cards[idx].BorderBrush = new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x88));
        else Cards[idx].SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        _paintDevice(idx, selected, _hover[idx]);
    }

    public void PaintAccent()
    {
        var a = ThemeManager.Accent;
        _glow.GradientStops = new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x4C), 0), new(ThemeManager.WithAlpha(a, 0x28), 0.45),
            new(ThemeManager.WithAlpha(a, 0x0A), 0.8), new(ThemeManager.WithAlpha(a, 0), 1),
        };
        for (int i = 0; i < Cards.Length; i++) Paint(i);
    }
}
