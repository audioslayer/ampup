using System.Windows.Controls;
using System.Windows.Media;
using AmpUp.Controls;
using AmpUp.Core.Engine;
using AmpUp.Core.Models;
using AmpUp.Services;
using Material.Icons;

namespace AmpUp.Views;

// The FiiO K13 R2R in the room: what its two lights show, and its card.
public partial class RoomView
{
    internal static readonly Color FiioColor = Color.FromRgb(0xE2, 0x3B, 0x4E);

    private static bool HasFiio(AppConfig config) => config.Fiio.Enabled && config.Fiio.Address.Length > 0;

    /// <param name="plain">The effect without the music in it.</param>
    /// <param name="picture">The painted effect, or null.</param>
    private void ShowOnFiio(AppConfig config, byte[] plain, RoomScene? picture, bool music)
    {
        if (App.Fiio is not { } lights || _roomPatternCorsairOnly || config.Ambience.ScreenSync.Enabled) return;
        BeatSnapshot? beat = (music || _vuFillActive) && App.AudioAnalyzer is { } analyzer ? analyzer.Beats.Read() : null;
        lights.Show(x => picture is { } drawn ? drawn.At(x, 0.4f, null) : GoveeBleProtocol.Sample(new[] { x }, plain)[0], beat);
    }

    private void AddFiioLight(List<StageLight> lights)
    {
        if (_config == null || !HasFiio(_config) || App.Fiio is not { } fiio) return;
        var settings = _config.Fiio;
        bool Here() => fiio.State != FiioState.Unreachable;
        lights.Add(new StageLight
        {
            Group = LightGroup.Fiio,
            Name = FiioName(settings),
            Picture = new RoomDevicePicture(RoomDeviceShape.Dac),
            Detail = () => !Here() ? "Out of reach or off" : !settings.PoweredOn ? "Off" : !settings.SyncWithAmpUp ? "Own lighting" : "Follows the room",
            Lit = () => settings.PoweredOn && settings.SyncWithAmpUp && Here(),
            Live = () => fiio.Showing is { } now ? new[] { Color.FromRgb(now.Top.R, now.Top.G, now.Top.B), Color.FromRgb(now.Knob.R, now.Knob.G, now.Knob.B) } : null,
            On = () => settings.PoweredOn,
            SetOn = SetFiioPower,
            Settings = picture => BuildFiioCard(settings, picture),
        });
    }

    internal static string FiioName(FiioConfig config) => config.Name.Length == 0 ? "FiiO K13 R2R" : config.Name.Replace("FIIO", "FiiO");

    private void SetFiioPower(bool on)
    {
        if (_config == null) return;
        _config.Fiio.PoweredOn = on;
        RefreshStageLights();
        QueueSave();
    }

    private Border BuildFiioCard(FiioConfig settings, RoomDevicePicture? picture)
    {
        var power = new CheckBox { IsChecked = settings.PoweredOn };
        power.Checked += (_, _) => { if (!_loading) SetFiioPower(true); };
        power.Unchecked += (_, _) => { if (!_loading) SetFiioPower(false); };

        var pace = new SegmentedControl { AccentColor = ThemeManager.Accent, SizeToText = true };
        foreach (var (name, value) in new[] { ("On the beat", FiioPace.Beat), ("Medium", FiioPace.Medium), ("Calm", FiioPace.Calm) }) pace.AddSegment(name, value);
        pace.SelectedIndex = (int)settings.Pace;
        pace.SelectionChanged += (_, _) =>
        {
            if (_loading || pace.SelectedIndex < 0) return;
            settings.Pace = (FiioPace)pace.SelectedIndex;
            QueueSave();
        };
        string details = App.Fiio?.State == FiioState.Unreachable ? "Out of reach or off  ·  2 lights" : "2 lights  ·  Bluetooth";
        return BuildLightCard(CardLead(picture, FiioColor, MaterialIconKind.Amplifier), FiioName(settings), details, ModelSwitch(power, "Turn its lights on or off"),
            SettingLine("Color changes", "It has seven colors and can't fade, so the knob changes color on the bass and the top light every few beats. On the beat is at most two changes a second. The DAC may store each change, so Calm is easier on it.", pace),
            SettingLine("Sync with Amp Up", "When off, it keeps its own lighting.", UiKit.Switch(settings.SyncWithAmpUp, on =>
            {
                if (_loading) return;
                settings.SyncWithAmpUp = on;
                RefreshStageLights();
                QueueSave();
            }, out _)));
    }

    private string _fiioShown = "";

    public void OnFiioChanged()
    {
        if (_config is not { Fiio.Enabled: true }) return;
        UpdateTopBarStatus();
        string now = $"{_config.Fiio.Address} {App.Fiio?.State == FiioState.Unreachable}";
        if (now == _fiioShown) { RefreshStageLights(); return; }
        _fiioShown = now;
        RebuildRoomTabContent();
    }
}
