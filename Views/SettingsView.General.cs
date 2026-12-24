using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using AmpUp.Controls;
using AmpUp.Services;
using Material.Icons;
using Material.Icons.WPF;

namespace AmpUp.Views;

using CardTheme = (string Name, string BgBase, string BgDark, string CardBg, string CardBorder, string InputBg, string InputBorder);

// General tab: accent color and theme with a live preview, startup, updates, community.
public partial class SettingsView
{
    private static readonly (string Name, string Hex)[] AccentPresets =
    {
        ("Green",      "#00E676"),
        ("Cyan",       "#00B4D8"),
        ("Blue",       "#448AFF"),
        ("Purple",     "#B388FF"),
        ("Pink",       "#FF4081"),
        ("Red",        "#FF5252"),
        ("Orange",     "#FF6E40"),
        ("Gold",       "#FFD740"),
        ("Mint",       "#69F0AE"),
        ("White",      "#E0E0E0"),
        ("Lime",       "#C6FF00"),
        ("Teal",       "#1DE9B6"),
        ("Sky",        "#40C4FF"),
        ("Indigo",     "#536DFE"),
        ("Lavender",   "#CE93D8"),
        ("Coral",      "#FF8A80"),
        ("Peach",      "#FFAB91"),
        ("Amber",      "#FFCA28"),
        ("Aqua",       "#84FFFF"),
        ("Rose",       "#F48FB1"),
    };

    // Small pictures of Amp Up are drawn at this size, then scaled
    private const double LookWidth = 240, LookHeight = 144;

    private readonly Viewbox _lookPreview = new() { Width = 300, Height = 180 };
    private readonly TextBlock _lookName = new() { FontSize = 12, Margin = new Thickness(2, 8, 0, 0) };
    private string? _themesDrawnFor;

    private void InitGeneralPage()
    {
        SideBySide(GeneralPage, AppearanceCard, GeneralSide, 3, 2, 900);
        AutoColumns(CardThemeSwatches, 118, 11);
        AddHelp(AccentHead, "Used for headers, highlights and selected things. Point at a color or theme to see it in the picture, click to use it.", "Accent color");

        _lookName.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");
        LookPreviewHost.Children.Add(_lookPreview);
        LookPreviewHost.Children.Add(_lookName);
        AppearanceCard.SizeChanged += (_, e) =>
        {
            // Leave the colors enough room for a few rows
            _lookPreview.Width = Math.Clamp(e.NewSize.Width * 0.34, 170, 300);
            _lookPreview.Height = _lookPreview.Width * LookHeight / LookWidth;
        };

        ChkStartWithWindows.Checked += OnValueChanged;
        ChkStartWithWindows.Unchecked += OnValueChanged;
        ChkAutoSuggestLayout.Checked += OnValueChanged;
        ChkAutoSuggestLayout.Unchecked += OnValueChanged;

        TxtVersion.Text = $"Amp Up {UpdateChecker.CurrentVersion}";
        BtnCheckUpdate.Click += OnCheckUpdate;
        WireCommunityTile(DiscordCommunityTile, DiscordCommunityTileShine,
            Color.FromRgb(0x58, 0x65, 0xF2), DiscordRpcIntegration.CommunityInviteUrl);
        WireCommunityTile(CoffeeTile, CoffeeTileShine,
            Color.FromRgb(0xFF, 0xB0, 0x20), "https://www.buymeacoffee.com/audioslayer");
    }

    // ── Accent color ───────────────────────────────────────────────────

