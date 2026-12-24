using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AmpUp.Controls;
using AmpUp.Core.Models;
using Material.Icons;

namespace AmpUp.Views;

/// <summary>
/// Smart mix: voice ducking and automatic profile switching. What is chosen shows as tiles in two cards;
/// a click on one opens the list to choose from below them, like the list of what a knob controls.
/// </summary>
public partial class MixerView
{
    private static readonly Color SmartDuckColor = Color.FromRgb(0x26, 0xC6, 0xDA);
    private static readonly Color SmartProfileColor = Color.FromRgb(0xAB, 0x47, 0xBC);
    private static readonly string[] CommonVoiceApps = { "discord", "teams", "zoom", "slack" };

    // Working state (copied into config by CollectSmartMixConfig on the debounced save)
    private bool _duckEnabled;
    private string _duckTrigger = "";
    private readonly List<string> _duckTargets = new();
    private bool _autoSwitchEnabled;
    private bool _autoSwitchRevert;
    private readonly List<AutoSwitchRule> _autoSwitchRules = new();

    private Action<bool>? _setDuckSwitch, _setAutoSwitch, _setRevertSwitch;
    private StackPanel? _duckBody, _autoBody;
    private readonly ContentControl _duckFlow = new() { Focusable = false };
    private readonly StackPanel _autoRuleRows = new();
    private readonly DuckCurve _duckCurve = new() { Height = 92, Margin = new Thickness(2, 10, 2, 8) };
    private StyledSlider? _duckAmountSlider, _duckFadeOutSlider, _duckFadeInSlider;

    private readonly TileList _smartList = new() { Visibility = Visibility.Collapsed };
    private AppTiles? _smartApps;
    // The tile whose list is open: a part of ducking, or the app or profile of a rule
    private enum SmartPart { None, Trigger, Targets, RuleApp, RuleProfile }
    private SmartPart _smartPart;
    private AutoSwitchRule? _smartRule; // null with RuleApp = a new rule

    // ── Build ──────────────────────────────────────────────────────────

