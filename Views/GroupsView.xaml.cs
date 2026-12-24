using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// Groups page. Shows two kinds of groups as cards; a click on one opens the list of what's in it below:
///  - Device groups: <see cref="DeviceGroup"/> entries in config.Groups (Govee / Corsair / HA / audio outputs),
///    referenced by knob targets "group:&lt;name&gt;" and the "group_toggle" button action.
///  - App groups: <see cref="AppGroupDef"/> entries in config.AppGroups, shared by every knob and N3 encoder
///    whose Target is "apps". The Mixer edits the same groups.
/// What devices there are is in GroupsView.Devices.cs, which knobs and buttons use a group in GroupsView.Users.cs.
/// </summary>
public partial class GroupsView : UserControl
{
    private const double MinCardWidth = 400;
    private const int MaxColumns = 5;

    private AppConfig? _config;
    private Action<AppConfig>? _onSave;
    private AudioMixer? _mixer;

    private CorsairSync? _corsairSync;
    private HAIntegration? _ha;

    /// <summary>Raised after an app group's app list changes so the Mixer can redraw its chips.</summary>
    public Action? OnAppGroupsChanged { get; set; }

    /// <summary>Raised by a click on a knob that uses a group: (isStreamController, knob idx).</summary>
    public Action<bool, int>? OnOpenInMixer { get; set; }

    /// <summary>Raised by a click on a button that uses a group: (isStreamController, button idx).</summary>
    public Action<bool, int>? OnOpenButton { get; set; }

    private readonly TileList _list = new() { Margin = new Thickness(0, 0, 0, 12) };
    private object? _editing; // the DeviceGroup or AppGroupDef whose list is open
    private AppTiles? _apps;
    private int _columns = 1;

