using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// The N3 Buttons page around the blueprint drawing:
///   - the Space's name and page controls on top,
///   - the device (every control labelled with what it does) or the Space map,
///   - a command bar below, with a search box and the full action list,
///   - a dock with every Space as a miniature of its keys, and "New Space",
///   - the settings panel, which slides in over the right side when a control is clicked.
/// </summary>
public partial class ButtonsView
{
    private const double V2SidePanelWidth = 404, V2PanelScale = 0.9; // at the normal window size
    private readonly ScaleTransform _v2PanelTransform = new(V2PanelScale, V2PanelScale);
    private Viewbox? _v2SheetBox;
    private const double V2ShrinkMinWidth = 1000; // below this the panel covers the sheet instead of shrinking it
    private static readonly Color V2SelectColor = Color.FromRgb(0xFF, 0xC9, 0x4D);

    private enum V2CatalogMode { Action, Target, NewSpace }

    private Grid? _v2Stage;
    private Border? _v2SheetCard;
    private Grid? _v2SheetHost;
    private Canvas? _v2SheetCanvas;
    private Border? _v2SidePanel;
    private TextBlock? _v2SidePanelTag;
    private bool _v2SidePanelOpen;
    private DispatcherTimer? _v2OpenPanelTimer;
    private ScrollViewer? _v2PanelScroll;
    private TextBlock? _v2NoOptions;
    private CatalogPanel? _v2Catalog;
    private V2CatalogMode _v2CatalogMode;
    private StackPanel? _v2SpaceDock;
    private ScrollViewer? _v2Dock;
    private bool _v2DockCompact; // names only, when the window is short
    private MaterialIcon? _v2SpaceIcon;
    private TextBlock? _v2SpaceTitle;
    private Grid? _v2TopRow;
    private Border? _v2CommandBar;
    private ContentControl? _v2BarIcon;
    private TextBlock? _v2BarLead, _v2BarCurrent, _v2BarPlaceholder, _v2BarAllText;
    private TextBox? _v2BarSearch;
    private StackPanel? _v2BarGestures;
    private Border? _v2BarLook, _v2BarSetup, _v2BarChange;
    private TextBlock? _v2BarSetupText, _v2BarChangeText;
    private SegmentedControl? _v2ViewSwitch;
    private bool _v2MapView;

    // Knobs: true while the panel and bar edit what turning does, false for its press gestures.
    private bool _v2KnobTurn;

    private bool V2EditsKnobTurn => _v2SelectionKind == V2SelectionKind.EncoderPress && _v2KnobTurn;

    // ── Layout ────────────────────────────────────────────────────────

    private FrameworkElement BuildV2ViewSwitch()
    {
        _v2ViewSwitch = new SegmentedControl { AccentColor = ThemeManager.Accent, MinWidth = 190 };
        _v2ViewSwitch.AddSegment("Device", false);
        _v2ViewSwitch.AddSegment("Map", true);
        _v2ViewSwitch.SelectedIndex = 0;
        _v2ViewSwitch.ToolTip = "Device shows one Space. Map shows every Space and which keys open it.";
        _v2ViewSwitch.SelectionChanged += (_, _) => SetV2MapView(_v2ViewSwitch.SelectedTag is true);
        return _v2ViewSwitch;
    }

    /// <summary>Assemble the page. <paramref name="editor"/> is the settings stack shown in the side panel.</summary>
    private void ComposeV2Page(FrameworkElement editor)
    {
        if (_v2Root == null) return;
        _v2Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _v2Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _v2Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _v2Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _v2TopRow = BuildV2TopRow();
        _v2Root.Children.Add(_v2TopRow);

        // The stage has an explicit height (UpdateV2StageSize), so the panel and list can scroll inside it.
        _v2Stage = new Grid { Height = 640 };
        Grid.SetRow(_v2Stage, 1);
        _v2Root.Children.Add(_v2Stage);
        _v2SheetCard = BuildV2HardwareDeviceBody();
        _v2Stage.Children.Add(_v2SheetCard);
        _v2Stage.Children.Add(BuildV2MapCard());
        _v2SidePanel = BuildV2SidePanel(editor);
        _v2Stage.Children.Add(_v2SidePanel);
        _v2Catalog = new CatalogPanel { Visibility = Visibility.Collapsed };
        _v2Catalog.Chosen += OnV2CatalogChosen;
        _v2Catalog.CloseRequested += CloseV2Catalog;
        _v2Stage.Children.Add(_v2Catalog);

        _v2CommandBar = BuildV2CommandBar();
        _v2CommandBar.MouseLeftButtonUp += (_, e) => e.Handled = true; // not the page's background
        Grid.SetRow(_v2CommandBar, 2);
        _v2Root.Children.Add(_v2CommandBar);

        _v2SpaceDock = new StackPanel { Orientation = Orientation.Horizontal };
        _v2Dock = new ScrollViewer
        {
            Content = _v2SpaceDock, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Margin = new Thickness(0, 8, 0, 0),
        };
        _v2Dock.PreviewMouseWheel += (_, e) =>
        {
            if (_v2Dock.ScrollableWidth < 1) return;
            _v2Dock.ScrollToHorizontalOffset(_v2Dock.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        Grid.SetRow(_v2Dock, 3);
        _v2Root.Children.Add(_v2Dock);

        _v2Root.SizeChanged += (_, _) => UpdateV2StageSize();
        ScrollViewer? page = null;
        Window? window = null;
        // Labels and keys don't take keyboard focus, so Escape is caught at the window.
        KeyEventHandler onKey = (_, e) =>
        {
            if (e.Key != Key.Escape || !_v2Root.IsVisible || (!_v2SidePanelOpen && _v2Catalog.Visibility != Visibility.Visible)) return;
            OnV2SheetBackgroundClick();
            e.Handled = true;
        };
        // Any empty spot on the page closes the panel, not just the area around the device.
        MouseButtonEventHandler onPageClick = (_, _) => { if (_v2Root.IsVisible) OnV2SheetBackgroundClick(); };
        SizeChangedEventHandler onPageSize = (_, _) => UpdateV2StageSize();
        _v2Root.Loaded += (_, _) =>
        {
            Unhook();
            page = FindV2PageScroller();
            if (page != null)
            {
                page.SizeChanged += onPageSize;
                page.Background ??= Brushes.Transparent; // so empty areas get clicks
                page.MouseLeftButtonUp += onPageClick;
            }
            window = Window.GetWindow(_v2Root);
            if (window != null) window.PreviewKeyDown += onKey;
            UpdateV2StageSize();
        };
        _v2Root.Unloaded += (_, _) =>
        {
            _v2OpenPanelTimer?.Stop();
            Unhook();
        };

        void Unhook()
        {
            if (page != null)
            {
                page.SizeChanged -= onPageSize;
                page.MouseLeftButtonUp -= onPageClick;
            }
            if (window != null) window.PreviewKeyDown -= onKey;
            page = null;
            window = null;
        }
    }

    private ScrollViewer? FindV2PageScroller()
    {
        for (DependencyObject? d = _v2Root; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer s) return s;
        return null;
    }

    /// <summary>Fill the window with the tabs, stage and command bar.</summary>
    private void UpdateV2StageSize()
    {
        if (_v2Stage == null || _v2Root == null || _v2Root.ActualWidth < 1) return;
        double height = _v2Root.ActualWidth * BpCanvasH / BpCanvasW;
        if (FindV2PageScroller() is { ActualHeight: > 0 } page)
        {
            if (_v2DockCompact != page.ActualHeight < 700)
            {
                _v2DockCompact = !_v2DockCompact;
                RefreshV2FoldersList();
            }
            // DesiredSize includes margins and the scale.
            height = page.ActualHeight - PageHeaderHost.ActualHeight - StreamControllerPanel.Margin.Top
                     - (_v2TopRow?.DesiredSize.Height ?? 0) - (_v2CommandBar?.DesiredSize.Height ?? 0)
                     - (_v2Dock?.DesiredSize.Height ?? 0) - 12;
        }
        height = Math.Max(300, height);
        // Leave some air around the drawing once there is room for it, and don't blow it up in a huge window.
        double drawing = Math.Min(height, Math.Clamp(height * 0.92, 600, 760));
        if (_v2SheetBox != null) _v2SheetBox.MaxHeight = drawing;
        if (_v2MapCanvas != null)
        {
            double map = Math.Max(1, drawing / BpCanvasH * 1.25); // its Viewbox shrinks it again when it has too many Spaces to fit
            _v2MapCanvas.LayoutTransform = new ScaleTransform(map, map);
        }
        if (Math.Abs(_v2Stage.Height - height) > 0.5) _v2Stage.Height = height;
        LayoutV2Stage();
    }

    /// <summary>
    /// With the panel open, the sheet moves over: the knob labels (which would be covered) are
    /// hidden and the device keeps the rest of the width.
    /// </summary>
    private void LayoutV2Stage()
    {
        if (_v2Root == null || _v2SheetHost == null || _v2SheetCanvas == null || _v2Catalog == null) return;
        bool shrink = _v2SidePanelOpen && _v2Root.ActualWidth >= V2ShrinkMinWidth;
        double right = shrink ? V2SidePanelWidth * _v2PanelTransform.ScaleX + 8 : 0;
        _v2SheetHost.Margin = new Thickness(0, 0, right, 0);
        _v2SheetCanvas.Width = shrink ? BpCanvasCompactW : BpCanvasW;
        foreach (var c in _v2Callouts.Where(c => c.Ctl?.EncoderIdx >= 0))
            c.Card.Visibility = c.Line.Visibility = shrink ? Visibility.Collapsed : Visibility.Visible;
        if (_v2MapHost != null) _v2MapHost.Margin = new Thickness(0, 0, right, 0);
        _v2Catalog.Margin = new Thickness(0, 0, right, 0);
    }

    // ── Top row: Spaces and pages ─────────────────────────────────────

    private Grid BuildV2TopRow()
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        _v2SpaceIcon = new MaterialIcon { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(_v2SpaceIcon);
        _v2SpaceTitle = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _v2SpaceTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        title.Children.Add(_v2SpaceTitle);
        row.Children.Add(title);

        var pages = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 3, 0, 0) };
        var nav = BuildV2PageToolbar();
        nav.Margin = new Thickness(0, 0, 10, 0);
        pages.Children.Add(nav);
        var addRemove = BuildV2PageAddRemoveRow();
        addRemove.Margin = new Thickness(0);
        pages.Children.Add(addRemove);
        Grid.SetColumn(pages, 1);
        row.Children.Add(pages);
        return row;
    }

