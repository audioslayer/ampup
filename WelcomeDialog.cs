using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AmpUp.Controls;
using Material.Icons;

namespace AmpUp;

/// <summary>First-run welcome: the six steps from plugging in to a working setup. Shown until setup is completed.</summary>
public class WelcomeDialog : DialogFrame
{
    public WelcomeDialog(Action onOpenSettings, Action? onImport = null)
        : base("Welcome to Amp Up", "Six steps from plugging in to your own setup", MaterialIconKind.HandWave, 700)
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetIcon(new BitmapImage(new Uri("pack://application:,,,/AmpUp;component/Assets/icon/ampup-64.png")));

        // Both leave the welcome behind: what they open is the next thing to do
        void Leave(Action open)
        {
            open();
            Close();
        }
        var cards = new[]
        {
            Step(1, MaterialIconKind.UsbPort, "Connect your hardware", "Plug in the USB cable. Windows installs the driver by itself.", Color.FromRgb(0x00, 0xE6, 0x76)),
            Step(2, MaterialIconKind.Magnify, "Find your device", "Open Settings and click Auto-Detect.", Color.FromRgb(0x00, 0xB0, 0xFF),
                new DialogButton("Open Settings", () => Leave(onOpenSettings), MaterialIconKind.CogOutline)),
            Step(3, MaterialIconKind.Import, "Import from Turn Up", "Used the Turn Up app before? Bring your knobs, buttons and lights along.", Color.FromRgb(0xFF, 0xB8, 0x00),
                onImport == null ? null : new DialogButton("Import", () => Leave(onImport), MaterialIconKind.Import)),
            Step(4, MaterialIconKind.TuneVertical, "Pick what your knobs do", "In Mixer, give each knob a volume: speakers, Spotify, Discord, anything.", Color.FromRgb(0xE0, 0x40, 0xFF)),
            Step(5, MaterialIconKind.GestureTapButton, "Set up your buttons", "In Buttons, add shortcuts, mutes, profile switches and more.", Color.FromRgb(0xFF, 0x6B, 0x6B)),
            Step(6, MaterialIconKind.LightbulbOutline, "Set up your lights", "In Lights, choose an effect and colors for each knob.", Color.FromRgb(0x26, 0xC6, 0xDA)),
        };
        var grid = new Grid { Margin = new Thickness(-4) };
        for (int i = 0; i < 2; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < cards.Length; i++)
        {
            if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(cards[i], i / 2);
            Grid.SetColumn(cards[i], i % 2);
            grid.Children.Add(cards[i]);
        }
        var body = new Border { Child = grid };
        SetBody(body);
        AddButton("Get started", Accept, MaterialIconKind.Check, DialogButton.Look.Main);
    }

    protected override void Accept() => Close();

    private static Border Step(int number, MaterialIconKind icon, string title, string text, Color color, DialogButton? button = null)
    {
        var tile = UiKit.IconTile(color, icon, 34);
        tile.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(tile, Dock.Left);
        var texts = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        texts.Children.Add(Text($"{number}. {title}", 13, "TextPrimaryBrush", semibold: true));
        var detail = Text(text, 12, "TextSecBrush");
        detail.Margin = new Thickness(0, 3, 0, 0);
        texts.Children.Add(detail);
        if (button != null)
        {
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 10, 0, 0);
            texts.Children.Add(button);
        }
        var row = new DockPanel();
        row.Children.Add(tile);
        row.Children.Add(texts);
        var card = new Border { Child = row, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(4) };
        card.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        return card;
    }
}
