using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// The Turn Up side of the Buttons page, in the same style as the N3 page:
///   - the device, lit with its real colors and knob positions,
///   - a card under each button with what Tap, Double press and Hold do,
///   - a command bar with a search box and the full action list,
///   - a panel with the selected action's options, which slides in on click.
/// The option fields themselves are built by BuildColumns (one set per button and gesture) and
/// CollectAndSave reads them, so this file only decides which ones are on screen.
/// </summary>
public partial class ButtonsView
{
    private const double TuCanvasW = 1200, TuCanvasH = 326, TuColumn = TuCanvasW / 5;
    private const double TuPanelWidth = 404;

    private sealed class TuColumnUi
    {
        public Border Card = null!;
        public TextBlock Name = null!;
        public readonly TuRowUi[] Rows = new TuRowUi[3];
        public Rectangle Key = null!;       // the button on the device
        public MaterialIcon KeyIcon = null!;
        public Rectangle Wire = null!;
        public Path Ring = null!;           // half ring of light around the knob
        public GradientStop[] Light = null!;
        public RotateTransform Pointer = null!;
        public bool Hover;
    }

    private sealed class TuRowUi
    {
        public Border Row = null!;
        public ContentControl Icon = null!;
        public TextBlock Title = null!, Detail = null!;
        public bool Hover;
    }

    private readonly StackPanel[,] _tuSections = new StackPanel[5, 3];
    private readonly TuColumnUi[] _tuColumns = new TuColumnUi[5];
    private readonly ScaleTransform _tuUiScale = new(1, 1), _tuPanelScale = new(0.9, 0.9);

    private int _tuButton;
    private V2Gesture _tuGesture = V2Gesture.Tap;
    private bool _tuPanelOpen, _tuFillingChoices;

    private Grid? _tuStage, _tuArea, _tuCardGrid;
    private StackPanel? _tuHost;
    private RadialGradientBrush? _tuGlow;
    private Border? _tuPanel, _tuBar, _tuBarSetup, _tuBarChange;
    private ScrollViewer? _tuPanelScroll;
    private TextBlock? _tuPanelTag, _tuNoOptions, _tuChoiceLabel;
    private StackPanel? _tuChoicePanel, _tuTextPanel;
    private ListPicker? _tuChoice;
    private TextBox? _tuTextBox;
    private CatalogPanel? _tuCatalog;
    private ContentControl? _tuBarIcon;
    private TextBlock? _tuBarLead, _tuBarCurrent, _tuBarPlaceholder, _tuBarSetupText, _tuBarChangeText;
    private StackPanel? _tuBarGestures;
    private TextBox? _tuBarSearch;
    private DispatcherTimer? _tuLiveTimer;
    private volatile byte[]? _tuFrame;      // latest light colors, written by the RGB thread

    // ── Page ──────────────────────────────────────────────────────────

    private void ComposeTurnUpPage()
    {
        TurnUpButtonsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        TurnUpButtonsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _tuGlow = new RadialGradientBrush { RadiusX = 0.55, RadiusY = 0.75, Center = new Point(0.5, 0.4), GradientOrigin = new Point(0.5, 0.4) };
        _tuHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _tuHost.Children.Add(new Viewbox { Child = BuildTuDevice(), Stretch = Stretch.Uniform });
        _tuCardGrid = new Grid { LayoutTransform = _tuUiScale };
        for (int i = 0; i < 5; i++)
        {
            _tuCardGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var card = BuildTuCard(i);
            Grid.SetColumn(card, i);
            _tuCardGrid.Children.Add(card);
        }
        _tuHost.Children.Add(_tuCardGrid);
        _tuArea = new Grid();
        _tuArea.Children.Add(new Rectangle { Fill = _tuGlow, IsHitTestVisible = false });
        _tuArea.Children.Add(_tuHost);
        var stageCard = NewBlueprintCard(_tuArea);
        stageCard.MouseLeftButtonUp += (_, e) => { e.Handled = true; OnTuBackgroundClick(); };

        _tuPanel = BuildTuPanel();
        _tuCatalog = new CatalogPanel { Visibility = Visibility.Collapsed, LayoutTransform = _tuUiScale };
        _tuCatalog.Chosen += OnTuCatalogChosen;
        _tuCatalog.CloseRequested += CloseTuCatalog;

        _tuStage = new Grid { Height = 560 };
        _tuStage.Children.Add(stageCard);
        _tuStage.Children.Add(_tuPanel);
        _tuStage.Children.Add(_tuCatalog);
        TurnUpButtonsPanel.Children.Add(_tuStage);

        _tuBar = BuildTuCommandBar();
        _tuBar.LayoutTransform = _tuUiScale;
        _tuBar.MouseLeftButtonUp += (_, e) => e.Handled = true; // not the page's background
        Grid.SetRow(_tuBar, 1);
        TurnUpButtonsPanel.Children.Add(_tuBar);

        HookTuPage();
        PaintTuGlow();
    }

