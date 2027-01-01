using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Engine;
using AmpUp.Core.Services;
using Material.Icons;

namespace AmpUp.Views;

// Logitech mice, keyboards, headsets and speakers in the room: what they show, and their cards.
public partial class RoomView
{
    private static readonly Color LogitechColor = Color.FromRgb(0x00, 0xB8, 0xFC);

    private readonly DeskLightMusic _deskMusic = new(); // room render thread only
    private long _deskMusicTick;

    private static IReadOnlyList<LogitechDevice> LogitechDevices => App.Logitech?.Devices ?? Array.Empty<LogitechDevice>();

    /// <summary>They lie on the desk, just right of the middle: the spot of each light in the room.</summary>
    private static (float X, float Y) LogitechSpot(LogitechDevice device, int zone)
    {
        float along = device.Zones.Length > 1 ? zone / (device.Zones.Length - 1f) : 0.5f;
        return device.Kind switch
        {
            LogitechKind.Mouse or LogitechKind.MousePad => (0.60f + 0.06f * along, 0.15f + 0.5f * along),
            LogitechKind.Keyboard => (0.38f + 0.2f * along, 0.3f),
            LogitechKind.Speakers => (0.2f + 0.6f * along, 0.4f),
            _ => (0.4f + 0.2f * along, 0.5f),
        };
    }

    /// <param name="plain">The effect without the music in it.</param>
    /// <param name="frame">What the other lights get.</param>
    /// <param name="picture">The painted effect without the music, or null.</param>
    /// <param name="scene">The painted effect the other lights get, or null.</param>
    private void ShowOnLogitech(AppConfig config, byte[] plain, byte[] frame, RoomScene? picture, RoomScene? scene, bool music)
    {
        if (App.Logitech is not { } lights || !config.Logitech.Enabled || _roomPatternCorsairOnly || config.Ambience.ScreenSync.Enabled) return;
        bool fill = _vuFillActive;
        music |= fill;
        if (music && App.AudioAnalyzer is { } analyzer)
        {
            long now = Environment.TickCount64;
            _deskMusic.Advance(analyzer.Beats.Read(), _deskMusicTick == 0 ? 0.05f : (now - _deskMusicTick) / 1000f);
            _deskMusicTick = now;
        }
        else music = false;

        foreach (var device in lights.Devices)
        {
            var colors = new (byte R, byte G, byte B)[device.Zones.Length];
            for (int z = 0; z < colors.Length; z++)
            {
                var (x, y) = LogitechSpot(device, z);
                var source = music ? picture : scene;
                var c = source is { } drawn ? drawn.At(x, y, drawn.Path?.At(device.Id, y)) : Services.GoveeBleProtocol.Sample(new[] { x }, music ? plain : frame)[0];
                colors[z] = music ? _deskMusic.Light(c, DeskLightMusic.TakesHighs(device, z), fill) : c;
            }
            lights.Show(device.Id, colors);
        }
    }

    private static RoomDeviceShape ShapeFor(LogitechDevice device) => device.Kind switch
    {
        LogitechKind.Mouse or LogitechKind.MousePad => RoomDeviceShape.GamingMouse,
        LogitechKind.Keyboard => RoomDeviceShape.Keyboard,
        LogitechKind.Headset => RoomDeviceShape.Headset,
        LogitechKind.Speakers => RoomDeviceShape.Bars,
        _ => RoomDeviceShape.GamingMouse,
    };

    internal static MaterialIconKind IconFor(LogitechKind kind) => kind switch
    {
        LogitechKind.Mouse => MaterialIconKind.Mouse,
        LogitechKind.Keyboard => MaterialIconKind.Keyboard,
        LogitechKind.Headset => MaterialIconKind.Headset,
        LogitechKind.Speakers => MaterialIconKind.Speaker,
        _ => MaterialIconKind.LightbulbOutline,
    };

    private void AddLogitechLights(List<StageLight> lights)
    {
        if (_config is not { Logitech.Enabled: true } || App.Logitech is not { } logitech) return;
        foreach (var device in logitech.Devices)
        {
            var settings = logitech.SettingsOf(device.Id);
            lights.Add(new StageLight
            {
                Group = LightGroup.Logitech,
                Name = device.Name,
                Picture = new RoomDevicePicture(ShapeFor(device)),
                Detail = () => device.Away ? "Asleep or off" : !settings.PoweredOn ? "Off" : !settings.SyncWithAmpUp ? "Own lighting"
                    : device.Resting ? "Resting" : $"{settings.Brightness}% bright",
                Lit = () => settings.PoweredOn && settings.SyncWithAmpUp && !device.Away && !device.Resting,
                Single = device.Zones.Length == 1,
                Brightness = () => settings.Brightness,
                On = () => settings.PoweredOn,
                SetOn = on => SetLogitechPower(settings, on),
                Settings = picture => BuildLogitechCard(device, settings, picture),
            });
        }
    }

    private void SetLogitechPower(LogitechDeviceConfig settings, bool on)
    {
        settings.PoweredOn = on;
        RefreshStageLights();
        QueueSave();
    }

    private Border BuildLogitechCard(LogitechDevice device, LogitechDeviceConfig settings, RoomDevicePicture? picture)
    {
        var details = new List<string> { device.Zones.Length == 1 ? "1 light" : $"{device.Zones.Length} lights" };
        if (device.Battery >= 0) details.Add(device.Charging ? $"charging, {device.Battery}%" : $"battery {device.Battery}%");
        if (device.Away) details.Insert(0, "Asleep or off");

        var power = new CheckBox { IsChecked = settings.PoweredOn };
        power.Checked += (_, _) => { if (!_loading) SetLogitechPower(settings, true); };
        power.Unchecked += (_, _) => { if (!_loading) SetLogitechPower(settings, false); };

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
            SettingLine("Sync with Amp Up", "When off, it keeps its own lighting.", UiKit.Switch(settings.SyncWithAmpUp, on =>
            {
                if (_loading) return;
                settings.SyncWithAmpUp = on;
                RefreshStageLights();
                QueueSave();
            }, out _)),
        };
        if (device.Wireless)
            body.Add(SettingLine("Rest when you're away", "Lights that keep changing use more battery. They go dark after 3 minutes without mouse or keyboard, and always below 10%.",
                UiKit.Switch(settings.RestWhenIdle, on =>
                {
                    if (_loading) return;
                    settings.RestWhenIdle = on;
                    QueueSave();
                }, out _)));
        return BuildLightCard(CardLead(picture, LogitechColor, IconFor(device.Kind)), device.Name, string.Join("  ·  ", details),
            ModelSwitch(power, "Turn its lights on or off"), body.ToArray());
    }

    /// <summary>A device came, left, or went to sleep.</summary>
    public void OnLogitechChanged()
    {
        if (_config is not { Logitech.Enabled: true }) return;
        UpdateTopBarStatus();
        string now = string.Join("|", LogitechDevices.Select(d => d.Id));
        if (now == _logitechShown) { RefreshStageLights(); return; }
        _logitechShown = now;
        RebuildRoomTabContent();
    }

    private string _logitechShown = "";
}
