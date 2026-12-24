using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace AmpUp.Views;

/// <summary>
/// The Quick Wheels tab: a tile per wheel, the selected wheel on a stage, and next to it what it
/// shows, how it opens and how it looks. Clicking a slice selects it; the bar below the wheel edits it.
/// </summary>
public partial class OsdView
{
    private enum WheelPart { Items, Opens, Look }

    private static readonly Color WheelColor = Color.FromRgb(0xFF, 0x70, 0x43);
    private const int WheelMaxItems = RadialWheelOverlay.MaxSlots;
    private const double ThreeColumnWidth = 1900;

    // Shown order → QuickWheelMode stored in config.
    private static readonly (QuickWheelMode Mode, string Name, string About, MaterialIconKind Icon, Color Color)[] WheelModes =
    {
        (QuickWheelMode.Profile, "Profiles", "Switch profile", MaterialIconKind.AccountSwitchOutline, Color.FromRgb(0xBA, 0x68, 0xC8)),
        (QuickWheelMode.OutputDevice, "Output devices", "Speakers or headset", MaterialIconKind.Speaker, Color.FromRgb(0xFF, 0xB3, 0x47)),
        (QuickWheelMode.InputDevice, "Input devices", "Choose a mic", MaterialIconKind.Microphone, Color.FromRgb(0xEF, 0x53, 0x50)),
        (QuickWheelMode.MediaControls, "Media controls", "Play, skip, mute", MaterialIconKind.PlayPause, Color.FromRgb(0x66, 0xBB, 0x6A)),
        (QuickWheelMode.SignalRgbEffect, "SignalRGB effects", "Change the lights", MaterialIconKind.Palette, Color.FromRgb(0x42, 0xA5, 0xF5)),
        (QuickWheelMode.ObsScene, "OBS scenes", "Switch scene", MaterialIconKind.MovieOpen, Color.FromRgb(0x9A, 0x7B, 0xFF)),
        (QuickWheelMode.Custom, "Custom", "Your own actions", MaterialIconKind.ViewGridPlusOutline, WheelColor),
    };

    /// <summary>Copies of the wheels in the config, saved by CollectAndSave.</summary>
    private List<QuickWheelConfig> _wheels = new();
    private int _wheelIndex;
    private int _slice; // selected slice of the shown wheel
    private WheelPart _part = WheelPart.Items;
    private QuickWheelContent _content = new();
    private List<(string id, string name)>? _available; // what the wheel can show, read once per visit
    private string _inUseId = "";

