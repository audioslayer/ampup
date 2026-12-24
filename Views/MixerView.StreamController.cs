using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AmpUp.Controls;
using AmpUp.Core.Models;

namespace AmpUp.Views;

/// <summary>
/// The N3 part of the Mixer: the device with live knobs, and a card wired to each knob.
/// The shared parts are in MixerView.KnobStage.cs.
/// </summary>
public partial class MixerView
{
    private const int ScChannelCount = 3;

    private readonly KnobUi[] _scKnobs = new KnobUi[ScChannelCount];
    private readonly TextBox[] _scChannelLabels = new TextBox[ScChannelCount];
    private readonly GridPicker[] _scTargetPickers = new GridPicker[ScChannelCount];
    private readonly StackPanel[] _scAppsPanels = new StackPanel[ScChannelCount];
    private readonly WrapPanel[] _scAppsListPanels = new WrapPanel[ScChannelCount];
    private readonly RangeSlider[] _scRangeSliders = new RangeSlider[ScChannelCount];
    private readonly StyledSlider[] _scSensitivitySliders = new StyledSlider[ScChannelCount];
    private readonly Border[] _scSensitivityCards = new Border[ScChannelCount], _scRangeCards = new Border[ScChannelCount];

    // Cards from top to bottom: big knob, right, left. Their wires never cross that way.
    private static readonly int[] ScCardOrder = { 1, 2, 0 };
    private readonly N3DeviceDrawing _scDevice = new();
    private readonly StackPanel _scCards = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Path[] _scWires = new Path[ScChannelCount];
    private readonly string?[] _scKeyPictures = new string?[6]; // settings each key picture was drawn from
    private Grid _scHost = null!;
    private Viewbox _scDeviceBox = null!;
    private KnobStage _scStage = null!;

    private readonly IconDock _deviceTabs;

    /// <summary>A Turn Up / N3 tab was clicked.</summary>
    public Action<DeviceSurface>? OnDeviceTab { get; set; }

    /// <summary>A key or button on the N3 drawing was clicked; its button index on the Home page.</summary>
    public Action<int>? OnEditN3Button { get; set; }

    public void SetDeviceTabs(bool show, DeviceSurface current)
    {
        _deviceTabs.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _deviceTabs.SelectedIndex = current == DeviceSurface.StreamController ? 1 : 0;
    }

    public void ShowDevice(DeviceSurface surface)
    {
        MixerDeviceSelector.SelectedIndex = surface == DeviceSurface.StreamController ? 1 : 0;
        UpdateMixerSurfaceVisibility(surface);
    }

    private void InitializeMixerDeviceSelector()
    {
        MixerDeviceSelector.AccentColor = ThemeManager.Accent;
        MixerDeviceSelector.ClearSegments();
        MixerDeviceSelector.AddSegment("Turn Up", DeviceSurface.TurnUp);
        MixerDeviceSelector.AddSegment("Stream Controller", DeviceSurface.StreamController);
        MixerDeviceSelector.AddSegment("Both", DeviceSurface.Both);
        MixerDeviceSelector.SelectionChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            if (MixerDeviceSelector.SelectedTag is DeviceSurface surface)
            {
                _config.TabSelection.Mixer = surface;
                UpdateMixerSurfaceVisibility(surface);
                QueueSave();
            }
        };

