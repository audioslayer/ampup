using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp;

/// <summary>
/// Imports a profile of the official Turn Up app: pick the profile, check what each knob and button
/// becomes, then name and save it. The caller switches to <see cref="ImportedProfileName"/>.
/// </summary>
public sealed class ImportWizardWindow : DialogFrame
{
    public IReadOnlyCollection<string> ExistingProfileNames { get; set; } = Array.Empty<string>();
    public bool ImportIntoDefault { get; set; }
    public string? ImportedProfileName { get; private set; }

    private const int LastStep = 2;

    private readonly StepRail _rail;
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly TextBlock _message = Text("", 12, "DangerRedBrush");
    private readonly DialogButton _back;
    private readonly DialogButton _next;
    private int _step;

    private TurnUpConfig? _turnUpConfig;
    private TurnUpProfile? _selectedProfile;
    private TurnUpProfile? _mappedProfile; // the one the mappings below belong to
    private TurnUpProfile? _namedFor;     // the one the name field was filled in for

    // Mapped automatically, then changed with the pickers of step 2
    private readonly KnobConfig[] _mappedKnobs = new KnobConfig[5];
    private readonly ButtonConfig[] _mappedButtons = new ButtonConfig[5];
    private readonly LightConfig[] _mappedLights = new LightConfig[5];
    private int _mappedBrightness = 100;
    private ResponseCurve _mappedCurve = ResponseCurve.Linear;

    private readonly GridPicker[] _knobPickers = new GridPicker[5];
    private readonly GridPicker[] _buttonPickers = new GridPicker[5];
    private readonly DialogField _name = new("Name of the new profile", MaterialIconKind.AccountOutline, maxLength: 60);
    private int _unsupportedCount;

    private static readonly Color AppColor = Color.FromRgb(0x42, 0xA5, 0xF5);
    private static readonly Color OffColor = Color.FromRgb(0x88, 0x88, 0x88);

    private sealed record Option(string Value, string Title, MaterialIconKind Kind, Color Color);

    private static readonly Option[] KnobTargets =
    {
        new("none", "Nothing", MaterialIconKind.Cancel, OffColor),
        new("master", "Master volume", MaterialIconKind.VolumeHigh, Color.FromRgb(0x00, 0xE6, 0x76)),
        new("mic", "Microphone", MaterialIconKind.Microphone, Color.FromRgb(0xFF, 0x6B, 0x6B)),
        new("system", "System sounds", MaterialIconKind.BellOutline, Color.FromRgb(0xFF, 0xB8, 0x00)),
        new("any", "Any app", MaterialIconKind.Apps, AppColor),
        new("active_window", "App in front", MaterialIconKind.WindowMaximize, AppColor),
        new("monitor", "Monitor brightness", MaterialIconKind.MonitorShimmer, Color.FromRgb(0xFF, 0xD5, 0x4F)),
        new("output_device", "Speaker or headset", MaterialIconKind.Speaker, Color.FromRgb(0x26, 0xC6, 0xDA)),
        new("input_device", "Another microphone", MaterialIconKind.MicrophoneVariant, Color.FromRgb(0xFF, 0x8A, 0x65)),
        new("led_brightness", "LED brightness", MaterialIconKind.Brightness6, Color.FromRgb(0xE0, 0x40, 0xFF)),
    };

    private static readonly string[] ButtonActions =
    {
        "none", "media_play_pause", "media_next", "media_prev", "mute_master", "mute_mic", "mute_program", "mute_active_window",
        "launch_exe", "close_program", "cycle_output", "cycle_input", "select_output", "select_input", "macro", "system_power",
        "switch_profile", "cycle_brightness",
    };

