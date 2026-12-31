using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AmpUp.Core.Services;
using AmpUp.Services;
using Material.Icons;

namespace AmpUp.Controls;

/// <param name="CoverPath">The saved cover, or empty.</param>
/// <param name="ForKey">Put cover and name on the N3 key.</param>
public sealed record PlaylistPick(SpotifyPlaylist Playlist, string CoverPath, bool ForKey);

/// <summary>Choose a Spotify playlist by its cover. The search field takes a Spotify link too.</summary>
public sealed class PlaylistPickerDialog : DialogFrame
{
    internal static readonly Color Green = Color.FromRgb(0x1D, 0xB9, 0x54);
    private const int Columns = 5, MaxCards = 200;

    /// <summary>Where the playlists come from; tests put their own here. Null when Spotify isn't connected.</summary>
    internal static Func<CancellationToken, Task<List<SpotifyPlaylist>>>? Source = null;

    private readonly CancellationTokenSource _stop = new();
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly DialogField _search = new("Search, or paste a Spotify link", MaterialIconKind.Magnify);
    private readonly TextBlock _status = Text("", 12, "TextSecBrush");
    private readonly string _current;
    private readonly bool _offerKey;
    private bool _forKey;
    private List<SpotifyPlaylist>? _all;
    private SpotifyPlaylist? _first;
    private int _lookUp;
    private bool _picking;
    private PlaylistPick? _result;

    /// <param name="current">The stored value, to mark what is chosen now.</param>
    /// <param name="forKey">Whether cover and name go on the key unless switched off; null when there is no key with a screen.</param>
    public static PlaylistPick? Prompt(Window? owner, string current, bool? forKey)
    {
        var dialog = new PlaylistPickerDialog(current, forKey);
        dialog.SetOwner(owner);
        dialog.ShowDialog();
        return dialog._result;
    }

    internal PlaylistPickerDialog(string current, bool? forKey)
        : base("Choose a playlist", "The key plays it, and pauses it when it's already on", MaterialIconKind.Spotify, 760, 640, Green)
    {
        _current = SpotifyLink.TryParse(current, out _, out var uri) ? uri : "";
        _offerKey = forKey != null;
        _forKey = forKey == true;
        AddHeaderItem(UiKit.HelpTip("Shows your own playlists and the ones you saved. Spotify leaves out the ones it makes for you, like Discover Weekly. For those, or an album or artist: in Spotify choose Share > Copy link and paste it in the search field.\n\nSpotify only lets other apps start music with a Premium account.", "Finding a playlist"));

        var layout = new DockPanel();
        _search.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(_search, Dock.Top);
        layout.Children.Add(_search);
        layout.Children.Add(_body);
        SetBody(layout, scroll: false);
        SetFooterLeft(_offerKey ? BuildKeyTick() : _status);
        AddButton("Cancel", Cancel);

        FirstField = SearchField = _search;
        _search.Changed += () => _ = ShowAsync();
        Loaded += (_, _) => _ = LoadAsync();
        Closed += (_, _) => _stop.Cancel();
    }

    protected override void Accept()
    {
        if (_first != null && _search.Value.Trim().Length > 0) _ = PickAsync(_first);
    }

    private async Task PickAsync(SpotifyPlaylist playlist)
    {
        if (_picking) return;
        _picking = true;
        _body.IsEnabled = false;
        _body.Opacity = 0.5;
        string cover = await SpotifyCovers.SaveAsync(playlist);
        if (IsClosed) return; // cancelled meanwhile
        _result = new PlaylistPick(playlist, cover, _offerKey && _forKey);
        Close();
    }

