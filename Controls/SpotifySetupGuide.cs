using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Spotify: create a developer app, add the redirect URI, turn on the Web API, paste the Client ID.
/// The caller saves <see cref="ClientId"/> and opens the login.
/// </summary>
public class SpotifySetupGuide : IntegrationSetupGuide
{
    public string ClientId { get; private set; } = "";

    public const string RedirectUrl = "http://127.0.0.1:5543/callback";
    private const string DashboardUrl = "https://developer.spotify.com/dashboard";

    private readonly DialogField _clientId;

    public SpotifySetupGuide()
        : base("Spotify", "Playback controls and what's playing", MaterialIconKind.Spotify, Color.FromRgb(0x1D, 0xB9, 0x54))
    {
        var s1 = AddStep("Create a Spotify app",
            "Open the Spotify Developer Dashboard and create a new app. Any name and description will do, only you see it.");
        AddLink(s1, "Open Spotify Dashboard", DashboardUrl);
        AddNote(s1, "You need a Spotify account. Free and Premium both work for this step.");

        var s2 = AddStep("Add the redirect URI",
            "In your new app's settings, click Edit and add this exact Redirect URI. Click Add, then Save.");
        AddCopy(s2, "Redirect URI", RedirectUrl);
        AddNote(s2, "It must match exactly, including the port number and /callback, with no slash at the end.");

        var s3 = AddStep("Turn on the Web API",
            "On the same settings screen, under \"Which API/SDKs are you planning to use?\", tick Web API. Amp Up uses it for playback control and to show what's playing.");
        AddNote(s3, "Save again once Web API is ticked.");

        var s4 = AddStep("Paste your Client ID",
            "Copy the Client ID from your app's overview page, below the app name. When you click Finish, Settings opens the Spotify login.");
        _clientId = AddField(s4, "Client ID", "Paste the Client ID");
        AddNote(s4, "Your Client ID is safe to paste here. It isn't a secret.");

        Init();
    }

    protected override Task<bool> TryFinishAsync()
    {
        var id = _clientId.Value.Trim();
        if (id.Length == 0) return Task.FromResult(Reject(_clientId, "Paste the Client ID first."));
        ClientId = id;
        return Task.FromResult(true);
    }
}