    public ImportWizardWindow()
        : base("Import from Turn Up", "Bring your knobs, buttons and lights to Amp Up", MaterialIconKind.Import, 780, 620)
    {
        _rail = new StepRail(new[] { "Pick a profile", "Check the mapping", "Name and import" }, step => step < _step, ShowStep) { Margin = new Thickness(-8, 2, 14, 0) };
        var layout = new DockPanel();
        DockPanel.SetDock(_rail, Dock.Left);
        layout.Children.Add(_rail);
        layout.Children.Add(_page);
        SetBody(layout, scroll: false);

        SetFooterLeft(_message);
        AddButton("Cancel", Cancel);
        _back = AddButton("Back", () => ShowStep(_step - 1), MaterialIconKind.ArrowLeft);
        _next = AddButton("Next", Accept, MaterialIconKind.ArrowRight, DialogButton.Look.Main);
        _name.Changed += () =>
        {
            _name.Error = false;
            _message.Text = "";
        };

        if (TurnUpImporter.FindConfigPath() is { } path) _turnUpConfig = TurnUpImporter.LoadConfig(path);
        ShowStep(0);
    }

    // ── Steps ──────────────────────────────────────────────────────

    private void ShowStep(int step)
    {
        if (_step == 1) ReadPickers();
        _step = step;
        _message.Text = "";
        _page.Content = new ScrollViewer
        {
            Content = step switch { 0 => BuildProfiles(), 1 => BuildMapping(), _ => BuildSummary() },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        _rail.Show(step);
        _back.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        _next.IsEnabled = _selectedProfile != null;
        _next.Label = step == LastStep ? "Import" : "Next";
        _next.Icon = step == LastStep ? MaterialIconKind.Import : MaterialIconKind.ArrowRight;
        if (step == LastStep && !ImportIntoDefault)
            Dispatcher.BeginInvoke(_name.FocusAll, System.Windows.Threading.DispatcherPriority.Input);
    }

    protected override void Accept()
    {
        if (_selectedProfile == null) return;
        if (_step == LastStep) DoImport();
        else ShowStep(_step + 1);
    }

    // ── 1. Profile ─────────────────────────────────────────────────

    private FrameworkElement BuildProfiles()
    {
        if (_turnUpConfig == null || _turnUpConfig.Profiles.Count == 0)
        {
            bool found = TurnUpImporter.FindConfigPath() != null;
            var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Turn Up", "TurnUpConfig.json");
            var empty = found
                ? UiKit.EmptyState(MaterialIconKind.FileAlertOutline, "No profiles in it", $"Amp Up found the Turn Up settings but couldn't read a profile from them:\n{expected}")
                : UiKit.EmptyState(MaterialIconKind.FileSearchOutline, "No Turn Up settings found",
                    $"Open the Turn Up app once so it saves its settings, then try again. Amp Up looks here:\n{expected}");
            empty.VerticalAlignment = VerticalAlignment.Top;
            return empty;
        }

        _selectedProfile ??= _turnUpConfig.Profiles[0];
        var stack = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
        var label = UiKit.SectionHeader("Turn Up profiles", _turnUpConfig.Profiles.Count.ToString());
        label.Margin = new Thickness(2, 4, 0, 6);
        stack.Children.Add(label);
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-2, 0, -2, 0) };
        foreach (var profile in _turnUpConfig.Profiles)
        {
            bool on = profile == _selectedProfile;
            int used = profile.Knobs.Count(k => k.EffectType != "None") + profile.Buttons.Count(b => b.EffectType != "None");
            var item = new CatalogItem("", profile.ProfileName, used == 0 ? "Nothing set up" : $"{used} knobs and buttons in use", MaterialIconKind.AccountOutline, ThemeManager.Accent, "");
            grid.Children.Add(CatalogPanel.BuildTile(item, on, enterPicks: false, () =>
            {
                _selectedProfile = profile;
                ShowStep(0);
            }, on ? MaterialIconKind.CheckCircle : null));
        }
        stack.Children.Add(grid);
        return stack;
    }

    private void AutoMapProfile()
    {
        if (_selectedProfile == null || _turnUpConfig == null) return;

        _mappedCurve = TurnUpImporter.MapResponseCurve(_turnUpConfig.Settings.ResponseCurve);
        _mappedBrightness = (int)Math.Round(_turnUpConfig.Settings.Brightness);

        for (int i = 0; i < 5; i++)
        {
            _mappedKnobs[i] = i < _selectedProfile.Knobs.Count
                ? TurnUpImporter.MapKnob(_selectedProfile.Knobs[i], i, _mappedCurve)
                : new KnobConfig { Idx = i };

            _mappedButtons[i] = i < _selectedProfile.Buttons.Count
                ? TurnUpImporter.MapButton(_selectedProfile.Buttons[i], i)
                : new ButtonConfig { Idx = i };

            _mappedLights[i] = i < _selectedProfile.Lights.Count
                ? TurnUpImporter.MapLight(_selectedProfile.Lights[i], i)
                : new LightConfig { Idx = i, R = 0, G = 150, B = 255 };
        }
    }

    // ── 2. Mapping ─────────────────────────────────────────────────

    private FrameworkElement BuildMapping()
    {
        // Going back and forth keeps what was changed here
        if (_mappedProfile != _selectedProfile)
        {
            AutoMapProfile();
            _mappedProfile = _selectedProfile;
        }
        _unsupportedCount = 0;

        var stack = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
        stack.Children.Add(Section("Knobs", top: 4));
        for (int i = 0; i < 5; i++)
        {
            var turnUp = _selectedProfile!.Knobs.ElementAtOrDefault(i);
            var picker = _knobPickers[i] = new GridPicker();
            foreach (var option in KnobTargets) picker.AddItem(option.Title, option.Value, option.Kind, option.Color);
            var target = KnobOption(_mappedKnobs[i]);
            if (KnobTargets.All(o => o.Value != target.Value))
                picker.AddItem(target.Title, target.Value, target.Kind, target.Color, KnobDetail(_mappedKnobs[i]));
            picker.SelectByTag(target.Value);
            stack.Children.Add(MappingRow($"Knob {i + 1}", turnUp == null ? "None" : TurnUpImporter.DescribeKnob(turnUp), picker,
                turnUp != null && TurnUpImporter.IsUnsupportedKnob(turnUp.EffectType)));
        }

        stack.Children.Add(Section("Buttons"));
        for (int i = 0; i < 5; i++)
        {
            var turnUp = _selectedProfile!.Buttons.ElementAtOrDefault(i);
            var picker = _buttonPickers[i] = new GridPicker();
            var mapped = _mappedButtons[i];
            foreach (var action in ButtonActions)
            {
                var option = ButtonOption(action);
                picker.AddItem(option.Title, action, option.Kind, option.Color, action == mapped.Action ? ButtonDetail(mapped) : null);
            }
            picker.SelectByTag(mapped.Action);
            stack.Children.Add(MappingRow($"Button {i + 1}", turnUp == null ? "None" : TurnUpImporter.DescribeButton(turnUp), picker,
                turnUp != null && TurnUpImporter.IsUnsupportedButton(turnUp.EffectType)));
        }

        stack.Children.Add(Section("Lights"));
        stack.Children.Add(BuildLights());
        return stack;
    }

    /// <summary>Which control, what it does in Turn Up, and what it becomes.</summary>
    private FrameworkElement MappingRow(string name, string turnUp, GridPicker picker, bool unsupported)
    {
        if (unsupported) _unsupportedCount++;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        texts.Children.Add(Text(name, 11, "TextDimBrush"));
        var was = Text(turnUp, 13, unsupported ? "WarnYellowBrush" : "TextPrimaryBrush");
        was.TextWrapping = TextWrapping.NoWrap;
        was.TextTrimming = TextTrimming.CharacterEllipsis;
        was.ToolTip = unsupported ? "Amp Up has nothing like this, so it's left empty." : turnUp;
        texts.Children.Add(was);
        grid.Children.Add(texts);

        var arrow = UiKit.Icon(MaterialIconKind.ArrowRight, 16);
        arrow.Margin = new Thickness(10, 0, 12, 0);
        Grid.SetColumn(arrow, 1);
        grid.Children.Add(arrow);
        Grid.SetColumn(picker, 2);
        grid.Children.Add(picker);
        return grid;
    }

    private FrameworkElement BuildLights()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 0) };
        foreach (var light in _mappedLights)
        {
            var first = Color.FromRgb((byte)light.R, (byte)light.G, (byte)light.B);
            var second = light.Effect is LightEffect.BlendSweep or LightEffect.Blink or LightEffect.Pulse ? Color.FromRgb((byte)light.R2, (byte)light.G2, (byte)light.B2) : first;
            Brush fill = light.Effect is LightEffect.RainbowCycle or LightEffect.RainbowWave
                ? new LinearGradientBrush(new GradientStopCollection { new(Colors.Red, 0), new(Colors.Lime, 0.5), new(Colors.Blue, 1) }, 0)
                : new LinearGradientBrush(first, second, 0);
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = fill, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
            dot.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
            row.Children.Add(dot);
        }
        var text = Text($"Colors and effects come along. Brightness {_mappedBrightness}%.", 12, "TextSecBrush");
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(text);
        return row;
    }

    /// <summary>Only target and action change; apps, paths and keys stay as they were mapped.</summary>
    private void ReadPickers()
    {
        for (int i = 0; i < 5; i++)
        {
            string target = _knobPickers[i].SelectedTag as string ?? "none";
            if (target != _mappedKnobs[i].Target) _mappedKnobs[i].Label = ""; // it named the old target
            _mappedKnobs[i].Target = target;
            _mappedButtons[i].Action = _buttonPickers[i].SelectedTag as string ?? "none";
        }
    }

    // ── 3. Name and summary ────────────────────────────────────────

    private FrameworkElement BuildSummary()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
        if (ImportIntoDefault)
            stack.Children.Add(Text("This goes into your Default profile, which is still empty.", 13, "TextSecBrush"));
        else
        {
            if (_name.Parent is Panel old) old.Children.Remove(_name);
            if (_namedFor != _selectedProfile)
            {
                _name.Value = _selectedProfile?.ProfileName ?? "Imported";
                _namedFor = _selectedProfile;
            }
            stack.Children.Add(Section("Profile name", top: 4));
            stack.Children.Add(_name);
        }

        if (_unsupportedCount > 0)
        {
            var warning = Text(_unsupportedCount == 1 ? "One Turn Up action has no match in Amp Up and is left empty." : $"{_unsupportedCount} Turn Up actions have no match in Amp Up and are left empty.", 12, "WarnYellowBrush");
            warning.Margin = new Thickness(2, 10, 0, 0);
            stack.Children.Add(warning);
        }

        var columns = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        columns.Children.Add(SummaryColumn("Knobs", _mappedKnobs.Select(k => (KnobOption(k), KnobDetail(k))), 6));
        columns.Children.Add(SummaryColumn("Buttons", _mappedButtons.Select(b => (ButtonOption(b.Action), ButtonDetail(b))), 0));
        stack.Children.Add(columns);
        stack.Children.Add(Section("Lights"));
        stack.Children.Add(BuildLights());
        var curve = Text($"Volume curve: {_mappedCurve}", 12, "TextSecBrush");
        curve.Margin = new Thickness(2, 10, 0, 0);
        stack.Children.Add(curve);
        return stack;
    }

    private static StackPanel SummaryColumn(string title, IEnumerable<(Option Option, string? Detail)> entries, double right)
    {
        var column = new StackPanel { Margin = new Thickness(0, 0, right, 0) };
        column.Children.Add(Section(title));
        int number = 0;
        foreach (var (option, detail) in entries)
        {
            var icon = GridPicker.BuildTile(option.Kind, null, null, option.Color, 28);
            icon.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(icon, Dock.Left);
            var name = Text($"{++number}. {option.Title}", 12.5, option.Value == "none" ? "TextDimBrush" : "TextPrimaryBrush");
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(name);
            if (!string.IsNullOrEmpty(detail))
            {
                var sub = Text(detail, 11, "TextDimBrush");
                sub.TextWrapping = TextWrapping.NoWrap;
                sub.TextTrimming = TextTrimming.CharacterEllipsis;
                texts.Children.Add(sub);
            }
            column.Children.Add(new DockPanel { Margin = new Thickness(2, 0, 0, 0), Height = 38, Children = { icon, texts } });
        }
        return column;
    }

    // ── What a target or action looks like ─────────────────────────

    private static Option KnobOption(KnobConfig knob)
        => KnobTargets.FirstOrDefault(o => o.Value == knob.Target)
        ?? (knob.Target == "apps" ? new Option("apps", "App group", MaterialIconKind.Apps, AppColor)
            : new Option(knob.Target, AppName(knob), MaterialIconKind.Application, AppColor));

    /// <summary>"Spotify" rather than the process name "spotify", unless the knob was given another label.</summary>
    private static string AppName(KnobConfig knob)
        => knob.Target.Equals(knob.Label, StringComparison.OrdinalIgnoreCase) ? knob.Label : knob.Target;

    private static string? KnobDetail(KnobConfig knob) => knob.Target switch
    {
        "none" => null,
        "apps" => string.Join(", ", knob.Apps),
        _ => knob.Label.Length == 0 || knob.Target.Equals(knob.Label, StringComparison.OrdinalIgnoreCase) ? null : knob.Label,
    };

    private static Option ButtonOption(string action)
    {
        if (action == "system_power") return new Option(action, "Power", MaterialIconKind.Power, Color.FromRgb(0xFF, 0x6B, 0x6B));
        var color = action switch
        {
            "none" => OffColor,
            _ when action.StartsWith("media_") => Color.FromRgb(0x00, 0xE6, 0x76),
            _ when action.StartsWith("mute_") => Color.FromRgb(0xFF, 0x6B, 0x6B),
            "launch_exe" or "close_program" => AppColor,
            "cycle_brightness" => Color.FromRgb(0xE0, 0x40, 0xFF),
            "macro" or "switch_profile" => Color.FromRgb(0xFF, 0xB8, 0x00),
            _ => Color.FromRgb(0x26, 0xC6, 0xDA),
        };
        return ActionPicker.ActionMeta.TryGetValue(action, out var meta)
            ? new Option(action, meta.Title, meta.Kind, color)
            : new Option(action, action, MaterialIconKind.GestureTapButton, color);
    }

    private static string? ButtonDetail(ButtonConfig button)
    {
        var detail = button.Action switch
        {
            "launch_exe" => Path.GetFileName(button.Path),
            "macro" => button.MacroKeys,
            "system_power" => button.PowerAction,
            "switch_profile" => button.ProfileName,
            _ => null,
        };
        return string.IsNullOrEmpty(detail) ? null : detail;
    }

    // ── Import ─────────────────────────────────────────────────────

    private AppConfig BuildConfig(string profileName)
    {
        var config = new AppConfig
        {
            ActiveProfile = profileName,
            Profiles = new List<string> { profileName },
            LedBrightness = _mappedBrightness,
            Knobs = _mappedKnobs.ToList(),
            Buttons = _mappedButtons.ToList(),
            Lights = _mappedLights.ToList(),
        };
        ConfigManager.NormalizeAndValidate(config);
        return config;
    }

    private void DoImport()
    {
        var profileName = ImportIntoDefault ? "Default" : _name.Value.Trim();
        if (profileName.Length == 0)
        {
            _name.Error = true;
            _name.FocusAll();
            _message.Text = "Give the profile a name.";
            return;
        }
        if (!ImportIntoDefault)
            profileName = ConfigManager.GetUniqueProfileName(ExistingProfileNames, profileName);

        ConfigManager.SaveProfile(BuildConfig(profileName), profileName);
        ImportedProfileName = profileName;
        Logger.Log($"Imported Turn Up profile \"{_selectedProfile?.ProfileName}\" as \"{profileName}\"");

        GlassDialog.ShowInfo(ImportIntoDefault
            ? "Your Turn Up settings are now in the Default profile. You can fine-tune them in Mixer and Buttons."
            : $"Your Turn Up settings are now in the profile \"{profileName}\". You can fine-tune them in Mixer and Buttons.",
            "Import complete", owner: this);
        Close();
    }
}
