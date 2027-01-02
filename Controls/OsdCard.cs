using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>
/// The pop-up for a volume, profile or device change. <see cref="OsdOverlay"/> puts it on the screen and
/// the On-Screen Display page shows the same one on its drawing, so the two can't look different.
/// </summary>
public sealed class OsdCard : Grid
{
    public const double SmallWidth = 340, WideWidth = 708;

    private readonly System.Windows.Controls.Border _glow = new() { CornerRadius = new CornerRadius(18), Margin = new Thickness(-4), IsHitTestVisible = false };
    private readonly System.Windows.Controls.Border _panel = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(14, 13, 16, 13) };
    private readonly ContentControl _icon = new() { VerticalAlignment = VerticalAlignment.Center, Focusable = false };
    private readonly TextBlock _title = new() { FontSize = 15.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _kind = new() { FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _value = new() { FontSize = 21, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Grid _bar = new() { Height = 6, Margin = new Thickness(0, 11, 0, 1) };
    private readonly System.Windows.Controls.Border _barFill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly DropShadowEffect _barGlow = new() { BlurRadius = 12, Opacity = 0.35, ShadowDepth = 0 };
    private readonly System.Windows.Controls.Border _barTrack = new() { CornerRadius = new CornerRadius(3) };
    private readonly Grid _bindings = new() { Margin = new Thickness(0, 11, 0, 1), Visibility = Visibility.Collapsed };
    private readonly MaterialIcon _arrowIcon = new() { Width = 18, Height = 18 };
    private readonly System.Windows.Controls.Border _arrow;
    private readonly StackPanel _head = new() { Background = Brushes.Transparent }; // the whole top is the button, not just the arrow
    private readonly StackPanel _body = new();
    private FrameworkElement? _more;
    private bool _canOpen, _openUp = true;

    public OsdCard()
    {
        Width = SmallWidth;
        _panel.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BgDarkBrush");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _kind.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        _value.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        _barFill.Effect = _barGlow;

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        text.Children.Add(_title);
        text.Children.Add(_kind);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(_icon);
        SetColumn(text, 1);
        row.Children.Add(text);
        SetColumn(_value, 2);
        row.Children.Add(_value);
        _arrow = new System.Windows.Controls.Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(8, 0, -4, 0), VerticalAlignment = VerticalAlignment.Center, Child = _arrowIcon };
        _arrow.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "InputBgBrush");
        _arrowIcon.SetResourceReference(MaterialIcon.ForegroundProperty, "TextSecBrush");
        SetColumn(_arrow, 3);
        row.Children.Add(_arrow);
        _head.MouseEnter += (_, _) => PaintArrow(true);
        _head.MouseLeave += (_, _) => PaintArrow(false);
        _head.MouseLeftButtonUp += (_, e) =>
        {
            if (!_canOpen || OpenClicked == null) return;
            e.Handled = true;
            OpenClicked();
        };

        _bar.Children.Add(_barTrack);
        _bar.Children.Add(_barFill);
        _head.Children.Add(row);
        _head.Children.Add(_bar);
        _body.Children.Add(_head);
        _body.Children.Add(_bindings);
        _panel.Child = _body;
        Children.Add(_glow);
        Children.Add(_panel);
        PaintAccent();
    }

    /// <summary>Repaint after the app's accent color changed.</summary>
    public void PaintAccent()
    {
        var a = ThemeManager.Accent;
        _panel.BorderBrush = new LinearGradientBrush(new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x88), 0), new(ThemeManager.WithAlpha(a, 0x3A), 0.5), new(ThemeManager.WithAlpha(a, 0x66), 1),
        }, new Point(0, 0), new Point(1, 1));
        _glow.Background = new RadialGradientBrush(new GradientStopCollection
        {
            new(ThemeManager.WithAlpha(a, 0x30), 0.3), new(ThemeManager.WithAlpha(a, 0), 1),
        }) { RadiusX = 0.6, RadiusY = 0.8 };
        _barTrack.Background = new SolidColorBrush(ThemeManager.WithAlpha(a, 0x22));
        _barFill.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(ThemeManager.AccentDim, 0), new(a, 0.7), new(ThemeManager.AccentGlow, 1),
        }, new Point(0, 0), new Point(1, 0));
        _barGlow.Color = a;
    }

    // ── The part that opens ───────────────────────────────────────────

    /// <summary>A click on the volume card, to open or close the app volumes. Without it the arrow is only a picture.</summary>
    public Action? OpenClicked { get; set; }

    /// <summary>Which way the card grows; the arrow points there.</summary>
    public bool OpenUp
    {
        get => _openUp;
        set { _openUp = value; PaintArrow(false); }
    }

    /// <summary>Adds <paramref name="content"/> on the side the card grows to, or takes it away with null.</summary>
    public void ShowMore(FrameworkElement? content)
    {
        if (_more != null) _body.Children.Remove(_more);
        _more = content;
        if (content != null)
        {
            content.Margin = _openUp ? new Thickness(-6, -5, -8, 11) : new Thickness(-6, 12, -8, -5);
            if (_openUp) _body.Children.Insert(0, content);
            else _body.Children.Add(content);
        }
        PaintArrow(_head.IsMouseOver);
    }

    private void PaintArrow(bool hover)
    {
        _arrowIcon.Kind = _openUp == (_more == null) ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown;
        bool usable = _canOpen && OpenClicked != null;
        _head.Cursor = usable ? System.Windows.Input.Cursors.Hand : null;
        _head.ToolTip = !usable ? null : _more == null ? "Show every app's volume" : "Close";
        _arrowIcon.SetResourceReference(MaterialIcon.ForegroundProperty, usable && hover ? "AccentBrush" : "TextSecBrush");
    }

    private void Fill(string kind, string title, string symbol, Color color)
    {
        _kind.Text = kind;
        _title.Text = title;
        _icon.Content = UiKit.IconTile(color, Enum.TryParse<MaterialIconKind>(symbol, out var k) ? k : MaterialIconKind.VolumeHigh, 40);
        _value.Visibility = _bar.Visibility = _bindings.Visibility = _arrow.Visibility = Visibility.Collapsed;
        _canOpen = false;
        PaintArrow(false);
        Width = SmallWidth;
    }

    /// <summary>A new level; the bar slides to it.</summary>
    public void ShowVolume(string label, int percent, string symbolName)
    {
        Fill(symbolName is "Speedometer" or "WeatherSunny" ? "Room lights" : "Volume", label, symbolName, ThemeManager.Accent);
        _value.Text = $"{percent}%";
        _value.Visibility = _bar.Visibility = _arrow.Visibility = Visibility.Visible;
        _canOpen = true;
        PaintArrow(_head.IsMouseOver);

        // The bar's width is known after layout
        Dispatcher.InvokeAsync(() =>
        {
            double full = _bar.ActualWidth > 0 ? _bar.ActualWidth : SmallWidth - 32;
            _barFill.BeginAnimation(WidthProperty, new DoubleAnimation(full * Math.Clamp(percent / 100.0, 0, 1), TimeSpan.FromMilliseconds(150))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _barGlow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.8, 0.35, TimeSpan.FromMilliseconds(600))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The new profile. With <paramref name="config"/>, also what its knobs and buttons do.</summary>
    public void ShowProfile(string name, ProfileIconConfig icon, AppConfig? config)
    {
        Fill("Profile", name, icon.Symbol, HaloWheel.ParseColor(icon.Color) ?? ThemeManager.Accent);
        if (config == null) return;
        Width = WideWidth;
        BuildBindings(config);
        _bindings.Visibility = Visibility.Visible;
    }

    public void ShowDevice(string name, bool isOutput) =>
        Fill(isOutput ? "Output device" : "Input device", name, isOutput ? "VolumeHigh" : "Microphone", ThemeManager.Accent);

    public void ShowNotice(string kind, string title, string symbolName, string colorHex) =>
        Fill(SentenceCase(kind), title, symbolName, HaloWheel.ParseColor(colorHex) ?? ThemeManager.Accent);

    public void ShowRoomEffect(string detail, string name, LightEffect effect)
    {
        Fill(detail, name, "PaletteOutline", ThemeManager.Accent);
        _icon.Content = new MiniLights(MiniLights.Scene.Room, effect);
    }

    /// <summary>"ADDED TO LIKED SONGS" reads as "Added to liked songs", like the rest of the app.</summary>
    private static string SentenceCase(string text) =>
        text.Length > 1 && text == text.ToUpperInvariant() ? text[0] + text[1..].ToLowerInvariant() : text;

    // ── What a profile's knobs and buttons do ─────────────────────────

    /// <summary>One column per knob, like on the Turn Up: the knob on top, its button below.</summary>
    private void BuildBindings(AppConfig config)
    {
        _bindings.Children.Clear();
        _bindings.ColumnDefinitions.Clear();
        for (int i = 0; i < 5; i++)
        {
            _bindings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var knob = config.Knobs.FirstOrDefault(k => k.Idx == i);
            var button = config.Buttons.FirstOrDefault(b => b.Idx == i);
            var light = config.Lights.FirstOrDefault(l => l.Idx == i);
            string target = knob?.Target ?? "none";

            string label = knob != null && !string.IsNullOrEmpty(knob.Label) ? knob.Label
                : target == "apps" && knob!.Apps.Count > 0 ? knob.Apps.Count == 1 ? knob.Apps[0] : "App group"
                : FormatTarget(target);
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.Children.Add(UiKit.IconTile(GetTargetColor(target), OsdOverlay.GetTargetIcon(target) ?? MaterialIconKind.Minus, 26));
            var name = new TextBlock
            {
                Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 31,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, label == None ? "TextDimBrush" : "TextPrimaryBrush");
            SetColumn(name, 1);
            head.Children.Add(name);
            head.MinHeight = 32;

            var actions = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            void Add(string gesture, string? action, Color color)
            {
                if (button != null && !string.IsNullOrEmpty(action) && action != "none")
                    actions.Children.Add(BuildGestureRow(gesture, FormatActionWithContext(action, button), color));
            }
            Add("Tap", button?.Action, Color.FromRgb(0x66, 0xBB, 0x6A));
            Add("Double", button?.DoublePressAction, Color.FromRgb(0xFF, 0xD5, 0x4F));
            Add("Hold", button?.HoldAction, Color.FromRgb(0xFF, 0x8A, 0x3D));
            if (actions.Children.Count == 0)
            {
                var none = UiKit.MutedText("No button action", 10.5);
                none.Margin = new Thickness(0, 1, 0, 1);
                actions.Children.Add(none);
            }

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(actions);
            var card = new System.Windows.Controls.Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 7),
                Margin = new Thickness(i > 0 ? 3 : 0, 0, i < 4 ? 3 : 0, 0), Child = stack,
            };
            card.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "CardBgBrush");
            // The edge has the color of the knob's lights
            if (light != null && (light.R > 10 || light.G > 10 || light.B > 10))
                card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x77, (byte)Math.Clamp(light.R, 0, 255), (byte)Math.Clamp(light.G, 0, 255), (byte)Math.Clamp(light.B, 0, 255)));
            else card.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "CardBorderBrush");
            SetColumn(card, i);
            _bindings.Children.Add(card);
        }
    }

    private const string None = "\u2014";

    private static UIElement BuildGestureRow(string gesture, string action, Color color)
    {
        var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(39) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = gesture, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center });
        var label = new TextBlock { Text = action, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    private static string FormatTarget(string target) => target switch
    {
        "master" => "Master volume",
        "mic" => "Microphone",
        "system" => "System sounds",
        "discord" => "Discord",
        "discord_input_volume" => "Discord input volume",
        "discord_output_volume" => "Discord output volume",
        "spotify" => "Spotify",
        "chrome" => "Chrome",
        "any" => "Auto (next playing app)",
        "active_window" => "Focused app",
        "none" or "" => "—",
        "ha_light" => "Home Assistant light",
        "ha_media" => "Home Assistant speaker",
        _ when target.StartsWith("govee:") => "Govee",
        _ when AmpUp.Services.RoomKnobs.Find(target) is { } room => room.Name,
        _ when AmpUp.Services.FanKnobs.Find(target) is { } fans => fans.Name,
        _ => char.ToUpper(target[0]) + target[1..].Replace('_', ' ')
    };

    private static Color GetTargetColor(string target) => target switch
    {
        "master" or "spotify" => Color.FromRgb(0x66, 0xBB, 0x6A),
        "mic" or "input_device" => Color.FromRgb(0xEF, 0x53, 0x50),
        "output_device" or "monitor" => Color.FromRgb(0xAB, 0x47, 0xBC),
        "discord" or "discord_input_volume" or "discord_output_volume" => Color.FromRgb(0x58, 0x65, 0xF2),
        "chrome" => Color.FromRgb(0x42, 0x85, 0xF4),
        _ when target.StartsWith("ha_") => Color.FromRgb(0x26, 0xC6, 0xDA),
        _ when target.StartsWith("govee") => Color.FromRgb(0xFF, 0x6F, 0x00),
        "system" or "any" or "active_window" => Color.FromRgb(0x42, 0xA5, 0xF5),
        "led_brightness" => Color.FromRgb(0xFF, 0xD5, 0x4F),
        _ when AmpUp.Services.RoomKnobs.Find(target) is { } room => room.Color,
        _ when AmpUp.Services.FanKnobs.Find(target) is { } fans => fans.Color,
        _ => ThemeManager.Accent
    };

    private static string FormatAction(string action) => action switch
    {
        "mute_toggle" => "Mute toggle",
        "play_pause" or "media_play_pause" => "Play / pause",
        "next_track" or "media_next" => "Next track",
        "prev_track" or "media_prev" => "Prev track",
        "volume_up" => "Volume up",
        "volume_down" => "Volume down",
        "switch_profile" => "Switch profile",
        "cycle_device" or "cycle_output" => "Cycle device",
        "cycle_input" => "Cycle input",
        "none" or "" => "—",
        "mute_master" => "Mute speakers",
        "mute_mic" => "Mute mic",
        "mute_program" => "Mute program",
        "mute_active_window" => "Mute active window",
        "mute_app_group" => "Mute app group",
        "mute_device" => "Mute device",
        "mute_input_device" => "Mute input device",
        "spotify_playlist" => "Playlist",
        "launch_exe" => "Launch app",
        "close_program" => "Close program",
        "select_output" => "Select output",
        "select_input" => "Select input",
        "macro" => "Keystroke",
        "macro_hold" => "Hold key",
        "cycle_brightness" => "Cycle brightness",
        "power_sleep" => "Sleep",
        "power_lock" => "Lock",
        "power_off" => "Shut down",
        "power_restart" => "Restart",
        "power_logoff" => "Log off",
        "power_hibernate" => "Hibernate",
        _ => action.Length == 0 ? "" : char.ToUpper(action[0]) + action[1..].Replace('_', ' ')
    };

    /// <summary>The app, profile or keys an action uses, which says more than its name in a small space.</summary>
    private static string FormatActionWithContext(string action, ButtonConfig btn)
    {
        // For actions with context, show just the context name (shorter for OSD)
        var context = action switch
        {
            "launch_exe" when !string.IsNullOrEmpty(btn.Path)
                => "Launch " + System.IO.Path.GetFileNameWithoutExtension(btn.Path),
            "close_program" when !string.IsNullOrEmpty(btn.Path)
                => "Close " + System.IO.Path.GetFileNameWithoutExtension(btn.Path),
            "mute_program" when !string.IsNullOrEmpty(btn.Path)
                => "Mute " + System.IO.Path.GetFileNameWithoutExtension(btn.Path),
            "spotify_playlist" when AmpUp.Core.Services.SpotifyLink.NameOf(btn.Path) is { Length: > 0 } playlist
                => playlist,
            "switch_profile" when !string.IsNullOrEmpty(btn.ProfileName)
                => btn.ProfileName,
            "switch_profile" when !string.IsNullOrEmpty(btn.Path)
                => btn.Path,
            "macro" or "macro_hold" when !string.IsNullOrEmpty(btn.MacroKeys)
                => btn.MacroKeys,
            _ => null
        };

        return context ?? FormatAction(action);
    }
}
