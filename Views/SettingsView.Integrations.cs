using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

// Integrations tab: a tile per service on the left. The selected one on the right: a header with its
// status, switch and setup guide, its settings, and what you can do with it.
// Settings for each service are in SettingsView.Services.cs.
public partial class SettingsView
{
    private enum IntegrationId { Govee, Corsair, SignalRgb, HomeAssistant, Obs, VoiceMeeter, Discord, Spotify, Logitech, Fiio, PcLights }

    private enum IntegrationState { Off, NotSetUp, Waiting, Connected, Problem }

    private sealed class IntegrationEntry
    {
        public IntegrationId Id;
        public string Name = "";
        public Color Color;
        public MaterialIconKind Kind;
        public bool Lighting;
        public FrameworkElement Section = null!;
        public SettingsSwitch? Switch; // Govee has two in its section; Discord and Spotify connect with a button
        public (MaterialIconKind Kind, string Title, string Description)[] Features = null!;
        public ImageSource? Icon; // the installed app's own
        public IntegrationState State;
        public string Status = "";
    }

    private readonly List<IntegrationEntry> _integrations = new();
    private Action _layoutIntegration = null!;

    // Survives tab switches and config reloads for the life of the view (the session).
    private IntegrationId _selectedIntegration = IntegrationId.Govee;

    private IntegrationEntry Integration(IntegrationId id) => _integrations.First(i => i.Id == id);

    private void InitIntegrationsPage()
    {
        void Add(IntegrationId id, string name, uint rgb, MaterialIconKind kind, bool lighting, FrameworkElement section, SettingsSwitch? sw,
                 params (MaterialIconKind, string, string)[] features)
            => _integrations.Add(new IntegrationEntry
            {
                Id = id, Name = name, Color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), Kind = kind, Lighting = lighting,
                Section = section, Switch = sw, Features = features,
            });

