using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Models;

namespace AmpUp.Views;

/// <summary>
/// The Turn Up part of the Mixer: the device with its real lights and knob positions, and a card
/// under each knob. The shared parts are in MixerView.KnobStage.cs.
/// </summary>
public partial class MixerView
{
    private readonly KnobUi[] _tuKnobs = new KnobUi[5];
    private readonly TurnUpDeviceDrawing _tuDevice = new();
    private readonly Grid _tuCards = new();
    private KnobStage _tuStage = null!;

    private void BuildChannelControls()
    {
        var host = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _tuStage = new KnobStage(TurnUpStage, 5, host, RefreshTurnUpKnobs, LayoutTuStage, _tuDevice.PaintKnob);
        for (int i = 0; i < 5; i++)
        {
            _tuKnobs[i] = new KnobUi();
            BuildTuSettings(i, _tuKnobs[i]);
            BuildKnobCard(_tuStage, _tuKnobs[i], i, _targetPickers[i]);
            _tuCards.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(_tuKnobs[i].Card, i);
            _tuCards.Children.Add(_tuKnobs[i].Card);

            var column = _tuDevice.Columns[i];
            _tuStage.Hook(i, column.KnobHit);
            int button = i;
            column.KeyHit.MouseEnter += (_, _) => _tuDevice.PaintKey(button, false, true);
            column.KeyHit.MouseLeave += (_, _) => _tuDevice.PaintKey(button, false, false);
            column.KeyHit.MouseLeftButtonUp += (_, e) => { e.Handled = true; OnEditButton?.Invoke(button); };
        }
        _tuDevice.WireFromKnobs();
        host.Children.Add(new Viewbox { Child = _tuDevice, Stretch = Stretch.Uniform });
        host.Children.Add(_tuCards);
        ShowKnobStage(_tuStage, _tuKnobs, host);
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshTuButtons(); }; // may have changed on the Buttons page
    }

    /// <summary>A button on the Turn Up drawing was clicked.</summary>
    public Action<int>? OnEditButton { get; set; }

    /// <summary>What each button does, as on the Buttons page.</summary>
    private void RefreshTuButtons()
    {
        for (int i = 0; i < 5; i++)
        {
            var button = _config?.Buttons.FirstOrDefault(b => b.Idx == i);
            _tuDevice.SetKeyIcon(i, ButtonsView.BlueprintActionIcon(button?.Action));
            _tuDevice.Columns[i].KeyHit.ToolTip = BindingsView.ButtonTip(button);
        }
    }

    /// <summary>The knob's fields: the target picker for its card, the rest for the panel.</summary>
    private void BuildTuSettings(int idx, KnobUi ui)
    {
        ui.Settings = new StackPanel { Visibility = Visibility.Collapsed };
        ui.Settings.Children.Add(MakeKnobNameRow(out var name));
        name.Text = $"Knob {idx + 1}";
        name.LostFocus += (_, _) => { if (!_loading) QueueSave(); };
        _channelLabels[idx] = name;

        var picker = new GridPicker
        {
            Margin = new Thickness(0, 0, 0, 6), ToolTip = "What this knob controls", BorderThickness = new Thickness(0),
            Tag = new TextBlock(), // SelectTarget writes the target's name here
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            string target = GetSelectedTarget(picker);
            name.Text = NameAfterTargetChange(name.Text, _config?.Knobs.FirstOrDefault(k => k.Idx == idx)?.Target ?? "", target);
            UpdatePickerVisibility(idx, target);
            QueueSave();
            if (target == "apps" || _tuStage.Open) _tuStage.Select(idx); // the apps are chosen in the panel
        };
        _targetPickers[idx] = picker;

        _appsPanels[idx] = MakeKnobApps(false, idx, out _appsListPanels[idx]);
        ui.Settings.Children.Add(_appsPanels[idx]);

        var curve = new CurvePickerControl
        {
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Linear: even response. Log: more sensitive at low volumes. Exp: more sensitive at high volumes",
        };
        curve.SelectionChanged += (_, _) => { if (!_loading) QueueSave(); };
        _curvePickers[idx] = curve;
        ui.Settings.Children.Add(MakeSectionCard("CURVE", curve));
        ui.Settings.Children.Add(MakeKnobRange(QueueSave, out _rangeSliders[idx]));
    }

    /// <summary>
    /// The device gets the page's width, up to a share of its height so Smart Mix stays in reach.
    /// The stage keeps its height when the panel opens; only the device moves over.
    /// </summary>
    private void LayoutTuStage(bool animate)
    {
        double full = TurnUpStage.ActualWidth, page = ((ScrollViewer)Content).ActualHeight;
        if (full < 1 || page < 1) return;
        double Width(double room) => Math.Max(200, Math.Min(room, Math.Clamp(page * 0.35, 180, 340) * TurnUpDeviceDrawing.DrawingWidth / TurnUpDeviceDrawing.DrawingHeight));

        double closed = Width(full - 36);
        _tuCards.Measure(new Size(closed, double.PositiveInfinity));
        TurnUpStage.Height = Math.Max(400, closed * TurnUpDeviceDrawing.DrawingHeight / TurnUpDeviceDrawing.DrawingWidth + _tuCards.DesiredSize.Height + 40);
        _tuStage.Resize(Width(full - _tuStage.PanelRoom - 36), animate);
    }

    private void RefreshTurnUpKnobs()
    {
        _tuDevice.Config = _config;
        RefreshTuButtons();
        _tuStage.PanelTag.Text = $"Knob {_tuStage.Selected + 1}";
        for (int i = 0; i < 5; i++)
        {
            var ui = _tuKnobs[i];
            ui.Name.Text = string.IsNullOrWhiteSpace(_channelLabels[i].Text) ? $"Knob {i + 1}" : _channelLabels[i].Text;
            ui.Settings.Visibility = i == _tuStage.Selected ? Visibility.Visible : Visibility.Collapsed;

            var parts = new List<string>();
            if (KnobRangeText(_rangeSliders[i]) is { } range) parts.Add(range);
            parts.Add(_curvePickers[i].SelectedTag switch
            {
                ResponseCurve.Logarithmic => "Log curve",
                ResponseCurve.Exponential => "Exp curve",
                ResponseCurve.Exponential2 => "Exp\u00B2 curve",
                _ => "Linear curve",
            });
            SetKnobDetail(ui, KnobApps(GetSelectedTarget(_targetPickers[i]), _config?.Knobs.FirstOrDefault(k => k.Idx == i)), parts);
            _tuStage.Paint(i);
        }
    }

    /// <summary>Tint a knob's level in its light color.</summary>
    private void SetTuColor(int idx, Color color)
    {
        _displayedColors[idx] = color;
        SetKnobColor(_tuKnobs[idx], color);
    }

    private void SetTuLevel(int idx, double volume, double peak, int percent) => SetKnobLevel(_tuKnobs[idx], volume, peak, $"{percent}%");
}