    private static bool SameHex(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void BuildAccentSwatches()
    {
        AccentSwatches.Children.Clear();
        string? current = _config?.AccentColor;
        foreach (var (name, hex) in AccentPresets)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            AccentSwatches.Children.Add(BuildSwatch(name, color, new SolidColorBrush(color), SameHex(hex, current), MaterialIconKind.Check, () => SetAccent(hex)));
        }

        // Any other color. Shows the one in use, inside the rainbow.
        bool custom = current != null && !AccentPresets.Any(p => SameHex(p.Hex, current));
        var rainbow = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Red, 0.0), new(Colors.Yellow, 0.17), new(Colors.Lime, 0.33),
            new(Colors.Cyan, 0.5), new(Colors.Blue, 0.67), new(Colors.Magenta, 0.83), new(Colors.Red, 1.0),
        }, new Point(0, 0), new Point(1, 1));
        AccentSwatches.Children.Add(BuildSwatch("Pick your own color", ThemeManager.Accent, rainbow, custom, custom ? MaterialIconKind.Check : MaterialIconKind.Plus, () =>
        {
            var dialog = new ColorPickerDialog(ThemeManager.Accent) { Owner = Window.GetWindow(this) };
            dialog.ShowDialog();
            SetAccent($"#{dialog.SelectedColor.R:X2}{dialog.SelectedColor.G:X2}{dialog.SelectedColor.B:X2}");
        }, alwaysIcon: true));
    }

    private void SetAccent(string hex)
    {
        if (_config == null || _onSave == null) return;
        _config.AccentColor = hex;
        ThemeManager.SetAccentColor(hex); // redraws the swatches, see RepaintAccent
        _onSave(_config);
    }

    private FrameworkElement BuildSwatch(string name, Color color, Brush fill, bool on, MaterialIconKind kind, Action onClick, bool alwaysIcon = false)
    {
        var dot = new Ellipse { Width = 26, Height = 26, Fill = fill };
        var ring = new Ellipse { Width = 36, Height = 36, StrokeThickness = 2, Stroke = on ? new SolidColorBrush(color) : Brushes.Transparent };
        var swatch = new Grid { Width = 38, Height = 38, Margin = new Thickness(0, 0, 3, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = name };
        swatch.Children.Add(ring);
        swatch.Children.Add(dot);
        if (on || alwaysIcon)
            swatch.Children.Add(new MaterialIcon
            {
                Kind = kind, Width = 16, Height = 16, Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x12, 0x1A)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        if (on) dot.Effect = new DropShadowEffect { Color = color, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.7 };
        swatch.MouseEnter += (_, _) =>
        {
            ring.Stroke = new SolidColorBrush(color);
            if (!alwaysIcon) UpdateLookPreview(accent: color, accentName: name);
        };
        swatch.MouseLeave += (_, _) =>
        {
            if (!on) ring.Stroke = Brushes.Transparent;
            UpdateLookPreview();
        };
        swatch.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return swatch;
    }

    // ── Theme ──────────────────────────────────────────────────────────

    private void BuildCardThemeSwatches()
    {
        string current = _config?.CardTheme ?? "Midnight";
        if (_themesDrawnFor == current) return; // they follow the accent color by themselves
        _themesDrawnFor = current;
        CardThemeSwatches.Children.Clear();
        foreach (var theme in ThemeManager.CardThemes)
        {
            bool on = theme.Name == current;
            var name = new TextBlock { Text = theme.Name, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "TextSecBrush");
            var stack = new StackPanel();
            stack.Children.Add(new Viewbox { Child = DrawLook(theme, null), Stretch = Stretch.Uniform });
            stack.Children.Add(name);
            var tile = new Border { Margin = new Thickness(4), Padding = new Thickness(5, 5, 5, 4), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = stack, ToolTip = $"Use {theme.Name}" };
            void Paint(bool hover)
            {
                tile.SetResourceReference(Border.BackgroundProperty, on ? "AccentBg30Brush" : "InputBgBrush");
                tile.SetResourceReference(Border.BorderBrushProperty, on || hover ? "AccentBrush" : "CardBorderBrush");
            }
            Paint(false);
            tile.MouseEnter += (_, _) => { Paint(true); UpdateLookPreview(theme); };
            tile.MouseLeave += (_, _) => { Paint(false); UpdateLookPreview(); };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (_config == null || _onSave == null) return;
                _config.CardTheme = theme.Name;
                ThemeManager.SetCardTheme(theme.Name);
                BuildCardThemeSwatches();
                UpdateLookPreview();
                _onSave(_config);
            };
            CardThemeSwatches.Children.Add(tile);
        }
    }

    // ── Preview ────────────────────────────────────────────────────────

    /// <summary>Show the theme and color in use, or the ones pointed at.</summary>
    private void UpdateLookPreview(CardTheme? theme = null, Color? accent = null, string? accentName = null)
    {
        var shown = theme ?? Array.Find(ThemeManager.CardThemes, t => t.Name == ThemeManager.CurrentCardTheme);
        if (shown.Name == null) return;
        accentName ??= AccentPresets.FirstOrDefault(p => SameHex(p.Hex, _config?.AccentColor)).Name ?? "Your own color";
        _lookPreview.Child = DrawLook(shown, accent ?? ThemeManager.Accent);
        _lookName.Text = $"{shown.Name} with {char.ToLowerInvariant(accentName[0])}{accentName[1..]}";
    }

    /// <summary>A small picture of Amp Up in a theme. No accent = follow the one in use.</summary>
    private static Canvas DrawLook(CardTheme theme, Color? accent)
    {
        static Brush Fill(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        Brush page = Fill(theme.BgBase), side = Fill(theme.BgDark), card = Fill(theme.CardBg), input = Fill(theme.InputBg), line = Fill(theme.CardBorder);
        Brush bright = Fill("#C8E8E8E8"), dim = Fill("#508A8A8A"), cap = Fill("#22252B");
        var canvas = new Canvas { Width = LookWidth, Height = LookHeight, Clip = new RectangleGeometry(new Rect(0, 0, LookWidth, LookHeight), 9, 9) };

        T Put<T>(T shape, double x, double y) where T : Shape
        {
            Canvas.SetLeft(shape, x);
            Canvas.SetTop(shape, y);
            canvas.Children.Add(shape);
            return shape;
        }
        Rectangle Box(double x, double y, double w, double h, double r, Brush? fill, Brush? stroke = null)
            => Put(new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill, Stroke = stroke, StrokeThickness = 1 }, x, y);
        void Tint(Shape shape, DependencyProperty part, string brushKey, byte alpha)
        {
            if (accent is { } a) shape.SetValue(part, new SolidColorBrush(ThemeManager.WithAlpha(a, alpha)));
            else shape.SetResourceReference(part, brushKey);
        }

        Box(0, 0, LookWidth, LookHeight, 9, page, line);
        // Sidebar, with the open page marked
        Box(0, 0, 28, LookHeight, 0, side);
        for (int i = 0; i < 5; i++)
            if (i != 1) Box(9, 14 + i * 20, 10, 10, 3, dim);
        Tint(Box(5, 30, 18, 18, 5, null), Shape.FillProperty, "AccentBg30Brush", 0x30);
        Tint(Box(9, 34, 10, 10, 3, null), Shape.FillProperty, "AccentBrush", 0xFF);
        // Title, and a tab
        Box(38, 10, 46, 6, 3, bright);
        Box(178, 10, 20, 5, 2.5, dim);
        Tint(Box(206, 10, 24, 5, 2.5, null), Shape.FillProperty, "AccentBrush", 0xFF);
        // Knobs in a card
        Box(38, 25, 192, 58, 8, card, line);
        for (int i = 0; i < 5; i++)
        {
            double x = 48 + i * 37;
            Tint(Put(new Ellipse { Width = 25, Height = 25, StrokeThickness = 3 }, x, 32), Shape.StrokeProperty, "AccentBrush", 0xFF);
            Put(new Ellipse { Width = 17, Height = 17, Fill = cap }, x + 4, 36);
            Box(x + 11.5, 38, 2, 6, 1, bright);
            Box(x + 2, 66, 21, 4, 2, i == 1 ? bright : dim);
        }
        // Tiles, one of them chosen
        for (int i = 0; i < 6; i++)
        {
            double x = 38 + i % 3 * 65, y = 91 + i / 3 * 25;
            var tile = Box(x, y, 62, 21, 6, input, line);
            var icon = Box(x + 5, y + 5, 11, 11, 3, dim);
            Box(x + 21, y + 6, 26, 4, 2, bright);
            Box(x + 21, y + 13, 18, 3, 1.5, dim);
            if (i != 1) continue;
            Tint(tile, Shape.FillProperty, "AccentBg30Brush", 0x30);
            Tint(tile, Shape.StrokeProperty, "AccentBrush", 0xCC);
            Tint(icon, Shape.FillProperty, "AccentBrush", 0xFF);
        }
        return canvas;
    }

    // ── Community and updates ──────────────────────────────────────────

    /// <summary>
    /// Hover lifts the tile with a brand-colored glow and sweeps a light sheen
    /// across it; click opens the link in the default browser.
    /// </summary>
    private static void WireCommunityTile(System.Windows.Controls.Border tile,
        System.Windows.Shapes.Rectangle shine, Color glow, string url)
    {
        var lift = (TranslateTransform)tile.RenderTransform;
        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = glow, BlurRadius = 0, ShadowDepth = 0, Opacity = 0,
        };
        tile.Effect = shadow;
        var shineMove = (TranslateTransform)((TransformGroup)shine.RenderTransform).Children[1];
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };

        System.Windows.Media.Animation.DoubleAnimation Anim(double to, double ms) =>
            new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };

        tile.MouseEnter += (_, _) =>
        {
            lift.BeginAnimation(TranslateTransform.YProperty, Anim(-4, 220));
            shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, Anim(28, 260));
            shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, Anim(0.55, 260));

            shine.Opacity = 1;
            shineMove.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(-120, tile.ActualWidth + 40, TimeSpan.FromMilliseconds(750))
                { EasingFunction = new System.Windows.Media.Animation.SineEase() });
        };
        tile.MouseLeave += (_, _) =>
        {
            lift.BeginAnimation(TranslateTransform.YProperty, Anim(0, 260));
            shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, Anim(0, 300));
            shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, Anim(0, 300));
        };
        tile.MouseLeftButtonDown += (_, _) => lift.BeginAnimation(TranslateTransform.YProperty, Anim(-1, 90));
        tile.MouseLeftButtonUp += (_, _) =>
        {
            lift.BeginAnimation(TranslateTransform.YProperty, Anim(-4, 160));
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Log($"Could not open {url}: {ex.Message}"); }
        };
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdate.IsEnabled = false;
        BtnCheckUpdate.Content = "Checking...";
        TxtUpdateStatus.Visibility = Visibility.Visible;
        TxtUpdateStatus.Text = "Checking for updates...";
        TxtUpdateStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecBrush");

        try
        {
            var update = await UpdateChecker.CheckForUpdateAsync();
            if (update == null)
            {
                TxtUpdateStatus.Text = "You're on the latest version.";
                TxtUpdateStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessGrnBrush");
            }
            else
            {
                TxtUpdateStatus.Text = $"New version available: {update.Tag}";
                TxtUpdateStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

                if (GlassDialog.Confirm(
                    $"Amp Up {update.Tag} is available. Download it, install it, and restart Amp Up now?",
                    "UPDATE", owner: Window.GetWindow(this)))
                {
                    TxtUpdateStatus.Text = "Downloading update...";
                    await UpdateChecker.DownloadAndInstallAsync(update, progress =>
                    {
                        Dispatcher.Invoke(() => TxtUpdateStatus.Text = $"Downloading... {progress}%");
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"Update check error: {ex.Message}");
            TxtUpdateStatus.Text = $"Update failed: {ex.Message}";
            TxtUpdateStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerRedBrush");
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
            BtnCheckUpdate.Content = "Check for updates";
        }
    }
}
