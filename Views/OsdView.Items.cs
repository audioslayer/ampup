using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Services;
using AmpUp.Services;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// "What it shows" of a Quick Wheel: the kind of wheel, a tile per item it can show, and for a Custom
/// wheel the actions, with an editor per slice that opens in the same place.
/// </summary>
public partial class OsdView
{
    private const int MaxItemTiles = 60; // SignalRGB can have hundreds of effects

    private sealed record SlotAction(string Id, string Name, string Category, string About);

    // Actions a Custom slice can run
    private static readonly SlotAction[] SlotActions =
    {
        new("media_play_pause", "Play / pause", "Media", "The app that's playing"),
        new("media_next", "Next track", "Media", "Skip forward"),
        new("media_prev", "Previous track", "Media", "Skip back"),
        new("media_stop", "Stop", "Media", "Stop playing"),
        new("volume_up", "Volume up", "Media", "Windows volume"),
        new("volume_down", "Volume down", "Media", "Windows volume"),
        new("mute_master", "Mute speakers", "Mute", "All sound"),
        new("mute_mic", "Mute mic", "Mute", "The default mic"),
        new("mute_active_window", "Mute active window", "Mute", "The app in front"),
        new("mute_device", "Mute output device", "Mute", "One speaker or headset"),
        new("mute_input_device", "Mute input device", "Mute", "One mic"),
        new("select_output", "Use output device", "Devices", "Switch to a speaker"),
        new("select_input", "Use input device", "Devices", "Switch to a mic"),
        new("cycle_output", "Next output device", "Devices", "One further each time"),
        new("cycle_input", "Next input device", "Devices", "One further each time"),
        new("launch_exe", "Launch app", "Apps and system", "Open an app"),
        new("open_url", "Open URL", "Apps and system", "Open a web page"),
        new("macro", "Macro", "Apps and system", "Press keys"),
        new("screenshot", "Screenshot", "Apps and system", "Capture the screen"),
        new("switch_profile", "Switch profile", "Apps and system", "Go to a profile"),
        new("cycle_brightness", "Cycle LED brightness", "Apps and system", "Next brightness step"),
        new("signalrgb_effect", "SignalRGB effect", "Apps and system", "Start an effect"),
        new("power_sleep", "Sleep", "Power", "Put the PC to sleep"),
        new("power_hibernate", "Hibernate", "Power", "Save and turn off"),
        new("power_lock", "Lock", "Power", "Lock Windows"),
        new("power_logoff", "Sign out", "Power", "Of Windows"),
        new("power_off", "Shutdown", "Power", "Turn the PC off"),
        new("power_restart", "Restart", "Power", "Restart the PC"),
    };

    private int _editSlot = -1; // slot of a Custom wheel being edited; one past the last = a new one
    private readonly Dictionary<string, Border> _itemRings = new(); // a frame around each item's tile, by item id

    private static string ActionName(string id) => SlotActions.FirstOrDefault(a => a.Id == id)?.Name ?? id;

    private static bool UsesDevice(string action) => action is "select_output" or "select_input" or "mute_device" or "mute_input_device";

    private static bool UsesInput(string action) => action is "select_input" or "mute_input_device";

    private static int SlotOf(string itemId) => int.Parse(itemId[QuickWheelContent.CustomSlotIdPrefix.Length..]);

    // ── What it shows ─────────────────────────────────────────────────

    private void RefreshItemsPart()
    {
        _itemsPart.Children.Clear();
        _itemRings.Clear();
        if (Wheel is not { } wheel) return;
        if (_editSlot >= 0)
        {
            BuildSlotEditor(wheel);
            return;
        }

        _itemsPart.Children.Add(Section("Fill the wheel with", WheelModeHelp(wheel.Mode), top: 4));
        var modes = TileGrid(168, 4);
        foreach (var m in WheelModes)
            modes.Children.Add(CatalogPanel.BuildTile(new CatalogItem("", m.Name, m.About, m.Icon, m.Color, ""), wheel.Mode == m.Mode, false, () => SetMode(m.Mode)));
        _itemsPart.Children.Add(modes);

        if (wheel.Mode == QuickWheelMode.Custom) AddSlotTiles(wheel);
        else AddItemTiles(wheel);
        PaintItemRings(_slice);
    }