    private readonly WrapPanel _wheelTiles = new() { Margin = new Thickness(-2, 0, 0, 8) };
    private readonly Grid _wheelGrid = new();
    private readonly RadialGradientBrush _wheelGlow = NewGlow();
    private readonly HaloWheel _halo = new();
    private readonly Viewbox _haloBox = new() { MaxWidth = 460, MaxHeight = 460, Margin = new Thickness(12), RenderTransformOrigin = new Point(0.5, 0.5), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _stageHead = new() { Margin = new Thickness(16, 12, 14, 0), MinHeight = 32 };
    private readonly TextBlock _stageHint = Text("", 12, "TextDimBrush");
    private readonly ContentControl _sliceBar = new() { Focusable = false, MaxWidth = 400, Margin = new Thickness(14, 0, 14, 0) };
    private Border _tryWheel = null!;
    private Border _wheelStage = null!;

    // The parts right of the stage. Side by side when there's room, behind chips when not.
    private readonly StackPanel _itemsPart = new(), _opensPart = new(), _lookPart = new();
    private readonly StackPanel _firstParts = new() { Margin = new Thickness(12, 0, 8, 12) }, _lookHost = new() { Margin = new Thickness(12, 0, 8, 12) };
    private readonly ScrollViewer _firstScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly WrapPanel _partChips = new() { Margin = new Thickness(14, 10, 8, 4) };
    private Border _partsCard = null!, _lookCard = null!;
    private bool _threeColumns;

    private RadialWheelOverlay? _previewWheel;

    private QuickWheelConfig? Wheel => _wheelIndex >= 0 && _wheelIndex < _wheels.Count ? _wheels[_wheelIndex] : null;

    // ── Build ─────────────────────────────────────────────────────────

    private void BuildWheelsTab()
    {
        _haloBox.Child = _halo;
        _halo.SegmentClicked += SelectSlice;
        _halo.SegmentRightClicked += (i, anchor) => { SelectSlice(i, openEditor: false); ShowItemIconMenu(i, anchor); };
        _halo.HighlightChanged += PaintItemRings;
        // Hovering only looks; the selected slice comes back when the mouse leaves
        _halo.MouseLeave += (_, _) => _halo.Highlight(_slice);

        _tryWheel = ButtonsView.BuildV2BarButton(MaterialIconKind.Play, "Try it for real", filled: false, PreviewWheel, out _);
        _tryWheel.ToolTip = "Open this wheel full size on your screen. Picking an item runs nothing.";
        _tryWheel.HorizontalAlignment = HorizontalAlignment.Center;
        _tryWheel.Margin = new Thickness(0, 8, 0, 14);
        _stageHint.Margin = new Thickness(18, 0, 16, 4);

        var stage = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            stage.RowDefinitions.Add(new RowDefinition { Height = height });
        var glow = new Rectangle { Fill = _wheelGlow, IsHitTestVisible = false };
        Grid.SetRowSpan(glow, 5);
        stage.Children.Add(glow);
        int row = 0;
        foreach (var part in new FrameworkElement[] { _stageHead, _stageHint, _haloBox, _sliceBar, _tryWheel })
        {
            Grid.SetRow(part, row++);
            stage.Children.Add(part);
        }
        _wheelStage = ButtonsView.NewBlueprintCard(stage);

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(_partChips);
        _firstScroll.Content = _firstParts;
        _firstScroll.Margin = new Thickness(0, 0, 4, 4);
        Grid.SetRow(_firstScroll, 1);
        layout.Children.Add(_firstScroll);
        _partsCard = Card(layout, new Thickness(0), 16);
        _lookCard = Card(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _lookHost, Margin = new Thickness(0, 6, 4, 4) }, new Thickness(0), 16);

        for (int i = 0; i < 3; i++) _wheelGrid.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (part, column) in new[] { (_wheelStage, 0), (_partsCard, 1), (_lookCard, 2) })
        {
            Grid.SetColumn(part, column);
            if (column > 0) part.Margin = new Thickness(10, 0, 0, 0);
            _wheelGrid.Children.Add(part);
        }
        _firstParts.Children.Add(_itemsPart);
        _firstParts.Children.Add(_opensPart);
        _firstParts.Children.Add(_lookPart);

        BuildOpensPart();
        BuildLookPart();
        _wheelsTab.Children.Add(_wheelTiles);
        _wheelsTab.Children.Add(_wheelGrid);
        PaintWheelsAccent();