    private void BuildSmartMixSection()
    {
        SmartMixContent.Children.Add(SectionTitle("Smart mix",
            "Mixing that follows what you're doing: lower the music while people talk, and switch profiles with the app in front."));
        var duck = BuildDuckingCard();
        var auto = BuildAutoSwitchCard();
        foreach (var card in new[] { duck, auto })
            card.VerticalAlignment = VerticalAlignment.Top; // one can be on while the other is off
        SmartMixContent.Children.Add(UiKit.ResponsivePair(duck, auto, 860));
        SmartMixContent.Children.Add(_smartList);

        _smartList.CloseRequested += CloseSmartList;
        ((ScrollViewer)Content).MouseLeftButtonUp += (_, _) => CloseSmartList();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _smartPart == SmartPart.None) return;
            e.Handled = true;
            _smartList.Escape();
        };
    }

    /// <summary>Section title with its explanation behind a "?".</summary>
    private static FrameworkElement SectionTitle(string text, string help)
    {
        var row = (StackPanel)UiKit.SectionHeader(text);
        row.Margin = new Thickness(4, 0, 0, 6);
        var tip = UiKit.HelpTip(help, text);
        tip.Margin = new Thickness(-2, 0, 0, 0);
        row.Children.Add(tip);
        return row;
    }

    /// <summary>Round it like the other cards, and leave no gap below the header while the rest is hidden.</summary>
    private static Border SmartCard(UiKit.CardParts card)
    {
        card.Body.Margin = new Thickness();
        ((FrameworkElement)card.Body.Children[0]).Margin = new Thickness(0, 14, 0, 0);
        card.Root.CornerRadius = new CornerRadius(14);
        KnobStage.KeepOpenOnPick(card.Root);
        return card.Root;
    }

    private Border BuildDuckingCard()
    {
        var sw = UiKit.Switch(false, on =>
        {
            _duckEnabled = on;
            _duckBody!.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on && _smartPart is SmartPart.Trigger or SmartPart.Targets) CloseSmartList();
            OnSmartMixChanged();
        }, out _setDuckSwitch, "Lower other apps while the chosen app is playing audio");

        _duckBody = new StackPanel { Visibility = Visibility.Collapsed };
        _duckBody.Children.Add(_duckFlow);
        _duckBody.Children.Add(_duckCurve);
        _duckBody.Children.Add(SliderRow("Lower by", "How much quieter the other apps get. 100% is silent",
            0, 100, 1, 50, v => $"{(int)v}%", out _duckAmountSlider));
        _duckBody.Children.Add(SliderRow("Fade out", "How long it takes to get quieter when the talking starts",
            0, 2000, 10, 200, v => $"{(int)v} ms", out _duckFadeOutSlider));
        _duckBody.Children.Add(SliderRow("Fade in", "How long it takes to come back when the talking stops",
            0, 3000, 10, 500, v => $"{(int)v} ms", out _duckFadeInSlider));
        ShowDucking();
        return SmartCard(UiKit.Card(SmartDuckColor, MaterialIconKind.AccountVoice, "Voice ducking",
            "Lower other apps while a voice or call app is playing", sw, _duckBody,
            "The other apps come back to their own volume when the voice app goes quiet."));
    }

    private Border BuildAutoSwitchCard()
    {
        var sw = UiKit.Switch(false, on =>
        {
            _autoSwitchEnabled = on;
            _autoBody!.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on && _smartPart is SmartPart.RuleApp or SmartPart.RuleProfile) CloseSmartList();
            OnSmartMixChanged();
        }, out _setAutoSwitch, "Switch profiles with the app in front");

        var revertSw = UiKit.Switch(false, on =>
        {
            _autoSwitchRevert = on;
            OnSmartMixChanged();
        }, out _setRevertSwitch, "Go back to the Default profile when the app in front has no rule");
        var revertText = new TextBlock { Text = "Return to Default for all other apps", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        revertText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var revert = new DockPanel { Margin = new Thickness(4, 10, 0, 0) };
        DockPanel.SetDock(revertSw, Dock.Right);
        revert.Children.Add(revertSw);
        revert.Children.Add(revertText);

        _autoBody = new StackPanel { Visibility = Visibility.Collapsed };
        _autoBody.Children.Add(_autoRuleRows);
        _autoBody.Children.Add(revert);
        ShowRules();
        return SmartCard(UiKit.Card(SmartProfileColor, MaterialIconKind.SwapHorizontal, "Auto profile switching",
            "Switch profiles with the app in front", sw, _autoBody, "If an app matches more than one rule, the first one counts."));
    }

    // ── Load / collect ─────────────────────────────────────────────────

    private void LoadSmartMixConfig(AppConfig config)
    {
        CloseSmartList(); // may be about a rule of another profile
        var duckRule = config.Ducking.Rules.Count > 0 ? config.Ducking.Rules[0] : new DuckingRule();
        _duckEnabled = config.Ducking.Enabled;
        _duckTrigger = duckRule.TriggerApp ?? "";
        _duckTargets.Clear();
        _duckTargets.AddRange(duckRule.TargetApps.Where(a => !string.IsNullOrWhiteSpace(a)));
        _setDuckSwitch?.Invoke(_duckEnabled);
        if (_duckBody != null) _duckBody.Visibility = _duckEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (_duckAmountSlider != null) _duckAmountSlider.Value = duckRule.DuckPercent;
        if (_duckFadeOutSlider != null) _duckFadeOutSlider.Value = duckRule.FadeOutMs;
        if (_duckFadeInSlider != null) _duckFadeInSlider.Value = duckRule.FadeInMs;
        ShowDucking();

        _autoSwitchEnabled = config.AutoSwitch.Enabled;
        _autoSwitchRevert = config.AutoSwitch.RevertToDefault;
        _setAutoSwitch?.Invoke(_autoSwitchEnabled);
        _setRevertSwitch?.Invoke(_autoSwitchRevert);
        if (_autoBody != null) _autoBody.Visibility = _autoSwitchEnabled ? Visibility.Visible : Visibility.Collapsed;
        _autoSwitchRules.Clear();
        foreach (var r in config.AutoSwitch.Rules)
            _autoSwitchRules.Add(new AutoSwitchRule { ProcessName = r.ProcessName, ProfileName = r.ProfileName });
        ShowRules();
    }

    private void CollectSmartMixConfig(AppConfig config)
    {
        config.Ducking.Enabled = _duckEnabled;
        var duckRule = config.Ducking.Rules.Count > 0 ? config.Ducking.Rules[0] : new DuckingRule();
        duckRule.TriggerApp = _duckTrigger;
        duckRule.TargetApps = new List<string>(_duckTargets); // empty = duck all
        duckRule.DuckPercent = (int)(_duckAmountSlider?.Value ?? 50);
        duckRule.FadeOutMs = (int)(_duckFadeOutSlider?.Value ?? 200);
        duckRule.FadeInMs = (int)(_duckFadeInSlider?.Value ?? 500);
        // Never set up: leave the settings as they are
        bool plain = _duckTrigger.Length == 0 && _duckTargets.Count == 0 && duckRule is { DuckPercent: 50, FadeOutMs: 200, FadeInMs: 500 };
        if (config.Ducking.Rules.Count == 0 && !plain) config.Ducking.Rules.Add(duckRule);

        config.AutoSwitch.Enabled = _autoSwitchEnabled;
        config.AutoSwitch.RevertToDefault = _autoSwitchRevert;
        config.AutoSwitch.Rules = _autoSwitchRules
            .Where(r => !string.IsNullOrEmpty(r.ProcessName) && !string.IsNullOrEmpty(r.ProfileName))
            .Select(r => new AutoSwitchRule { ProcessName = r.ProcessName, ProfileName = r.ProfileName })
            .ToList();
    }

    private void OnSmartMixChanged()
    {
        if (!_loading) QueueSave();
    }

    // ── What's chosen ──────────────────────────────────────────────────

    /// <summary>"When Discord plays → lower Spotify", as two tiles, and the curve below them.</summary>
    private void ShowDucking()
    {
        bool chosen = _duckTrigger.Length > 0;
        var trigger = chosen
            ? new CatalogItem("", AppPathPicker.NameFor(_duckTrigger), "While this app plays", MaterialIconKind.Application, SmartDuckColor, "", null, AppTiles.Icon(_duckTrigger))
            : new CatalogItem("", "Choose an app", "Ducking starts when it plays", MaterialIconKind.Plus, KnobStage.MissingColor, "");
        string names = string.Join(", ", _duckTargets.Select(AppPathPicker.NameFor));
        var targets = _duckTargets.Count switch
        {
            0 => new CatalogItem("", "All other apps", "Get quieter", MaterialIconKind.Apps, SmartDuckColor, ""),
            1 => new CatalogItem("", names, "Gets quieter", MaterialIconKind.Application, SmartDuckColor, "", null, AppTiles.Icon(_duckTargets[0])),
            _ => new CatalogItem("", $"{_duckTargets.Count} apps", names, MaterialIconKind.Apps, SmartDuckColor, ""),
        };
        _duckFlow.Content = Flow(
            CatalogPanel.BuildTile(trigger, _smartPart == SmartPart.Trigger, !chosen, () => OpenSmartList(SmartPart.Trigger), MaterialIconKind.ChevronRight),
            CatalogPanel.BuildTile(targets, _smartPart == SmartPart.Targets, false, () => OpenSmartList(SmartPart.Targets), MaterialIconKind.ChevronRight));
        ShowDuckCurve();
    }

    private void ShowDuckCurve() => _duckCurve.Show(_duckTrigger.Length > 0 ? AppPathPicker.NameFor(_duckTrigger) : "Voice app",
        _duckAmountSlider?.Value ?? 50, _duckFadeOutSlider?.Value ?? 200, _duckFadeInSlider?.Value ?? 500, SmartDuckColor);

    private void ShowRules()
    {
        _autoRuleRows.Children.Clear();
        foreach (var rule in _autoSwitchRules)
        {
            bool missing = string.IsNullOrEmpty(rule.ProfileName);
            var app = new CatalogItem("", AppPathPicker.NameFor(rule.ProcessName), "When it's in front", MaterialIconKind.Application, SmartProfileColor, "", null, AppTiles.Icon(rule.ProcessName));
            var profile = missing ? new CatalogItem("", "Choose a profile", "This rule does nothing yet", MaterialIconKind.Plus, KnobStage.MissingColor, "")
                : ProfileItem(rule.ProfileName, _config == null || _config.Profiles.Contains(rule.ProfileName) ? "Switch to this profile" : "This profile is gone. Choose another");
            _autoRuleRows.Children.Add(Flow(
                CatalogPanel.BuildTile(app, _smartRule == rule && _smartPart == SmartPart.RuleApp, false, () => OpenSmartList(SmartPart.RuleApp, rule), MaterialIconKind.ChevronRight),
                CatalogPanel.BuildTile(profile, _smartRule == rule && _smartPart == SmartPart.RuleProfile, missing, () => OpenSmartList(SmartPart.RuleProfile, rule), MaterialIconKind.ChevronRight),
                UiKit.IconButton(MaterialIconKind.Close, "Remove this rule", _ =>
                {
                    _autoSwitchRules.Remove(rule);
                    if (_smartRule == rule) CloseSmartList();
                    ShowRules();
                    OnSmartMixChanged();
                }, danger: true)));
        }
        var add = new CatalogItem("", _autoSwitchRules.Count == 0 ? "Add your first rule" : "Add a rule", "Choose an app, then the profile it switches to", MaterialIconKind.Plus, SmartProfileColor, "");
        _autoRuleRows.Children.Add(CatalogPanel.BuildTile(add, _smartPart == SmartPart.RuleApp && _smartRule == null, false, () => OpenSmartList(SmartPart.RuleApp)));
    }

    private CatalogItem ProfileItem(string name, string description)
    {
        var icon = _config?.ProfileIcons.GetValueOrDefault(name) ?? new ProfileIconConfig();
        var color = SmartProfileColor;
        try { color = (Color)ColorConverter.ConvertFromString(icon.Color); } catch { } // edited by hand
        return new CatalogItem("", name, description, Enum.TryParse<MaterialIconKind>(icon.Symbol, out var kind) ? kind : MaterialIconKind.AccountCircleOutline, color, "");
    }

    /// <summary>Two tiles with an arrow in between.</summary>
    private static Grid Flow(FrameworkElement from, FrameworkElement to, FrameworkElement? action = null)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var arrow = UiKit.Icon(MaterialIconKind.ArrowRight, 18);
        arrow.Margin = new Thickness(5, 0, 5, 0);
        foreach (var (part, column) in new (FrameworkElement?, int)[] { (from, 0), (arrow, 1), (to, 2), (action, 3) })
        {
            if (part == null) continue;
            Grid.SetColumn(part, column);
            row.Children.Add(part);
        }
        return row;
    }

    // ── The list ───────────────────────────────────────────────────────

    private void OpenSmartList(SmartPart part, AutoSwitchRule? rule = null)
    {
        if (part == _smartPart && rule == _smartRule)
        {
            CloseSmartList();
            return;
        }
        _smartPart = part;
        _smartRule = rule;
        _smartApps = null;
        ShowDucking();
        ShowRules();
        _smartList.Show(part switch
        {
            SmartPart.Trigger => TriggerList(),
            SmartPart.Targets => TargetsList(),
            SmartPart.RuleApp => RuleAppList(rule),
            _ => ProfileList(rule!),
        });
        bool profile = part is SmartPart.RuleApp or SmartPart.RuleProfile;
        _smartList.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(profile ? SmartProfileColor : SmartDuckColor, 0x88));
        _smartList.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _smartList.BringIntoView());
    }

    private void CloseSmartList()
    {
        if (_smartPart == SmartPart.None) return;
        _smartPart = SmartPart.None;
        _smartRule = null;
        _smartList.Visibility = Visibility.Collapsed;
        ShowDucking();
        ShowRules();
    }

    private AppTiles ListSmartApps(IReadOnlyCollection<string> mine) =>
        _smartApps ??= new AppTiles(_mixer, mine, _config?.AppGroups.SelectMany(g => g.Apps) ?? Enumerable.Empty<string>());

    private TileList.Source TriggerList()
    {
        string[] mine = { _duckTrigger };
        void Pick(string app)
        {
            _duckTrigger = app;
            _duckTargets.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase));
            CloseSmartList();
            OnSmartMixChanged();
        }
        List<GridPicker.Choice> Tiles()
        {
            const string voice = "Voice apps";
            var apps = ListSmartApps(mine).Tiles(mine, ticks: false, Pick);
            bool IsVoice(GridPicker.Choice t) => t.Category != AppTiles.Playing && CommonVoiceApps.Contains(t.Keywords);
            var voiceApps = CommonVoiceApps.Where(a => apps.All(t => t.Keywords != a || IsVoice(t)))
                .Select(a => apps.Find(t => t.Keywords == a) is { } known ? known with { Category = voice }
                    : AppTiles.Tile(a, voice, "Works when it's opened", on: false, ticks: false, Pick));
            var tiles = apps.Where(t => t.Category == AppTiles.Playing).Concat(voiceApps).Concat(apps.Where(t => t.Category != AppTiles.Playing && !IsVoice(t))).ToList();
            tiles.Add(AppTiles.Other(() => Window.GetWindow(this), () => mine, Pick));
            if (_duckTrigger.Length > 0)
                tiles.Add(new GridPicker.Choice("No app", "Ducking does nothing until you choose one", "none remove clear", AppTiles.Closed, MaterialIconKind.Cancel, null, null, AppTiles.Color, false, () => Pick("")));
            return tiles;
        }
        return new TileList.Source(() => "Which app makes the others quieter?", Tiles, text => AppTiles.Typed(text, Tiles(), Pick), Close: "Cancel");
    }

    private TileList.Source TargetsList()
    {
        void Changed()
        {
            ShowDucking();
            OnSmartMixChanged();
        }
        void Toggle(string app)
        {
            if (app.Equals(_duckTrigger, StringComparison.OrdinalIgnoreCase)) return;
            if (_duckTargets.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)) == 0) _duckTargets.Add(app);
            Changed();
        }
        List<GridPicker.Choice> Tiles()
        {
            var tiles = ListSmartApps(_duckTargets).Tiles(_duckTargets, ticks: true, Toggle).Where(t => !t.Keywords!.Equals(_duckTrigger, StringComparison.OrdinalIgnoreCase)).ToList();
            tiles.Insert(0, new GridPicker.Choice("All other apps", "Everything that's playing", "all every", AppTiles.Playing, MaterialIconKind.Apps, null, null, SmartDuckColor, _duckTargets.Count == 0, () =>
            {
                _duckTargets.Clear();
                Changed();
            }));
            tiles.Add(AppTiles.Other(() => Window.GetWindow(this), () => _duckTargets.Append(_duckTrigger), Toggle));
            return tiles;
        }
        return new TileList.Source(() => "Which apps should get quieter?", Tiles, text => AppTiles.Typed(text, Tiles(), Toggle));
    }

    private TileList.Source RuleAppList(AutoSwitchRule? rule)
    {
        string[] mine = rule == null ? Array.Empty<string>() : new[] { rule.ProcessName };
        var taken = _autoSwitchRules.Where(r => r != rule).Select(r => r.ProcessName).ToList();
        void Pick(string app)
        {
            if (rule != null)
            {
                rule.ProcessName = app;
                CloseSmartList();
            }
            else
            {
                var added = new AutoSwitchRule { ProcessName = app };
                _autoSwitchRules.Add(added);
                OpenSmartList(SmartPart.RuleProfile, added); // a rule needs both
            }
            OnSmartMixChanged();
        }
        List<GridPicker.Choice> Tiles() => ListSmartApps(mine).Tiles(mine, ticks: false, Pick)
            .Where(t => !taken.Contains(t.Keywords!, StringComparer.OrdinalIgnoreCase))
            .Append(AppTiles.Other(() => Window.GetWindow(this), () => taken, Pick)).ToList();
        return new TileList.Source(() => rule == null ? "Which app should switch the profile?" : "Which app is this rule for?", Tiles, text => AppTiles.Typed(text, Tiles(), Pick), Close: "Cancel");
    }

    private TileList.Source ProfileList(AutoSwitchRule rule) => new(
        () => $"Which profile goes with {AppPathPicker.NameFor(rule.ProcessName)}?",
        () => (_config?.Profiles ?? new List<string>()).Select(name =>
        {
            var item = ProfileItem(name, name == _config!.ActiveProfile ? "In use now" : "Profile");
            return new GridPicker.Choice(name, item.Description, name, "Profiles", item.Kind, null, null, item.Color, name == rule.ProfileName, () =>
            {
                rule.ProfileName = name;
                CloseSmartList();
                OnSmartMixChanged();
            });
        }).ToList(), SearchHint: "Search profiles", Close: "Cancel");

    // ── Helpers ────────────────────────────────────────────────────────

    private FrameworkElement SliderRow(string caption, string tooltip, double min, double max, double step, double initial,
        Func<double, string> format, out StyledSlider slider)
    {
        var grid = new Grid { Margin = new Thickness(4, 0, 2, 2), ToolTip = tooltip };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

        var cap = new TextBlock { Text = caption, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        cap.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        grid.Children.Add(cap);

        var s = new StyledSlider
        {
            Minimum = min, Maximum = max, Value = initial, Step = step,
            ShowLabel = false, Height = 26, AccentColor = ThemeManager.Accent,
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
        };
        Grid.SetColumn(s, 1);
        grid.Children.Add(s);

        var lbl = new TextBlock
        {
            Text = format(initial), FontSize = 12, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        Grid.SetColumn(lbl, 2);
        grid.Children.Add(lbl);

        s.ValueChanged += (_, _) =>
        {
            lbl.Text = format(s.Value);
            ShowDuckCurve();
            OnSmartMixChanged();
        };
        slider = s;
        return grid;
    }

    private void RefreshSmartMixAccent()
    {
        foreach (var slider in new[] { _duckAmountSlider, _duckFadeOutSlider, _duckFadeInSlider })
            if (slider != null) slider.AccentColor = ThemeManager.Accent;
        // A switch only paints itself when it changes
        foreach (var (set, on) in new[] { (_setDuckSwitch, _duckEnabled), (_setAutoSwitch, _autoSwitchEnabled), (_setRevertSwitch, _autoSwitchRevert) })
        {
            set?.Invoke(!on);
            set?.Invoke(on);
        }
        ShowDucking();
        ShowRules();
        if (_smartPart != SmartPart.None) _smartList.Refresh();
    }
}