    public GroupsView()
    {
        InitializeComponent();
        _list.CloseRequested += () => Edit(null);
        ThemeManager.OnAccentChanged += () => Dispatcher.Invoke(() => { if (IsVisible) RebuildGroupPanel(); });
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RebuildGroupPanel();
            else _editing = null;
        };
        GroupPanel.SizeChanged += (_, e) =>
        {
            int columns = ColumnsFor(e.NewSize.Width);
            if (e.WidthChanged && columns != _columns) RebuildGroupPanel();
        };
        PageScroll.MouseLeftButtonUp += (_, _) => Edit(null);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _editing == null || e.OriginalSource is TextBox { Tag: "name" }) return;
            e.Handled = true;
            _list.Escape();
        };
    }

    private static int ColumnsFor(double width) => Math.Clamp((int)(width / MinCardWidth), 1, MaxColumns);

    public void SetCorsairSync(CorsairSync corsairSync) => _corsairSync = corsairSync;
    public void SetHAIntegration(HAIntegration? ha) => _ha = ha;
    public void SetMixer(AudioMixer? mixer) => _mixer = mixer;

    public void LoadConfig(AppConfig config, Action<AppConfig> onSave)
    {
        _config = config;
        _onSave = onSave;
        RebuildGroupPanel();
    }

    private void Save()
    {
        if (_config != null) _onSave?.Invoke(_config);
    }

    /// <summary>Push the group's apps onto every knob using it, save, and redraw here + in the Mixer.</summary>
    private void SaveAppGroups(AppGroupDef? group)
    {
        if (_config != null && group != null) AppGroupSync.Mirror(_config, group);
        Save();
        OnAppGroupsChanged?.Invoke();
        RebuildGroupPanel();
    }

    private void SaveDeviceGroups()
    {
        Save();
        RebuildGroupPanel();
    }

    // ── Page ─────────────────────────────────────────────────────────

    private void RebuildGroupPanel()
    {
        TopBar.Children.Clear();
        GroupPanel.Children.Clear();
        if (_config == null) return;
        // A profile switch or a deletion can take the open group away
        if (_editing is DeviceGroup d && !_config.Groups.Contains(d) || _editing is AppGroupDef a && !_config.AppGroups.Contains(a)) _editing = null;
        if (GroupPanel.ActualWidth > 0) _columns = ColumnsFor(GroupPanel.ActualWidth);

        TopBar.Children.Add(BuildPageHeader());
        AddSection("Device groups", "Lights, fans and speakers together. Point a knob at a group to dim or turn everything at once, or give it to a button to switch it on and off.",
            _config.Groups.Select(g => ((object)g, BuildDeviceGroupCard(g))).ToList(),
            BuildNewCard("New device group", "Lights, fans and speakers on one knob or button", MaterialIconKind.LightbulbGroupOutline, NewDeviceGroup));
        AddSection("App groups", "Several apps on one knob, like Spotify and Steam as Music. Knobs can share a group. They're the same groups as in the Mixer, so you can change them in either place.",
            _config.AppGroups.Select(g => ((object)g, BuildAppGroupCard(g))).ToList(),
            BuildNewCard("New app group", "Several apps on one knob", MaterialIconKind.Apps, NewAppGroup));
    }

    /// <summary>A row of cards for every kind of group. The open list goes right below the row of its card.</summary>
    private void AddSection(string title, string help, List<(object Group, Border Card)> cards, Border newCard)
    {
        var header = (StackPanel)UiKit.SectionHeader(title, cards.Count == 0 ? null : $"{cards.Count}");
        header.Margin = new Thickness(4, GroupPanel.Children.Count == 0 ? 0 : 10, 0, 6);
        var tip = UiKit.HelpTip(help, title);
        tip.Margin = new Thickness(6, 0, 0, 0);
        header.Children.Add(tip);
        GroupPanel.Children.Add(header);

        foreach (var chunk in cards.Append((Group: newCard, Card: newCard)).Chunk(_columns))
        {
            var row = new Grid { Margin = new Thickness(-5, 0, -5, 10) };
            for (int i = 0; i < _columns; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < chunk.Length; i++)
            {
                chunk[i].Card.Margin = new Thickness(5, 0, 5, 0);
                Grid.SetColumn(chunk[i].Card, i);
                row.Children.Add(chunk[i].Card);
            }
            GroupPanel.Children.Add(row);
            if (_editing == null || chunk.All(c => c.Group != _editing)) continue;
            _list.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ColorOf(_editing), 0x88));
            GroupPanel.Children.Add(_list);
        }
    }

    private static Color ColorOf(object group) => group is DeviceGroup d ? ParseColor(d.Color) : AppTiles.Color;

    /// <summary>Open the list of what's in a group, or close it with null.</summary>
    private void Edit(object? group)
    {
        if (group == _editing) return;
        _editing = group;
        _apps = null;
        RebuildGroupPanel();
        if (group is DeviceGroup devices) ShowDeviceList(devices);
        else if (group is AppGroupDef apps) ShowAppList(apps);
        else return;
        Focus(); // so Esc works
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BringListIntoView());
    }

    /// <summary>Scroll down as far as needed, but keep the card above the list in sight.</summary>
    private void BringListIntoView()
    {
        int at = GroupPanel.Children.IndexOf(_list);
        if (at < 1) return;
        double top = GroupPanel.Children[at - 1].TranslatePoint(new Point(), PageScroll).Y;
        double hidden = _list.TranslatePoint(new Point(0, _list.ActualHeight), PageScroll).Y - PageScroll.ViewportHeight;
        double by = top < 0 ? top : Math.Min(Math.Max(0, hidden), top);
        if (by != 0) PageScroll.ScrollToVerticalOffset(PageScroll.VerticalOffset + by);
    }

    /// <summary>Open the app group of a knob (used by the Mixer's "Open on the Groups page").</summary>
    public void FocusAppGroup(bool streamController, int knobIdx)
    {
        var knobs = streamController ? _config?.N3.Knobs : _config?.Knobs;
        var knob = knobs?.FirstOrDefault(k => k.Idx == knobIdx);
        Edit(_config != null && knob != null ? AppGroupSync.Find(_config, knob.AppGroup) : null);
    }

    private FrameworkElement BuildPageHeader()
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        int total = (_config?.Groups.Count ?? 0) + (_config?.AppGroups.Count ?? 0);
        if (total > 0)
        {
            var count = MakeCountPill(total == 1 ? "1 group" : $"{total} groups");
            count.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(count);
        }
        var add = MakePillButton("New group", MaterialIconKind.Plus);
        add.Click += (_, _) => GlassContextMenuHost.Show(add, new List<GlassMenuItem>
        {
            new("Device group", MaterialIconKind.LightbulbGroupOutline, NewDeviceGroup),
            new("App group", MaterialIconKind.Apps, NewAppGroup),
        });
        actions.Children.Add(add);
        var help = UiKit.HelpTip(
            "Click a group to tick what belongs to it.\n\n"
            + "\u201CUsed by\u201D shows the knobs and buttons that work with a group. Give one to a knob in the Mixer, or to a button on the Buttons page.",
            "Groups");
        return UiKit.PageHeader("Groups", "Several devices or apps on one knob or button",
            actions, MaterialIconKind.Group, titleHelp: help);
    }

    /// <summary>Small accent-tinted pill ("3 groups").</summary>
    private static Border MakeCountPill(string text)
    {
        var a = ThemeManager.Accent;
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 2, 9, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x18)),
            BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x55)),
            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(a) },
        };
    }

    // ── Cards ────────────────────────────────────────────────────────

    /// <summary>Card: icon, name and what's in it, the members, and who uses it. A click opens the list.</summary>
    private Border BuildCard(object group, MaterialIconKind icon, string name, Action<string> onRename, string subtitle,
        Func<IReadOnlyList<GlassMenuItem>> menu, IEnumerable<FrameworkElement> members, string choose, List<GroupUser> users, string unused)
    {
        var color = ColorOf(group);
        bool on = group == _editing;

        var tile = UiKit.IconTile(color, icon, 38);
        tile.Margin = new Thickness(0, 0, 12, 0);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        names.Children.Add(BuildInlineName(name, onRename));
        var sub = UiKit.MutedText(subtitle, 12);
        sub.Margin = new Thickness(0, 2, 0, 0);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(sub);
        var more = UiKit.MoreButton(menu);
        more.VerticalAlignment = VerticalAlignment.Top;
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (part, column) in new (UIElement, int)[] { (tile, 0), (names, 1), (more, 2) })
        {
            Grid.SetColumn(part, column);
            head.Children.Add(part);
        }

        var inside = new WrapPanel { Margin = new Thickness(0, 0, -6, 6) };
        foreach (var member in members) inside.Children.Add(member);
        inside.Children.Add(TargetGallery.BuildChip(choose, true, () => Edit(group)));

        var used = new WrapPanel { Margin = new Thickness(0, 0, -6, -4) };
        var label = UiKit.MutedText(users.Count == 0 ? unused : "Used by", 12);
        label.Margin = new Thickness(0, 0, 8, 4);
        label.TextWrapping = TextWrapping.Wrap;
        used.Children.Add(label);
        foreach (var user in users) used.Children.Add(BuildUserPill(user));

        // "Used by" stays at the bottom, so it lines up in cards next to each other
        var body = new DockPanel { Margin = new Thickness(16, 14, 14, 13) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(used, Dock.Bottom);
        body.Children.Add(head);
        body.Children.Add(used);
        body.Children.Add(inside);

        var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = body, Cursor = Cursors.Hand };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        HookCard(card, tile, color, on, () => Edit(on ? null : group));
        return card;
    }

    private static void HookCard(Border card, Border tile, Color color, bool on, Action onClick)
    {
        void Paint(bool hover)
        {
            if (on || hover) card.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(color, on ? (byte)0xCC : (byte)0x77));
            else card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            tile.Effect = on || hover ? new DropShadowEffect { Color = color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6 } : null;
        }
        Paint(false);
        card.MouseEnter += (_, _) => Paint(true);
        card.MouseLeave += (_, _) => Paint(false);
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
    }

    /// <summary>The last card of a section, to add one. The only one while there are none.</summary>
    private Border BuildNewCard(string title, string text, MaterialIconKind icon, Action onClick)
    {
        var tile = UiKit.IconTile(ThemeManager.Accent, MaterialIconKind.Plus, 38);
        tile.Margin = new Thickness(0, 0, 12, 0);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        names.Children.Add(name);
        var sub = UiKit.MutedText(text, 12);
        sub.Margin = new Thickness(0, 2, 0, 0);
        sub.TextWrapping = TextWrapping.Wrap;
        names.Children.Add(sub);
        var faint = UiKit.Icon(icon, 30);
        faint.Opacity = 0.35;
        faint.Margin = new Thickness(12, 0, 4, 0);
        var body = new DockPanel { Margin = new Thickness(16, 14, 14, 14), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(faint, Dock.Right);
        body.Children.Add(tile);
        body.Children.Add(faint);
        body.Children.Add(names);
        var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = body, Cursor = Cursors.Hand, MinHeight = 76, VerticalAlignment = VerticalAlignment.Top };
        card.SetResourceReference(Border.BackgroundProperty, "BgDarkBrush"); // quieter than a real group
        HookCard(card, tile, ThemeManager.Accent, false, onClick);
        return card;
    }

    /// <summary>Name text that swaps to a borderless text box on click.</summary>
    private FrameworkElement BuildInlineName(string name, Action<string> onRename)
    {
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        var text = new TextBlock
        {
            Text = name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = "Click to rename",
            Cursor = Cursors.IBeam,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        host.Children.Add(text);

        var box = new TextBox
        {
            Text = name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(-5, -2, 0, -2),
            MinWidth = 180,
            MaxLength = 40,
            Visibility = Visibility.Collapsed,
            Tag = "name",
        };
        box.SetResourceReference(TextBox.BackgroundProperty, "InputBgBrush");
        box.SetResourceReference(TextBox.ForegroundProperty, "TextPrimaryBrush");
        box.SetResourceReference(TextBox.CaretBrushProperty, "AccentBrush");
        box.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x88));
        host.Children.Add(box);

        bool committing = false;
        void Commit(bool accept)
        {
            if (committing) return;
            committing = true;
            var newName = box.Text.Trim();
            box.Visibility = Visibility.Collapsed;
            text.Visibility = Visibility.Visible;
            if (accept && !string.IsNullOrEmpty(newName) && newName != name)
                Dispatcher.BeginInvoke(() => onRename(newName));
            committing = false;
        }

        text.MouseEnter += (_, _) => text.TextDecorations = TextDecorations.Underline;
        text.MouseLeave += (_, _) => text.TextDecorations = null;
        text.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            box.Text = name;
            text.Visibility = Visibility.Collapsed;
            box.Visibility = Visibility.Visible;
            box.Focus();
            box.SelectAll();
        };
        box.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) => e.Handled = true), true);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Commit(false); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => { if (box.Visibility == Visibility.Visible) Commit(true); };
        return host;
    }

    /// <summary>What's in a group: icon and name. Dimmed when it isn't there right now.</summary>
    private static Border BuildMember(FrameworkElement icon, string name, string tooltip, bool there, FrameworkElement? mark = null)
    {
        var text = new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(7, 0, 0, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, there ? "TextPrimaryBrush" : "TextSecBrush");
        icon.VerticalAlignment = VerticalAlignment.Center;
        if (!there) icon.Opacity = 0.55;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        if (mark != null) row.Children.Add(mark);
        var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 4, 10, 4), Margin = new Thickness(0, 2, 6, 2), ToolTip = tooltip, Child = row };
        chip.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        return chip;
    }

    // ── App groups ───────────────────────────────────────────────────

    private Border BuildAppGroupCard(AppGroupDef group)
    {
        var playing = AppTiles.PlayingApps(_mixer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var users = UsersOf(group);
        int now = group.Apps.Count(playing.Contains);
        string subtitle = group.Apps.Count == 0 ? "No apps yet" : $"{group.Apps.Count} app{(group.Apps.Count == 1 ? "" : "s")}";
        if (now > 0) subtitle += $" \u00B7 {now} playing now";

        return BuildCard(group, MaterialIconKind.Apps, group.Name, name => RenameAppGroup(group, name), subtitle, () => new List<GlassMenuItem>
        {
            new("Add or remove apps", MaterialIconKind.CheckboxMultipleMarkedOutline, () => Edit(group)),
            new("Rename", MaterialIconKind.PencilOutline, () =>
            {
                var name = GroupNameDialog.Prompt(Window.GetWindow(this), "Rename app group",
                    "The knobs that use it keep working.", group.Name,
                    _config?.AppGroups.Select(x => x.Name) ?? Enumerable.Empty<string>(), "Save");
                if (!string.IsNullOrWhiteSpace(name)) RenameAppGroup(group, name);
            }),
            GlassMenuItem.Sep,
            new("Remove all apps", MaterialIconKind.DeleteSweepOutline, () =>
            {
                if (!GlassDialog.Confirm($"Remove all {group.Apps.Count} apps from {group.Name}?", "Clear app group",
                    dangerYes: true, Window.GetWindow(this))) return;
                group.Apps.Clear();
                SaveAppGroups(group);
                _list.Refresh();
            }, IsDanger: true, IsEnabled: group.Apps.Count > 0),
            new("Delete group", MaterialIconKind.DeleteOutline, () =>
            {
                string msg = $"Delete \"{group.Name}\"?";
                var knobs = users.Where(u => u.IsKnob).ToList();
                if (knobs.Count > 0)
                    msg += $"\n\n{string.Join(", ", knobs.Select(u => u.Label))} will keep their current apps but won't be linked any more.";
                if (!GlassDialog.Confirm(msg, "Delete app group", dangerYes: true, Window.GetWindow(this)) || _config == null) return;
                AppGroupSync.Delete(_config, group);
                SaveAppGroups(null);
            }, IsDanger: true),
        }, group.Apps.Select(app => BuildAppMember(app, playing.Contains(app))),
            group.Apps.Count == 0 ? "Choose apps" : "Add or remove apps", users, "Not on a knob yet. Choose it for a knob in the Mixer.");
    }

    private static FrameworkElement BuildAppMember(string app, bool playing)
    {
        FrameworkElement icon;
        if (AppTiles.Icon(app) is { } image)
        {
            icon = new Image { Source = image, Width = 18, Height = 18, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        }
        else icon = UiKit.Icon(MaterialIconKind.Application, 16);

        StackPanel? bars = null;
        if (playing)
        {
            bars = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (double height in new[] { 6.0, 10.0, 7.0 })
            {
                var bar = new Border { Width = 2, Height = height, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Bottom };
                bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                bars.Children.Add(bar);
            }
        }
        return BuildMember(icon, AppPathPicker.NameFor(app), $"{app}.exe \u00B7 {(playing ? "playing audio now" : "not playing")}", playing, bars);
    }

    private void ShowAppList(AppGroupDef group)
    {
        _apps = new AppTiles(_mixer, group.Apps, _config!.AppGroups.SelectMany(g => g.Apps));
        List<GridPicker.Choice> Tiles() => _apps.Tiles(group.Apps, ticks: true, app => ToggleApp(group, app), app => InOtherGroup(group, app));
        _list.Show(new TileList.Source(
            Title: () => $"Which apps are in {group.Name}?",
            Tiles: () => Tiles().Append(AppTiles.Other(() => Window.GetWindow(this), () => group.Apps, app => ToggleApp(group, app))).ToList(),
            Typed: text => AppTiles.Typed(text, Tiles(), app => ToggleApp(group, app))));
    }

    private string? InOtherGroup(AppGroupDef group, string app) =>
        _config!.AppGroups.FirstOrDefault(g => g != group && g.Apps.Contains(app, StringComparer.OrdinalIgnoreCase)) is { } other ? $"Also in {other.Name}" : null;

    private void ToggleApp(AppGroupDef group, string app)
    {
        if (group.Apps.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)) == 0) group.Apps.Add(app);
        SaveAppGroups(group);
    }

    private void RenameAppGroup(AppGroupDef group, string newName)
    {
        if (_config == null || string.IsNullOrWhiteSpace(newName)) return;
        AppGroupSync.Rename(_config, group, newName.Trim());
        SaveAppGroups(group);
        _list.Refresh();
    }

    private void NewAppGroup()
    {
        if (_config == null) return;
        var name = GroupNameDialog.Prompt(Window.GetWindow(this), "New app group",
            "Put several apps on one knob, like Spotify and Steam as Music.", "",
            _config.AppGroups.Select(x => x.Name), "Create",
            GroupNameDialog.AppGroupSuggestions, MaterialIconKind.Plus);
        if (string.IsNullOrWhiteSpace(name)) return;
        var group = AppGroupSync.Create(_config, name);
        SaveAppGroups(null);
        Edit(group);
    }

    // ── Buttons and colors ───────────────────────────────────────────

    /// <summary>Rounded accent button with an icon.</summary>
    private static Button MakePillButton(string text, MaterialIconKind icon)
    {
        var button = new Button { Cursor = Cursors.Hand, Focusable = false };
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.PaddingProperty, new Thickness(12, 7, 14, 7));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };

        var image = UiKit.Icon(icon, 14, "BgBaseBrush");
        image.Margin = new Thickness(0, 0, 6, 0);
        var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "BgBaseBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(image);
        row.Children.Add(label);
        button.Content = row;

        void Paint(bool hover) => button.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, hover ? (byte)0xDD : (byte)0xFF));
        Paint(false);
        button.MouseEnter += (_, _) => Paint(true);
        button.MouseLeave += (_, _) => Paint(false);
        return button;
    }

    private static readonly (string Name, string Hex)[] GroupColors =
    {
        ("Mint", "#69F0AE"), ("Blue", "#42A5F5"), ("Orange", "#FF7043"), ("Purple", "#AB47BC"), ("Amber", "#FFCA28"),
        ("Cyan", "#26C6DA"), ("Red", "#EF5350"), ("Green", "#66BB6A"), ("Coral", "#FF8A65"), ("Violet", "#7E57C2"),
    };

    private static Color ParseColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(0x69, 0xF0, 0xAE); }
    }
}