        // Unplugged devices, new profiles, scenes: look again whenever the tab is opened
        _wheelsTab.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true || _config == null) return;
            _available = null;
            RefreshWheelPage();
        };
        // Click an empty spot or press Esc to leave a slice
        PageScroll.MouseLeftButtonUp += (_, _) => EditSlot(-1);
        _wheelStage.MouseLeftButtonUp += (_, e) => { e.Handled = true; EditSlot(-1); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _editSlot < 0 || _wheelsTab.Visibility != Visibility.Visible || _renaming) return;
            e.Handled = true;
            EditSlot(-1);
        };
        _partsCard.MouseLeftButtonUp += (_, e) => e.Handled = true;
        _lookCard.MouseLeftButtonUp += (_, e) => e.Handled = true;
    }

    // ── Load ──────────────────────────────────────────────────────────

    private void LoadWheels()
    {
        _wheels = _config!.Osd.QuickWheels.Select(Copy).ToList();
        foreach (var w in _wheels)
        {
            if (!Enum.IsDefined(w.Mode)) w.Mode = QuickWheelMode.Profile;
            w.Name = w.Name?.Trim() ?? "";
            w.OutputDeviceIds ??= new();
            w.InputDeviceIds ??= new();
            w.SignalRgbEffects ??= new();
            w.ObsScenes ??= new();
            w.MediaActions ??= new();
            w.ProfileNames ??= new();
            w.ItemIcons ??= new();
            foreach (var slot in w.CustomSlots)
                if (string.IsNullOrEmpty(slot.Label)) slot.Label = ActionName(slot.ActionId);
        }
        // The page is also loaded again after some of its own changes: keep the place
        _wheelIndex = Math.Clamp(_wheelIndex, 0, Math.Max(0, _wheels.Count - 1));
        if (Wheel is not { Mode: QuickWheelMode.Custom } wheel || _editSlot >= wheel.CustomSlots.Count) _editSlot = -1;
        _available = null;
        SldWheelStay.Value = _config.Osd.WheelDuration;
        PaintStay();
        SyncLookControls();
        if (_wheelsTab.IsVisible) RefreshWheelPage();
    }

    private void RefreshWheelPage()
    {
        RefreshWheelTiles();
        RefreshStageHead();
        RefreshWheel(startSlice: true);
        ShowParts();
    }

    /// <summary>The shown wheel's contents changed: save and draw it again.</summary>
    private void WheelChanged()
    {
        QueueSave();
        RefreshWheel();
        RefreshWheelTiles();
    }

    // ── Size ──────────────────────────────────────────────────────────

    private void LayoutWheels(double width, double height)
    {
        _wheelTiles.Measure(new Size(width, double.PositiveInfinity));
        _wheelGrid.Height = Math.Max(430, height - _wheelTiles.DesiredSize.Height);
        bool three = width >= ThreeColumnWidth && Wheel != null;
        var columns = _wheelGrid.ColumnDefinitions;
        columns[0].Width = Wheel == null || three ? new GridLength(1, GridUnitType.Star) : new GridLength(Math.Clamp(width * 0.38, 330, 640));
        columns[1].Width = Wheel == null ? new GridLength(0) : three ? new GridLength(Math.Clamp(width * 0.36, 640, 1080)) : new GridLength(1, GridUnitType.Star);
        columns[2].Width = three ? new GridLength(Math.Clamp(width * 0.26, 560, 800)) : new GridLength(0);
        if (three == _threeColumns) return;
        _threeColumns = three;
        ShowParts();
    }

    /// <summary>Everything at once in a wide window, otherwise the part chosen with the chips.</summary>
    private void ShowParts()
    {
        _partsCard.Visibility = Vis(Wheel != null);
        _lookCard.Visibility = Vis(_threeColumns && Wheel != null);
        var home = _threeColumns ? _lookHost : _firstParts;
        if (_lookPart.Parent != home)
        {
            ((Panel)_lookPart.Parent).Children.Remove(_lookPart);
            home.Children.Add(_lookPart);
        }
        bool editing = _editSlot >= 0;
        _itemsPart.Visibility = Vis(_threeColumns || _part == WheelPart.Items || editing);
        _opensPart.Visibility = Vis(!editing && (_threeColumns || _part == WheelPart.Opens));
        _lookPart.Visibility = Vis(_threeColumns || !editing && _part == WheelPart.Look);

        _partChips.Children.Clear();
        _partChips.Visibility = Vis(!_threeColumns && !editing);
        foreach (var (part, name) in new[] { (WheelPart.Items, "What it shows"), (WheelPart.Opens, "How it opens"), (WheelPart.Look, "Look") })
            _partChips.Children.Add(TargetGallery.BuildChip(name, part == _part, () =>
            {
                _part = part;
                _firstScroll.ScrollToTop();
                ShowParts();
            }));
        if (Wheel == null) return;
        if (_itemsPart.Visibility == Visibility.Visible) RefreshItemsPart();
        if (_opensPart.Visibility == Visibility.Visible) RefreshOpensPart();
    }

    // ── Wheels ────────────────────────────────────────────────────────

    private string WheelName(int i) => string.IsNullOrWhiteSpace(_wheels[i].Name) ? $"Wheel {i + 1}" : _wheels[i].Name;

    private static (QuickWheelMode Mode, string Name, string About, MaterialIconKind Icon, Color Color) ModeOf(QuickWheelMode mode) =>
        WheelModes.FirstOrDefault(m => m.Mode == mode) is { Name: not null } found ? found : WheelModes[0];

    private void RefreshWheelTiles()
    {
        _wheelTiles.Children.Clear();
        for (int i = 0; i < _wheels.Count; i++)
        {
            int index = i;
            var mode = ModeOf(_wheels[i].Mode);
            var item = new CatalogItem("", WheelName(i), _wheels[i].Enabled ? $"{mode.Name}, {TriggerName(_wheels[i])}" : $"{mode.Name}, turned off", mode.Icon, mode.Color, "");
            var tile = CatalogPanel.BuildTile(item, i == _wheelIndex, false, () => SelectWheel(index));
            tile.Width = 236;
            tile.Opacity = _wheels[i].Enabled ? 1 : 0.6;
            _wheelTiles.Children.Add(tile);
        }
        var add = CatalogPanel.BuildTile(new CatalogItem("", "Add a wheel", _wheels.Count == 0 ? "Make your first one" : "On another button", MaterialIconKind.Plus, ThemeManager.Accent, ""), false, false, AddWheel);
        add.Width = 180;
        _wheelTiles.Children.Add(add);
    }

    private void SelectWheel(int index)
    {
        _wheelIndex = index;
        _editSlot = -1;
        _available = null;
        _firstScroll.ScrollToTop();
        RefreshWheelPage();
        LayoutPage();
    }

    private void AddWheel()
    {
        // The first button that isn't doing anything on hold yet, so a new wheel never takes one by surprise
        var free = WheelTriggers().Where(t => !_wheels.Any(w => w.Enabled && Uses(w, t)) && !HasHoldAction(t)).ToList();
        var trigger = free.Count > 0 ? free[0] : WheelTriggers().First();
        _wheels.Add(new QuickWheelConfig { Enabled = free.Count > 0, Device = trigger.Device, TriggerButton = trigger.Index });
        _part = WheelPart.Items;
        SelectWheel(_wheels.Count - 1);
        QueueSave();
    }

    private void RemoveWheel()
    {
        if (Wheel == null) return;
        _wheels.RemoveAt(_wheelIndex);
        SelectWheel(Math.Max(0, _wheelIndex - 1));
        QueueSave();
    }

    // ── Stage ─────────────────────────────────────────────────────────

    private bool _renaming;

    /// <summary>The wheel's name, its switch and the remove button above the wheel.</summary>
    private void RefreshStageHead()
    {
        _stageHead.Children.Clear();
        _renaming = false;
        if (Wheel is not { } wheel)
        {
            _stageHint.Text = "";
            return;
        }
        var name = Text(WheelName(_wheelIndex), 15, bold: true);
        var pencil = UiKit.Icon(MaterialIconKind.PencilOutline, 14);
        pencil.Margin = new Thickness(7, 1, 0, 0);
        var title = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Rename this wheel", Margin = new Thickness(2, 0, 170, 0) };
        DockPanel.SetDock(pencil, Dock.Right);
        title.Children.Add(pencil);
        title.Children.Add(name);
        title.MouseEnter += (_, _) => pencil.SetResourceReference(MaterialIcon.ForegroundProperty, "AccentBrush");
        title.MouseLeave += (_, _) => pencil.SetResourceReference(MaterialIcon.ForegroundProperty, "TextDimBrush");
        title.MouseLeftButtonUp += (_, e) => { e.Handled = true; BeginRename(title); };
        _stageHead.Children.Add(title);

        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var state = Text(wheel.Enabled ? "On" : "Off", 12, "TextSecBrush");
        state.Margin = new Thickness(0, 0, 8, 0);
        right.Children.Add(state);
        right.Children.Add(UiKit.Switch(wheel.Enabled, on =>
        {
            wheel.Enabled = on;
            state.Text = on ? "On" : "Off";
            QueueSave();
            RefreshWheelTiles();
            RefreshStageHint();
        }, out _, "Turn this wheel on or off. Off gives the button's hold action back."));
        var remove = UiKit.IconButton(MaterialIconKind.DeleteOutline, "Remove this wheel", _ => RemoveWheel(), danger: true, size: 30);
        remove.Margin = new Thickness(6, 0, 0, 0);
        right.Children.Add(remove);
        _stageHead.Children.Add(right);
        RefreshStageHint();
    }

    private void RefreshStageHint()
    {
        if (Wheel is not { } wheel) return;
        _stageHint.Text = wheel.Enabled ? $"Hold {TriggerName(wheel)}, turn a knob, let go to pick" : "Turned off: its button doesn't open it";
        _stageHint.ToolTip = _stageHint.Text;
        _haloBox.Opacity = wheel.Enabled ? 1 : 0.5;
    }

    /// <summary>Type over the name. Enter or clicking away saves, Esc cancels, empty = "Wheel 1".</summary>
    private void BeginRename(FrameworkElement title)
    {
        if (_renaming || Wheel is not { } wheel) return;
        _renaming = true;
        int number = _wheelIndex + 1;
        var box = new TextBox { Text = WheelName(_wheelIndex), FontSize = 13.5, FontWeight = FontWeights.SemiBold, MaxLength = 24, Width = 170, Height = 32, Padding = new Thickness(6, 2, 6, 2), HorizontalAlignment = HorizontalAlignment.Left };
        title.Visibility = Visibility.Collapsed;
        _stageHead.Children.Add(box);
        void Finish(bool save)
        {
            if (!_renaming) return;
            _renaming = false;
            if (save && box.Text.Trim() != WheelName(_wheels.IndexOf(wheel)))
            {
                var name = box.Text.Trim();
                wheel.Name = name == $"Wheel {number}" ? "" : name;
                QueueSave();
                RefreshWheelTiles();
            }
            RefreshStageHead();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            Finish(e.Key == Key.Enter);
        };
        box.LostKeyboardFocus += (_, _) => Finish(_wheels.Contains(wheel));
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    /// <summary>Draw the wheel with what's on it now.</summary>
    /// <param name="startSlice">Select the slice the real wheel would start on.</param>
    private void RefreshWheel(bool startSlice = false)
    {
        if (_config == null) return;
        // With no wheel yet, show what one looks like
        var wheel = Wheel ?? new QuickWheelConfig { Mode = QuickWheelMode.MediaControls };
        _content = QuickWheelContent.Build(_config, wheel);
        if (startSlice && _editSlot < 0) _slice = _content.CurrentIndex;
        if (_editSlot >= 0 && _editSlot < wheel.CustomSlots.Count) _slice = Math.Max(0, _content.Items.FindIndex(i => i.Id == QuickWheelContent.CustomSlotIdPrefix + _editSlot));
        _slice = Math.Clamp(_slice, 0, Math.Max(0, _content.Items.Count - 1));
        StyleWheel();
        _halo.SetContent(_content);
        _halo.Highlight(_slice);
        _halo.IsHitTestVisible = Wheel != null;
        if (Wheel == null) _haloBox.Opacity = 0.5;
        _tryWheel.Visibility = Vis(_content.Items.Count > 0 && Wheel != null);
        RefreshSliceBar();
    }

    private void StyleWheel()
    {
        if (_config == null) return;
        _halo.ApplyStyle(_config.Osd);
        // Follow the size setting a little, without leaving the stage
        double size = 0.8 + 0.2 * (Math.Clamp(_config.Osd.Scale, 60, 160) - 60) / 100;
        _haloBox.RenderTransform = new ScaleTransform(size, size);
    }

    private void SelectSlice(int index) => SelectSlice(index, openEditor: true);

    private void SelectSlice(int index, bool openEditor)
    {
        if (Wheel is not { } wheel || index < 0 || index >= _content.Items.Count) return;
        _slice = index;
        _halo.Highlight(index);
        RefreshSliceBar();
        if (openEditor && wheel.Mode == QuickWheelMode.Custom) EditSlot(SlotOf(_content.Items[index].Id));
        else if (!_threeColumns && _part != WheelPart.Items)
        {
            _part = WheelPart.Items; // where this slice is listed
            ShowParts();
        }
        PaintItemRings(index);
    }

    /// <summary>What can be done with the selected slice, below the wheel.</summary>
    private void RefreshSliceBar()
    {
        if (Wheel is not { } wheel)
        {
            var add = ButtonsView.BuildV2BarButton(MaterialIconKind.Plus, "Add your first wheel", filled: true, AddWheel, out _);
            add.Margin = new Thickness(0, 6, 0, 20);
            add.HorizontalAlignment = HorizontalAlignment.Center;
            _sliceBar.Content = add;
            return;
        }
        if (_slice >= _content.Items.Count)
        {
            _sliceBar.Content = null;
            return;
        }
        var item = _content.Items[_slice];
        int count = _content.Items.Count;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = GridPicker.BuildTile(GridPicker.ParseKind(item.Symbol), null, item.Image, item.Color, 34);
        row.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(Text(item.Label, 12.5, bold: true));
        text.Children.Add(Text($"Slice {_slice + 1} of {count}{(_slice == _content.ActiveIndex ? ", in use" : "")}", 11, "TextDimBrush"));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        void Tool(MaterialIconKind kind, string tip, Action<FrameworkElement> onClick, bool enabled = true, bool danger = false)
        {
            var b = UiKit.IconButton(kind, tip, onClick, danger, 30);
            b.IsEnabled = enabled;
            b.Opacity = enabled ? 1 : 0.35;
            tools.Children.Add(b);
        }
        Tool(MaterialIconKind.ImageEditOutline, "Change this slice's icon", _ => PickItemIcon(item.Id));
        if (HasOwnIcon(item.Id)) Tool(MaterialIconKind.Restore, "Use the default icon", _ => SetItemIcon(item.Id, "", ""));
        Tool(MaterialIconKind.RotateLeft, "Move one place back", _ => MoveSlice(-1), count > 1);
        Tool(MaterialIconKind.RotateRight, "Move one place on", _ => MoveSlice(1), count > 1);
        // Without picks a wheel shows everything, so the last slice can't be taken off
        bool canRemove = count > 1 || wheel.Mode == QuickWheelMode.Custom;
        Tool(MaterialIconKind.Close, canRemove ? "Take this slice off the wheel" : "A wheel needs at least one slice", _ => RemoveSlice(item.Id), canRemove, danger: true);
        Grid.SetColumn(tools, 2);
        row.Children.Add(tools);
        var bar = Card(row, new Thickness(8, 6, 6, 6), 12);
        bar.MouseLeftButtonUp += (_, e) => e.Handled = true;
        _sliceBar.Content = bar;
    }

    private void MoveSlice(int by)
    {
        if (Wheel is not { } wheel) return;
        int to = (_slice + by + _content.Items.Count) % _content.Items.Count;
        if (wheel.Mode == QuickWheelMode.Custom)
        {
            int from = SlotOf(_content.Items[_slice].Id), target = SlotOf(_content.Items[to].Id);
            var slot = wheel.CustomSlots[from];
            wheel.CustomSlots.RemoveAt(from);
            wheel.CustomSlots.Insert(target, slot);
            if (_editSlot == from) _editSlot = target;
        }
        else
        {
            var picked = OwnPicks(wheel);
            string id = _content.Items[_slice].Id, other = _content.Items[to].Id;
            int target = picked.IndexOf(other);
            picked.Remove(id);
            picked.Insert(target, id);
        }
        _slice = to;
        WheelChanged();
        RefreshItemsPart();
    }

    private void RemoveSlice(string id)
    {
        if (Wheel is not { } wheel) return;
        if (wheel.Mode == QuickWheelMode.Custom)
        {
            wheel.CustomSlots.RemoveAt(SlotOf(id));
            _editSlot = -1;
        }
        else OwnPicks(wheel).Remove(id);
        WheelChanged();
        ShowParts();
    }

    /// <summary>
    /// Open the real wheel overlay full size with the current items. Hover, arrow keys or the
    /// mouse wheel move the highlight; picking an item only closes it.
    /// </summary>
    private void PreviewWheel()
    {
        if (_config == null || Wheel == null) return;
        _previewWheel?.Dismiss();

        var content = QuickWheelContent.Build(_config, Wheel);
        if (content.Items.Count == 0) return;

        var wheel = new RadialWheelOverlay();
        wheel.SetMonitor(DisplayMonitorResolver.ResolveOsdMonitorIndex(_config.Osd));
        wheel.ApplyStyle(_config.Osd);
        wheel.SetContent(content);
        wheel.OnSegmentClicked = _ => { }; // preview only: picking an item runs nothing
        wheel.Deactivated += (_, _) => wheel.Dismiss(); // click anywhere else to close
        wheel.Closed += (_, _) => { if (_previewWheel == wheel) _previewWheel = null; };
        _previewWheel = wheel;
        wheel.Show();
        wheel.Activate();
    }

    private void PaintWheelsAccent()
    {
        PaintGlow(_wheelGlow);
        SldWheelStay.AccentColor = ThemeManager.Accent;
        PaintLookAccent();
        if (_config == null) return;
        PaintStay();
        SyncLookControls();
        if (_wheelsTab.IsVisible) RefreshWheelPage();
    }

    // ══════════════════ How it opens ══════════════════

    private readonly record struct Trigger(QuickWheelDevice Device, int Index);

    private readonly StyledSlider SldWheelStay = new() { Minimum = 0, Maximum = 15, Step = 0.1, ShowLabel = false, Height = 24, ToolTip = "How long the wheel stays up after you let go" };
    private readonly TextBlock _stayText = Text("", 12, "AccentBrush", bold: true);
    private readonly Grid _stayTiles = new();
    private readonly Grid _stayRow = new() { Margin = new Thickness(6, 8, 6, 0) };
    private readonly TurnUpDeviceDrawing _turnUp = new();
    private readonly N3DeviceDrawing _n3 = new();
    private Viewbox _turnUpBox = null!, _n3Box = null!;
    private readonly TextBlock _triggerText = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 10, 6, 0) };

    private static bool Uses(QuickWheelConfig w, Trigger t) => w.Device == t.Device && w.TriggerButton == t.Index;

    /// <summary>The buttons of the devices in use, in reading order.</summary>
    private IEnumerable<Trigger> WheelTriggers()
    {
        var mode = _config?.HardwareMode ?? HardwareMode.Auto;
        if (mode != HardwareMode.StreamControllerOnly)
            for (int i = 0; i < 5; i++) yield return new Trigger(QuickWheelDevice.TurnUp, i);
        if (mode == HardwareMode.TurnUpOnly) yield break;
        for (int i = 0; i < 3; i++) yield return new Trigger(QuickWheelDevice.ScSideButton, i);
        for (int i = 0; i < 3; i++) yield return new Trigger(QuickWheelDevice.ScEncoderPress, i);
    }

    private static string TriggerName(QuickWheelConfig w) => TriggerName(new Trigger(w.Device, w.TriggerButton));

    private static string TriggerName(Trigger t) => t.Device switch
    {
        QuickWheelDevice.ScSideButton => $"N3 button {t.Index + 1}",
        QuickWheelDevice.ScEncoderPress => $"N3 {ButtonsView.V2KnobName(t.Index).ToLower()}",
        _ => $"Turn Up button {t.Index + 1}",
    };

    private ButtonConfig? ButtonOf(Trigger t)
    {
        if (_config == null) return null;
        if (t.Device == QuickWheelDevice.TurnUp) return _config.Buttons.ElementAtOrDefault(t.Index);
        int idx = new QuickWheelConfig { Device = t.Device, TriggerButton = t.Index }.GetVirtualButtonIdx();
        return _config.N3.Buttons.FirstOrDefault(b => b.Idx == idx);
    }

    private bool HasHoldAction(Trigger t) => ButtonOf(t)?.HoldAction is not (null or "" or "none" or "quick_wheel");

    /// <summary>The devices themselves: click the button that should open the wheel.</summary>
    private void BuildOpensPart()
    {
        _opensPart.Children.Add(Section("Hold this button to open it",
            "Click a button on the drawing. While you hold the real one, any knob moves the highlight.\n\nTaking a button for a wheel replaces its hold action. Its normal press keeps working.", top: 4));
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            Hook(_turnUp.Columns[i].KeyHit, new Trigger(QuickWheelDevice.TurnUp, i));
            _turnUp.Columns[index].KnobHit.IsHitTestVisible = false;
        }
        for (int i = 0; i < 3; i++)
        {
            Hook(_n3.ButtonHits[6 + i], new Trigger(QuickWheelDevice.ScSideButton, i));
            Hook(_n3.KnobHits[i], new Trigger(QuickWheelDevice.ScEncoderPress, i));
        }
        for (int i = 0; i < 6; i++) _n3.ButtonHits[i].IsHitTestVisible = false; // the screens can't open a wheel
        _turnUpBox = new Viewbox { Child = _turnUp, MaxWidth = 620, Margin = new Thickness(0, 0, 0, 8) };
        _n3Box = new Viewbox { Child = _n3, MaxWidth = 340 };
        _opensPart.Children.Add(_turnUpBox);
        _opensPart.Children.Add(_n3Box);
        _triggerText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        _opensPart.Children.Add(_triggerText);

        _opensPart.Children.Add(Section("When you let go",
            "Pick right away: letting go of the button picks the highlighted item.\n" +
            "Stay open: the wheel stays up for a while after you let go, so you can keep turning the knob or click with the mouse.\n\nThis goes for every wheel.", top: 16));
        _stayTiles.ColumnDefinitions.Add(new ColumnDefinition());
        _stayTiles.ColumnDefinitions.Add(new ColumnDefinition());
        _opensPart.Children.Add(_stayTiles);
        _stayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _stayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _stayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stays = Text("Stays", 12, "TextSecBrush");
        stays.Margin = new Thickness(0, 0, 10, 0);
        _stayRow.Children.Add(stays);
        Grid.SetColumn(SldWheelStay, 1);
        _stayRow.Children.Add(SldWheelStay);
        _stayText.MinWidth = 40;
        _stayText.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(_stayText, 2);
        _stayRow.Children.Add(_stayText);
        _opensPart.Children.Add(_stayRow);
        SldWheelStay.ValueChanged += (_, _) => { if (!_loading) SetStay(SldWheelStay.Value); };
    }

    private void Hook(UIElement hit, Trigger trigger)
    {
        hit.MouseEnter += (_, _) => PaintTrigger(trigger, true);
        hit.MouseLeave += (_, _) => PaintTrigger(trigger, false);
        hit.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (Wheel is not { } wheel) return;
            (wheel.Device, wheel.TriggerButton) = (trigger.Device, trigger.Index);
            QueueSave();
            RefreshWheelTiles();
            RefreshStageHint();
            RefreshOpensPart();
        };
    }

    private void RefreshOpensPart()
    {
        if (Wheel is not { } wheel) return;
        var shown = WheelTriggers().Append(new Trigger(wheel.Device, wheel.TriggerButton)).ToHashSet();
        _turnUpBox.Visibility = Vis(shown.Any(t => t.Device == QuickWheelDevice.TurnUp));
        _n3Box.Visibility = Vis(shown.Any(t => t.Device != QuickWheelDevice.TurnUp));
        _turnUp.Config = _config;
        for (int i = 0; i < 5; i++)
        {
            var t = new Trigger(QuickWheelDevice.TurnUp, i);
            _turnUp.SetKeyIcon(i, TriggerIcon(t));
            _turnUp.Columns[i].KeyHit.ToolTip = BindingsView.ButtonTip(ButtonOf(t));
            PaintTrigger(t, false);
        }
        for (int i = 0; i < 3; i++)
        {
            foreach (var t in new[] { new Trigger(QuickWheelDevice.ScSideButton, i), new Trigger(QuickWheelDevice.ScEncoderPress, i) }) PaintTrigger(t, false);
            _n3.SetButtonIcon(i, TriggerIcon(new Trigger(QuickWheelDevice.ScSideButton, i)));
        }

        var current = new Trigger(wheel.Device, wheel.TriggerButton);
        string name = TriggerName(current);
        int other = _wheels.FindIndex(w => w != wheel && w.Enabled && Uses(w, current));
        _triggerText.Text = other >= 0 ? $"{Capital(name)} also opens {WheelName(other)}. Only the first of the two will work."
            : HasHoldAction(current) && !_config!.Osd.QuickWheels.Any(w => w.Enabled && Uses(w, current)) ? $"{Capital(name)} opens this wheel. What it did on hold is replaced."
            : $"{Capital(name)} opens this wheel.";
    }

    private static string Capital(string text) => char.ToUpper(text[0]) + text[1..];

    /// <summary>A wheel icon on buttons that open one, otherwise what the button does.</summary>
    private MaterialIconKind? TriggerIcon(Trigger t) =>
        _wheels.FirstOrDefault(w => Uses(w, t) && (w.Enabled || w == Wheel)) is { } w ? ModeOf(w.Mode).Icon : ButtonsView.BlueprintActionIcon(ButtonOf(t)?.Action);

    private void PaintTrigger(Trigger t, bool hover)
    {
        bool on = Wheel is { } wheel && Uses(wheel, t);
        if (t.Device == QuickWheelDevice.TurnUp) _turnUp.PaintKey(t.Index, on, hover);
        else if (t.Device == QuickWheelDevice.ScEncoderPress) _n3.PaintKnob(t.Index, on, hover);
        else _n3.ButtonHits[6 + t.Index].Stroke = on || hover ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, on ? (byte)0xFF : (byte)0x99)) : null;
    }

    private void SetStay(double seconds)
    {
        if (_config == null) return;
        _config.Osd.WheelDuration = Math.Round(seconds, 1);
        QueueSave();
        PaintStay();
    }

    private void PaintStay()
    {
        double seconds = _config?.Osd.WheelDuration ?? 0;
        bool stays = seconds >= 0.05;
        _stayTiles.Children.Clear();
        var now = CatalogPanel.BuildTile(new CatalogItem("", "Pick right away", "Letting go picks the item", MaterialIconKind.CursorDefaultClickOutline, ThemeManager.Accent, ""), !stays, false,
            () => { SldWheelStay.Value = 0; SetStay(0); });
        var later = CatalogPanel.BuildTile(new CatalogItem("", "Stay open", "Keep turning, or click", MaterialIconKind.TimerOutline, ThemeManager.Accent, ""), stays, false,
            () => { if (_config?.Osd.WheelDuration < 0.05) SldWheelStay.Value = 3; });
        Grid.SetColumn(later, 1);
        _stayTiles.Children.Add(now);
        _stayTiles.Children.Add(later);
        _stayRow.Visibility = Vis(stays);
        _stayText.Text = $"{seconds:F1} s";
    }
}