        Add(IntegrationId.Govee, "Govee", 0x1FB6F0, MaterialIconKind.LightbulbOutline, true, GoveeIntegration, null,
            (MaterialIconKind.SofaOutline, "Room lighting", "Effects across your lights, on the Room page"),
            (MaterialIconKind.Knob, "Brightness on a knob", "One light, a group or the whole room"),
            (MaterialIconKind.PaletteOutline, "Power and color on a button", "On, off, white or any color"),
            (MaterialIconKind.CloudOutline, "Scenes and music mode", "With a Govee API key"));
        Add(IntegrationId.Corsair, "Corsair iCUE", 0xF2C500, MaterialIconKind.Chip, true, CorsairIntegration, ChkCorsairEnabled,
            (MaterialIconKind.SofaOutline, "Part of your room", "Your PC's lights join the effects on the Room page"),
            (MaterialIconKind.Fan, "Fans on a knob", "Speed of your Corsair fans"),
            (MaterialIconKind.GestureTapButton, "Lights on a button", "Turn them on or off"));
        Add(IntegrationId.Logitech, "Logitech", 0x00B8FC, MaterialIconKind.Mouse, true, LogitechIntegration, ChkLogitechEnabled,
            (MaterialIconKind.SofaOutline, "Part of your room", "Your mouse, keyboard or headset joins the effects on the Room page"),
            (MaterialIconKind.MusicNote, "Hits with the music", "Bass on the logo, high notes on the second light"),
            (MaterialIconKind.MonitorShimmer, "Follows your screen", "With Screen Sync and Game Mode"),
            (MaterialIconKind.BatteryHeartVariant, "Easy on the battery", "Rests while you're away"));
        Add(IntegrationId.Fiio, "FiiO", 0xE23B4E, MaterialIconKind.Amplifier, true, FiioIntegration, ChkFiioEnabled,
            (MaterialIconKind.MusicNote, "Changes with the music", "A new color around the knob on the bass"),
            (MaterialIconKind.SofaOutline, "Part of your room", "The closest of its seven colors to the room effect"),
            (MaterialIconKind.MonitorShimmer, "Follows your screen", "With Screen Sync and Game Mode"),
            (MaterialIconKind.Bluetooth, "Lights over Bluetooth", "The sound stays on the USB cable"));
        Add(IntegrationId.PcLights, "RAM and motherboard", 0x8B7CFF, MaterialIconKind.Memory, true, PcLightsIntegration, ChkPcLightsEnabled,
            (MaterialIconKind.Memory, "Effects on your RAM", "Every light on its own"),
            (MaterialIconKind.DeveloperBoard, "Motherboard in the room's color", "Many ASRock boards, older ASUS Aura boards"),
            (MaterialIconKind.Waveform, "Moves with the music", "VU Fill climbs the memory like a meter"),
            (MaterialIconKind.GamepadVariantOutline, "Light on your CPU", "Can hold still in fullscreen games"));
        Add(IntegrationId.SignalRgb, "SignalRGB", 0xB57BFF, MaterialIconKind.PaletteSwatchOutline, true, SignalRgbIntegration, ChkSignalRgbEnabled,
            (MaterialIconKind.Knob, "Turn Up lights", "SignalRGB effects run on your knobs"),
            (MaterialIconKind.GestureTapButton, "Effects on a button", "Pick one, go through a list, or black out"),
            (MaterialIconKind.AccountSwitchOutline, "Follows your profile", "An effect for each Amp Up profile"));
        Add(IntegrationId.HomeAssistant, "Home Assistant", 0x18BCF2, MaterialIconKind.HomeAssistant, false, HomeAssistantIntegration, ChkHaEnabled,
            (MaterialIconKind.Knob, "Devices on a knob", "Dim lights and set other levels"),
            (MaterialIconKind.GestureTapButton, "Switches and scenes", "Toggle devices or run a scene with a button"),
            (MaterialIconKind.PaletteOutline, "Light colors", "Set a color or white tone with a button"),
            (MaterialIconKind.SofaOutline, "Room effects", "Add lights in Room, under Devices"));
        Add(IntegrationId.Obs, "OBS Studio", 0x9AA7BD, MaterialIconKind.Video, false, ObsIntegration, ChkObsEnabled,
            (MaterialIconKind.Knob, "Source volume", "Any OBS audio source on a knob"),
            (MaterialIconKind.Video, "Record and stream", "Start, stop, pause and add chapters"),
            (MaterialIconKind.ViewCarouselOutline, "Scenes and sources", "Switch scenes, show or hide sources and filters"),
            (MaterialIconKind.Replay, "Replays", "Save the last moments with one press"));
        Add(IntegrationId.VoiceMeeter, "VoiceMeeter", 0xFF6A5C, MaterialIconKind.TuneVertical, false, VoiceMeeterIntegration, ChkVmEnabled,
            (MaterialIconKind.Knob, "Strips and buses", "Their volume on a knob"),
            (MaterialIconKind.VolumeOff, "Mute", "Any strip or bus with a button"));
        Add(IntegrationId.Discord, "Discord", 0x7280FF, MaterialIconKind.Headset, false, DiscordIntegration, null,
            (MaterialIconKind.MicrophoneOff, "Mute and deafen", "Switch them, or always on or off"),
            (MaterialIconKind.AccountVoice, "Push to talk", "Hold a button to speak"),
            (MaterialIconKind.PhoneHangupOutline, "Leave the call", "With one press"),
            (MaterialIconKind.Waveform, "Voice settings", "Noise suppression, echo cancellation, auto gain"));
        Add(IntegrationId.Spotify, "Spotify", 0x1ED760, MaterialIconKind.Spotify, false, SpotifyIntegration, null,
            (MaterialIconKind.PlayPause, "Playback", "Play, pause and skip"),
            (MaterialIconKind.HeartOutline, "Like and shuffle", "For the song that's playing"),
            (MaterialIconKind.ImageOutline, "Album art", "On an N3 screen key"));

        _layoutIntegration = SideBySide(IntegrationBody, IntegrationSettings, IntegrationFeatures, 3, 2, 760);
        AutoColumns(IntegrationFeatureList, 230, 4);
        AutoColumns(GoveeDeviceList, 200, 4);
        AutoColumns(CorsairDeviceList, 200, 4);
        AutoColumns(LogitechDeviceList, 200, 4);
        AutoColumns(FiioDeviceList, 240, 3);
        AutoColumns(PcLightsDeviceList, 240, 3);
        InitServices();