    private void HookTuPage()
    {
        ScrollViewer? page = null;
        Window? window = null;
        SizeChangedEventHandler onSize = (_, _) => UpdateTuSize();
        KeyEventHandler onKey = (_, e) =>
        {
            if (e.Key != Key.Escape || !TurnUpButtonsPanel.IsVisible || (!_tuPanelOpen && _tuCatalog?.Visibility != Visibility.Visible)) return;
            OnTuBackgroundClick();
            e.Handled = true;
        };
        MouseButtonEventHandler onClick = (_, _) => { if (TurnUpButtonsPanel.IsVisible) OnTuBackgroundClick(); };
        Action<byte[]> onFrame = frame => { if (frame.Length >= 45) _tuFrame = (byte[])frame.Clone(); };

        _tuLiveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
        _tuLiveTimer.Tick += (_, _) => PaintTuLive();
        TurnUpButtonsPanel.IsVisibleChanged += (_, _) =>
        {
            if (TurnUpButtonsPanel.IsVisible) _tuLiveTimer.Start();
            else _tuLiveTimer.Stop();
        };
        TurnUpButtonsPanel.SizeChanged += onSize;
        TurnUpButtonsPanel.Loaded += (_, _) =>
        {
            Unhook();
            for (DependencyObject? d = TurnUpButtonsPanel; d != null && page == null; d = VisualTreeHelper.GetParent(d)) page = d as ScrollViewer;
            if (page != null)
            {
                page.SizeChanged += onSize;
                page.Background ??= Brushes.Transparent; // so empty areas get clicks
                page.MouseLeftButtonUp += onClick;
            }
            window = Window.GetWindow(TurnUpButtonsPanel);
            if (window != null) window.PreviewKeyDown += onKey;
            if (App.Rgb != null) App.Rgb.OnFrameReady += onFrame;
            UpdateTuSize();
        };
        TurnUpButtonsPanel.Unloaded += (_, _) => Unhook();

        void Unhook()
        {
            if (page != null)
            {
                page.SizeChanged -= onSize;
                page.MouseLeftButtonUp -= onClick;
            }
            if (window != null) window.PreviewKeyDown -= onKey;
            if (App.Rgb != null) App.Rgb.OnFrameReady -= onFrame;
            page = null;
            window = null;
        }
    }

    /// <summary>Fill the window with the stage and bar, and scale them with its size.</summary>
    private void UpdateTuSize()
    {
        if (_tuStage == null || _tuBar == null || TurnUpButtonsPanel.ActualWidth < 1) return;
        ScrollViewer? page = null;
        for (DependencyObject? d = TurnUpButtonsPanel; d != null && page == null; d = VisualTreeHelper.GetParent(d)) page = d as ScrollViewer;
        if (page is not { ActualHeight: > 0 }) return;
        double ui = Math.Clamp(Math.Min(page.ActualHeight / 940, TurnUpButtonsPanel.ActualWidth / 1500), 1, 1.35);
        if (Math.Abs(_tuUiScale.ScaleX - ui) > 0.005)
        {
            _tuUiScale.ScaleX = _tuUiScale.ScaleY = ui;
            _tuPanelScale.ScaleX = _tuPanelScale.ScaleY = ui * 0.9;
        }
        double height = page.ActualHeight - PageHeaderHost.ActualHeight - _tuBar.DesiredSize.Height - 12;
        // Room for the cards and a readable device; a very small window scrolls instead.
        _tuStage.Height = Math.Max(384 * ui, height);
        LayoutTuStage(animate: false);
    }

