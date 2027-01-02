using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Engine;
using AmpUp.Core.Models;
using AmpUp.Services;
using Material.Icons;

namespace AmpUp.Views;

// The lights on the memory and the motherboard in the room: what they show, and their cards.
public partial class RoomView
{
    internal static readonly Color PcLightsColor = Color.FromRgb(0x8B, 0x7C, 0xFF);

    private static bool HasPcLights(AppConfig config) => config.PcLights.Enabled && App.PcLights?.State == PcLightsState.Ready;

    /// <param name="frame">What the other lights get.</param>
    /// <param name="scene">The painted effect the other lights get, or null.</param>
    private void ShowOnPcLights(AppConfig config, byte[] frame, RoomScene? scene)
    {
        if (App.PcLights is not { } lights || _roomPatternCorsairOnly || config.Ambience.ScreenSync.Enabled) return;
        // Each stick shows the whole effect from bottom to top, so VU Fill climbs it like a meter
        (byte, byte, byte) At(float x, float y, float along) => scene is { } drawn ? drawn.At(x, y, null) : GoveeBleProtocol.Sample(new[] { along }, frame)[0];
        // The board has one color: the brightest one the effect has right now, since many leave gaps
        (byte, byte, byte) Brightest()
        {
            (byte R, byte G, byte B) best = default;
            for (int i = 0; i < 9; i++)
            {
                (byte R, byte G, byte B) c = At(i / 8f, 0.5f, i / 8f);
                if (Math.Max(c.R, Math.Max(c.G, c.B)) > Math.Max(best.R, Math.Max(best.G, best.B))) best = c;
            }
            return best;
        }
        var room = config.Ambience;
        lights.Show((stick, along) => At(0.72f + 0.03f * stick, along, along), Brightest,
            $"{_activePattern} {room.RoomEffect} {room.RoomColor1} {room.RoomColor2} {room.RoomColorsAuto} {room.RoomPalette} {room.RoomTemperatureKelvin} {_vuFillActive}");
    }

    private void AddPcLights(List<StageLight> lights)
    {
        if (_config == null || !HasPcLights(_config) || App.PcLights is not { } pc) return;
        void Add(string name, RoomDeviceShape shape, PcLightConfig settings, bool single, string about, string help) => lights.Add(new StageLight
        {
            Group = LightGroup.PcLights,
            Name = name,
            Picture = new RoomDevicePicture(shape),
            Detail = () => !settings.PoweredOn ? "Off" : !settings.SyncWithAmpUp ? "Own lighting" : $"{settings.Brightness}% bright",
            Lit = () => settings is { PoweredOn: true, SyncWithAmpUp: true },
            Single = single,
            Brightness = () => settings.Brightness,
            On = () => settings.PoweredOn,
            SetOn = on => SetPcLightPower(settings, on),
            Settings = picture => BuildPcLightCard(name, about, help, settings, picture),
        });
        if (pc.Sticks > 0)
            Add("T-Force Xtreem RAM", RoomDeviceShape.RamSticks, _config.PcLights.Ram, false, pc.Sticks == 1 ? "1 stick  ·  15 lights" : $"{pc.Sticks} sticks  ·  {pc.Sticks * PcLightRules.LightsPerStick} lights", "");
        if (pc.HasBoard)
            Add("ASRock motherboard", RoomDeviceShape.Motherboard, _config.PcLights.Board, true, "1 color",
                "It shows one color. The board may store each one for good, so it follows what you pick right away, and a moving effect about once a minute.");
    }

    private void SetPcLightPower(PcLightConfig settings, bool on)
    {
        settings.PoweredOn = on;
        RefreshStageLights();
        QueueSave();
    }

    private Border BuildPcLightCard(string name, string about, string help, PcLightConfig settings, RoomDevicePicture? picture)
    {
        var power = new CheckBox { IsChecked = settings.PoweredOn };
        power.Checked += (_, _) => { if (!_loading) SetPcLightPower(settings, true); };
        power.Unchecked += (_, _) => { if (!_loading) SetPcLightPower(settings, false); };

        var slider = MakeSlider(1, 100, settings.Brightness);
        var value = MakeValueText($"{(int)slider.Value}%");
        slider.ValueChanged += (_, _) =>
        {
            value.Text = $"{(int)slider.Value}%";
            if (_loading) return;
            settings.Brightness = (int)slider.Value;
            RefreshStageLights();
            QueueSave();
        };
        var body = new List<UIElement>
        {
            SliderLine("Brightness", slider, value),
            SettingLine("Sync with Amp Up", "When off, it keeps its own lighting. " + help, UiKit.Switch(settings.SyncWithAmpUp, on =>
            {
                if (_loading) return;
                settings.SyncWithAmpUp = on;
                RefreshStageLights();
                QueueSave();
            }, out _)),
        };
        if (_config is { } config && settings == config.PcLights.Ram)
            body.Add(SettingLine("Hold still in games", "Moving colors take some processor time. While something runs in full screen, the memory keeps the colors it has.",
                UiKit.Switch(config.PcLights.StillInGames, on =>
                {
                    if (_loading) return;
                    config.PcLights.StillInGames = on;
                    QueueSave();
                }, out _)));
        bool memory = help.Length == 0;
        return BuildLightCard(CardLead(picture, PcLightsColor, memory ? MaterialIconKind.Memory : MaterialIconKind.DeveloperBoard), name, about, ModelSwitch(power, "Turn its lights on or off"), body.ToArray());
    }

    private string _pcLightsShown = "";

    public void OnPcLightsChanged()
    {
        UpdateTopBarStatus();
        string now = $"{_config?.PcLights.Enabled} {App.PcLights?.State} {App.PcLights?.Sticks} {App.PcLights?.HasBoard}";
        if (now == _pcLightsShown) { RefreshStageLights(); return; }
        _pcLightsShown = now;
        RebuildRoomTabContent();
    }
}