        BtnIntegrationSetupGuide.Click += OnIntegrationSetupGuide;
        SelectIntegration(_selectedIntegration);
    }

    // ── Tiles ──────────────────────────────────────────────────────────

    private void RefreshIntegrationNav()
    {
        IntegrationNavList.Children.Clear();
        foreach (var group in _integrations.GroupBy(i => i.Lighting))
        {
            var head = UiKit.SectionHeader(group.Key ? "Lighting" : "Apps and services");
            head.Margin = new Thickness(4, IntegrationNavList.Children.Count == 0 ? 0 : 12, 0, 6);
            IntegrationNavList.Children.Add(head);
            foreach (var entry in group) IntegrationNavList.Children.Add(BuildIntegrationTile(entry));
        }
        RefreshIntegrationHeader();
    }

    private Border BuildIntegrationTile(IntegrationEntry entry)
    {
        bool on = entry.Id == _selectedIntegration;
        var icon = BuildIntegrationIcon(entry, 34);
        var name = new TextBlock { Text = entry.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 1, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Shape.FillProperty, StateBrush(entry.State));
        var word = UiKit.MutedText(entry.State switch
        {
            IntegrationState.Connected => "Connected",
            IntegrationState.Waiting => "On",
            IntegrationState.Problem => "Not connected",
            IntegrationState.NotSetUp => "Not set up",
            _ => "Off",
        });
        word.Margin = new Thickness(0);
        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
        status.Children.Add(dot);
        status.Children.Add(word);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        text.Children.Add(name);
        text.Children.Add(status);
        var row = new DockPanel();
        row.Children.Add(icon);
        row.Children.Add(text);

        var tile = new Border { Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(7, 6, 8, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = row };
        void Paint(bool hover)
        {
            if (on) tile.Background = new SolidColorBrush(ThemeManager.WithAlpha(entry.Color, 0x24));
            else tile.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
            if (on || hover) tile.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(entry.Color, 0xCC));
            else tile.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            icon.Effect = on || hover ? new DropShadowEffect { Color = entry.Color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6 } : null;
        }
        Paint(false);
        tile.MouseEnter += (_, _) => Paint(true);
        tile.MouseLeave += (_, _) => Paint(false);
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; SelectIntegration(entry.Id); };
        return tile;
    }

    /// <summary>The app's own icon when it's installed, else a tinted tile in the service's color.</summary>
    private static FrameworkElement BuildIntegrationIcon(IntegrationEntry entry, double size)
    {
        if (entry.Icon == null) return UiKit.IconTile(entry.Color, entry.Kind, size);
        var image = new Image
        {
            Source = entry.Icon, Width = size, Height = size, Stretch = Stretch.Uniform,
            Clip = new RectangleGeometry(new Rect(0, 0, size, size), size * 0.26, size * 0.26),
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return new Border { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Child = image };
    }

    /// <summary>Look up the icons of the installed apps. Services without one keep their tinted tile.</summary>
    private void LoadIntegrationIcons(string? voiceMeeterDir)
    {
        _ = Task.Run(() =>
        {
            var icons = _integrations.Where(i => i.Id != IntegrationId.HomeAssistant) // no desktop app
                .Select(i => (Entry: i, Icon: IntegrationAppIcons.Get(i.Id.ToString().ToLowerInvariant(), voiceMeeterDir))).ToList();
            Dispatcher.BeginInvoke(() =>
            {
                if (icons.All(i => i.Entry.Icon == i.Icon)) return;
                foreach (var (entry, icon) in icons) entry.Icon = icon;
                RefreshIntegrationNav();
            });
        });
    }

    // ── Selected service ───────────────────────────────────────────────

    private void SelectIntegration(IntegrationId id)
    {
        _selectedIntegration = id;
        if (id == IntegrationId.Corsair) RefreshCorsairStatus();
        if (id == IntegrationId.Logitech) RefreshLogitechStatus();
        if (id == IntegrationId.Fiio) RefreshFiioStatus();
        if (id == IntegrationId.PcLights) RefreshPcLightsStatus();
        RefreshIntegrationNav();
        RefreshIntegrationBody();
    }

    /// <summary>
    /// Deep-link entry point: open Settings → Integrations on a service
    /// ("govee", "corsair", "logitech", "fiio", "pclights", "signalrgb", "homeassistant", "obs", "voicemeeter", "discord", "spotify").
    /// Unknown keys just open the tab on the last selected service.
    /// </summary>
    public void ShowIntegration(string key)
    {
        SelectSettingsTab(IntegrationsTabIndex);
        if (Enum.TryParse<IntegrationId>(key, ignoreCase: true, out var id))
            SelectIntegration(id);
    }

    private void RefreshIntegrationHeader()
    {
        var entry = Integration(_selectedIntegration);
        IntegrationDetailTitle.Text = entry.Name;
        IntegrationDetailIconHost.Child = BuildIntegrationIcon(entry, 50);
        IntegrationDetailStatusDot.SetResourceReference(Shape.FillProperty, StateBrush(entry.State));
        IntegrationDetailStatusText.Text = entry.Status;
    }

    /// <summary>Settings of the selected service, when it's on, and what it's good for.</summary>
    private void RefreshIntegrationBody()
    {
        var selected = Integration(_selectedIntegration);
        foreach (var entry in _integrations)
        {
            entry.Section.Visibility = entry == selected ? Visibility.Visible : Visibility.Collapsed;
            if (entry.Switch != null) entry.Switch.Visibility = entry.Section.Visibility;
        }
        // RAM and motherboard also when off: what it needs, and the button to remove the driver
        IntegrationSettings.Visibility = selected.Switch == null || selected.Switch.IsChecked == true || selected.Id == IntegrationId.PcLights ? Visibility.Visible : Visibility.Collapsed;
        _layoutIntegration();

        IntegrationFeatureList.Children.Clear();
        foreach (var (kind, title, description) in selected.Features)
        {
            var name = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var about = UiKit.MutedText(description, 11.5);
            about.Margin = new Thickness(0, 1, 0, 0);
            about.TextWrapping = TextWrapping.Wrap;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0) };
            text.Children.Add(name);
            text.Children.Add(about);
            var row = new DockPanel { Margin = new Thickness(0, 5, 12, 5), VerticalAlignment = VerticalAlignment.Top };
            row.Children.Add(UiKit.IconTile(selected.Color, kind, 32));
            row.Children.Add(text);
            IntegrationFeatureList.Children.Add(row);
        }
    }

    // ── Status ─────────────────────────────────────────────────────────

    private static string StateBrush(IntegrationState state) => state switch
    {
        IntegrationState.Connected => "SuccessGrnBrush",
        IntegrationState.Waiting => "WarnYellowBrush",
        IntegrationState.Problem => "DangerRedBrush",
        _ => "TextDimBrush",
    };

    private void SetStatus(IntegrationId id, IntegrationState state, string status)
    {
        var entry = Integration(id);
        if (entry.State == state && entry.Status == status) return;
        entry.State = state;
        entry.Status = status;
        if (!_loading) RefreshIntegrationNav();
    }

    /// <summary>Result of a test next to its button: green, red, or grey while it runs.</summary>
    private static void SetResult(TextBlock text, bool? ok, string result)
    {
        text.Text = result;
        text.SetResourceReference(TextBlock.ForegroundProperty, ok switch { true => "SuccessGrnBrush", false => "DangerRedBrush", _ => "TextSecBrush" });
    }

    // ── Setup guides ───────────────────────────────────────────────────

    private void OnIntegrationSetupGuide(object sender, RoutedEventArgs e)
    {
        switch (_selectedIntegration)
        {
            case IntegrationId.Govee: OnGoveeSetupGuide(sender, e); break;
            case IntegrationId.Discord: OnDiscordSetupGuide(sender, e); break;
            case IntegrationId.Spotify: OnSpotifySetupGuide(sender, e); break;
            case IntegrationId.HomeAssistant: OnHaSetupGuide(sender, e); break;
            case IntegrationId.Obs: OnObsSetupGuide(sender, e); break;
            case IntegrationId.VoiceMeeter: OnVmSetupGuide(sender, e); break;
            case IntegrationId.Corsair: OnCorsairSetupGuide(sender, e); break;
            case IntegrationId.Logitech: OnLogitechSetupGuide(); break;
            case IntegrationId.Fiio: OnFiioSetupGuide(); break;
            case IntegrationId.PcLights: OnPcLightsSetupGuide(); break;
            case IntegrationId.SignalRgb: OnSignalRgbSetupGuide(sender, e); break;
        }
    }

    // Finish wiring follows Controls/SETUP_GUIDES.md: switch on first so the save has Enabled = true.

    private void OnHaSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.HomeAssistantSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkHaEnabled.IsChecked = true;
        TxtHaUrl.Text = guide.Url;
        TxtHaToken.Password = guide.Token;
        CollectAndSave();
        OnHaTest(this, e);
    }

    private void OnObsSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.ObsSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkObsEnabled.IsChecked = true;
        TxtObsHost.Text = guide.Host;
        TxtObsPort.Text = guide.Port.ToString();
        TxtObsPassword.Password = guide.Password;
        CollectAndSave();
        OnObsTest(this, e);
    }

    private void OnVmSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.VoiceMeeterSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkVmEnabled.IsChecked = true; // the Checked handler saves
    }

    private void OnCorsairSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.CorsairSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkCorsairEnabled.IsChecked = true; // OnCorsairEnabledChanged saves
    }

    private void OnFiioSetupGuide()
    {
        var guide = new AmpUp.Controls.FiioSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkFiioEnabled.IsChecked = true; // OnFiioEnabledChanged saves
    }

    private bool OnPcLightsSetupGuide()
    {
        var guide = new AmpUp.Controls.PcLightsSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return false;
        if (ChkPcLightsEnabled.IsChecked == true) App.PcLights?.Retry();
        else ChkPcLightsEnabled.IsChecked = true; // OnPcLightsEnabledChanged saves
        return true;
    }

    private void OnLogitechSetupGuide()
    {
        var guide = new AmpUp.Controls.LogitechSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkLogitechEnabled.IsChecked = true; // OnLogitechEnabledChanged saves
    }

    private void OnSignalRgbSetupGuide(object sender, RoutedEventArgs e)
    {
        var guide = new AmpUp.Controls.SignalRgbSetupGuide { Owner = Window.GetWindow(this) };
        if (guide.ShowDialog() != true || !guide.WasSuccessful) return;
        ChkSignalRgbEnabled.IsChecked = true; // OnSignalRgbEnabledChanged saves
        OnSignalRgbInstallPlugin(this, e);
    }
}