    /// <summary>Size the device and cards for the space the panel leaves.</summary>
    private void LayoutTuStage(bool animate)
    {
        if (_tuStage == null || _tuHost == null || _tuArea == null || _tuCardGrid == null) return;
        double full = TurnUpButtonsPanel.ActualWidth, ui = _tuUiScale.ScaleX;
        if (full < 1) return;
        double right = _tuPanelOpen && full >= V2ShrinkMinWidth ? TuPanelWidth * _tuPanelScale.ScaleX + 8 : 0;
        double room = full - right - 36;
        _tuCardGrid.Measure(new Size(room, double.PositiveInfinity));
        double byHeight = (_tuStage.Height - 36 - _tuCardGrid.DesiredSize.Height) * TuCanvasW / TuCanvasH;
        double width = Math.Max(200, Math.Min(room, Math.Min(byHeight, 1560 * ui)));
        // Icons go first when the cards get narrow, so the text stays readable.
        foreach (var column in _tuColumns)
            foreach (var row in column.Rows)
                row.Icon.Visibility = width / 5 / ui < 158 ? Visibility.Collapsed : Visibility.Visible;

        var margin = new Thickness(0, 0, right, 0);
        double from = _tuHost.ActualWidth;
        var fromMargin = _tuArea.Margin;
        _tuHost.BeginAnimation(WidthProperty, null);
        _tuArea.BeginAnimation(MarginProperty, null);
        _tuHost.Width = width;
        _tuArea.Margin = margin;
        if (!animate || from < 1) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(200);
        _tuHost.BeginAnimation(WidthProperty, new DoubleAnimation(from, width, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        _tuArea.BeginAnimation(MarginProperty, new ThicknessAnimation(fromMargin, margin, time) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void PaintTuGlow()
    {
        if (_tuGlow == null) return;
        var a = ThemeManager.Accent;
        _tuGlow.GradientStops = new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x4C), 0), new(ThemeManager.WithAlpha(a, 0x28), 0.45),
            new(ThemeManager.WithAlpha(a, 0x0A), 0.8), new(ThemeManager.WithAlpha(a, 0), 1),
        };
    }

    // ── Device ────────────────────────────────────────────────────────

    private Canvas BuildTuDevice()
    {
        var c = new Canvas { Width = TuCanvasW, Height = TuCanvasH };
        // Metal edge, then the glossy front plate.
        var body = new Rectangle
        {
            Width = TuCanvasW - 12, Height = 296, RadiusX = 22, RadiusY = 22, StrokeThickness = 1.4,
            Stroke = FrozenGradient(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Fill = FrozenGradient(Color.FromRgb(0x2B, 0x2E, 0x34), Color.FromRgb(0x10, 0x12, 0x15)),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 44, ShadowDepth = 14, Direction = 270, Opacity = 0.6 },
        };
        At(body, 6, 6);
        c.Children.Add(body);
        var plate = new Rectangle
        {
            Width = TuCanvasW - 36, Height = 272, RadiusX = 13, RadiusY = 13, StrokeThickness = 1,
            Stroke = new SolidColorBrush(BpLine(0x16)),
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x1C, 0x1F, 0x27), 0), new(Color.FromRgb(0x0A, 0x0B, 0x0F), 0.5), new(Color.FromRgb(0x05, 0x06, 0x08), 1),
            }, new Point(0, 0), new Point(1, 1)),
        };
        At(plate, 18, 18);
        c.Children.Add(plate);

        for (int i = 0; i < 5; i++) AddTuControl(c, i);
        return c;
    }

    private void AddTuControl(Canvas c, int i)
    {
        var ui = _tuColumns[i] = new TuColumnUi();
        double cx = TuColumn * i + TuColumn / 2;
        const double knobY = 112, ringR = 62, capD = 92, keyD = 64, keyY = 198;

        // The light: a half ring over the knob, left, middle and right LED blended together.
        ui.Light = new GradientStop[] { new(Colors.Black, 0), new(Colors.Black, 0.5), new(Colors.Black, 1) };
        var ring = new PathFigure { StartPoint = new Point(cx - ringR, knobY + 6), IsFilled = false };
        ring.Segments.Add(new ArcSegment(new Point(cx + ringR, knobY + 6), new Size(ringR, ringR), 0, true, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(ring);
        ui.Ring = new Path
        {
            Data = geometry, StrokeThickness = 24, IsHitTestVisible = false,
            Stroke = new LinearGradientBrush(new GradientStopCollection(ui.Light), 0),
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 26, Opacity = 0.75 },
        };
        c.Children.Add(ui.Ring);

        var cap = new Ellipse
        {
            Width = capD, Height = capD, Fill = V2CapFill, StrokeThickness = 1.6, IsHitTestVisible = false,
            Stroke = FrozenGradient(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 7, Direction = 270, Opacity = 0.85 },
        };
        At(cap, cx - capD / 2, knobY - capD / 2);
        c.Children.Add(cap);
        ui.Pointer = new RotateTransform(-135);
        var pointer = new Grid { Width = capD, Height = capD, RenderTransform = ui.Pointer, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
        pointer.Children.Add(new Border
        {
            Width = 3.4, Height = 21, CornerRadius = new CornerRadius(1.7), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, Background = new SolidColorBrush(BpLine(0xEE)),
        });
        At(pointer, cx - capD / 2, knobY - capD / 2);
        c.Children.Add(pointer);

        ui.Wire = new Rectangle { Width = 2.4, Height = TuCanvasH - keyY - keyD, IsHitTestVisible = false };
        At(ui.Wire, cx - 1.2, keyY + keyD);
        c.Children.Add(ui.Wire);

        ui.Key = new Rectangle { Width = keyD, Height = keyD, RadiusX = 9, RadiusY = 9, Fill = V2CapFill, IsHitTestVisible = false };
        At(ui.Key, cx - keyD / 2, keyY);
        c.Children.Add(ui.Key);
        ui.KeyIcon = new MaterialIcon { Width = 30, Height = 30, IsHitTestVisible = false };
        At(ui.KeyIcon, cx - 15, keyY + keyD / 2 - 15);
        c.Children.Add(ui.KeyIcon);

        // The whole strip selects the button, so it doesn't take aim.
        var hit = new Rectangle { Width = TuColumn - 12, Height = 284, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
        At(hit, TuColumn * i + 6, 12);
        hit.MouseEnter += (_, _) => SetTuHover(i, true);
        hit.MouseLeave += (_, _) => SetTuHover(i, false);
        hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuButton(i, i == _tuButton ? _tuGesture : V2Gesture.Tap); };
        c.Children.Add(hit);
    }

    /// <summary>Knob pointers and lights follow the device.</summary>
    private void PaintTuLive()
    {
        var frame = _tuFrame;
        for (int k = 0; k < 5; k++)
        {
            var ui = _tuColumns[k];
            double angle = -135 + 270 * Math.Clamp(App.KnobPositions[k], 0f, 1f);
            if (Math.Abs(ui.Pointer.Angle - angle) > 0.3) ui.Pointer.Angle = angle;

            var light = frame == null ? _config?.Lights.FirstOrDefault(l => l.Idx == k) : null;
            for (int led = 0; led < 3; led++)
            {
                Color color;
                if (frame != null)
                {
                    int at = k * 9 + led * 3;
                    color = Color.FromRgb(frame[at], frame[at + 1], frame[at + 2]);
                }
                else color = light == null ? Colors.Black : Color.FromRgb((byte)light.R, (byte)light.G, (byte)light.B);
                // An LED that's off looks like dark glass, not a hole.
                color = Color.FromRgb(Math.Max(color.R, (byte)0x1A), Math.Max(color.G, (byte)0x1C), Math.Max(color.B, (byte)0x22));
                if (ui.Light[led].Color != color) ui.Light[led].Color = color;
            }
            if (ui.Ring.Effect is DropShadowEffect glow && glow.Color != ui.Light[1].Color) glow.Color = ui.Light[1].Color;
        }
    }

    // ── Cards ─────────────────────────────────────────────────────────

    private Border BuildTuCard(int i)
    {
        var ui = _tuColumns[i];
        ui.Name = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(6, 1, 6, 7) };
        ui.Name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var stack = new StackPanel();
        stack.Children.Add(ui.Name);
        for (int g = 0; g < 3; g++) stack.Children.Add(BuildTuRow(i, g));

        ui.Card = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(6, 9, 6, 6),
            Margin = new Thickness(5, 0, 5, 0), Child = stack, Cursor = Cursors.Hand,
        };
        ui.Card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        ui.Card.MouseEnter += (_, _) => SetTuHover(i, true);
        ui.Card.MouseLeave += (_, _) => SetTuHover(i, false);
        ui.Card.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuButton(i, i == _tuButton ? _tuGesture : V2Gesture.Tap); };
        return ui.Card;
    }

    private Border BuildTuRow(int i, int g)
    {
        var ui = _tuColumns[i].Rows[g] = new TuRowUi();
        ui.Icon = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        ui.Title = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        ui.Detail = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(ui.Title);
        text.Children.Add(ui.Detail);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(ui.Icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        ui.Row = new Border
        {
            Height = 46, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 0, 3), Child = grid, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
        };
        ui.Row.MouseEnter += (_, _) => { ui.Hover = true; PaintTuRow(i, g); };
        ui.Row.MouseLeave += (_, _) => { ui.Hover = false; PaintTuRow(i, g); };
        ui.Row.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuButton(i, (V2Gesture)g); };
        return ui.Row;
    }

    private void SetTuHover(int i, bool on)
    {
        _tuColumns[i].Hover = on;
        PaintTuColumn(i);
    }

    private void PaintTuColumn(int i)
    {
        var ui = _tuColumns[i];
        var a = ThemeManager.Accent;
        bool selected = i == _tuButton, lit = selected || ui.Hover;
        if (lit) ui.Card.BorderBrush = new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x88));
        else ui.Card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        ui.Wire.Fill = lit ? new SolidColorBrush(selected ? a : ThemeManager.WithAlpha(a, 0x88)) : Brushes.Transparent;
        ui.Key.Stroke = new SolidColorBrush(lit ? (selected ? a : ThemeManager.WithAlpha(a, 0x99)) : BpLine(0x2C));
        ui.Key.StrokeThickness = lit ? 2.4 : 1.2;
        ui.Key.Effect = selected ? new DropShadowEffect { Color = a, ShadowDepth = 0, BlurRadius = 22, Opacity = 0.7 } : null;
        for (int g = 0; g < 3; g++) PaintTuRow(i, g);
    }

    private void PaintTuRow(int i, int g)
    {
        var row = _tuColumns[i].Rows[g];
        bool selected = i == _tuButton && g == (int)_tuGesture;
        var a = ThemeManager.Accent;
        row.Row.Background = selected ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x2A))
            : row.Hover ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x14)) : Brushes.Transparent;
        row.Row.BorderBrush = selected ? new SolidColorBrush(ThemeManager.WithAlpha(a, 0x77)) : Brushes.Transparent;
    }

    // ── Selection ─────────────────────────────────────────────────────

    private void SelectTuButton(int i, V2Gesture gesture)
    {
        Keyboard.ClearFocus(); // saves a name or address still being typed
        CloseTuCatalog();
        bool changed = i != _tuButton || gesture != _tuGesture;
        _tuButton = i;
        _tuGesture = gesture;
        RefreshTurnUpPage();
        if (!_tuPanelOpen) OpenTuPanel();
        else if (changed)
        {
            _tuPanelScroll?.ScrollToTop();
            _tuPanelScroll?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(160)));
        }
    }

    private void OnTuBackgroundClick()
    {
        if (_tuCatalog?.Visibility == Visibility.Visible) CloseTuCatalog();
        else CloseTuPanel();
    }

    private ButtonConfig? TuConfig(int i) => _config?.Buttons.FirstOrDefault(b => b.Idx == i);

    private ActionPicker TuCombo(int i, V2Gesture g) => (g switch { V2Gesture.Double => _dblCombos, V2Gesture.Hold => _holdCombos, _ => _tapCombos })[i];
    private TextBox TuPathBox(int i, V2Gesture g) => (g switch { V2Gesture.Double => _dblPathBoxes, V2Gesture.Hold => _holdPathBoxes, _ => _tapPathBoxes })[i];
    private TextBox TuMacroBox(int i, V2Gesture g) => (g switch { V2Gesture.Double => _dblMacroBoxes, V2Gesture.Hold => _holdMacroBoxes, _ => _tapMacroBoxes })[i];
    private StackPanel TuPathPanel(int i, V2Gesture g) => (g switch { V2Gesture.Double => _dblPathPanels, V2Gesture.Hold => _holdPathPanels, _ => _tapPathPanels })[i];
    private ListPicker TuKnobPicker(int i, V2Gesture g) => (g switch { V2Gesture.Double => _dblKnobPickers, V2Gesture.Hold => _holdKnobPickers, _ => _tapKnobPickers })[i];

    private static string TuGestureName(V2Gesture g) => g switch { V2Gesture.Double => "Double press", V2Gesture.Hold => "Hold", _ => "Tap" };

    // ── What an action does and still needs ───────────────────────────

    /// <summary>Wording for actions with something to set. Turn Up offers a few options the N3 doesn't.</summary>
    private static (string Missing, string Choose, string Change)? TuSetupLabels(string action) => action switch
    {
        "cycle_output" or "cycle_input" => ("", "", "Change devices"),
        "system_power" => ("", "", "Change power action"),
        "mute_mic" => ("", "", "Change microphone"),
        "mute_app_group" or "add_active_app_to_group" => ("No knob chosen yet", "Choose knob", "Change knob"),
        _ => V2SetupLabels(action),
    };

    private (string Says, string Do)? TuMissing(int i, V2Gesture g)
    {
        string action = TuCombo(i, g).SelectedValue;
        if (action is "cycle_output" or "cycle_input" or "system_power" or "mute_mic") return null;
        if (UsesLinkedKnob(action))
            return TuKnobPicker(i, g).SelectedIndex < 0 && TuSetupLabels(action) is { } knob ? (knob.Missing, knob.Choose) : null;
        return V2MissingSetup(TuConfig(i), g);
    }

    private static string TuTitle(string action) => action == "none" ? "Not set"
        : ActionPicker.ActionMeta.TryGetValue(action, out var meta) ? meta.Title : GetActionDisplay(action);

    /// <summary>The app, device, keys… an action is set to, or "" when there's nothing to tell.</summary>
    private string TuDetail(int i, V2Gesture g)
    {
        var combo = TuCombo(i, g);
        string action = combo.SelectedValue;
        if (action is "macro" or "macro_hold") return V2KeysText(GetTextBoxValue(TuMacroBox(i, g)));
        if (action == "type_text") return TuConfig(i)?.TextSnippet ?? "";
        if (UsesLinkedKnob(action)) return TuKnobPicker(i, g).SelectedDisplay;
        if (!string.IsNullOrEmpty(combo.SelectedSubTag))
            return combo.GetOptions(action).FirstOrDefault(o => o.Tag == combo.SelectedSubTag)?.Display ?? "";
        string path = GetTextBoxValue(TuPathBox(i, g));
        if (action is "launch_exe" or "close_program" or "mute_program")
        {
            string app = System.IO.Path.GetFileNameWithoutExtension(path);
            return app.Length == 0 ? path : char.ToUpperInvariant(app[0]) + app[1..];
        }
        return TuSetupLabels(action) != null && action is not ("cycle_output" or "cycle_input" or "system_power" or "mute_mic") ? path : "";
    }

    // ── Refresh ───────────────────────────────────────────────────────

    /// <summary>Bring the cards, bar and panel in line with the settings. Called on load, selection and after every save.</summary>
    private void RefreshTurnUpPage()
    {
        if (_config == null || _tuBar == null) return;
        for (int i = 0; i < 5; i++)
        {
            var ui = _tuColumns[i];
            ui.Name.Text = _headers[i].Text;
            for (int g = 0; g < 3; g++)
            {
                var gesture = (V2Gesture)g;
                string action = TuCombo(i, gesture).SelectedValue;
                var (kind, color) = V2ActionLook(action, "");
                var row = ui.Rows[g];
                row.Icon.Content = GridPicker.BuildTile(kind ?? MaterialIconKind.Plus, null, null, kind == null ? Color.FromRgb(0x6A, 0x74, 0x80) : color, 28);
                row.Title.Text = TuTitle(action);
                row.Title.SetResourceReference(TextBlock.ForegroundProperty, kind == null ? "TextDimBrush" : "TextPrimaryBrush");
                var missing = TuMissing(i, gesture);
                string detail = missing?.Says ?? TuDetail(i, gesture);
                row.Detail.Inlines.Clear();
                var name = new System.Windows.Documents.Run(TuGestureName(gesture));
                name.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextDimBrush");
                if (missing == null) row.Detail.Inlines.Add(name);
                if (detail.Length > 0)
                {
                    var run = new System.Windows.Documents.Run(missing != null ? detail : " \u00B7 " + detail);
                    if (missing != null) run.Foreground = new SolidColorBrush(V2MissingColor);
                    else run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextSecBrush");
                    row.Detail.Inlines.Add(run);
                }
                row.Row.ToolTip = $"{TuGestureName(gesture)}: {row.Title.Text}{(detail.Length > 0 ? "\n" + detail : "")}";
                if (g == 0) SetBlueprintIcon(ui.KeyIcon, kind);
            }
            PaintTuColumn(i);
        }
        RefreshTuPanel();
        RefreshTuBar();
        PaintTuLive();
    }

    private void RefreshTuPanel()
    {
        if (_config == null || _tuPanelTag == null || _tuChoice == null || _tuChoicePanel == null || _tuChoiceLabel == null || _tuTextPanel == null || _tuTextBox == null || _tuNoOptions == null) return;
        string action = TuCombo(_tuButton, _tuGesture).SelectedValue;
        _tuPanelTag.Text = $"Button {_tuButton + 1} \u00B7 {TuGestureName(_tuGesture)}";
        for (int i = 0; i < 5; i++)
        {
            _headers[i].Visibility = i == _tuButton ? Visibility.Visible : Visibility.Collapsed;
            for (int g = 0; g < 3; g++)
                _tuSections[i, g].Visibility = i == _tuButton && g == (int)_tuGesture ? Visibility.Visible : Visibility.Collapsed;
        }

        // Device, profile, group, light, effect: one list for whatever this action works on.
        var combo = TuCombo(_tuButton, _tuGesture);
        var options = TuOptions(action);
        _tuChoicePanel.Visibility = options != null ? Visibility.Visible : Visibility.Collapsed;
        if (options != null)
        {
            _tuChoiceLabel.Text = action switch
            {
                "switch_profile" => "PROFILE",
                "group_toggle" => "DEVICE GROUP",
                "ha_scene" => "SCENE",
                "signalrgb_effect_cycle" => "ADD AN EFFECT",
                "signalrgb_effect" or "signalrgb_restore" or "room_effect" => "EFFECT",
                "ha_color" or "ha_color_temp" or "govee_toggle" or "govee_color" => "LIGHT",
                "mute_mic" => "MICROPHONE",
                _ => "DEVICE",
            };
            _tuFillingChoices = true;
            _tuChoice.ClearItems();
            foreach (var o in options) _tuChoice.AddItem(o.Display, o.Tag);
            string? now = action == "room_effect" ? GetTextBoxValue(TuPathBox(_tuButton, _tuGesture))
                : action == "signalrgb_effect_cycle" ? null
                : action == "mute_mic" && string.IsNullOrEmpty(combo.SelectedSubTag) ? "default" : combo.SelectedSubTag;
            int at = string.IsNullOrEmpty(now) ? -1 : options.FindIndex(o => o.Tag == now);
            if (at < 0 && !string.IsNullOrEmpty(now))
            {
                // Unplugged, or its integration is off: keep showing that something is set.
                _tuChoice.AddItem("Not available right now", now);
                at = options.Count;
            }
            _tuChoice.SelectedIndex = at;
            _tuFillingChoices = false;
        }
        // These are picked from the list above; the plain text field would only repeat it.
        if (action is "signalrgb_effect" or "signalrgb_restore") TuPathPanel(_tuButton, _tuGesture).Visibility = Visibility.Collapsed;

        _tuTextPanel.Visibility = action == "type_text" ? Visibility.Visible : Visibility.Collapsed;
        if (!_tuTextBox.IsKeyboardFocused) _tuTextBox.Text = TuConfig(_tuButton)?.TextSnippet ?? "";

        _tuNoOptions.Visibility = TuSetupLabels(action) == null ? Visibility.Visible : Visibility.Collapsed;
        _tuNoOptions.Text = action == "none" ? "Nothing is set yet. Pick an action in the bar below."
            : action == "quick_wheel" ? "Set up what the wheel shows on the OSD page." : "This action has nothing else to set.";
    }

    private List<ActionPicker.SubItem>? TuOptions(string action)
    {
        if (action == "room_effect")
            return Enum.GetValues<LightEffect>().Select(e => new ActionPicker.SubItem(e.ToString(), e.ToString())).ToList();
        // The white toggle works on the whole room now.
        if (action == "govee_white_toggle" || !TuCombo(_tuButton, _tuGesture).HasOptions(action)) return null;
        return TuCombo(_tuButton, _tuGesture).GetOptions(action);
    }

    private void OnTuChoice()
    {
        if (_tuFillingChoices || _loading || _tuChoice?.SelectedTag is not string tag) return;
        var combo = TuCombo(_tuButton, _tuGesture);
        var path = TuPathBox(_tuButton, _tuGesture);
        string action = combo.SelectedValue;
        _loading = true;
        if (action == "room_effect") SetTextBoxValue(path, tag);
        else if (action == "signalrgb_effect_cycle")
        {
            var names = SplitSignalRgbEffectNames(GetTextBoxValue(path));
            if (!names.Contains(tag, StringComparer.OrdinalIgnoreCase)) names.Add(tag);
            combo.SelectWithSub(action, null); // the text field holds the whole list
            SetTextBoxValue(path, string.Join("; ", names));
        }
        else combo.SelectWithSub(action, tag);
        _loading = false;
        SaveTuNow();
    }

    private void SaveTuNow()
    {
        _debounce.Stop();
        CollectAndSave(); // refreshes the page too
    }

    /// <summary>Give the selected gesture an action. The previous action's app, address or device goes with it.</summary>
    private void ChooseTuAction(string value)
    {
        int i = _tuButton;
        var combo = TuCombo(i, _tuGesture);
        string? group = value.StartsWith(V2GroupPrefix, StringComparison.Ordinal) ? value[V2GroupPrefix.Length..] : null;
        string action = group != null ? "group_toggle" : value;
        _loading = true;
        if (action != combo.SelectedValue)
        {
            combo.Select(action);
            SetTextBoxValue(TuPathBox(i, _tuGesture), "");
        }
        if (group != null) combo.SelectWithSub(action, group);
        UpdateTuFields(i, _tuGesture, action);
        _loading = false;
        SaveTuNow();
    }

    /// <summary>Show the fields that belong to an action.</summary>
    private void UpdateTuFields(int i, V2Gesture gesture, string action)
    {
        switch (gesture)
        {
            case V2Gesture.Double:
                UpdateGestureVisibility(_dblPathPanels[i], _dblPathLabels[i], _dblBrowseButtons[i], _dblPickButtons[i], _dblMacroPanels[i],
                    _dblDevicePanels[i], _dblCycleDevicePanels[i], _dblCycleDevicePickers[i], _dblCycleTypePanels[i],
                    _dblPowerPanels[i], _dblKnobPanels[i], action, _dblAppChips[i], _dblPathBoxes[i]);
                break;
            case V2Gesture.Hold:
                UpdateGestureVisibility(_holdPathPanels[i], _holdPathLabels[i], _holdBrowseButtons[i], _holdPickButtons[i], _holdMacroPanels[i],
                    _holdDevicePanels[i], _holdCycleDevicePanels[i], _holdCycleDevicePickers[i], _holdCycleTypePanels[i],
                    _holdPowerPanels[i], _holdKnobPanels[i], action, _holdAppChips[i], _holdPathBoxes[i]);
                break;
            default:
                UpdateTapVisibility(i, action);
                break;
        }
    }

    // ── Side panel ────────────────────────────────────────────────────

    private Border BuildTuPanel()
    {
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tuPanelTag = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _tuPanelTag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        head.Children.Add(_tuPanelTag);
        var done = BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, CloseTuPanel, out _);
        done.ToolTip = "Close this panel. Changes are already saved.";
        Grid.SetColumn(done, 1);
        head.Children.Add(done);

        var body = new StackPanel { Margin = new Thickness(16, 4, 12, 8) };
        var names = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var box in _headers) names.Children.Add(box);
        var pencil = UiKit.Icon(MaterialIconKind.PencilOutline, 14);
        pencil.HorizontalAlignment = HorizontalAlignment.Right;
        pencil.VerticalAlignment = VerticalAlignment.Center;
        pencil.Margin = new Thickness(0, 0, 8, 0);
        pencil.IsHitTestVisible = false;
        names.Children.Add(pencil);
        body.Children.Add(names);

        _tuChoicePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        _tuChoiceLabel = MakeLabel("");
        _tuChoicePanel.Children.Add(_tuChoiceLabel);
        _tuChoice = new ListPicker { HorizontalAlignment = HorizontalAlignment.Stretch };
        _tuChoice.SelectionChanged += (_, _) => OnTuChoice();
        _tuChoicePanel.Children.Add(_tuChoice);
        body.Children.Add(_tuChoicePanel);

        _tuTextPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        _tuTextPanel.Children.Add(MakeLabel("TEXT TO TYPE"));
        _tuTextBox = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, FontSize = 12, Padding = new Thickness(8, 6, 8, 6) };
        _tuTextBox.SetResourceReference(Control.BackgroundProperty, "InputBgBrush");
        _tuTextBox.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _tuTextBox.SetResourceReference(Control.BorderBrushProperty, "InputBorderBrush");
        _tuTextBox.TextChanged += (_, _) =>
        {
            if (_loading || !_tuTextBox.IsKeyboardFocused || TuConfig(_tuButton) is not { } button) return;
            button.TextSnippet = _tuTextBox.Text;
            QueueSave();
        };
        _tuTextPanel.Children.Add(_tuTextBox);
        body.Children.Add(_tuTextPanel);

        foreach (var section in _tuSections) body.Children.Add(section);
        _tuNoOptions = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 12) };
        _tuNoOptions.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        body.Children.Add(_tuNoOptions);

        _tuPanelScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body, Margin = new Thickness(0, 0, 4, 8) };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(_tuPanelScroll, 1);
        layout.Children.Add(_tuPanelScroll);
        var panel = new Border
        {
            Width = TuPanelWidth, LayoutTransform = _tuPanelScale, HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1), Child = layout, Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform(),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return panel;
    }

    private void OpenTuPanel()
    {
        if (_tuPanelOpen || _tuPanel == null) return;
        _tuPanelOpen = true;
        _tuPanel.Visibility = Visibility.Visible;
        _tuPanel.IsHitTestVisible = true;
        _tuPanelScroll?.ScrollToTop();
        SlideTuPanel(70, 0, 0, 1, 180, EasingMode.EaseOut);
        LayoutTuStage(animate: true);
        RefreshTuBar();
    }

    private void CloseTuPanel()
    {
        if (!_tuPanelOpen || _tuPanel == null) return;
        Keyboard.ClearFocus(); // commits a text box that saves on LostFocus
        _tuPanelOpen = false;
        _tuPanel.IsHitTestVisible = false;
        SlideTuPanel(0, 50, 1, 0, 130, EasingMode.EaseIn).Completed += (_, _) => { if (!_tuPanelOpen) _tuPanel.Visibility = Visibility.Collapsed; };
        LayoutTuStage(animate: true);
        RefreshTuBar();
    }

    private AnimationClock SlideTuPanel(double fromX, double toX, double from, double to, int ms, EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        var time = TimeSpan.FromMilliseconds(ms);
        ((TranslateTransform)_tuPanel!.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, toX, time) { EasingFunction = ease });
        var fade = new DoubleAnimation(from, to, time) { EasingFunction = ease }.CreateClock();
        _tuPanel.ApplyAnimationClock(OpacityProperty, fade);
        return fade;
    }

    // ── Command bar ───────────────────────────────────────────────────

    private Border BuildTuCommandBar()
    {
        var row = new Grid();
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        void Add(FrameworkElement e, int column)
        {
            Grid.SetColumn(e, column);
            row.Children.Add(e);
        }

        _tuBarIcon = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        Add(_tuBarIcon, 0);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 14, 0), MaxWidth = 230 };
        _tuBarLead = UiKit.MutedText("", 11);
        _tuBarLead.Margin = new Thickness(0);
        names.Children.Add(_tuBarLead);
        _tuBarCurrent = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _tuBarCurrent.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        names.Children.Add(_tuBarCurrent);
        Add(names, 1);
        _tuBarGestures = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        Add(_tuBarGestures, 2);

        _tuBarSearch = new TextBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 13, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
        _tuBarSearch.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _tuBarSearch.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimaryBrush");
        _tuBarPlaceholder = UiKit.MutedText("Type what you want, like \u201Cmute discord\u201D", 13);
        _tuBarPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        _tuBarPlaceholder.Margin = new Thickness(2, 0, 0, 0);
        _tuBarPlaceholder.IsHitTestVisible = false;
        _tuBarPlaceholder.TextTrimming = TextTrimming.CharacterEllipsis;
        _tuBarPlaceholder.TextWrapping = TextWrapping.NoWrap;
        var search = new Grid();
        search.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        search.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var glass = UiKit.Icon(MaterialIconKind.Magnify, 17);
        glass.Margin = new Thickness(0, 0, 8, 0);
        search.Children.Add(glass);
        Grid.SetColumn(_tuBarPlaceholder, 1);
        Grid.SetColumn(_tuBarSearch, 1);
        search.Children.Add(_tuBarPlaceholder);
        search.Children.Add(_tuBarSearch);
        var searchHost = new Border { Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(11, 0, 11, 0), Child = search, Cursor = Cursors.IBeam };
        searchHost.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        searchHost.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        searchHost.PreviewMouseLeftButtonUp += (_, _) => { _tuBarSearch.Focus(); OpenTuCatalog(); };
        _tuBarSearch.TextChanged += (_, _) =>
        {
            _tuBarPlaceholder.Visibility = _tuBarSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_tuBarSearch.Text.Length > 0) OpenTuCatalog();
            _tuCatalog?.Filter(_tuBarSearch.Text);
        };
        _tuBarSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _tuCatalog?.Visibility != Visibility.Visible) return;
            e.Handled = true;
            if (_tuCatalog.FirstMatch is { } first) OnTuCatalogChosen(first);
        };
        Add(searchHost, 3);

        _tuBarSetup = BuildV2BarButton(MaterialIconKind.AlertCircleOutline, "", filled: true, StartTuSetup, out _tuBarSetupText);
        _tuBarSetup.Background = new SolidColorBrush(V2MissingColor);
        _tuBarSetupText.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x08));
        ((MaterialIcon)((StackPanel)_tuBarSetup.Child).Children[0]).Foreground = _tuBarSetupText.Foreground;
        _tuBarSetup.Margin = new Thickness(8, 0, 0, 0);
        _tuBarSetup.ToolTip = "This action doesn't do anything until you set this";
        Add(_tuBarSetup, 4);
        _tuBarChange = BuildV2BarButton(MaterialIconKind.PencilOutline, "", filled: false, StartTuSetup, out _tuBarChangeText);
        _tuBarChange.Margin = new Thickness(8, 0, 0, 0);
        Add(_tuBarChange, 4);
        var all = BuildV2BarButton(MaterialIconKind.ViewGridOutline, "All actions", filled: true, () =>
        {
            if (_tuCatalog?.Visibility == Visibility.Visible) CloseTuCatalog();
            else OpenTuCatalog();
        }, out _);
        all.Margin = new Thickness(8, 0, 0, 0);
        Add(all, 5);

        var bar = new Border { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 6, 8, 6), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = row };
        bar.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return bar;
    }

    private void RefreshTuBar()
    {
        if (_config == null || _tuBarIcon == null || _tuBarLead == null || _tuBarCurrent == null || _tuBarGestures == null) return;
        string action = TuCombo(_tuButton, _tuGesture).SelectedValue;
        var (kind, color) = V2ActionLook(action, "");
        _tuBarIcon.Content = GridPicker.BuildTile(kind ?? MaterialIconKind.Plus, null, null, kind == null ? Color.FromRgb(0x8A, 0x96, 0xA3) : color, 32);
        string how = _tuGesture switch { V2Gesture.Double => ", pressed twice,", V2Gesture.Hold => ", held down,", _ => "" };
        _tuBarLead.Text = $"Button {_tuButton + 1}{how} should";
        _tuBarCurrent.Text = kind == null ? "Do nothing yet" : TuTitle(action);
        _tuBarCurrent.ToolTip = _tuBarCurrent.Text;

        _tuBarGestures.Children.Clear();
        foreach (var (g, label) in new[] { (V2Gesture.Tap, "Tap"), (V2Gesture.Double, "Double"), (V2Gesture.Hold, "Hold") })
        {
            bool on = g == _tuGesture;
            var text = new TextBlock { Text = label, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
            text.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextSecBrush");
            var chip = new Border
            {
                Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(0, 0, 3, 0), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Child = text,
                Background = on ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2A)) : Brushes.Transparent,
            };
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectTuButton(_tuButton, g); };
            _tuBarGestures.Children.Add(chip);
        }

        var missing = TuMissing(_tuButton, _tuGesture);
        string? change = missing != null ? null : TuSetupLabels(action)?.Change;
        if (_tuBarSetup != null) _tuBarSetup.Visibility = missing != null ? Visibility.Visible : Visibility.Collapsed;
        if (_tuBarSetupText != null) _tuBarSetupText.Text = missing?.Do ?? "";
        if (_tuBarChange != null) _tuBarChange.Visibility = change != null ? Visibility.Visible : Visibility.Collapsed;
        if (_tuBarChangeText != null) _tuBarChangeText.Text = change ?? "";
        SetV2BarButtonOn(_tuBarChange, _tuPanelOpen);
    }

    /// <summary>Keystrokes go straight to the recorder; everything else is set in the panel.</summary>
    private void StartTuSetup()
    {
        CloseTuCatalog();
        var box = TuMacroBox(_tuButton, _tuGesture);
        if (TuCombo(_tuButton, _tuGesture).SelectedValue is "macro" or "macro_hold" && _tuBar != null)
        {
            if (KeyCaptureDialog.Capture(_tuBar, GetTextBoxValue(box)) is not { } keys) return;
            SetTextBoxValue(box, keys);
            SaveTuNow();
        }
        else if (!_tuPanelOpen) OpenTuPanel();
        else if (TuMissing(_tuButton, _tuGesture) == null) CloseTuPanel(); // the orange next step only ever opens
    }

    // ── The list ──────────────────────────────────────────────────────

    private List<CatalogItem> BuildTuCatalog()
    {
        var items = new List<CatalogItem>();
        string current = TuCombo(_tuButton, _tuGesture).SelectedValue;
        foreach (var i in TuCombo(_tuButton, _tuGesture).GetCatalog())
        {
            // ButtonGestureEngine only passes the text on for a tap.
            if (i.Value == "type_text" && _tuGesture != V2Gesture.Tap && current != "type_text") continue;
            // Which Space to open is only set on the N3 itself.
            if (i.Value == "open_folder" && current != "open_folder") continue;
            if (i.Value == "group_toggle" && _config!.Groups.Any(g => !string.IsNullOrWhiteSpace(g.Name)))
            {
                foreach (var g in _config.Groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)))
                    items.Add(i with { Value = V2GroupPrefix + g.Name, Title = $"{g.Name} on / off", Description = "Turn this device group on or off", Category = "Lights" });
                continue;
            }
            items.Add(i with { Category = V2CatalogCategory(i.Value) });
        }
        return items;
    }

    private void OpenTuCatalog()
    {
        if (_tuCatalog == null || _config == null || _tuCatalog.Visibility == Visibility.Visible) return;
        var combo = TuCombo(_tuButton, _tuGesture);
        string selected = combo.SelectedValue == "group_toggle" ? V2GroupPrefix + combo.SelectedSubTag : combo.SelectedValue;
        string when = _tuGesture switch { V2Gesture.Double => " do when pressed twice?", V2Gesture.Hold => " do when held down?", _ => " do?" };
        _tuCatalog.Show($"What should button {_tuButton + 1}{when}", BuildTuCatalog(), V2ActionCatalogCategories, selected);
        _tuCatalog.Visibility = Visibility.Visible;
        _tuCatalog.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    private void CloseTuCatalog()
    {
        if (_tuCatalog != null) _tuCatalog.Visibility = Visibility.Collapsed;
        if (_tuBarSearch == null) return;
        bool typing = _tuBarSearch.IsKeyboardFocusWithin;
        _tuBarSearch.Text = "";
        if (typing) Keyboard.ClearFocus();
    }

    private void OnTuCatalogChosen(CatalogItem item)
    {
        CloseTuCatalog();
        if (_config != null) ChooseTuAction(item.Value);
    }
}
