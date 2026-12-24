using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Controls;

/// <summary>What the tray mixer (left click) and the tray menu (right click) share.</summary>
internal static class TrayKit
{
    /// <summary>Logo, "Amp Up" and whether a device is connected.</summary>
    public static StackPanel Brand(bool connected, string? device)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        try
        {
            var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/AmpUp;component/Assets/icon/ampup-48.png")), Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0) };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            row.Children.Add(logo);
        }
        catch { }
        row.Children.Add(Text("Amp Up", 13, "TextPrimaryBrush", FontWeights.SemiBold));
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(10, 1, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Border.BackgroundProperty, connected ? "SuccessGrnBrush" : "TextDimBrush");
        row.Children.Add(dot);
        row.Children.Add(Text(connected ? "Connected" : "No device", 11, "TextSecBrush"));
        row.ToolTip = connected ? device == null ? "Connected" : $"Connected: {device}" : "No Turn Up or N3 found";
        return row;
    }

    public static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    /// <summary>The name people know an app by: "chrome" is Google Chrome. Names Windows gives are kept.</summary>
    public static string NameOf(string app) => app.Any(char.IsUpper) && app.Contains(' ') ? app : AppPathPicker.NameFor(app);

    public static FrameworkElement AppTile(string app, ImageSource? icon, double size)
        => GridPicker.BuildTile(MaterialIconKind.Application, null, icon, ColorOf(app), size);

    /// <summary>A colour that fits the app's own icon. Any other app gets the accent.</summary>
    public static Color ColorOf(string app)
    {
        bool Is(string part) => app.Contains(part, StringComparison.OrdinalIgnoreCase);
        return Is("spotify") ? Color.FromRgb(0x1D, 0xB9, 0x54)
            : Is("discord") ? Color.FromRgb(0x58, 0x65, 0xF2)
            : Is("chrome") ? Color.FromRgb(0xFF, 0xA0, 0x00)
            : Is("firefox") ? Color.FromRgb(0xFF, 0x67, 0x11)
            : Is("vlc") ? Color.FromRgb(0xFF, 0x87, 0x00)
            : Is("steam") ? Color.FromRgb(0x4C, 0x6B, 0x9A)
            : Is("foobar") ? Color.FromRgb(0x00, 0x9A, 0xFF)
            : Is("edge") ? Color.FromRgb(0x00, 0x78, 0xD4)
            : Is("teams") ? Color.FromRgb(0x46, 0x4E, 0xB8)
            : Is("zoom") ? Color.FromRgb(0x22, 0x8B, 0xFF)
            : ThemeManager.Accent;
    }

    private static KnobConfig? KnobAt(AppConfig config, int index) => config.Knobs.FirstOrDefault(k => k.Idx == index);

    private static bool Controls(KnobConfig? knob, string app) => knob?.Target?.Equals(app, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Five small buttons, one per knob. The knob that controls the app is lit; clicking it takes the app off.</summary>
    public static StackPanel KnobButtons(AppConfig config, string app, Action<int, bool> onPick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            var knob = KnobAt(config, i);
            bool current = Controls(knob, app);
            string taken = current || string.IsNullOrWhiteSpace(knob?.Label) || knob.Label == $"Knob {i + 1}" ? "" : $" (now {NameOf(knob.Label)})";
            var number = Text($"{i + 1}", 11.5, "TextSecBrush", FontWeights.SemiBold);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var button = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0),
                Cursor = Cursors.Hand, Child = number, Tag = index,
                ToolTip = current ? $"Take {NameOf(app)} off knob {i + 1}" : $"Control {NameOf(app)} with knob {i + 1}{taken}",
            };
            void Paint(bool hot)
            {
                if (current || hot)
                {
                    button.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, current ? (byte)0x33 : (byte)0x18));
                    button.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, current ? (byte)0xFF : (byte)0x99));
                    number.Foreground = new SolidColorBrush(ThemeManager.Accent);
                    return;
                }
                button.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
                button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
                number.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
            }
            Paint(false);
            button.MouseEnter += (_, _) => Paint(true);
            button.MouseLeave += (_, _) => Paint(false);
            button.MouseLeftButtonUp += (_, e) => { e.Handled = true; onPick(index, current); };
            row.Children.Add(button);
        }
        return row;
    }

    /// <summary>Put an app on a knob, or take it off the knob it is on. False when there is no such knob.</summary>
    public static bool Assign(AppConfig config, string app, int index, bool takeOff)
    {
        var knob = KnobAt(config, index);
        if (knob == null) return false;
        knob.Target = takeOff ? "none" : app;
        knob.Label = takeOff ? $"Knob {index + 1}" : app;
        // Nothing left of what the knob did before
        knob.Apps = new List<string>();
        knob.AppGroup = "";
        knob.DeviceId = "";
        return true;
    }

    /// <summary>[icon] app name [1 2 3 4 5]</summary>
    public static Border AssignRow(AppConfig config, string app, Action<int, bool> onPick)
    {
        var buttons = KnobButtons(config, app, onPick);
        buttons.Margin = new Thickness(10, 0, 0, 0);
        return FlyoutKit.Row(AppTile(app, AmpUp.Views.MixerView.GetAppIcon(app), 28), NameOf(app), null, false, null, buttons);
    }

    /// <summary>A small button with an icon and a word.</summary>
    public static Border TextButton(MaterialIconKind icon, string text, string tooltip, Action onClick, bool active = false)
    {
        var glyph = new MaterialIcon { Kind = icon, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        var label = Text(text, 11.5, "TextPrimaryBrush", FontWeights.SemiBold);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, label } };
        var button = new Border { Child = content, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 9, 4), Cursor = Cursors.Hand, ToolTip = tooltip, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(MaterialIcon.ForegroundProperty, "AccentBrush");
        void Paint(bool hot)
        {
            if (hot || active)
            {
                button.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, active ? (byte)0x2A : (byte)0x14));
                button.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Accent, 0x99));
                return;
            }
            button.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            button.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        }
        Paint(false);
        button.MouseEnter += (_, _) => Paint(true);
        button.MouseLeave += (_, _) => Paint(false);
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return button;
    }
}
