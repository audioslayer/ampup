using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Models;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

/// <summary>
/// The layout of the Lights page: the Turn Up with its real lights, a card under each knob, the
/// effects below, and a panel with colors and the other settings, which slides in on click.
/// </summary>
public partial class LightsView
{
    private const int PresetsTab = 100;

    private readonly TurnUpDeviceDrawing _device = new();
    private readonly Grid _knobCards = new();
    private readonly StackPanel _stageHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private KnobStage _stage = null!;

    // Parts of the knob cards, by knob
    private readonly TextBlock[] _headers = new TextBlock[5];
    private readonly EffectPreviewControl[] _headerIcons = new EffectPreviewControl[5];
    private readonly TextBlock[] _headerEffects = new TextBlock[5];
    private readonly TextBlock[] _headerDetails = new TextBlock[5];
    private readonly Border[] _knobSwitches = new Border[5];

    // Panel contents: one per knob, and one for all knobs
    private readonly StackPanel[] _knobSettings = new StackPanel[5];
    private readonly StackPanel _globalSettings = new() { Visibility = Visibility.Collapsed };

    // Below the stage
    private readonly StackPanel PresetsPanel = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _calibrationHost = new();
    private readonly TextBlock _galleryTitle = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
    private readonly WrapPanel _galleryTabs = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };
    private Border _gallerySettings = null!;
    private ScrollViewer _galleryScroll = null!;
    private readonly ScaleTransform _tileScale = new(1, 1);
    private int _galleryTab = -1; // -1 = all, 0-3 = picker category, PresetsTab

    // ── Build ─────────────────────────────────────────────────────────

    private void BuildStage()
    {
        _stage = new KnobStage(TurnUpLightsContent, 5, _stageHost, RefreshStage, LayoutStage, _device.PaintKnob) { KeepSelection = true };
        _stage.Clicked = OnStageClick;
        for (int i = 0; i < 5; i++)
        {
            _knobCards.ColumnDefinitions.Add(new ColumnDefinition());
            var card = BuildKnobCard(i);
            Grid.SetColumn(card, i);
            _knobCards.Children.Add(card);
            _stage.Hook(i, _device.Columns[i].KnobHit);
            _stage.PanelBody.Children.Add(_knobSettings[i]);
        }
        _device.HookButtons(button => OnEditButton?.Invoke(button));
        _device.WireFromKnobs();
        _stage.PanelBody.Children.Add(_globalSettings);
        _stageHost.Children.Add(new Viewbox { Child = _device, Stretch = Stretch.Uniform });
        _stageHost.Children.Add(_knobCards);
        _stage.Show(_stageHost, BuildGallery());
        KnobStage.HookPage(this, (ScrollViewer)Content, new[] { _stage });
        UpdateGlobalVisibility();
        _previewEnd.Tick += (_, _) => EndPreview();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _device.ShowButtons(_config); // may have changed on the Buttons page
            else EndPreview();
        };
    }

    /// <summary>A button on the Turn Up drawing was clicked.</summary>
    public Action<int>? OnEditButton { get; set; }

    private Border BuildKnobCard(int idx)
    {
        _headers[idx] = new TextBlock { Text = $"Knob {idx + 1}", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 1, 6, 8) };
        _headers[idx].SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        _headerIcons[idx] = new EffectPreviewControl { Width = 42, Height = 26, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var picture = new Border { Width = 50, Height = 34, CornerRadius = new CornerRadius(8), Child = _headerIcons[idx], Margin = new Thickness(4, 0, 8, 0) };
        picture.SetResourceReference(Border.BackgroundProperty, "BgBaseBrush");
        _headerEffects[idx] = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _headerEffects[idx].SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _headerDetails[idx] = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        _knobSwitches[idx] = BuildKnobSwitch(idx);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_headerEffects[idx]);
        text.Children.Add(_headerDetails[idx]);
        text.Children.Add(_knobSwitches[idx]);

        var row = new Grid { MinHeight = 40, Margin = new Thickness(0, 0, 4, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(picture);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var stack = new StackPanel();
        stack.Children.Add(_headers[idx]);
        stack.Children.Add(row);
        return _stage.AddCard(idx, stack);
    }

    /// <summary>On / off for one knob while one effect runs across all of them.</summary>
    private Border BuildKnobSwitch(int idx)
    {
        var icon = new MaterialIcon { Kind = MaterialIconKind.Power, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        var chip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 8, 2), Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Child = row };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _ledEnabled[idx] = !_ledEnabled[idx];
            RefreshStage();
            if (!_loading) QueueSave();
        };
        return chip;
    }

    /// <summary>The effects, presets or calibration below the stage.</summary>
    private Border BuildGallery()
    {
        _galleryTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _gallerySettings = ButtonsView.BuildV2BarButton(MaterialIconKind.PaletteOutline, "Colors and settings", filled: false, () =>
        {
            if (_stage.Open) _stage.Close();
            else _stage.Select(_globalEnabled ? -1 : _selectedKnob);
        }, out _);
        var head = new Grid { Margin = new Thickness(16, 12, 12, 8), MinHeight = 32 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_galleryTitle);
        Grid.SetColumn(_galleryTabs, 1);
        head.Children.Add(_galleryTabs);
        Grid.SetColumn(_gallerySettings, 2);
        head.Children.Add(_gallerySettings);

        var body = new StackPanel { Margin = new Thickness(14, 0, 8, 10) };
        foreach (var picker in _effectPickers) body.Children.Add(picker);
        body.Children.Add(_globalEffectPicker!);
        body.Children.Add(PresetsPanel);
        body.Children.Add(_calibrationHost);
        foreach (FrameworkElement part in body.Children)
            if (part != _calibrationHost) part.LayoutTransform = _tileScale;
        _calibrationHost.MaxWidth = 860;
        _calibrationHost.HorizontalAlignment = HorizontalAlignment.Left;
        _calibrationHost.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = body });
        _galleryScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body, Margin = new Thickness(0, 0, 4, 4) };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(head);
        Grid.SetRow(_galleryScroll, 1);
        layout.Children.Add(_galleryScroll);
        var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Margin = new Thickness(0, 10, 0, 0), Child = layout };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        // Picking something isn't a click on the background, so it leaves the panel open.
        card.MouseLeftButtonUp += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d != null && d != card; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is FrameworkElement { Cursor: not null } or StyledSlider or Control { IsTabStop: true } and not ScrollViewer) { e.Handled = true; return; }
        };
        return card;
    }

    /// <summary>Settings for the effect that runs across all knobs.</summary>
    private void BuildGlobalSettings()
    {
        _globalEffectPicker = new EffectPickerControl(showGlobal: true, showFavorites: false);
        _globalEffectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            ApplyGlobalEffectPresetColors(_globalEffectPicker.SelectedEffect);
            UpdateGlobalEffectVisibility(_globalEffectPicker.SelectedEffect);
            if (_globalEffectPicker.SelectedEffect is LightEffect.AudioReactive or LightEffect.AudioPositionBlend) _stage.Select(-1);
            RefreshStage();
            QueueSave();
        };

        _globalEffectPicker.EffectHovered += (_, effect) => PreviewEffect(-1, effect);
        _globalEffectPicker.EffectHoverEnd += (_, _) => _previewEnd.Start();

        _globalReactiveModeCombo = MakeReactiveModePicker("Each knob shows the live OBS level of the OBS source it controls");
        _globalReactiveModePanel = new StackPanel { Visibility = Visibility.Collapsed };
        _globalReactiveModePanel.Children.Add(_globalReactiveModeCombo);
        _globalSettings.Children.Add(MakeConditionalCard("REACTIVE MODE", _globalReactiveModePanel));

        _globalPaletteEditor = new PaletteEditorControl { Margin = new Thickness(0, 4, 0, 0) };
        _globalPaletteEditor.PaletteChanged += palette =>
        {
            if (_loading) return;
            // The first and last color double as the effect's two plain colors.
            if (palette.Stops.Count >= 2)
            {
                var sorted = palette.Stops.OrderBy(s => s.Position).ToList();
                _globalColor1 = Color.FromRgb(sorted[0].R, sorted[0].G, sorted[0].B);
                _globalColor2 = Color.FromRgb(sorted[^1].R, sorted[^1].G, sorted[^1].B);
                _globalGradientColors = sorted.Select(s => $"#{s.R:X2}{s.G:X2}{s.B:X2}").ToList();
            }
            _activePresetName = palette.Name;
            RefreshStage();
            QueueSave();
        };
        _globalPaletteEditor.StopClicked += (_, current) =>
        {
            var dialog = new ColorPickerDialog(current) { Owner = Window.GetWindow(this) };
            dialog.ColorChanged += c => _globalPaletteEditor.UpdateSelectedStopColor(c);
            dialog.ShowDialog();
            _globalPaletteEditor.ClearSelection();
        };
        _globalPaletteCard = MakeSectionCard("COLORS", _globalPaletteEditor);
        _globalSettings.Children.Add(_globalPaletteCard);

        _globalSpeedSlider = new StyledSlider { Minimum = 1, Maximum = 100, Value = 50, ShowLabel = false, Height = 28, AccentColor = ThemeManager.Accent, ToolTip = "Animation speed. Higher = faster." };
        _globalSpeedSlider.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            if (_config != null) _config.GlobalLight.EffectSpeed = (int)_globalSpeedSlider.Value;
            QueueSave();
        };
        _globalSettings.Children.Add(MakeSliderCard(("SPEED", _globalSpeedSlider)));

        _globalIdleEffectPicker = new EffectPickerControl(showGlobal: true, showFavorites: false);
        _globalIdleEffectPicker.SelectionChanged += (_, _) =>
        {
            if (_loading || _config == null) return;
            _config.GlobalLight.IdleEffect = _globalIdleEffectPicker.SelectedEffect;
            QueueSave();
        };
        _globalIdleEffectPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _globalIdleEffectPanel.Children.Add(_globalIdleEffectPicker);
        _globalSettings.Children.Add(MakeConditionalCard("WHEN NO MUSIC IS PLAYING", _globalIdleEffectPanel));

        BuildCalibrationPanel(_calibrationHost);
    }

    private static ActionPicker MakeReactiveModePicker(string obsHint)
    {
        var picker = new ActionPicker { HorizontalAlignment = HorizontalAlignment.Stretch };
        picker.AddItem("Beat Pulse", "BeatPulse", "MusicNote", Color.FromRgb(0xFF, 0x80, 0xAB), "All knobs pulse with the bass");
        picker.AddItem("Spectrum Bands", "SpectrumBands", "Equalizer", Color.FromRgb(0x64, 0xB5, 0xF6), "Each knob = its own frequency band");
        picker.AddItem("Color Shift", "ColorShift", "PaletteOutline", Color.FromRgb(0xBA, 0x68, 0xC8), "Colors shift with the music's energy");
        picker.AddItem("OBS Meter", "ObsMeter", "Broadcast", Color.FromRgb(0x7C, 0x4D, 0xFF), obsHint);
        picker.Select("SpectrumBands");
        return picker;
    }

    /// <summary>Card with one labelled slider per row, the value on the right.</summary>
    private static Border MakeSliderCard(params (string Label, StyledSlider Slider)[] sliders)
    {
        var stack = new StackPanel();
        foreach (var (label, slider) in sliders)
        {
            var head = new Grid { Margin = new Thickness(0, stack.Children.Count == 0 ? 0 : 10, 0, 2) };
            var name = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
            var value = new TextBlock { Text = $"{(int)slider.Value}%", FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            value.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            slider.ValueChanged += (_, _) => value.Text = $"{(int)slider.Value}%";
            head.Children.Add(name);
            head.Children.Add(value);
            stack.Children.Add(head);
            stack.Children.Add(slider);
        }
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 10), Margin = new Thickness(0, 0, 0, 10), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }

    /// <summary>The Global colors as saved, so opening the page can't replace them with defaults.</summary>
    private void LoadGlobalPalette()
    {
        if (_config == null || _globalPaletteEditor == null) return;
        var gl = _config.GlobalLight;
        string name = string.IsNullOrEmpty(gl.PaletteName) ? "Custom" : gl.PaletteName;
        ColorPalette palette;
        if (BuiltInPalettes.ByName.ContainsKey(name) || _config.CustomPalettes?.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) == true)
        {
            var saved = BuiltInPalettes.Resolve(name, _config.CustomPalettes);
            palette = new ColorPalette(saved.Name, saved.Stops.Select(s => new ColorStop(s.Position, s.R, s.G, s.B)).ToArray());
        }
        else if (ParseColors(gl.GradientColors) is { Length: >= 2 } colors)
            palette = new ColorPalette(name, colors.Select((c, i) => new ColorStop(i / (double)(colors.Length - 1), c.R, c.G, c.B)).ToArray());
        else
        {
            palette = ColorPalette.FromTwoColors(gl.R, gl.G, gl.B, gl.R2, gl.G2, gl.B2);
            palette.Name = name;
        }
        _globalPaletteEditor.Palette = palette;
    }

    private static Color[] ParseColors(List<string>? colors)
    {
        try { return colors?.Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray() ?? Array.Empty<Color>(); }
        catch (FormatException) { return Array.Empty<Color>(); }
    }

    // ── Size ──────────────────────────────────────────────────────────

    /// <summary>The page fills the window: the stage takes what it needs, the effects scroll in the rest.</summary>
    private void LayoutStage(bool animate)
    {
        double full = TurnUpLightsContent.ActualWidth, page = ((ScrollViewer)Content).ActualHeight;
        if (full < 1 || page < 1) return;
        double height = Math.Max(620, page - PageHeaderHost.ActualHeight - 4);
        TurnUpLightsContent.Height = height;

        const double shape = TurnUpDeviceDrawing.DrawingWidth / TurnUpDeviceDrawing.DrawingHeight;
        double Width(double room) => Math.Max(200, Math.Min(room - 36, Math.Clamp(height * 0.28 * shape, 780, 1130)));
        double closed = Width(full);
        _knobCards.Measure(new Size(closed, double.PositiveInfinity));
        _stage.StageCard.Height = closed / shape + _knobCards.DesiredSize.Height + 36;
        _stage.Resize(Width(full - _stage.PanelRoom), animate);

        // Bigger tiles on a big window. Sized as if the panel were open, so opening it changes nothing.
        double scale = Math.Clamp(Math.Min((height - _stage.StageCard.Height - 70) / 330, (full - 380) / 1100), 1, 1.4);
        if (Math.Abs(scale - _tileScale.ScaleX) > 0.01) _tileScale.ScaleX = _tileScale.ScaleY = scale;
    }

    // ── Selection ─────────────────────────────────────────────────────

    private void OnStageClick(int idx)
    {
        if (_calibrationMode) return; // nothing per knob to set there
        if (_globalEnabled)
        {
            _stage.Select(-1);
            return;
        }
        _selectedKnob = idx;
        _stage.Select(idx);
    }

    /// <summary>Some effects do nothing until an app or device is chosen; show where.</summary>
    private void OnKnobEffectPicked(int idx)
    {
        var effect = _effectPickers[idx].SelectedEffect;
        if (EffectsNeedingProgramName.Contains(effect) || EffectsNeedingDeviceSelect.Contains(effect) || effect == LightEffect.AudioReactive)
            _stage.Select(idx);
        else RefreshStage();
    }

    /// <summary>What the chosen effect still needs, or null.</summary>
    private string? MissingFor(int idx)
    {
        var effect = _effectPickers[idx].SelectedEffect;
        if (EffectsNeedingProgramName.Contains(effect) && string.IsNullOrWhiteSpace(_programNameBoxes[idx].Text)) return "No app chosen yet";
        if (EffectsNeedingDeviceSelect.Contains(effect) && _dsDevicePickers[idx].All(p => string.IsNullOrEmpty(p.SelectedTag as string))) return "No devices chosen yet";
        return null;
    }

    // ── Hover preview ────────

    // A short wait, so moving from tile to tile doesn't flash the saved effect in between
    private readonly System.Windows.Threading.DispatcherTimer _previewEnd = new() { Interval = TimeSpan.FromMilliseconds(120) };

    /// <summary>
    /// Play an effect on the Turn Up and the drawing while the mouse is on its tile, in the colors
    /// a click would give it. It's a copy; the saved settings don't change. Knob -1 = all knobs.
    /// </summary>
    private void PreviewEffect(int idx, LightEffect effect)
    {
        _previewEnd.Stop();
        if (_config == null) return;
        static T Copy<T>(T source) => Newtonsoft.Json.JsonConvert.DeserializeObject<T>(Newtonsoft.Json.JsonConvert.SerializeObject(source))!;
        bool preset = EffectPresetColors.TryGetValue(effect, out var colors);
        if (idx < 0)
        {
            var all = Copy(_config.GlobalLight);
            all.Enabled = true;
            all.Effect = effect;
            if (preset)
            {
                (all.R, all.G, all.B) = (colors.c1.R, colors.c1.G, colors.c1.B);
                (all.R2, all.G2, all.B2) = (colors.c2.R, colors.c2.G, colors.c2.B);
            }
            App.PreviewEffect(null, all);
            return;
        }

        if (_config.Lights.FirstOrDefault(l => l.Idx == idx) is not { } saved) return;
        var light = Copy(saved);
        light.Effect = effect;
        light.ActivityEffect = null;
        var (c1, c2, c3, c4) = effect == LightEffect.ProgramStatus ? ProgramStatusPresetColors
            : (preset ? colors.c1 : _colors1[idx], preset ? colors.c2 : _colors2[idx], _colors3[idx], _colors4[idx]);
        (light.R, light.G, light.B) = (c1.R, c1.G, c1.B);
        (light.R2, light.G2, light.B2) = (c2.R, c2.G, c2.B);
        (light.R3, light.G3, light.B3) = (c3.R, c3.G, c3.B);
        (light.R4, light.G4, light.B4) = (c4.R, c4.G, c4.B);
        App.PreviewEffect(light, null);
    }

    private void EndPreview()
    {
        _previewEnd.Stop();
        // An effect that was just clicked may not be saved yet; save it so the old one doesn't flash.
        if (_debounce.IsEnabled)
        {
            _debounce.Stop();
            CollectAndSave();
        }
        App.PreviewEffect(null, null);
    }

    // ── Refresh ───────────────────────────────────────────────────────

    /// <summary>Show the part of the page that belongs to the current tab.</summary>
    private void UpdateGlobalVisibility()
    {
        bool calib = _calibrationMode;
        if (_modeDock != null) _modeDock.SelectedIndex = calib ? 2 : _globalEnabled ? 1 : 0;
        if (_calibrationPanel != null) _calibrationPanel.Visibility = calib ? Visibility.Visible : Visibility.Collapsed;
        // Leaving calibration stops a test color that's still showing
        if (!calib && _calibPreviewColor != null) ClearCalibPreview();
        if (_globalEnabled && !calib && _globalEffectPicker != null) UpdateGlobalEffectVisibility(_globalEffectPicker.SelectedEffect);
        if (_stage == null) return;

        int selected = _globalEnabled ? -1 : _selectedKnob;
        if (calib || (selected < 0) != (_stage.Selected < 0)) _stage.Close();
        _stage.Selected = selected;
        _stage.KeepSelection = !_globalEnabled && !calib;
        BuildGalleryTabs();
        RefreshStage();
    }

    private void BuildGalleryTabs()
    {
        var tabs = new List<(string Name, int Tab)> { ("All", -1), ("Static", 0), ("Animated", 1), ("Reactive", 2) };
        if (_globalEnabled) tabs.Add(("Scenes", 3));
        tabs.Add(("Presets", PresetsTab));
        if (tabs.All(t => t.Tab != _galleryTab)) _galleryTab = -1;
        _galleryTabs.Children.Clear();
        foreach (var (name, tab) in tabs)
        {
            var pill = MakePill(name, () =>
            {
                _galleryTab = tab;
                _galleryScroll.ScrollToTop();
                RefreshGallery();
            });
            pill.Tag = tab;
            _galleryTabs.Children.Add(pill);
        }
    }

    private static Border MakePill(string text, Action onClick)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(0, 2, 6, 2),
            Cursor = Cursors.Hand, Child = new TextBlock { Text = text, FontSize = 12 },
        };
        pill.MouseLeftButtonUp += (_, _) => onClick();
        return pill;
    }

    private static void PaintPill(Border pill, bool active)
    {
        var text = (TextBlock)pill.Child;
        if (active) pill.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x2E));
        else pill.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        text.SetResourceReference(TextBlock.ForegroundProperty, active ? "AccentBrush" : "TextSecBrush");
        text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void RefreshGallery()
    {
        bool calib = _calibrationMode, presets = !calib && _galleryTab == PresetsTab;
        _galleryTitle.Text = calib ? "Calibration" : presets ? "Presets" : _globalEnabled ? "Effect for all knobs" : $"Effect for {_headers[_selectedKnob].Text}";
        _galleryTabs.Visibility = _gallerySettings.Visibility = calib ? Visibility.Collapsed : Visibility.Visible;
        foreach (Border pill in _galleryTabs.Children) PaintPill(pill, (int)pill.Tag == _galleryTab);
        PresetsPanel.Visibility = presets ? Visibility.Visible : Visibility.Collapsed;

        void Show(EffectPickerControl picker, bool on)
        {
            picker.Visibility = on && !calib && !presets ? Visibility.Visible : Visibility.Collapsed;
            if (picker.Visibility == Visibility.Visible && picker.VisibleCategory != _galleryTab) picker.SetVisibleCategory(_galleryTab);
        }
        for (int i = 0; i < 5; i++) Show(_effectPickers[i], !_globalEnabled && i == _selectedKnob);
        Show(_globalEffectPicker!, _globalEnabled);
    }

    /// <summary>Bring cards, effects and panel in line with the settings.</summary>
    private void RefreshStage()
    {
        if (_stage?.Panel == null) return;
        _device.Config = _config;
        _stage.PanelTag.Text = _globalEnabled ? "All knobs" : _headers[_selectedKnob].Text;
        _globalSettings.Visibility = _globalEnabled ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < 5; i++)
        {
            _knobSettings[i].Visibility = !_globalEnabled && i == _selectedKnob ? Visibility.Visible : Visibility.Collapsed;
            var picker = _globalEnabled ? _globalEffectPicker! : _effectPickers[i];
            var effect = picker.SelectedEffect;
            var usual = EffectPickerControl.EffectColors.GetValueOrDefault(effect, ThemeManager.Accent);
            Color Visible(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) < 40 ? usual : c; // black would look broken
            _headerEffects[i].Text = picker.LabelOf(effect);
            _headerIcons[i].EffectKind = effect;
            _headerIcons[i].TileColor = Visible(_globalEnabled ? _globalColor1 : _colors1[i]);
            _headerIcons[i].AccentColor = Visible(_globalEnabled ? _globalColor2 : _colors2[i]);

            string? missing = _globalEnabled ? null : MissingFor(i);
            _headerDetails[i].Text = missing ?? (effect == LightEffect.Off ? "Lights off" : $"{(int)_brightnessSliders[i].Value}% bright");
            if (missing != null) _headerDetails[i].Foreground = new SolidColorBrush(KnobStage.MissingColor);
            else _headerDetails[i].SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

            // With one effect for all knobs, each card switches its knob on or off instead.
            bool on = _ledEnabled[i];
            _headerDetails[i].Visibility = _globalEnabled ? Visibility.Collapsed : Visibility.Visible;
            _knobSwitches[i].Visibility = _globalEnabled ? Visibility.Visible : Visibility.Collapsed;
            _knobSwitches[i].ToolTip = on ? "Leave this knob out of the effect" : "Include this knob in the effect";
            _knobSwitches[i].SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            var parts = (StackPanel)_knobSwitches[i].Child;
            ((MaterialIcon)parts.Children[0]).SetResourceReference(Control.ForegroundProperty, on ? "AccentBrush" : "TextDimBrush");
            ((TextBlock)parts.Children[1]).Text = on ? "On" : "Off";
            ((TextBlock)parts.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextDimBrush");
            _headerIcons[i].Opacity = _headers[i].Opacity = _headerEffects[i].Opacity = _globalEnabled && !on ? 0.4 : 1;
            _stage.Paint(i);
        }
        RefreshGallery();
    }
}