    /// <summary>Rebuild the Space dock. Called on load, navigation and after create / rename / delete.</summary>
    private void RefreshV2FoldersList()
    {
        if (_v2SpaceDock == null || _config == null) return;
        string current = _scActiveFolder ?? "";
        if (_v2SpaceTitle != null) _v2SpaceTitle.Text = current.Length == 0 ? "Home" : current;
        if (_v2SpaceIcon != null)
        {
            _v2SpaceIcon.Kind = V2SpaceIcon(current);
            _v2SpaceIcon.Foreground = new SolidColorBrush(V2StageColor);
        }
        _v2SpaceDock.Children.Clear();
        _v2SpaceDock.Children.Add(BuildV2SpaceTab(null));
        foreach (var folder in _config.N3.Folders)
            _v2SpaceDock.Children.Add(BuildV2SpaceTab(folder));

        var plus = UiKit.Icon(MaterialIconKind.Plus, 15, "AccentBrush");
        var text = new TextBlock { Text = "New Space", FontSize = 12.5, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5, 16, 5), VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(plus);
        content.Children.Add(text);
        var outline = new Rectangle
        {
            RadiusX = 12, RadiusY = 12, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 },
            Stroke = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x88)), Fill = Brushes.Transparent,
        };
        var add = new Grid { Cursor = Cursors.Hand, ToolTip = "Start with an empty Space or a ready-made one" };
        add.Children.Add(outline);
        add.Children.Add(content);
        add.MouseEnter += (_, _) => outline.Fill = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x18));
        add.MouseLeave += (_, _) => outline.Fill = Brushes.Transparent;
        add.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenV2Catalog(V2CatalogMode.NewSpace); };
        _v2SpaceDock.Children.Add(add);
    }

    /// <summary>The first page of a Space as six tiny keys. New pictures are drawn when the UI is idle.</summary>
    private Grid BuildV2MiniKeys(ButtonFolderConfig? folder)
    {
        const double size = 26, step = 30;
        string space = folder?.Name ?? "";
        bool back = folder?.BackKeyEnabled == true;
        var keys = folder?.DisplayKeys ?? _config!.N3.DisplayKeys;
        var grid = new Grid { Width = 3 * step - 4, Height = 2 * step - 4, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < StreamControllerKeysPerPage; i++)
        {
            int slot = i;
            var key = back && slot == 0 ? App.BuildBackKeyDisplay() : keys.FirstOrDefault(k => k.Idx == slot - (back ? 1 : 0));
            var image = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            grid.Children.Add(new Border
            {
                Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(slot % 3 * step, slot / 3 * step, 0, 0), Background = new SolidColorBrush(Color.FromRgb(0x05, 0x07, 0x0A)),
                Clip = new RectangleGeometry(new Rect(0, 0, size, size), 6, 6), Child = image,
            });
            if (_v2MapThumbs.TryGetValue($"{space}|{slot}", out var known)) image.Source = known.Image;
            // Settings load before the page is first opened, so wait until the picture can be seen.
            image.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (image.IsVisible) image.Source = V2MapThumb(space, slot, key, live: false);
            });
        }
        return grid;
    }

    /// <summary>folder == null is Home, which can't be renamed or deleted.</summary>
    private Border BuildV2SpaceTab(ButtonFolderConfig? folder)
    {
        string space = folder?.Name ?? "";
        bool on = (_scActiveFolder ?? "") == space;
        var color = V2SpaceColor(space);

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new MaterialIcon
        {
            Kind = V2SpaceIcon(space), Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(color),
        });
        var name = new TextBlock
        {
            Text = folder?.Name ?? "Home", FontSize = 12.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, on ? "TextPrimaryBrush" : "TextSecBrush");
        content.Children.Add(name);

        UIElement body = content;
        if (!_v2DockCompact)
        {
            name.MaxWidth = 100;
            content.Margin = new Thickness(0, 7, 0, 0);
            var stack = new StackPanel { MinWidth = 104 };
            stack.Children.Add(BuildV2MiniKeys(folder));
            stack.Children.Add(content);
            body = stack;
        }
        var tab = new Border
        {
            Padding = _v2DockCompact ? new Thickness(10, 4, 11, 4) : new Thickness(10, 9, 10, 7), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(_v2DockCompact ? 9 : 14),
            BorderThickness = new Thickness(_v2DockCompact ? 1 : 1.5), Cursor = Cursors.Hand, Child = body,
        };
        if (folder != null)
        {
            IReadOnlyList<GlassMenuItem> Menu() => new[]
            {
                new GlassMenuItem("Rename", MaterialIconKind.PencilOutline, () => RenameV2Space(folder)),
                GlassMenuItem.Sep,
                new GlassMenuItem("Delete", MaterialIconKind.TrashCanOutline, () => DeleteV2Space(folder), IsDanger: true),
            };
            tab.MouseRightButtonUp += (_, e) => { e.Handled = true; GlassContextMenuHost.Show(tab, Menu()); };
            if (on)
            {
                var more = UiKit.MoreButton(Menu, "Rename or delete this Space");
                more.Width = more.Height = 20;
                more.Margin = new Thickness(6, -2, -6, -2);
                content.Children.Add(more);
            }
        }

        void Paint(bool hover)
        {
            if (on)
            {
                tab.Background = new SolidColorBrush(ThemeManager.WithAlpha(color, 0x26));
                tab.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, 0xAA));
                return;
            }
            tab.SetResourceReference(Border.BackgroundProperty, hover ? "InputBgBrush" : "CardBgBrush");
            tab.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        Paint(false);
        tab.MouseEnter += (_, _) => Paint(true);
        tab.MouseLeave += (_, _) => Paint(false);
        tab.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            CloseV2Catalog();
            NavigateToFolderInEditor(space);
        };
        return tab;
    }

    private Color V2SpaceColor(string space)
    {
        if (space.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return BpSpotifyGreen;
        int i = _config?.N3.Folders.FindIndex(f => f.Name == space) ?? -1;
        return i < 0 ? ThemeManager.Accent : V2SpacePalette[i % V2SpacePalette.Length];
    }

    private static MaterialIconKind V2SpaceIcon(string space)
    {
        var s = space.ToLowerInvariant();
        return s is "" or "home" ? MaterialIconKind.HomeOutline
            : s.Contains("spotify") ? MaterialIconKind.Spotify
            : s.Contains("discord") ? MaterialIconKind.Headset
            : s.Contains("effect") || s.Contains("fx") ? MaterialIconKind.CreationOutline
            : s.Contains("light") || s.Contains("rgb") ? MaterialIconKind.LightbulbOutline
            : s.Contains("music") || s.Contains("podcast") || s.Contains("pocket") || s.Contains("media") ? MaterialIconKind.PlaylistMusic
            : s.Contains("audio") ? MaterialIconKind.TuneVertical
            : s.Contains("app") ? MaterialIconKind.AppsBox
            : s.Contains("system") ? MaterialIconKind.Cog
            : s.Contains("game") ? MaterialIconKind.GamepadVariant
            : MaterialIconKind.ViewDashboardOutline;
    }

    // ── Side panel ────────────────────────────────────────────────────

    private Border BuildV2SidePanel(FrameworkElement editor)
    {
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _v2SidePanelTag = new TextBlock
        {
            FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _v2SidePanelTag.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        head.Children.Add(_v2SidePanelTag);
        var done = BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, CloseV2SidePanel, out _);
        done.ToolTip = "Close this panel. Changes are already saved.";
        Grid.SetColumn(done, 1);
        head.Children.Add(done);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = editor, Margin = new Thickness(0, 0, 4, 8) };
        editor.Margin = new Thickness(16, 4, 12, 8);
        _v2PanelScroll = scroll;
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(head);
        Grid.SetRow(scroll, 1);
        body.Children.Add(scroll);

        var panel = new Border
        {
            Width = V2SidePanelWidth, LayoutTransform = _v2PanelTransform, HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1), Child = body, Visibility = Visibility.Collapsed,
            RenderTransform = new TranslateTransform(),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        panel.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return panel;
    }

    /// <summary>Bar buttons: show the panel on a tab (0 = icon and text, 2 = the action's options), or close it when that is already showing.</summary>
    private void ToggleV2SidePanel(int tab)
    {
        CloseV2Catalog();
        if (_v2SidePanelOpen && _v2RightTabIndex == tab)
        {
            CloseV2SidePanel();
            return;
        }
        ShowV2PanelFace(tab);
        OpenV2SidePanel();
    }

    private void ShowV2PanelFace(int tab)
    {
        _v2RightTabIndex = tab;
        ApplyV2RightTabSelection();
        RefreshV2CommandBar(); // the panel's title
    }

    /// <summary>A clicked key shows its icon and text, or what its action still needs. Buttons and knobs only have options.</summary>
    private int V2PanelFaceForSelection() =>
        _v2SelectionKind != V2SelectionKind.LcdKey || V2MissingSetup(V2SelectedButton(), _v2Gesture) != null ? 2 : 0;

    /// <summary>A button whose action has nothing to set. Screen keys always have an icon and text.</summary>
    private bool V2PanelIsEmpty => _v2SelectionKind != V2SelectionKind.LcdKey && _v2NoOptions?.Visibility == Visibility.Visible;

    /// <summary>
    /// A control was clicked: show its settings. Opening moves the device over, so a key that
    /// reacts to a double-click waits until the second click can no longer come.
    /// </summary>
    private void OpenV2PanelForSelection(bool waitForDoubleClick = false)
    {
        _v2OpenPanelTimer?.Stop();
        ShowV2PanelFace(V2PanelFaceForSelection());
        if (V2PanelIsEmpty)
        {
            CloseV2SidePanel();
            return;
        }
        if (_v2SidePanelOpen)
        {
            // Another control's settings: start at the top, with a short fade so the change is noticed.
            _v2PanelScroll?.ScrollToTop();
            _v2PanelScroll?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(160)));
            return;
        }
        if (!waitForDoubleClick)
        {
            OpenV2SidePanel();
            return;
        }
        if (_v2OpenPanelTimer == null)
        {
            _v2OpenPanelTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };
            _v2OpenPanelTimer.Tick += (_, _) =>
            {
                _v2OpenPanelTimer.Stop();
                OpenV2SidePanel();
            };
        }
        _v2OpenPanelTimer.Start();
    }

    /// <summary>Lay the stage out for the panel's new state and let the device glide to its new place.</summary>
    private void SlideV2Stage()
    {
        if (_v2SheetBox == null || _v2SheetCard == null || _v2KeyTiles.Count == 0 || !_v2SheetBox.IsVisible)
        {
            LayoutV2Stage();
            return;
        }
        double X() => _v2KeyTiles[0].TranslatePoint(new Point(), _v2SheetCard).X;
        double before = X();
        _v2SheetBox.RenderTransform = Transform.Identity;
        LayoutV2Stage();
        _v2SheetCard.UpdateLayout();
        double shift = before - X();
        if (Math.Abs(shift) < 1) return;
        var move = new TranslateTransform();
        var glide = new DoubleAnimation(shift, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        glide.Completed += (_, _) =>
        {
            if (_v2SheetBox.RenderTransform != move) return; // a newer glide took over
            _v2SheetBox.RenderTransform = Transform.Identity;
            _v2SheetCanvas?.InvalidateArrange(); // line the outlines up with the pixels again
        };
        _v2SheetBox.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, glide);
    }

    /// <summary>Slide the settings of the selected control in.</summary>
    private void OpenV2SidePanel()
    {
        _v2OpenPanelTimer?.Stop();
        if (_v2SidePanelOpen || _v2SidePanel == null) return;
        _v2SidePanelOpen = true;
        _v2SidePanel.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(180);
        ((TranslateTransform)_v2SidePanel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(70, 0, time) { EasingFunction = ease });
        _v2SidePanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        _v2SidePanel.IsHitTestVisible = true;
        _v2PanelScroll?.ScrollToTop();
        SlideV2Stage();
        RefreshV2CommandBar();
    }

    private void CloseV2SidePanel()
    {
        _v2OpenPanelTimer?.Stop();
        if (!_v2SidePanelOpen || _v2SidePanel == null) return;
        Keyboard.ClearFocus(); // commits a text box that saves on LostFocus
        _v2SidePanelOpen = false;
        _v2SidePanel.IsHitTestVisible = false;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var time = TimeSpan.FromMilliseconds(130);
        var fade = new DoubleAnimation(0, time) { EasingFunction = ease };
        fade.Completed += (_, _) => { if (!_v2SidePanelOpen) _v2SidePanel.Visibility = Visibility.Collapsed; };
        ((TranslateTransform)_v2SidePanel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(50, time) { EasingFunction = ease });
        _v2SidePanel.BeginAnimation(OpacityProperty, fade);
        SlideV2Stage();
        RefreshV2CommandBar();
    }

    /// <summary>An empty spot or Escape: close the list if it's open, otherwise the panel.</summary>
    private void OnV2SheetBackgroundClick()
    {
        if (_v2Catalog?.Visibility == Visibility.Visible) CloseV2Catalog();
        else CloseV2SidePanel();
    }

    // ── Command bar ───────────────────────────────────────────────────

    private Border BuildV2CommandBar()
    {
        var row = new Grid();
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        _v2BarIcon = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_v2BarIcon);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 14, 0), MaxWidth = 230 };
        _v2BarLead = UiKit.MutedText("", 11);
        _v2BarLead.Margin = new Thickness(0);
        names.Children.Add(_v2BarLead);
        _v2BarCurrent = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _v2BarCurrent.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        names.Children.Add(_v2BarCurrent);
        Grid.SetColumn(names, 1);
        row.Children.Add(names);

        _v2BarGestures = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        Grid.SetColumn(_v2BarGestures, 2);
        row.Children.Add(_v2BarGestures);

        // Search box: typing or clicking opens the list, so nobody has to know what to type.
        _v2BarSearch = new TextBox
        {
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 13, Padding = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        _v2BarSearch.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _v2BarSearch.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimaryBrush");
        _v2BarPlaceholder = UiKit.MutedText("", 13);
        _v2BarPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        _v2BarPlaceholder.Margin = new Thickness(2, 0, 0, 0);
        _v2BarPlaceholder.IsHitTestVisible = false;
        _v2BarPlaceholder.TextTrimming = TextTrimming.CharacterEllipsis;
        var searchRow = new Grid();
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var glass = UiKit.Icon(MaterialIconKind.Magnify, 17);
        glass.Margin = new Thickness(0, 0, 8, 0);
        searchRow.Children.Add(glass);
        Grid.SetColumn(_v2BarSearch, 1);
        Grid.SetColumn(_v2BarPlaceholder, 1);
        searchRow.Children.Add(_v2BarPlaceholder);
        searchRow.Children.Add(_v2BarSearch);
        var searchHost = new Border
        {
            Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(11, 0, 11, 0),
            Child = searchRow, Cursor = Cursors.IBeam, Background = Brushes.Transparent,
        };
        searchHost.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        searchHost.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        searchHost.PreviewMouseLeftButtonUp += (_, _) =>
        {
            _v2BarSearch.Focus();
            OpenV2SelectionCatalog();
        };
        _v2BarSearch.TextChanged += (_, _) =>
        {
            _v2BarPlaceholder.Visibility = _v2BarSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_v2BarSearch.Text.Length > 0) OpenV2SelectionCatalog();
            _v2Catalog?.Filter(_v2BarSearch.Text);
        };
        _v2BarSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _v2Catalog?.Visibility != Visibility.Visible) return;
            e.Handled = true;
            if (_v2Catalog.FirstMatch is { } first) OnV2CatalogChosen(first);
        };
        Grid.SetColumn(searchHost, 3);
        row.Children.Add(searchHost);

        // The next step for an action that can't do anything yet: record its keys, choose its app…
        _v2BarSetup = BuildV2BarButton(MaterialIconKind.AlertCircleOutline, "", filled: true, StartV2Setup, out _v2BarSetupText);
        _v2BarSetup.Background = new SolidColorBrush(V2MissingColor);
        _v2BarSetupText.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x08));
        ((MaterialIcon)((StackPanel)_v2BarSetup.Child).Children[0]).Foreground = _v2BarSetupText.Foreground;
        _v2BarSetup.Margin = new Thickness(8, 0, 0, 0);
        _v2BarSetup.ToolTip = "This action doesn't do anything until you set this";
        Grid.SetColumn(_v2BarSetup, 4);
        row.Children.Add(_v2BarSetup);
        // Once that's done the same spot changes it: "Change app", "Change keys", "Knob options"…
        _v2BarChange = BuildV2BarButton(MaterialIconKind.PencilOutline, "", filled: false, () => StartV2Setup(), out _v2BarChangeText);
        _v2BarChange.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_v2BarChange, 4);
        row.Children.Add(_v2BarChange);

        _v2BarLook = BuildV2BarButton(MaterialIconKind.PaletteOutline, "Icon and text", filled: false, () => ToggleV2SidePanel(0), out _);
        _v2BarLook.Margin = new Thickness(8, 0, 0, 0);
        _v2BarLook.ToolTip = "Change the picture, title and colors on this key, or show a clock or live info";
        Grid.SetColumn(_v2BarLook, 5);
        row.Children.Add(_v2BarLook);


        var all = BuildV2BarButton(MaterialIconKind.ViewGridOutline, "All actions", filled: true, () =>
        {
            if (_v2Catalog?.Visibility == Visibility.Visible && _v2CatalogMode != V2CatalogMode.NewSpace) CloseV2Catalog();
            else OpenV2SelectionCatalog();
        }, out _v2BarAllText);
        all.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(all, 7);
        row.Children.Add(all);

        var bar = new Border
        {
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 6, 8, 6), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1), Child = row,
        };
        bar.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return bar;
    }

    private static void SetV2BarButtonOn(Border? button, bool on)
    {
        if (on && button != null) button.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2A));
        else button?.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
    }

    internal static Border BuildV2BarButton(MaterialIconKind kind, string label, bool filled, Action onClick, out TextBlock text)
    {
        var icon = new MaterialIcon { Kind = kind, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        text = new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var button = new Border
        {
            Height = 32, Padding = new Thickness(11, 0, 12, 0), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(filled ? 0 : 1),
            Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
        };
        if (filled)
        {
            // Dark text on light accents, white on dark ones.
            var a = ThemeManager.Accent;
            bool light = 0.299 * a.R + 0.587 * a.G + 0.114 * a.B > 150;
            var ink = new SolidColorBrush(light ? Color.FromRgb(0x0B, 0x12, 0x1A) : Colors.White);
            icon.Foreground = text.Foreground = ink;
            button.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            button.MouseEnter += (_, _) => button.Opacity = 0.88;
            button.MouseLeave += (_, _) => button.Opacity = 1;
        }
        else
        {
            icon.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            button.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            button.MouseEnter += (_, _) => button.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            button.MouseLeave += (_, _) => button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        }
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(text);
        button.Child = content;
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return button;
    }

    /// <summary>"Key 1", "Button 2", "Big knob": the name used across the page for the selected control.</summary>
    private string V2SelectionName()
    {
        if (_v2SelectionKind == V2SelectionKind.EncoderPress)
            return V2KnobName(_scSelectedButtonIdx - StreamControllerEncoderPressBase);
        if (_v2SelectionKind == V2SelectionKind.SideButton)
            return $"Button {_scSelectedButtonIdx - StreamControllerSideButtonBase + 1}";
        int slot = _scSelectedButtonIdx - PagedDisplayKeyBase + (IsBackKeyShown ? 1 : 0);
        return $"Key {slot + 1}";
    }

    internal static string V2KnobName(int encoderIdx) => encoderIdx switch
    {
        V2BigKnobEncoder => "Big knob",
        0 => "Left knob",
        _ => "Right knob",
    };

    private ButtonConfig? V2SelectedButton() =>
        GetOwningButtonList().FirstOrDefault(b => b.Idx == _scSelectedButtonIdx);

    /// <summary>Bring the command bar, panel title and knob sections in line with the selection.</summary>
    private void RefreshV2CommandBar()
    {
        if (_config == null || _v2BarIcon == null || _v2BarLead == null || _v2BarCurrent == null || _v2BarGestures == null) return;

        string name = V2SelectionName();
        bool knob = _v2SelectionKind == V2SelectionKind.EncoderPress;
        bool turn = V2EditsKnobTurn;
        MaterialIconKind? kind;
        Color color;
        if (turn)
        {
            string? target = GetEffectiveEditorEncoderBinding(SelectedN3EncoderIndex)?.Target;
            (kind, color) = V2TargetLook(target);
            _v2BarLead.Text = $"{name} controls";
            _v2BarCurrent.Text = kind == null ? "Nothing yet" : V2TargetTitle(target);
        }
        else
        {
            var button = V2SelectedButton();
            string action = button == null ? "none" : GetGestureAction(button);
            (kind, color) = V2ActionLook(action, button == null ? "" : GetGestureFolderName(button));
            string gesture = !SelectionSupportsGestures() ? "" : _v2Gesture switch
            {
                V2Gesture.Double => ", pressed twice,",
                V2Gesture.Hold => ", held down,",
                _ => knob ? ", pressed," : "",
            };
            _v2BarLead.Text = $"{name}{gesture} should";
            _v2BarCurrent.Text = kind == null ? "Do nothing yet" : V2ActionText(button, _v2Gesture);
        }
        _v2BarCurrent.ToolTip = _v2BarCurrent.Text;
        _v2BarIcon.Content = GridPicker.BuildTile(kind ?? MaterialIconKind.Plus, null, null, kind == null ? Color.FromRgb(0x8A, 0x96, 0xA3) : color, 32);

        if (_v2BarPlaceholder != null) _v2BarPlaceholder.Text = turn ? "Type what to control, like \u201Cdiscord\u201D" : "Type what you want, like \u201Cmute discord\u201D";
        if (_v2BarAllText != null) _v2BarAllText.Text = turn ? "All controls" : "All actions";
        if (_v2BarLook != null) _v2BarLook.Visibility = _v2SelectionKind == V2SelectionKind.LcdKey ? Visibility.Visible : Visibility.Collapsed;

        var selected = turn ? null : V2SelectedButton();
        var missing = V2MissingSetup(selected, _v2Gesture);
        string? change = turn ? "Knob options" : missing != null || selected == null ? null : V2SetupLabels(GetGestureAction(selected))?.Change;
        bool noOptions = change == null && missing == null;
        // Open Space and Screenshot show a card of their own.
        string set = selected == null ? "none" : GetGestureAction(selected);
        bool emptyPanel = noOptions && set is not ("open_folder" or "screenshot");
        if (emptyPanel && _v2SelectionKind == V2SelectionKind.SideButton) change = "Rename";
        if (_v2BarSetup != null) _v2BarSetup.Visibility = missing != null ? Visibility.Visible : Visibility.Collapsed;
        if (_v2BarSetupText != null) _v2BarSetupText.Text = missing?.Do ?? "";
        if (_v2BarChangeText != null) _v2BarChangeText.Text = change ?? "";
        if (_v2BarChange != null)
        {
            _v2BarChange.Visibility = change != null ? Visibility.Visible : Visibility.Collapsed;
            _v2BarChange.ToolTip = turn ? "Name, sensitivity and range, and whether this Space has its own" : null;
        }
        // A key whose action has no options goes back to its icon and text.
        if (noOptions && _v2RightTabIndex == 2 && _v2SelectionKind == V2SelectionKind.LcdKey)
        {
            _v2RightTabIndex = 0;
            ApplyV2RightTabSelection();
        }
        if (_v2NoOptions != null)
        {
            bool nothing = set is "" or "none";
            _v2NoOptions.Text = nothing ? "Nothing is set yet. Pick an action in the bar below." : "This action has nothing else to set.";
            _v2NoOptions.Visibility = emptyPanel ? Visibility.Visible : Visibility.Collapsed;
        }
        // The button whose settings are showing stays lit.
        SetV2BarButtonOn(_v2BarLook, _v2SidePanelOpen && _v2RightTabIndex != 2);
        SetV2BarButtonOn(_v2BarChange, _v2SidePanelOpen && _v2RightTabIndex == 2);

        _v2BarGestures.Children.Clear();
        if (SelectionSupportsGestures())
        {
            if (knob) AddV2BarGesture("Turn", turn, () => SetV2KnobTurn(true));
            foreach (var (gesture, label) in new[] { (V2Gesture.Tap, knob ? "Press" : "Tap"), (V2Gesture.Double, "Double"), (V2Gesture.Hold, "Hold") })
                AddV2BarGesture(label, !turn && _v2Gesture == gesture, () => { SetV2KnobTurn(false); SwitchV2Gesture(gesture); });
        }
        _v2BarGestures.Visibility = _v2BarGestures.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_v2SidePanelTag != null)
        {
            string about = turn ? "knob options" : _v2RightTabIndex == 2 ? _v2BarCurrent.Text : "icon and text";
            _v2SidePanelTag.Text = $"{name} \u00B7 {about}";
        }

        // Knobs: what turning does and what pressing does are separate; show the one being edited.
        if (_v2EncoderRotationCard != null) _v2EncoderRotationCard.Visibility = turn ? Visibility.Visible : Visibility.Collapsed;
        if (turn && !_v2EncoderRotationExpanded) SetV2EncoderRotationExpanded(true);
        if (_v2ActionPicker != null) _v2ActionPicker.Visibility = turn || _v2NoOptions?.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddV2BarGesture(string label, bool on, Action onClick)
    {
        var text = new TextBlock { Text = label, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
        if (on) text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        else text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        var chip = new Border
        {
            Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(0, 0, 3, 0), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Child = text,
            Background = on ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2A)) : Brushes.Transparent,
        };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseV2Catalog();
            onClick();
            OpenV2PanelForSelection();
        };
        _v2BarGestures!.Children.Add(chip);
    }

    private void SetV2KnobTurn(bool turn)
    {
        if (_v2SelectionKind != V2SelectionKind.EncoderPress || _v2KnobTurn == turn) return;
        _v2KnobTurn = turn;
        RefreshV2CommandBar();
    }

    // ── Unfinished actions ────────────────────────────────────────────

    private static readonly Color V2MissingColor = Color.FromRgb(0xFF, 0x9E, 0x55);

    /// <summary>What an action still needs before it can do anything (label text, button text), or null when it's ready.</summary>
    private static (string Says, string Do)? V2MissingSetup(ButtonConfig? b, V2Gesture gesture)
    {
        if (b == null) return null;
        var (action, path, macro, device, profile) = gesture switch
        {
            V2Gesture.Double => (b.DoublePressAction, b.DoublePressPath, b.DoublePressMacroKeys, b.DoublePressDeviceId, b.DoublePressProfileName),
            V2Gesture.Hold => (b.HoldAction, b.HoldPath, b.HoldMacroKeys, b.HoldDeviceId, b.HoldProfileName),
            _ => (b.Action, b.Path, b.MacroKeys, b.DeviceId, b.ProfileName),
        };
        static bool No(string? s) => string.IsNullOrWhiteSpace(s);
        bool missing = action switch
        {
            "macro" or "macro_hold" => No(macro),
            "type_text" => No(b.TextSnippet),
            "select_output" or "select_input" or "mute_device" or "mute_input_device" => No(device),
            "switch_profile" => No(profile) && No(b.ProfileName),
            "multi_action" => b.ActionSequence.Count == 0,
            "toggle_action" => b.ToggleActionA is null or "" or "none" && b.ToggleActionB is null or "" or "none",
            "signalrgb_effect_cycle" or "signalrgb_restore" or "mute_app_group" or "add_active_app_to_group"
                or "room_vu_fill" or "room_music_reactive" or "room_light" or "room_screen_sound" or "fan_mode" => false, // work without a choice
            "spotify_playlist" => !AmpUp.Core.Services.SpotifyLink.TryParse(path, out _, out _),
            _ => No(path),
        };
        return missing && V2SetupLabels(action) is { } text ? (text.Missing, text.Choose) : null;
    }

    /// <summary>Wording for an action that has something to set, or null when there is nothing to it.</summary>
    private static (string Missing, string Choose, string Change)? V2SetupLabels(string? action) => action switch
    {
        "macro" or "macro_hold" => ("No keys recorded yet", "Record keys", "Change keys"),
        "launch_exe" or "close_program" or "mute_program" => ("No app chosen yet", "Choose app", "Change app"),
        "spotify_playlist" => ("No playlist chosen yet", "Choose playlist", "Change playlist"),
        "open_url" => ("No address yet", "Add address", "Change address"),
        "type_text" => ("No text yet", "Write text", "Change text"),
        "select_output" or "select_input" or "mute_device" or "mute_input_device" => ("No device chosen yet", "Choose device", "Change device"),
        "switch_profile" => ("No profile chosen yet", "Choose profile", "Change profile"),
        "group_toggle" => ("No group chosen yet", "Choose group", "Change group"),
        "room_effect" or "signalrgb_effect" => ("No effect chosen yet", "Choose effect", "Change effect"),
        "room_vu_fill" => ("", "", "Change mode"),
        "room_music_reactive" => ("", "", "Change style"),
        "room_light" => ("", "", "Change white"),
        "fan_mode" => ("", "", "Change mode"),
        "room_screen_sound" => ("", "", "Change sound"),
        "signalrgb_effect_cycle" => ("", "", "Choose effects"),
        "signalrgb_restore" => ("", "", "Backup effect"),
        "mute_app_group" or "add_active_app_to_group" => ("", "", "Change knob"),
        "govee_toggle" => ("No light chosen yet", "Choose light", "Change light"),
        "govee_color" => ("No light chosen yet", "Choose light", "Change color"),
        "ha_toggle" or "ha_scene" or "ha_color" or "ha_color_temp" or "ha_service" => ("Nothing chosen yet", "Choose device", "Change device"),
        "obs_scene" => ("No scene chosen yet", "Choose scene", "Change scene"),
        "obs_mute" or "obs_source_toggle" or "obs_filter_toggle" => ("No source chosen yet", "Choose source", "Change source"),
        "vm_mute_strip" or "vm_mute_bus" => ("No channel chosen yet", "Choose channel", "Change channel"),
        "discord_join_voice" => ("No channel chosen yet", "Add channel ID", "Change channel"),
        "sc_go_to_page" => ("No page chosen yet", "Choose page", "Change page"),
        "multi_action" => ("No steps yet", "Add steps", "Edit steps"),
        "toggle_action" => ("No actions chosen yet", "Choose actions", "Change actions"),
        _ => null,
    };

    /// <summary>"ctrl+shift+m wait:500 f13" as "Ctrl+Shift+M, F13".</summary>
    private static string V2KeysText(string macro) => string.Join(", ", macro
        .Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
        .Where(step => !step.StartsWith("wait:", StringComparison.OrdinalIgnoreCase))
        .Select(step => string.Join("+", step.Split('+').Select(k => k.Length == 0 ? k : char.ToUpperInvariant(k[0]) + k[1..]))));

    /// <summary>What a gesture does, for a label: the missing step, the recorded keys, or the action's name.</summary>
    private string V2LabelText(ButtonConfig? button, V2Gesture gesture)
    {
        if (V2MissingSetup(button, gesture) is { } missing) return missing.Says;
        string? keys = gesture switch
        {
            V2Gesture.Double => button?.DoublePressAction is "macro" or "macro_hold" ? button.DoublePressMacroKeys : null,
            V2Gesture.Hold => button?.HoldAction is "macro" or "macro_hold" ? button.HoldMacroKeys : null,
            _ => button?.Action is "macro" or "macro_hold" ? button.MacroKeys : null,
        };
        return string.IsNullOrWhiteSpace(keys) ? V2ActionText(button, gesture) : "Keys: " + V2KeysText(keys);
    }

    /// <summary>Keystrokes go straight to the recorder, playlists to their covers and groups to the list; everything else is set in the panel.</summary>
    private void StartV2Setup()
    {
        CloseV2Catalog();
        var button = V2EditsKnobTurn ? null : V2SelectedButton();
        if (button != null && GetGestureAction(button) == "group_toggle" && _v2BarSearch != null)
        {
            _v2BarSearch.Text = "device group"; // opens the list on the groups
            return;
        }
        if (button != null && GetGestureAction(button) == "spotify_playlist" && _scAppChip is AppPathPicker playlists)
        {
            playlists.PickPlaylist();
            return;
        }
        if (button == null || _v2CommandBar == null || GetGestureAction(button) is not ("macro" or "macro_hold"))
        {
            // The orange next step only ever opens: the panel may already be showing it.
            if (!_v2SidePanelOpen || _v2RightTabIndex != 2 || V2MissingSetup(button, _v2Gesture) == null) ToggleV2SidePanel(2);
            if (_v2SidePanelOpen && V2PanelIsEmpty) StartRename(_v2HeaderBox);
            return;
        }
        if (KeyCaptureDialog.Capture(_v2CommandBar, GetGestureMacroKeys(button)) is { } keys) SaveV2Keys(button, keys);
    }

    private void SaveV2Keys(ButtonConfig button, string keys)
    {
        SetGestureMacroKeys(button, keys);
        LoadStreamControllerConfig(); // also fills the text box the save reads from
        QueueSave();
    }

    // ── Names, icons and colors ───────────────────────────────────────

    /// <summary>Icon and color of an action; no icon when nothing is assigned.</summary>
    private (MaterialIconKind? Kind, Color Color) V2ActionLook(string? action, string space)
    {
        if (string.IsNullOrWhiteSpace(action) || action == "none") return (null, ThemeManager.Accent);
        if (action == "open_folder") return (V2SpaceIcon(space), V2SpaceColor(space));
        return (BlueprintActionIcon(action), ActionColors.GetValueOrDefault(action, ThemeManager.Accent));
    }

    private (MaterialIconKind? Kind, Color Color) V2TargetLook(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target == "none") return (null, ThemeManager.Accent);
        var item = V2TargetItem(target);
        return item != null ? (item.Kind, item.Color) : (BlueprintTargetIcon(target), ThemeManager.Accent);
    }

    private string V2TargetTitle(string? target) => V2TargetItem(target)?.Title ?? FormatN3EncoderTarget(target);

    private List<CatalogItem>? _v2TargetItems;
    private CatalogItem? V2TargetItem(string? target)
    {
        _v2TargetItems ??= _v2EncoderTargetPicker?.GetCatalog();
        return _v2TargetItems?.FirstOrDefault(i => string.Equals(i.Value, target, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Plain text for what a gesture does: "Open Lights", "Spotify: Next Track"…</summary>
    private string V2ActionText(ButtonConfig? button, V2Gesture gesture)
    {
        if (button == null) return "Nothing yet";
        var (action, space) = gesture switch
        {
            V2Gesture.Double => (button.DoublePressAction, button.DoublePressFolderName),
            V2Gesture.Hold => (button.HoldAction, button.HoldFolderName),
            _ => (button.Action, button.FolderName),
        };
        if (string.IsNullOrWhiteSpace(action) || action == "none") return "Nothing yet";
        if (action == "open_folder")
        {
            if (string.IsNullOrEmpty(space) && gesture != V2Gesture.Tap) space = button.FolderName;
            return $"Open {(string.IsNullOrEmpty(space) ? "Home" : space)}";
        }
        if (action == "group_toggle")
        {
            string? group = gesture switch { V2Gesture.Double => button.DoublePressPath, V2Gesture.Hold => button.HoldPath, _ => button.Path };
            if (!string.IsNullOrWhiteSpace(group)) return $"{group} on / off";
        }
        if (action == "spotify_playlist")
        {
            string playlist = AmpUp.Core.Services.SpotifyLink.NameOf(gesture switch { V2Gesture.Double => button.DoublePressPath, V2Gesture.Hold => button.HoldPath, _ => button.Path });
            if (playlist.Length > 0) return $"Play {playlist}";
        }
        string text = gesture == V2Gesture.Tap ? GetStreamActionDisplay(button) : GetStreamActionDisplay(action);
        return text.StartsWith("SC: ", StringComparison.Ordinal) ? text[4..] : text;
    }

    // ── The list ──────────────────────────────────────────────────────

    private static readonly CatalogCategory[] V2ActionCatalogCategories =
    {
        new("Spaces", MaterialIconKind.ViewDashboardOutline, Color.FromRgb(0x42, 0xA5, 0xF5)),
        new("Media", MaterialIconKind.MusicNote, Color.FromRgb(0x00, 0xE6, 0x76)),
        new("Mute", MaterialIconKind.VolumeOff, Color.FromRgb(0xFF, 0x52, 0x52)),
        new("Apps", MaterialIconKind.AppsBox, Color.FromRgb(0x44, 0x8A, 0xFF)),
        new("Speakers and mics", MaterialIconKind.Speaker, Color.FromRgb(0xB3, 0x88, 0xFF)),
        new("Keyboard", MaterialIconKind.Keyboard, Color.FromRgb(0xFF, 0xD5, 0x4F)),
        new("Lights", MaterialIconKind.LightbulbOutline, Color.FromRgb(0xE8, 0x6F, 0xFF)),
        new("Spotify", MaterialIconKind.Spotify, BpSpotifyGreen),
        new("Pocket Casts", MaterialIconKind.Podcast, Color.FromRgb(0xF4, 0x3E, 0x37)),
        new("OBS", MaterialIconKind.Broadcast, Color.FromRgb(0x7C, 0x4D, 0xFF)),
        new("Discord", MaterialIconKind.Headset, Color.FromRgb(0x58, 0x65, 0xF2)),
        new("Govee", MaterialIconKind.Lightbulb, Color.FromRgb(0x66, 0xBB, 0x6A)),
        new("Home Assistant", MaterialIconKind.HomeAssistant, Color.FromRgb(0x26, 0xC6, 0xDA)),
        new("SignalRGB", MaterialIconKind.AutoFix, Color.FromRgb(0xFF, 0x9E, 0x55)),
        new("Chrome", MaterialIconKind.GoogleChrome, Color.FromRgb(0x42, 0x85, 0xF4)),
        new("VoiceMeeter", MaterialIconKind.TuneVertical, Color.FromRgb(0x4D, 0xD0, 0xE1)),
        new("Profiles and pages", MaterialIconKind.BookOpenPageVariantOutline, Color.FromRgb(0xFF, 0xA7, 0x26)),
        new("Power", MaterialIconKind.Power, Color.FromRgb(0xFF, 0x70, 0x43)),
        new("Combine actions", MaterialIconKind.Tune, Color.FromRgb(0x9C, 0x8C, 0xFF)),
        new("Other", MaterialIconKind.DotsHorizontal, Color.FromRgb(0x8A, 0x96, 0xA3)),
    };

    private static string V2CatalogCategory(string action) => action switch
    {
        "open_folder" => "Spaces",
        "launch_exe" or "close_program" or "open_url" or "screenshot" or "add_active_app_to_group" => "Apps",
        "cycle_output" or "cycle_input" or "select_output" or "select_input" => "Speakers and mics",
        "macro" or "macro_hold" or "type_text" => "Keyboard",
        "group_toggle" or "corsair_toggle" or "cycle_brightness" => "Lights",
        "switch_profile" or "cycle_profile" or "quick_wheel" => "Profiles and pages",
        "multi_action" or "toggle_action" => "Combine actions",
        _ => action[..Math.Max(0, action.IndexOf('_'))] switch
        {
            "media" => "Media",
            "mute" => "Mute",
            "room" => "Lights",
            "spotify" => "Spotify",
            "pocketcasts" => "Pocket Casts",
            "obs" => "OBS",
            "discord" => "Discord",
            "govee" => "Govee",
            "ha" => "Home Assistant",
            "signalrgb" => "SignalRGB",
            "chrome" => "Chrome",
            "vm" => "VoiceMeeter",
            "sc" => "Profiles and pages",
            "power" => "Power",
            _ => "Other",
        },
    };

    private static readonly CatalogCategory[] V2TargetCatalogCategories =
    {
        new("Audio", MaterialIconKind.VolumeHigh, Color.FromRgb(0x66, 0xBB, 0x6A)),
        new("Apps", MaterialIconKind.AppsBox, Color.FromRgb(0x44, 0x8A, 0xFF)),
        new("Devices", MaterialIconKind.MonitorShimmer, Color.FromRgb(0xFF, 0xA7, 0x26)),
        new("Lights & Integrations", MaterialIconKind.LightbulbOutline, Color.FromRgb(0xFF, 0xD5, 0x4F)),
        new("N3", MaterialIconKind.ViewDashboardOutline, Color.FromRgb(0x26, 0xC6, 0xDA)),
    };

    private const string V2SpacePrefix = "space:";
    private const string V2GroupPrefix = "group:";
    private const string V2BlankSpace = "blank";

    private List<CatalogItem> BuildV2ActionCatalog()
    {
        var items = new List<CatalogItem> { new(V2SpacePrefix, "Open Home", "Go back to your Home keys", MaterialIconKind.HomeOutline, ThemeManager.Accent, "Spaces") };
        foreach (var f in _config!.N3.Folders.Where(f => !string.IsNullOrEmpty(f.Name)))
            items.Add(new(V2SpacePrefix + f.Name, $"Open {f.Name}", V2SpaceDetail(Math.Max(1, f.PageCount), CountV2FolderKeys(f)), V2SpaceIcon(f.Name), V2SpaceColor(f.Name), "Spaces"));
        foreach (var i in _v2ActionPicker!.GetCatalog())
        {
            if (i.Value == "open_folder") continue; // listed per Space above
            if (i.Value == "group_toggle" && _config.Groups.Any(g => !string.IsNullOrWhiteSpace(g.Name)))
            {
                foreach (var g in _config.Groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)))
                    items.Add(i with { Value = V2GroupPrefix + g.Name, Title = $"{g.Name} on / off", Description = "Turn this device group on or off", Category = "Lights" });
                continue;
            }
            items.Add(i with { Category = V2CatalogCategory(i.Value) });
        }
        return items;
    }

    private void OpenV2SelectionCatalog()
        => OpenV2Catalog(V2EditsKnobTurn ? V2CatalogMode.Target : V2CatalogMode.Action);

    private void OpenV2Catalog(V2CatalogMode mode)
    {
        if (_v2Catalog == null || _config == null || _v2ActionPicker == null || _v2EncoderTargetPicker == null) return;
        if (_v2Catalog.Visibility == Visibility.Visible && _v2CatalogMode == mode) return;
        _v2CatalogMode = mode;
        switch (mode)
        {
            case V2CatalogMode.NewSpace:
                if (_v2BarSearch != null) _v2BarSearch.Text = "";
                var spaces = new List<CatalogItem> { new(V2BlankSpace, "Blank Space", "Six empty keys, ready to fill", MaterialIconKind.Plus, ThemeManager.Accent, "Start from scratch") };
                foreach (var t in SpaceTemplates.All)
                {
                    var color = ThemeManager.Accent;
                    try { color = (Color)ColorConverter.ConvertFromString(t.AccentHex); } catch (FormatException) { }
                    spaces.Add(new(t.Name, t.Name, t.Description, V2SpaceIcon(t.Name), color, "Ready-made"));
                }
                _v2Catalog.Show("New Space", spaces, new[]
                {
                    new CatalogCategory("Start from scratch", MaterialIconKind.Plus, ThemeManager.Accent),
                    new CatalogCategory("Ready-made", MaterialIconKind.ViewDashboardOutline, Color.FromRgb(0xAB, 0x47, 0xBC)),
                }, "");
                break;
            case V2CatalogMode.Target:
                string target = GetEffectiveEditorEncoderBinding(SelectedN3EncoderIndex)?.Target ?? "none";
                if (V2TargetItem(target) == null) target = "__custom__";
                _v2Catalog.Show($"What should the {V2SelectionName().ToLowerInvariant()} control?", _v2EncoderTargetPicker.GetCatalog(), V2TargetCatalogCategories, target);
                break;
            default:
                var button = V2SelectedButton();
                string action = button == null ? "none" : GetGestureAction(button);
                if (action == "open_folder") action = V2SpacePrefix + GetGestureFolderName(button!);
                if (action == "group_toggle") action = V2GroupPrefix + GetGesturePath(button!);
                _v2Catalog.Show($"What should {V2SelectionName().ToLowerInvariant()} do?", BuildV2ActionCatalog(), V2ActionCatalogCategories, action);
                break;
        }
        _v2Catalog.Visibility = Visibility.Visible;
        _v2Catalog.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    private void CloseV2Catalog()
    {
        if (_v2Catalog != null) _v2Catalog.Visibility = Visibility.Collapsed;
        if (_v2BarSearch == null) return;
        bool typing = _v2BarSearch.IsKeyboardFocusWithin;
        _v2BarSearch.Text = "";
        if (typing) Keyboard.ClearFocus();
    }

    private void OnV2CatalogChosen(CatalogItem item)
    {
        CloseV2Catalog();
        if (_config == null) return;
        switch (_v2CatalogMode)
        {
            case V2CatalogMode.NewSpace:
                if (item.Value == V2BlankSpace) CreateV2Space();
                else if (SpaceTemplates.All.FirstOrDefault(t => t.Name == item.Value) is { } template) AddTemplateToSpaces(template);
                return;
            case V2CatalogMode.Target:
                ChooseV2KnobTarget(item.Value);
                break;
            default:
                ChooseV2Action(item.Value);
                break;
        }
        // Follow the new action
        if (_v2SelectionKind != V2SelectionKind.LcdKey && !V2EditsKnobTurn) OpenV2PanelForSelection();
        else if (_v2SidePanelOpen) ShowV2PanelFace(V2PanelFaceForSelection());
    }

    private void ChooseV2KnobTarget(string target)
    {
        if (_v2EncoderTargetPicker == null) return;
        int index = -1;
        for (int i = 0; i < _v2EncoderTargetPicker.ItemCount; i++)
            if (_v2EncoderTargetPicker.GetTagAt(i) as string == target) index = i;
        if (index < 0) return;
        UseV2EffectiveEncoderScope();
        _v2EncoderTargetPicker.SelectedIndex = index;
        SaveV2EncoderTarget();
        RefreshV2CommandBar();
        if (target == "__custom__") _v2EncoderCustomTargetBox?.Focus();
    }

    /// <summary>Edit the binding that is in effect here, so a change always shows up on the knob.</summary>
    private void UseV2EffectiveEncoderScope()
    {
        int knob = SelectedN3EncoderIndex;
        if (knob < 0) return;
        _v2EncoderEditScope = GetExactEditorEncoderBinding(N3EncoderEditScope.Page, knob) != null ? N3EncoderEditScope.Page
            : GetExactEditorEncoderBinding(N3EncoderEditScope.Space, knob) != null ? N3EncoderEditScope.Space
            : N3EncoderEditScope.Global;
        RefreshV2EncoderRotationEditor();
    }

    private void ChooseV2Action(string value)
    {
        if (_v2ActionPicker == null) return;
        string? space = value.StartsWith(V2SpacePrefix, StringComparison.Ordinal) ? value[V2SpacePrefix.Length..] : null;
        var before = V2SelectedButton();
        var oldLook = before == null ? default : V2AutoLook(before.Action, before.FolderName);

        string? group = value.StartsWith(V2GroupPrefix, StringComparison.Ordinal) ? value[V2GroupPrefix.Length..] : null;
        string action = space != null ? "open_folder" : group != null ? "group_toggle" : value;
        // An effect's name means nothing to VU Fill, nor a playlist to an app
        if (before != null && GetGestureAction(before) is var was && was != action
            && (Services.RoomKeyChoices.Has(was) || Services.RoomKeyChoices.Has(action) || was == "spotify_playlist" || action == "spotify_playlist"))
        {
            SetGesturePath(before, "");
            if (_scPathBox != null) SetTextBoxValue(_scPathBox, "");
        }
        _v2ActionPicker.Choose(action);
        var button = GetOrCreateSelectedV2Button();
        if (button == null) return;
        if (space != null) SetGestureFolderName(button, space);
        if (group != null) SetGesturePath(button, group);
        if (_v2SelectionKind == V2SelectionKind.LcdKey && _v2Gesture == V2Gesture.Tap) ApplyV2AutoLook(button, oldLook);

        QueueSave();
        LoadStreamControllerConfig();
    }

    /// <summary>The icon, color and title a key gets when it has no look of its own.</summary>
    private (string Icon, string Color, string Title) V2AutoLook(string? action, string? space)
    {
        var (kind, color) = V2ActionLook(action, space ?? "");
        if (kind == null) return ("", "", "");
        string title = action == "open_folder" ? (string.IsNullOrEmpty(space) ? "Home" : space)
            : ActionPicker.ActionMeta.TryGetValue(action!, out var m) ? m.Title : GetStreamActionDisplay(action);
        int prefix = title.IndexOf(": ", StringComparison.Ordinal);
        if (prefix > 0) title = char.ToUpperInvariant(title[prefix + 2]) + title[(prefix + 3)..];
        return (kind.Value.ToString(), $"#{color.R:X2}{color.G:X2}{color.B:X2}", title);
    }

    /// <summary>Whether a chosen playlist puts its cover on the key by default: unless a playlist key got another picture by hand. Null when there is no screen to put it on.</summary>
    private bool? PlaylistCoverForKey()
    {
        if (_v2Gesture != V2Gesture.Tap || GetSelectedDisplayKeyConfig() is not { } key || V2SelectedButton() is not { } button) return null;
        bool hadPlaylist = AmpUp.Core.Services.SpotifyLink.TryParse(button.Path, out _, out _);
        return !hadPlaylist || Services.SpotifyCovers.IsCover(key.ImagePath);
    }

    private void UsePlaylistCover(PlaylistPick pick)
    {
        if (GetSelectedDisplayKeyConfig() is not { } key || V2SelectedButton() is not { } button) return;
        SetGesturePath(button, AmpUp.Core.Services.SpotifyLink.Store(pick.Playlist.Name, pick.Playlist.Uri)); // reloading below reads it back
        if (key.DisplayType is not (DisplayKeyType.Normal or DisplayKeyType.DynamicState)) key.DisplayType = DisplayKeyType.Normal;
        key.ImagePath = pick.CoverPath;
        key.PresetIconKind = pick.CoverPath.Length > 0 ? "" : V2AutoLook(button.Action, "").Icon;
        key.ImageColor = "";
        key.Title = pick.Playlist.Name;
        key.Subtitle = "";
        key.TextSize = pick.Playlist.Name.Length > 11 ? 10 : 12;
        // The real cover speaks for itself; a drawn one looks the same for every playlist
        key.TextPosition = pick.CoverPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || pick.Playlist.Uri == AmpUp.Core.Services.SpotifyLink.LikedSongs
            ? DisplayTextPosition.Hidden : DisplayTextPosition.Bottom;
        key.TextColor = "#FFFFFF";
        key.AccentColor = "#1DB954";
        LoadStreamControllerSelection();
        QueueSave();
    }

    /// <summary>Give an empty key (or one still wearing the previous automatic look) the new action's icon and name.</summary>
    private void ApplyV2AutoLook(ButtonConfig button, (string Icon, string Color, string Title) previous)
    {
        var key = GetSelectedDisplayKeyConfig();
        if (key == null || key.DisplayType != DisplayKeyType.Normal || !string.IsNullOrEmpty(key.ImagePath)) return;
        bool empty = string.IsNullOrEmpty(key.PresetIconKind) && string.IsNullOrEmpty(key.Title) && string.IsNullOrEmpty(key.Subtitle);
        bool automatic = !string.IsNullOrEmpty(previous.Icon) && key.PresetIconKind == previous.Icon && key.Title == previous.Title;
        if (!empty && !automatic) return;
        var look = V2AutoLook(button.Action, button.FolderName);
        key.PresetIconKind = look.Icon;
        key.Title = look.Title;
        if (look.Icon.Length == 0) return;
        key.IconColor = key.AccentColor = look.Color;
        key.ImageColor = "";
        key.TextSize = look.Title.Length > 11 ? 10 : 12;
    }
}