        BuildStreamControllerMixerPanel();
    }

    private void BuildStreamControllerMixerPanel()
    {
        _scDeviceBox = new Viewbox { Child = _scDevice, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        var root = new Grid();
        StreamControllerMixerContent.Children.Add(root);
        _scStage = new KnobStage(root, ScChannelCount, _scDeviceBox, RefreshN3Knobs, LayoutScStage, PaintScDevice);

        var wires = new Canvas { IsHitTestVisible = false };
        for (int i = 0; i < ScChannelCount; i++)
        {
            _scKnobs[i] = new KnobUi();
            BuildScSettings(i, _scKnobs[i]);
            BuildKnobCard(_scStage, _scKnobs[i], i, _scTargetPickers[i]);
            _scKnobs[i].Card.Margin = new Thickness(0, 5, 0, 5);
            _scStage.Hook(i, _scDevice.KnobHits[i]);
            _scWires[i] = new Path { StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round };
            wires.Children.Add(_scWires[i]);
        }
        for (int i = 0; i < _scDevice.ButtonHits.Length; i++)
        {
            int button = N3ButtonIdx(i);
            _scDevice.ButtonHits[i].MouseLeftButtonUp += (_, e) => { e.Handled = true; OnEditN3Button?.Invoke(button); };
        }
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshScKeyPictures(); }; // may have changed on the Buttons page
        foreach (int i in ScCardOrder) _scCards.Children.Add(_scKnobs[i].Card);

        _scHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _scHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _scHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScWireGap) });
        _scHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _scHost.Children.Add(_scDeviceBox);
        Grid.SetColumn(_scCards, 2);
        _scHost.Children.Add(_scCards);
        Grid.SetColumnSpan(wires, 3);
        _scHost.Children.Add(wires);
        _scHost.SizeChanged += (_, _) => PlaceScWires();
        _scDeviceBox.SizeChanged += (_, _) => PlaceScWires();
        _scCards.SizeChanged += (_, _) => PlaceScWires();
        ShowKnobStage(_scStage, _scKnobs, _scHost);
    }

    private const double ScWireGap = 48;

    /// <summary>The knob's fields: the target picker for its card, the rest for the panel.</summary>
    private void BuildScSettings(int idx, KnobUi ui)
    {
        ui.Settings = new StackPanel { Visibility = Visibility.Collapsed };
        ui.Settings.Children.Add(MakeKnobNameRow(out var name));
        name.LostFocus += (_, _) => { if (!_loading) SaveScLabel(idx, name.Text); };
        _scChannelLabels[idx] = name;

        var picker = new GridPicker
        {
            Margin = new Thickness(0, 0, 0, 6), ToolTip = "What this knob controls", BorderThickness = new Thickness(0),
            Tag = new TextBlock(), // SelectTarget writes the target's name here
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            string target = GetSelectedTarget(picker);
            string label = NameAfterTargetChange(name.Text, ScKnob(idx)?.Target ?? "", target);
            if (label != name.Text)
            {
                name.Text = label;
                SaveScLabel(idx, label);
            }
            SaveScTargetSelection(idx);
            UpdateScPickerVisibility(idx, target);
            RefreshN3Knobs();
            if (target == "apps" || _scStage.Open) _scStage.Select(idx); // the apps are chosen in the panel
        };
        _scTargetPickers[idx] = picker;

        _scAppsPanels[idx] = MakeKnobApps(true, idx, out _scAppsListPanels[idx]);
        ui.Settings.Children.Add(_scAppsPanels[idx]);

        // The N3's knobs turn endlessly, so what matters is how much one click changes.
        // Shown as "% per click", stored as the raw step (x10).
        var sensitivity = new StyledSlider
        {
            Minimum = 0.1, Maximum = 12.8, Value = 3.2, Step = 0.1, LabelFormat = "F1", Suffix = "% per click",
            ShowLabel = false, Height = 24, ToolTip = "How much one click of the knob changes the volume. Lower = finer control.",
        };
        var amount = new TextBlock { Text = $"{sensitivity.Value:F1}% per click", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        amount.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        sensitivity.ValueChanged += (_, _) =>
        {
            amount.Text = $"{sensitivity.Value:F1}% per click";
            if (!_loading) SaveScSensitivity(idx);
        };
        _scSensitivitySliders[idx] = sensitivity;
        ui.Settings.Children.Add(_scSensitivityCards[idx] = MakeSectionCard("SENSITIVITY", sensitivity, amount));
        ui.Settings.Children.Add(_scRangeCards[idx] = MakeKnobRange(() => SaveScRange(idx), out _scRangeSliders[idx]));
    }

    private KnobConfig? ScKnob(int idx) => _config?.N3.Knobs.FirstOrDefault(k => k.Idx == idx);

    // ── Size and wires ────────────────────────────────────────────────

    /// <summary>The cards keep their width; the device takes what's left, up to a share of the page's height.</summary>
    private void LayoutScStage(bool animate)
    {
        double full = _scStage.Root.ActualWidth, page = ((ScrollViewer)Content).ActualHeight;
        if (full < 1 || page < 1) return;
        const double shape = N3DeviceDrawing.DrawingWidth / N3DeviceDrawing.DrawingHeight;
        _scCards.Width = Math.Clamp(full * 0.24, 210, 290);
        double Width(double room) => Math.Max(160, Math.Min(room - _scCards.Width - ScWireGap - 40, Math.Clamp(page * 0.36, 220, 350) * shape));

        _scCards.Measure(new Size(_scCards.Width, double.PositiveInfinity));
        _scStage.Root.Height = Math.Max(_scCards.DesiredSize.Height, Width(full) / shape) + 40;
        _scStage.Resize(Width(full - _scStage.PanelRoom), animate);
    }

    /// <summary>Run each wire from its knob to its card, through the gap between them.</summary>
    private void PlaceScWires()
    {
        double scale = _scDeviceBox.ActualWidth / N3DeviceDrawing.DrawingWidth;
        if (scale <= 0 || _scCards.ActualWidth < 1) return;
        var device = _scDeviceBox.TranslatePoint(new Point(), _scHost);
        for (int n = 0; n < ScChannelCount; n++)
        {
            int i = ScCardOrder[n];
            var card = _scKnobs[i].Card.TranslatePoint(new Point(0, _scKnobs[i].Card.ActualHeight / 2), _scHost);
            var center = N3DeviceDrawing.KnobCenter(i);
            double r = N3DeviceDrawing.KnobSize(i) / 2, lane = card.X - ScWireGap / 2;
            Point At(double x, double y) => new(device.X + x * scale, device.Y + y * scale);
            // The left knob's wire dips under the right knob.
            var points = i == 0
                ? new List<Point> { At(center.X, center.Y + r * 0.78), At(center.X, center.Y + r + 9) }
                : new List<Point> { At(center.X + r, center.Y) };
            points.Add(new Point(lane, points[^1].Y));
            points.Add(new Point(lane, card.Y));
            points.Add(card);
            _scWires[i].Data = new PathGeometry { Figures = { new PathFigure(points[0], new[] { new PolyLineSegment(points.Skip(1), true) }, false) } };
        }
    }

    private void PaintScDevice(int idx, bool selected, bool hover)
    {
        _scDevice.PaintKnob(idx, selected, hover);
        _scWires[idx].Stroke = selected || hover ? new SolidColorBrush(selected ? ThemeManager.Accent : ThemeManager.WithAlpha(ThemeManager.Accent, 0x99)) : null;
        SetKnobColor(_scKnobs[idx], EnsureMinBrightness(ThemeManager.Accent));
    }

    // ── Refresh ───────────────────────────────────────────────────────

    /// <summary>Knobs that flip through Spaces or pages, or do nothing, have no level.</summary>
    private static bool ScHasLevel(string target) => target is not ("none" or "" or "sc_space_cycle" or "sc_page_cycle");

    private void RefreshN3Knobs()
    {
        _scStage.PanelTag.Text = ButtonsView.V2KnobName(_scStage.Selected);
        for (int i = 0; i < ScChannelCount; i++)
        {
            var ui = _scKnobs[i];
            string target = GetSelectedTarget(_scTargetPickers[i]);
            bool level = ScHasLevel(target);
            ui.Name.Text = string.IsNullOrWhiteSpace(_scChannelLabels[i].Text) ? ButtonsView.V2KnobName(i) : _scChannelLabels[i].Text;
            ui.Settings.Visibility = i == _scStage.Selected ? Visibility.Visible : Visibility.Collapsed;
            _scSensitivityCards[i].Visibility = _scRangeCards[i].Visibility = level ? Visibility.Visible : Visibility.Collapsed;

            ui.LevelRow.Visibility = level ? Visibility.Visible : Visibility.Collapsed;

            var parts = new List<string>();
            if (level)
            {
                if (KnobRangeText(_scRangeSliders[i]) is { } range) parts.Add(range);
                parts.Add($"{_scSensitivitySliders[i].Value:F1}% per click");
            }
            else parts.Add(target == "sc_space_cycle" ? "One click = next Space" : target == "sc_page_cycle" ? "One click = next page" : "Pick what this knob controls");
            SetKnobDetail(ui, KnobApps(target, ScKnob(i)), parts);
            _scStage.Paint(i);
        }
        RefreshTargets();
        RefreshScKeyPictures();
    }

    /// <summary>Button index of the N3 drawing's keys (0-5) and round buttons (6-8).</summary>
    private static int N3ButtonIdx(int i) => i < 6 ? 100 + i : ButtonsView.StreamControllerSideButtonBase + i - 6;

    /// <summary>Show what's on the N3's Home keys and what its buttons do. Only redraws keys that changed.</summary>
    private void RefreshScKeyPictures()
    {
        if (_config == null || StreamControllerMixerPanel.Visibility != Visibility.Visible) return;
        for (int i = 0; i < _scDevice.ButtonHits.Length; i++)
        {
            var button = _config.N3.Buttons.FirstOrDefault(b => b.Idx == N3ButtonIdx(i));
            if (i >= 6) _scDevice.SetButtonIcon(i - 6, ButtonsView.N3ActionIcon(button));
            _scDevice.ButtonHits[i].ToolTip = BindingsView.ButtonTip(button);
        }
        for (int slot = 0; slot < 6; slot++)
        {
            var key = _config.N3.DisplayKeys.FirstOrDefault(k => k.Idx == slot);
            string drawn = key == null ? "" : Newtonsoft.Json.JsonConvert.SerializeObject(key);
            if (_scKeyPictures[slot] == drawn) continue;
            _scKeyPictures[slot] = drawn;
            try { _scDevice.SetKey(slot, key == null ? null : StreamControllerDisplayRenderer.CreateEditorPreview(key, 160)); }
            catch (Exception ex) { Logger.Log($"Mixer N3 key {slot}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Re-populate every SC target picker with the full integration-aware
    /// catalogue, plus the N3-only Stream Controller navigation targets.
    /// Must be called after _config is available and whenever an
    /// integration flag or groups list changes.
    /// </summary>
    private void RebuildScTargetPickerItems(AppConfig config)
    {
        for (int i = 0; i < ScChannelCount; i++)
        {
            var picker = _scTargetPickers[i];
            if (picker == null) continue;
            PopulateTargetPickerItems(picker, config, includeN3Nav: true);
        }
    }

    /// <summary>Show/hide the SC strip's App Group chip list based on the selected target.</summary>
    private void UpdateScPickerVisibility(int idx, string target)
    {
        var baseTarget = target.Contains(':') ? target.Split(':')[0] : target;
        bool showApps = baseTarget == "apps";
        if (_scAppsPanels[idx] != null)
            _scAppsPanels[idx].Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
        if (showApps)
            RebuildScAppToggles(idx);
    }

    /// <summary>
    /// Redraws every app-group chip list (Turn Up + SC) from the current config.
    /// Called when the Groups page edits a knob's Apps list.
    /// </summary>
    public void RefreshAppGroups()
    {
        if (_config == null || _mixer == null) return;
        for (int i = 0; i < _appsListPanels.Length; i++)
            if (_appsListPanels[i] != null) RebuildAppToggles(i);
        for (int i = 0; i < _scAppsListPanels.Length; i++)
            if (_scAppsListPanels[i] != null) RebuildScAppToggles(i);
    }

    /// <summary>SC-side chip rebuild — same logic as the Turn Up path, writes to N3 knobs.</summary>
    private void RebuildScAppToggles(int idx)
    {
        if (_config == null || _mixer == null) return;
        var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == idx);
        if (knob == null) return;
        RebuildAppTogglesFor(_scAppsListPanels[idx], knob, () => RebuildScAppToggles(idx));
    }

    private void LoadStreamControllerMixerConfig(AppConfig config)
    {
        MixerDeviceSelector.SelectedIndex = config.TabSelection.Mixer switch
        {
            DeviceSurface.StreamController => 1,
            DeviceSurface.Both => 2,
            _ => 0,
        };

        // Populate every SC target picker with the full integration-aware
        // catalogue (App Group, HA, Groups, Room Lights, Govee, VM,
        // Corsair, Stream Controller nav). Runs every config load so the
        // picker stays in sync when the user flips integration toggles.
        RebuildScTargetPickerItems(config);

        for (int i = 0; i < ScChannelCount; i++)
        {
            var knob = config.N3.Knobs.FirstOrDefault(k => k.Idx == i);
            if (knob == null) continue;

            _scChannelLabels[i].Text = GetDisplayLabel(knob);
            SelectTarget(_scTargetPickers[i], knob.Target, knob.DeviceId);
            // Encoder step -> "% per click" display (round-trip via /10).
            int stepRaw = knob.EncoderStep > 0 ? knob.EncoderStep : 32;
            _scSensitivitySliders[i].Value = Math.Clamp(stepRaw / 10.0, 0.1, 12.8);
            _scRangeSliders[i].LowerValue = Math.Clamp(knob.MinVolume, 0, 100);
            _scRangeSliders[i].UpperValue = Math.Clamp(knob.MaxVolume, 0, 100);

            UpdateScPickerVisibility(i, knob.Target);
        }

        UpdateMixerSurfaceVisibility(config.TabSelection.Mixer);
    }

    private void UpdateMixerSurfaceVisibility(DeviceSurface surface)
    {
        TurnUpMixerContent.Visibility = surface is DeviceSurface.TurnUp or DeviceSurface.Both
            ? Visibility.Visible
            : Visibility.Collapsed;
        StreamControllerMixerPanel.Visibility = surface is DeviceSurface.StreamController or DeviceSurface.Both
            ? Visibility.Visible
            : Visibility.Collapsed;
        StreamControllerMixerPanel.Margin = new Thickness(0, surface == DeviceSurface.Both ? 10 : 0, 0, 0);
        foreach (var stage in _knobStages) stage.Close();
        RefreshTargets();
        RefreshScKeyPictures();
    }

    private void SaveScTargetSelection(int idx)
    {
        if (_config == null) return;
        var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == idx);
        if (knob == null) return;

        var picker = _scTargetPickers[idx];
        var target = GetSelectedTarget(picker);

        if (HATargetDomains.ContainsKey(target))
        {
            var entityId = picker.SelectedSubTag ?? "";
            knob.Target = !string.IsNullOrEmpty(entityId) ? $"{target}:{entityId}" : target;
            knob.DeviceId = "";
        }
        else if (target is "output_device" or "input_device" && !string.IsNullOrEmpty(picker.SelectedSubTag))
        {
            knob.Target = target;
            knob.DeviceId = picker.SelectedSubTag;
        }
        else if (target == "monitor")
        {
            var tags = picker.SelectedSubTags;
            knob.Target = target;
            knob.DeviceId = tags.Count > 0 ? string.Join(";", tags) : "";
        }
        else if (target == "govee")
        {
            var deviceIp = picker.SelectedSubTag ?? "";
            knob.Target = !string.IsNullOrEmpty(deviceIp) ? $"govee:{deviceIp}" : "govee";
            knob.DeviceId = "";
        }
        else if (target == "obs_source")
        {
            var source = picker.SelectedSubTag ?? "";
            knob.Target = !string.IsNullOrEmpty(source) ? $"obs:{source}" : "none";
            knob.DeviceId = "";
        }
        else
        {
            knob.Target = target;
            knob.DeviceId = "";
        }

        QueueSave();
    }

    private void SaveScLabel(int idx, string text)
    {
        if (_config == null) return;
        var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == idx);
        if (knob == null || text.Trim() == GetDisplayLabel(knob)) return; // not changed
        knob.Label = text.Trim();
        QueueSave();
    }

    private void SaveScRange(int idx)
    {
        if (_config == null) return;
        var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == idx);
        if (knob == null) return;
        knob.MinVolume = (int)Math.Round(_scRangeSliders[idx].LowerValue);
        knob.MaxVolume = (int)Math.Round(_scRangeSliders[idx].UpperValue);
        QueueSave();
    }

    private void SaveScSensitivity(int idx)
    {
        if (_config == null) return;
        var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == idx);
        if (knob == null) return;
        // UI value is "% per click" (0.1-12.8). Stored as raw step = x10, clamped 1-128.
        double pct = _scSensitivitySliders[idx].Value;
        knob.EncoderStep = Math.Clamp((int)Math.Round(pct * 10), 1, 128);
        QueueSave();
    }

    private void TickStreamControllerMixer()
    {
        if (StreamControllerMixerPanel.Visibility != Visibility.Visible) return;
        if (_mixer == null || _config == null) return;

        for (int i = 0; i < ScChannelCount; i++)
        {
            var knob = _config.N3.Knobs.FirstOrDefault(k => k.Idx == i);
            if (knob == null) continue;

            try
            {
                var baseTarget = knob.Target.Contains(':') ? knob.Target.Split(':')[0] : knob.Target;
                bool isNonAudio = baseTarget.StartsWith("ha_") || baseTarget == "monitor" || baseTarget == "led_brightness";

                float vol;
                float peak;
                if (App.TryGetObsMixerLevels(knob, App.StreamControllerKnobPositions[i], out vol, out peak))
                {
                    // OBS source: slider position + live meter come from OBS
                }
                else if (isNonAudio)
                {
                    vol = App.StreamControllerKnobPositions[i];
                    peak = 0f;
                }
                else
                {
                    vol = _mixer.GetVolume(knob);
                    if (vol <= 0f)
                        vol = App.StreamControllerKnobPositions[i];
                    peak = Math.Min(_mixer.GetPeakLevel(knob) * 2.3f, 1f);
                }

                bool level = ScHasLevel(knob.Target);
                if (!level) vol = peak = 0f;
                SetKnobLevel(_scKnobs[i], vol, peak, level ? $"{(int)Math.Round(vol * 100)}%" : "");
                _scDevice.SetLevel(i, _scKnobs[i].Volume);
            }
            catch { }
        }
    }
}