    private void SetMode(QuickWheelMode mode)
    {
        if (Wheel is not { } wheel || wheel.Mode == mode) return;
        wheel.Mode = mode;
        _available = null;
        QueueSave();
        RefreshWheel(startSlice: true);
        RefreshWheelTiles();
        RefreshItemsPart();
    }

    /// <summary>A light frame around the tile of the slice being pointed at.</summary>
    private void PaintItemRings(int slice)
    {
        string? id = slice >= 0 && slice < _content.Items.Count ? _content.Items[slice].Id : null;
        foreach (var (key, ring) in _itemRings)
            ring.BorderBrush = key == id ? new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0xCC)) : Brushes.Transparent;
    }

    private FrameworkElement Ringed(string id, FrameworkElement tile)
    {
        var ring = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Child = tile };
        ring.MouseEnter += (_, _) =>
        {
            int at = _content.Items.FindIndex(i => i.Id == id);
            if (at >= 0) _halo.Highlight(at);
        };
        ring.MouseLeave += (_, _) => _halo.Highlight(_slice);
        _itemRings[id] = ring;
        return ring;
    }

    private static List<string> PicksOf(QuickWheelConfig w) => w.Mode switch
    {
        QuickWheelMode.OutputDevice => w.OutputDeviceIds,
        QuickWheelMode.InputDevice => w.InputDeviceIds,
        QuickWheelMode.SignalRgbEffect => w.SignalRgbEffects,
        QuickWheelMode.ObsScene => w.ObsScenes,
        QuickWheelMode.MediaControls => w.MediaActions,
        _ => w.ProfileNames,
    };

    /// <summary>The user's picks. A wheel without any shows everything; that becomes the list to change.</summary>
    private List<string> OwnPicks(QuickWheelConfig w)
    {
        var picks = PicksOf(w);
        if (picks.Count == 0) picks.AddRange(_content.Items.Select(i => i.Id));
        return picks;
    }

    /// <summary>What a wheel of this kind can show on this PC, and which of it is in use.</summary>
    private List<(string id, string name)> Available(QuickWheelMode mode)
    {
        if (_available != null) return _available;
        switch (mode)
        {
            case QuickWheelMode.OutputDevice or QuickWheelMode.InputDevice:
                var flow = mode == QuickWheelMode.OutputDevice ? NAudio.CoreAudioApi.DataFlow.Render : NAudio.CoreAudioApi.DataFlow.Capture;
                _inUseId = GetDefaultDeviceId(flow);
                return _available = GetAudioDevices(flow);
            case QuickWheelMode.SignalRgbEffect:
                _inUseId = SignalRgbEffectCatalog.LastAppliedEffectName;
                return _available = GetSignalRgbEffectNames().Select(n => (n, n)).ToList();
            case QuickWheelMode.ObsScene:
                _inUseId = App.Obs?.CurrentScene ?? "";
                return _available = App.Obs?.IsAvailable == true ? App.Obs.Scenes.Select(n => (n, n)).ToList() : new();
            case QuickWheelMode.MediaControls:
                _inUseId = "";
                return _available = QuickWheelContent.MediaControls.Select(m => (m.id, m.label)).ToList();
            default:
                _inUseId = _config?.ActiveProfile ?? "";
                return _available = (_config?.Profiles ?? new()).Select(p => (p, p)).ToList();
        }
    }

    private void AddItemTiles(QuickWheelConfig wheel)
    {
        var available = Available(wheel.Mode);
        if (wheel.Mode == QuickWheelMode.SignalRgbEffect && available.Count == 0)
            _itemsPart.Children.Add(MakeWarning("SignalRGB isn't installed on this PC, so there are no effects to pick. Install SignalRGB and reopen this page."));
        if (wheel.Mode == QuickWheelMode.ObsScene && available.Count == 0)
            _itemsPart.Children.Add(MakeWarning(App.Obs?.IsAvailable == true ? "OBS has no scenes yet."
                : "Connect OBS in Settings \u2192 Integrations to pick its scenes. Until then the wheel shows the first scenes OBS reports."));

        var picks = PicksOf(wheel);
        // On the wheel first, in wheel order. Picked ones that are away (unplugged, removed) stay listed so they aren't lost.
        var items = picks.Select(id => available.FirstOrDefault(a => a.id == id) is { id: not null } found ? (found.id, found.name, away: false) : (id, name: id, away: true))
            .Concat(available.Where(a => !picks.Contains(a.id)).Select(a => (a.id, a.name, away: false))).ToList();
        if (items.Count == 0)
        {
            if (wheel.Mode is QuickWheelMode.OutputDevice or QuickWheelMode.InputDevice or QuickWheelMode.Profile)
                _itemsPart.Children.Add(Text("Nothing found on this PC.", 12.5, "TextDimBrush"));
            return;
        }

        bool all = picks.Count == 0;
        var everything = TargetGallery.BuildChip("Show everything", all, () =>
        {
            if (picks.Count == 0) return;
            picks.Clear();
            WheelChanged();
            RefreshItemsPart();
        }, $"No picks of your own: the wheel shows what's there, up to {WheelMaxItems}, and new ones appear by themselves");
        _itemsPart.Children.Add(Section($"On the wheel ({_content.Items.Count} of {WheelMaxItems})",
            "Click a tile to put it on the wheel or take it off. The arrows below the wheel change the order.\n\n" +
            "Right-click a tile, or a slice on the wheel, to give it your own icon.", everything, top: 14));

        var grid = TileGrid(204, 3);
        var more = Text("", 12, "TextDimBrush");
        more.Margin = new Thickness(6, 8, 0, 0);
        void Fill(string query)
        {
            grid.Children.Clear();
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = items.Where(i => words.All(w => i.name.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var (id, name, away) in matches.Take(MaxItemTiles))
            {
                int at = _content.Items.FindIndex(i => i.Id == id);
                bool on = at >= 0 || picks.Contains(id), full = !on && _content.Items.Count >= WheelMaxItems;
                bool inUse = _inUseId.Length > 0 && id.Equals(_inUseId, StringComparison.OrdinalIgnoreCase);
                var (symbol, color, image) = ItemVisual(wheel, id);
                string about = away ? "Not available now" : string.Join(", ", new[] { at >= 0 ? $"Slice {at + 1}" : null, inUse ? "in use" : null }.Where(t => t != null));
                if (about.Length == 0) about = full ? "The wheel is full" : "Click to add";
                var item = new CatalogItem(id, away ? "Not connected" : name, Capital(about), GridPicker.ParseKind(symbol), color, "", null, image);
                if (away && wheel.Mode is not (QuickWheelMode.OutputDevice or QuickWheelMode.InputDevice)) item = item with { Title = name };
                var tile = CatalogPanel.BuildTile(item, on, false, () => { if (!full) ToggleItem(wheel, id, on); }, on ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline);
                tile.Opacity = full || away ? 0.55 : 1;
                tile.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowItemIconMenu(id, name, tile); };
                grid.Children.Add(Ringed(id, tile));
            }
            more.Text = matches.Count == 0 ? $"Nothing matches \u201C{query}\u201D." : $"{matches.Count - MaxItemTiles} more. Type a name to find one.";
            more.Visibility = Vis(matches.Count == 0 || matches.Count > MaxItemTiles);
            PaintItemRings(_slice);
        }
        if (items.Count > 24) _itemsPart.Children.Add(BuildSearch("Search", _itemQuery, q => { _itemQuery = q; _itemRings.Clear(); Fill(q); }));
        else _itemQuery = "";
        _itemsPart.Children.Add(grid);
        _itemsPart.Children.Add(more);
        Fill(_itemQuery);
    }

    private string _itemQuery = "";

    private void ToggleItem(QuickWheelConfig wheel, string id, bool on)
    {
        var picks = OwnPicks(wheel);
        if (on)
        {
            if (picks.Count == 1) return; // an empty list means "everything"
            picks.Remove(id);
        }
        else picks.Add(id);
        WheelChanged();
        if (!on && _content.Items.FindIndex(i => i.Id == id) is >= 0 and var at) SelectSlice(at, openEditor: false);
        RefreshItemsPart();
    }

    private static Border BuildSearch(string placeholder, string text, Action<string> onChanged)
    {
        var box = new TextBox { FontSize = 12.5, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), Text = text };
        var hint = Text(placeholder, 12.5, "TextDimBrush");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(2, 0, 0, 0);
        hint.Visibility = Vis(text.Length == 0);
        box.TextChanged += (_, _) =>
        {
            hint.Visibility = Vis(box.Text.Length == 0);
            onChanged(box.Text.Trim());
        };
        var row = new DockPanel();
        var icon = UiKit.Icon(MaterialIconKind.Magnify, 15);
        icon.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(icon);
        var typing = new Grid();
        typing.Children.Add(hint);
        typing.Children.Add(box);
        row.Children.Add(typing);
        var frame = Card(row, new Thickness(10, 0, 10, 0), 9, "InputBgBrush");
        frame.Height = 32;
        frame.MaxWidth = 300;
        frame.HorizontalAlignment = HorizontalAlignment.Stretch;
        frame.Margin = new Thickness(2, 0, 2, 6);
        frame.Cursor = Cursors.IBeam;
        frame.MouseLeftButtonUp += (_, _) => box.Focus();
        return frame;
    }

    // ── Icons ─────────────────────────────────────────────────────────

    /// <summary>What an item looks like on this wheel: its default, with the wheel's own icon on top.</summary>
    private (string symbol, Color color, ImageSource? image) ItemVisual(QuickWheelConfig wheel, string id)
    {
        var (symbol, color) = QuickWheelContent.GetDefaultItemVisual(_config!, wheel.Mode, id);
        if (!wheel.ItemIcons.TryGetValue(id, out var own)) return (symbol, color, null);
        var (ownSymbol, ownColor, image) = QuickWheelContent.GetSlotVisuals(new CustomWheelSlot { Icon = own.Icon, Color = own.Color });
        return (string.IsNullOrEmpty(own.Icon) || image != null ? symbol : ownSymbol,
            string.IsNullOrEmpty(own.Color) ? color : ownColor, image);
    }

    /// <summary>A Custom wheel keeps the icon on the slot, the others in a list by item id.</summary>
    private (string icon, string color) OwnIcon(string id)
    {
        if (Wheel is not { } wheel) return ("", "");
        if (wheel.Mode == QuickWheelMode.Custom) return (wheel.CustomSlots[SlotOf(id)].Icon ?? "", wheel.CustomSlots[SlotOf(id)].Color ?? "");
        return wheel.ItemIcons.TryGetValue(id, out var own) ? (own.Icon ?? "", own.Color ?? "") : ("", "");
    }

    private bool HasOwnIcon(string id) => OwnIcon(id) != ("", "");

    /// <summary>Give an item its own icon and color; both empty = back to the default.</summary>
    private void SetItemIcon(string id, string icon, string color)
    {
        if (Wheel is not { } wheel) return;
        if (wheel.Mode == QuickWheelMode.Custom) (wheel.CustomSlots[SlotOf(id)].Icon, wheel.CustomSlots[SlotOf(id)].Color) = (icon, color);
        else if (icon.Length == 0 && color.Length == 0) wheel.ItemIcons.Remove(id);
        else wheel.ItemIcons[id] = new WheelItemIcon { Icon = icon, Color = color };
        WheelChanged();
        RefreshItemsPart();
    }

    private void PickItemIcon(string id)
    {
        var dialog = new StreamControllerIconPickerDialog(bakeColor: true) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;
        string color = dialog.SelectedColor.Length > 0 ? dialog.SelectedColor : OwnIcon(id).color;
        if (!string.IsNullOrWhiteSpace(dialog.SelectedDownloadedImagePath)) SetItemIcon(id, dialog.SelectedDownloadedImagePath!, color);
        else if (!string.IsNullOrWhiteSpace(dialog.SelectedIconKind))
            SetItemIcon(id, dialog.SelectedIconKind!, dialog.SelectedColor.Length == 0 && dialog.SelectedAccent is Color a ? $"#{a.R:X2}{a.G:X2}{a.B:X2}" : color);
    }

    private void ShowItemIconMenu(int slice, FrameworkElement anchor) => ShowItemIconMenu(_content.Items[slice].Id, _content.Items[slice].Label, anchor);

    private void ShowItemIconMenu(string id, string name, FrameworkElement anchor) => GlassContextMenuHost.Show(anchor, new List<GlassMenuItem>
    {
        new($"Choose icon for \u201C{name}\u201D\u2026", MaterialIconKind.ImageEditOutline, () => PickItemIcon(id)),
        new("Use default icon", MaterialIconKind.Restore, () => SetItemIcon(id, "", ""), IsEnabled: HasOwnIcon(id)),
    });

    // ── Custom wheel ──────────────────────────────────────────────────

    private void AddSlotTiles(QuickWheelConfig wheel)
    {
        _itemsPart.Children.Add(Section($"Slices ({wheel.CustomSlots.Count} of {WheelMaxItems})",
            "Each slice runs one action. Click one, here or on the wheel, to change what it does and what it's called.", top: 14));
        var grid = TileGrid(204, 3);
        for (int i = 0; i < wheel.CustomSlots.Count; i++)
        {
            int index = i;
            var slot = wheel.CustomSlots[i];
            var (symbol, color, image) = QuickWheelContent.GetSlotVisuals(slot);
            string id = QuickWheelContent.CustomSlotIdPrefix + i, action = ActionName(slot.ActionId);
            var item = new CatalogItem(id, slot.Label, action == slot.Label ? $"Slice {i + 1}" : $"Slice {i + 1}, {action}", GridPicker.ParseKind(symbol), color, "", null, image);
            var tile = CatalogPanel.BuildTile(item, false, false, () => EditSlot(index), MaterialIconKind.ChevronRight);
            tile.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowItemIconMenu(id, slot.Label, tile); };
            grid.Children.Add(Ringed(id, tile));
        }
        if (wheel.CustomSlots.Count < WheelMaxItems)
            grid.Children.Add(new Border
            {
                BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
                Child = CatalogPanel.BuildTile(new CatalogItem("", "Add a slice", "Choose what it does", MaterialIconKind.Plus, ThemeManager.Accent, ""), false, false, () => EditSlot(wheel.CustomSlots.Count)),
            });
        _itemsPart.Children.Add(grid);
    }

    /// <summary>Open the editor of a slot, or close it with -1.</summary>
    private void EditSlot(int slot)
    {
        if (slot < 0 && _editSlot < 0) return;
        _editSlot = slot;
        _firstScroll.ScrollToTop();
        if (Wheel != null) RefreshWheel();
        ShowParts();
    }

    private void BuildSlotEditor(QuickWheelConfig wheel)
    {
        var slot = _editSlot < wheel.CustomSlots.Count ? wheel.CustomSlots[_editSlot] : null;

        var head = new Grid { Margin = new Thickness(0, 10, 0, 6) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var back = UiKit.IconButton(MaterialIconKind.ArrowLeft, "Back to all slices", _ => EditSlot(-1));
        back.Margin = new Thickness(0, 0, 8, 0);
        left.Children.Add(back);
        left.Children.Add(Text(slot == null ? "What should the new slice do?" : $"Slice {_editSlot + 1}", 14, bold: true));
        head.Children.Add(left);
        if (slot != null)
        {
            var done = ButtonsView.BuildV2BarButton(MaterialIconKind.Check, "Done", filled: false, () => EditSlot(-1), out _);
            done.HorizontalAlignment = HorizontalAlignment.Right;
            done.ToolTip = "Back to all slices. Changes are already saved.";
            head.Children.Add(done);
        }
        _itemsPart.Children.Add(head);

        if (slot != null)
        {
            _itemsPart.Children.Add(Section("Name on the wheel", top: 2));
            var name = new TextBox { Text = slot.Label, FontSize = 13, Height = 34, Padding = new Thickness(6, 2, 6, 2), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(2, 0, 2, 0), ToolTip = "Shown in the middle of the wheel. Empty = the name of the action." };
            name.TextChanged += (_, _) =>
            {
                slot.Label = name.Text.Trim().Length > 0 ? name.Text.Trim() : AutoName(slot);
                WheelChanged();
            };
            _slotName = name;
            var nameRow = new Grid(); // MaxWidth centers a stretched box; keep it at the left
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 424 });
            nameRow.Children.Add(name);
            _itemsPart.Children.Add(nameRow);
            AddSlotSetting(slot);
        }

        foreach (var group in SlotActions.GroupBy(a => a.Category))
        {
            _itemsPart.Children.Add(Section(group.Key));
            var grid = TileGrid(196, 3);
            foreach (var a in group)
            {
                var (symbol, color) = QuickWheelContent.GetActionVisuals(a.Id);
                grid.Children.Add(CatalogPanel.BuildTile(new CatalogItem(a.Id, a.Name, a.About, GridPicker.ParseKind(symbol), color, a.Category), slot?.ActionId == a.Id, false, () => SetSlotAction(wheel, a.Id)));
            }
            _itemsPart.Children.Add(grid);
        }
    }

    private TextBox? _slotName;

    /// <summary>What a slice is called until the user types a name: the app, device or profile it's for, or its action.</summary>
    private string AutoName(CustomWheelSlot slot) => slot.ActionId switch
    {
        "launch_exe" when !string.IsNullOrWhiteSpace(slot.Path) => AppPathPicker.NameFor(slot.Path),
        "switch_profile" when !string.IsNullOrEmpty(slot.ProfileName) => slot.ProfileName,
        "signalrgb_effect" when !string.IsNullOrEmpty(slot.Path) => slot.Path,
        _ when UsesDevice(slot.ActionId) && SlotDevices(slot).FirstOrDefault(d => d.id == slot.DeviceId).name is { } device => device,
        _ => ActionName(slot.ActionId),
    };

    private static List<(string id, string name)> SlotDevices(CustomWheelSlot slot) =>
        GetAudioDevices(UsesInput(slot.ActionId) ? NAudio.CoreAudioApi.DataFlow.Capture : NAudio.CoreAudioApi.DataFlow.Render);

    /// <summary>Change a slot; a name the user didn't type follows what the slice does.</summary>
    private void ChangeSlot(CustomWheelSlot slot, Action change)
    {
        bool auto = string.IsNullOrEmpty(slot.Label) || slot.Label == "Mute Master" || SlotActions.Any(a => a.Name.Equals(slot.Label, StringComparison.OrdinalIgnoreCase)) || slot.Label == AutoName(slot);
        change();
        if (auto) slot.Label = AutoName(slot);
        WheelChanged();
    }

    private void SetSlotAction(QuickWheelConfig wheel, string action)
    {
        CustomWheelSlot slot;
        if (_editSlot < wheel.CustomSlots.Count) slot = wheel.CustomSlots[_editSlot];
        else wheel.CustomSlots.Add(slot = new CustomWheelSlot());
        if (slot.ActionId == action) return;
        ChangeSlot(slot, () =>
        {
            // Path is shared by app / URL / effect, so don't carry an app over into a web address
            slot.Path = "";
            if (UsesInput(action) != UsesInput(slot.ActionId)) slot.DeviceId = "";
            slot.ActionId = action;
            // Start with a choice that works
            if (UsesDevice(action) && slot.DeviceId.Length == 0) slot.DeviceId = SlotDevices(slot).FirstOrDefault().id ?? "";
            if (action == "switch_profile" && slot.ProfileName.Length == 0) slot.ProfileName = _config?.Profiles.FirstOrDefault() ?? "";
            if (action == "signalrgb_effect") slot.Path = GetSignalRgbEffectNames().FirstOrDefault() ?? "";
        });
        _firstScroll.ScrollToTop();
        ShowParts();
    }

    /// <summary>The setting that belongs to the slot's action, if it has one.</summary>
    private void AddSlotSetting(CustomWheelSlot slot)
    {
        TextBox Box(string text, string tip, Action<string> set)
        {
            var box = new TextBox { Text = text, FontSize = 13, MinHeight = 34, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(2, 0, 2, 0), ToolTip = tip };
            box.TextChanged += (_, _) => { set(box.Text); WheelChanged(); };
            return box;
        }
        void Choices(string title, IEnumerable<(string value, string name, string about)> choices, string current, MaterialIconKind icon, Color color, Action<string> set)
        {
            _itemsPart.Children.Add(Section(title));
            var grid = TileGrid(204, 3);
            foreach (var (value, name, about) in choices)
                grid.Children.Add(CatalogPanel.BuildTile(new CatalogItem(value, name, about, icon, color, ""), value == current, false, () =>
                {
                    ChangeSlot(slot, () => set(value));
                    RefreshItemsPart();
                }));
            if (grid.Children.Count > 0) _itemsPart.Children.Add(grid);
            else _itemsPart.Children.Add(Text("None found on this PC.", 12.5, "TextDimBrush"));
        }

        var (symbol, tint) = QuickWheelContent.GetActionVisuals(slot.ActionId);
        var kind = GridPicker.ParseKind(symbol) ?? MaterialIconKind.CircleOutline;
        switch (slot.ActionId)
        {
            case "macro":
                _itemsPart.Children.Add(Section("Keys to press"));
                _itemsPart.Children.Add(KeyCaptureDialog.MakeRecorder(Box(slot.MacroKeys, "Key combo, e.g. win+shift+s or ctrl+alt+m", v => slot.MacroKeys = v)));
                break;
            case "open_url":
                _itemsPart.Children.Add(Section("Web address"));
                _itemsPart.Children.Add(Box(slot.Path, "Web address to open, e.g. https://example.com", v => slot.Path = v));
                break;
            case "launch_exe":
                _itemsPart.Children.Add(Section("App to open"));
                var picker = new AppPathPicker { Margin = new Thickness(2, 0, 2, 0) };
                picker.SetValue(slot.Path);
                picker.ValuePicked += v => { ChangeSlot(slot, () => slot.Path = v); if (_slotName != null) _slotName.Text = slot.Label; };
                _itemsPart.Children.Add(picker);
                break;
            case "switch_profile":
                var profiles = new List<string>(_config?.Profiles ?? new());
                if (!string.IsNullOrEmpty(slot.ProfileName) && !profiles.Contains(slot.ProfileName)) profiles.Insert(0, slot.ProfileName);
                Choices("Profile to switch to", profiles.Select(p => (p, p, p == _config!.ActiveProfile ? "In use now" : "Profile")), slot.ProfileName, kind, tint, v => slot.ProfileName = v);
                break;
            case "signalrgb_effect":
                var effects = GetSignalRgbEffectNames();
                _itemsPart.Children.Add(Section("Effect"));
                if (effects.Count == 0) _itemsPart.Children.Add(MakeWarning("SignalRGB isn't installed on this PC. You can still type the name of an effect."));
                // Typing finds an effect in the list, and works for one that isn't in it
                var typed = Box(slot.Path, "Effect name, e.g. Aurora", v => slot.Path = v);
                _itemsPart.Children.Add(typed);
                if (effects.Count > 0)
                    Choices("Installed effects", effects.Take(MaxItemTiles).Select(n => (n, n, "SignalRGB effect")), slot.Path, kind, tint, v => slot.Path = v);
                break;
            case var action when UsesDevice(action):
                var devices = SlotDevices(slot).Select(d => (d.id, d.name, UsesInput(action) ? "Input device" : "Output device")).ToList();
                if (!string.IsNullOrEmpty(slot.DeviceId) && devices.All(d => d.id != slot.DeviceId)) devices.Insert(0, (slot.DeviceId, "Saved device", "Not connected"));
                Choices("Device", devices, slot.DeviceId, kind, tint, v => slot.DeviceId = v);
                break;
        }
    }

    // ── What's on this PC ─────────────────────────────────────────────

    private static string WheelModeHelp(QuickWheelMode mode) => (mode switch
    {
        QuickWheelMode.Custom => $"Each slice runs one action, up to {WheelMaxItems}. Choose the action, fill in its setting if it has one, and type the name to show on the wheel.",
        QuickWheelMode.MediaControls => "Shows all media controls, or only the ones you pick.",
        QuickWheelMode.OutputDevice => "Shows your speakers and headsets, or only the ones you pick.",
        QuickWheelMode.InputDevice => "Shows your mics, or only the ones you pick.",
        QuickWheelMode.ObsScene => "Shows your OBS scenes, or only the ones you pick. The live scene is marked on the wheel.",
        QuickWheelMode.SignalRgbEffect => $"Shows the first {WheelMaxItems} SignalRGB effects, or the ones you pick.",
        _ => "Shows every profile, or only the ones you pick. The one you're using now is marked ACTIVE.",
    }) + "\n\nWhat you chose for one kind is kept when you switch to another.";

    private static List<(string id, string name)> GetAudioDevices(NAudio.CoreAudioApi.DataFlow flow)
    {
        var list = new List<(string id, string name)>();
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(flow, NAudio.CoreAudioApi.DeviceState.Active);
            for (int i = 0; i < devices.Count; i++)
            {
                using var d = devices[i];
                list.Add((d.ID, d.FriendlyName));
            }
        }
        catch (Exception ex) { Logger.Log($"OSD wheel device list error: {ex.Message}"); }
        return list;
    }

    private static string GetDefaultDeviceId(NAudio.CoreAudioApi.DataFlow flow)
    {
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var d = enumerator.GetDefaultAudioEndpoint(flow, NAudio.CoreAudioApi.Role.Multimedia);
            return d.ID;
        }
        catch { return ""; }
    }

    private static List<string> GetSignalRgbEffectNames()
    {
        try { return AmpUp.Services.SignalRgbEffectCatalog.GetInstalledEffects().Select(e => e.Name).ToList(); }
        catch (Exception ex) { Logger.Log($"OSD wheel SignalRGB list error: {ex.Message}"); return new(); }
    }

    private static readonly Color WarnColor = Color.FromRgb(0xFF, 0xB8, 0x00);

    private static FrameworkElement MakeWarning(string text)
    {
        var row = new DockPanel();
        row.Children.Add(new Material.Icons.WPF.MaterialIcon
        {
            Kind = MaterialIconKind.AlertOutline, Width = 16, Height = 16, Foreground = new SolidColorBrush(WarnColor),
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var tb = Text(text, 12, "TextPrimaryBrush");
        tb.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(tb);
        return new Border
        {
            Child = row, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(2, 8, 2, 4), CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(ThemeManager.WithAlpha(WarnColor, 0x1E)),
        };
    }
}