    // ── Loading ───────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        var source = Source ?? (App.Spotify is { IsConnected: true } spotify ? spotify.GetPlaylistsAsync : null);
        if (source == null)
        {
            _all = new();
            bool waiting = App.Spotify?.IsRestoring == true;
            if (waiting) Message("Spotify is still connecting", "Try again in a moment.", MaterialIconKind.Spotify, "Try again", () => _ = LoadAsync());
            else Message("Spotify isn't connected", "Connect it once in Settings, then your playlists show up here.", MaterialIconKind.Spotify, "Connect Spotify", () =>
            {
                Close();
                (Application.Current.MainWindow as MainWindow)?.OpenIntegration("spotify");
            });
            return;
        }
        Message("Getting your playlists\u2026", "", MaterialIconKind.Spotify);
        try { _all = await source(_stop.Token); }
        catch (OperationCanceledException) when (IsClosed) { return; }
        catch (Exception ex)
        {
            Logger.Log($"Spotify playlists failed: {ex.Message}");
            if (!IsClosed) Message("Couldn't get your playlists", "Spotify didn't answer. A pasted link still works.", MaterialIconKind.CloudOffOutline, "Try again", () => _ = LoadAsync());
            return;
        }
        if (!IsClosed) await ShowAsync();
    }

    private async Task ShowAsync()
    {
        int turn = ++_lookUp;
        string text = _search.Value.Trim();
        _first = null;
        if (text.Equals("dj", StringComparison.OrdinalIgnoreCase) || SpotifyLink.Same(text, SpotifyLink.Dj))
        {
            Message("DJ only starts in Spotify itself", "Spotify doesn't let other apps start it.", MaterialIconKind.Spotify);
            return;
        }
        if (SpotifyLink.TryParse(text, out _, out var uri))
        {
            Message("Looking it up\u2026", "", MaterialIconKind.LinkVariant);
            var found = _all?.FirstOrDefault(p => p.Uri == uri) ?? await SpotifyIntegration.LookUpAsync(uri, _stop.Token);
            if (turn != _lookUp || IsClosed) return;
            // No name for private playlists and some that Spotify makes for one person, but they do play
            ShowCards(new() { found ?? new SpotifyPlaylist(SpotifyLink.NameOf(uri), uri, "", null, "") }, found != null ? "From your link" : "Spotify doesn't tell the name of this one, but it can still play");
            return;
        }
        if (_all == null) return; // still loading, or the message about it is up
        if (text.Length == 0)
        {
            ShowCards(_all.Where(p => p.Uri != SpotifyLink.LikedSongs).Prepend(new SpotifyPlaylist("Liked Songs", SpotifyLink.LikedSongs, "", null, "")).ToList(), null);
            return;
        }
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = _all.Prepend(new SpotifyPlaylist("Liked Songs", SpotifyLink.LikedSongs, "", null, ""))
            .Where(p => words.All(w => p.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || p.Owner.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(p => p.Name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (hits.Count == 0) Message("No playlist with that name", "Spotify leaves out the ones it makes for you, like Discover Weekly. For those, paste the link: Share > Copy link.", MaterialIconKind.Magnify);
        else ShowCards(hits, null);
    }

    // ── Cards ─────────────────────────────────────────────────────

    private void ShowCards(List<SpotifyPlaylist> playlists, string? title)
    {
        bool searching = _search.Value.Trim().Length > 0;
        _first = playlists[0];
        var grid = new UniformGrid { Columns = Columns, VerticalAlignment = VerticalAlignment.Top };
        foreach (var playlist in playlists.Take(MaxCards)) grid.Children.Add(Card(playlist, searching && playlist == _first));
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        if (title != null) panel.Children.Add(Section(title, 0));
        panel.Children.Add(grid);
        if (playlists.Count > MaxCards) panel.Children.Add(Text($"{playlists.Count - MaxCards} more. Search to find them.", 12, "TextSecBrush"));
        _body.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _status.Text = title != null ? "" : searching ? $"{playlists.Count} found" : $"{playlists.Count - 1} playlists";
    }

    private FrameworkElement Card(SpotifyPlaylist playlist, bool enterPicks)
    {
        const double size = 114;
        bool on = playlist.Uri == _current;
        var cover = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), Child = Clipped(SpotifyCovers.Drawn(playlist.Uri, size), size) };
        _ = FillAsync();
        async Task FillAsync()
        {
            if (await SpotifyCovers.LoadAsync(playlist.CoverUrl, _stop.Token) is not { } image || IsClosed) return;
            cover.Child = null;
            cover.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }

        var play = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = new SolidColorBrush(Green), Margin = new Thickness(0, 0, 7, 7),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = on ? Visibility.Visible : Visibility.Collapsed,
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.5 },
            Child = new Material.Icons.WPF.MaterialIcon { Kind = MaterialIconKind.Check, Width = 20, Height = 20, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var picture = new Grid { Width = size, Height = size };
        picture.Children.Add(cover);
        picture.Children.Add(play);

        var name = Text(playlist.Name, 12.5, "TextPrimaryBrush", semibold: true);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(1, 7, 1, 0);
        if (on) name.Foreground = new SolidColorBrush(Green);
        var about = Text(Describe(playlist), 11, "TextDimBrush");
        about.TextWrapping = TextWrapping.NoWrap;
        about.TextTrimming = TextTrimming.CharacterEllipsis;
        about.Margin = new Thickness(1, 1, 1, 0);

        var stack = new StackPanel { Width = size };
        stack.Children.Add(picture);
        stack.Children.Add(name);
        stack.Children.Add(about);
        var card = new Border
        {
            Margin = new Thickness(3), Padding = new Thickness(8), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = stack,
            ToolTip = playlist.Owner.Length > 0 ? $"{playlist.Name}\nby {playlist.Owner}" : playlist.Name,
        };
        ToolTipService.SetInitialShowDelay(card, 700);
        void Paint(bool hover)
        {
            if (on) card.Background = new SolidColorBrush(ThemeManager.WithAlpha(Green, 0x24));
            else card.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            if (on || hover || enterPicks) card.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(Green, on || hover ? (byte)0xCC : (byte)0x66));
            else card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
        Paint(false);
        card.MouseEnter += (_, _) => Paint(true);
        card.MouseLeave += (_, _) => Paint(false);
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _ = PickAsync(playlist);
        };
        return card;
    }

    private static FrameworkElement Clipped(FrameworkElement child, double size)
    {
        child.Clip = new RectangleGeometry(new Rect(0, 0, size, size), 8, 8);
        return child;
    }

    private static string Describe(SpotifyPlaylist p) => p.Uri == SpotifyLink.LikedSongs ? "Songs you liked"
        : p.Songs is { } songs ? songs == 1 ? "1 song" : $"{songs:N0} songs"
        : p.Owner.Length > 0 ? $"by {p.Owner}"
        : p.Uri.StartsWith("spotify:album:", StringComparison.Ordinal) ? "Album" : p.Uri.StartsWith("spotify:artist:", StringComparison.Ordinal) ? "Artist" : "Playlist";

    private void Message(string title, string text, MaterialIconKind icon, string? button = null, Action? onClick = null)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        var tile = UiKit.IconTile(Green, icon, 48);
        tile.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(tile);
        var head = Text(title, 15, "TextPrimaryBrush", semibold: true);
        head.TextAlignment = TextAlignment.Center;
        head.Margin = new Thickness(0, 14, 0, 0);
        stack.Children.Add(head);
        if (text.Length > 0)
        {
            var more = Text(text, 12.5, "TextSecBrush");
            more.TextAlignment = TextAlignment.Center;
            more.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(more);
        }
        if (button != null)
            stack.Children.Add(new DialogButton(button, onClick!, look: DialogButton.Look.Main) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) });
        _status.Text = "";
        _body.Content = stack;
    }

    // ── "Use the playlist's cover on the key" ───────────────────────────

    private FrameworkElement BuildKeyTick()
    {
        var tick = new CheckBox { Content = "Use the playlist's cover on the key", IsChecked = _forKey, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        tick.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        tick.Checked += (_, _) => _forKey = true;
        tick.Unchecked += (_, _) => _forKey = false;
        return tick;
    }
}
