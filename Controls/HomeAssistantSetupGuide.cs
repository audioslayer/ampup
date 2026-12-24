using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Home Assistant: find the address, create a long-lived access token, paste both.
/// The caller saves <see cref="Url"/> and <see cref="Token"/> and tests the connection.
/// </summary>
public class HomeAssistantSetupGuide : IntegrationSetupGuide
{
    public string Url { get; private set; } = "";
    public string Token { get; private set; } = "";

    public const string DefaultUrl = "http://homeassistant.local:8123";
    private const string TokenDocsUrl = "https://www.home-assistant.io/docs/authentication/";

    private readonly DialogField _url;
    private readonly DialogField _token;

    public HomeAssistantSetupGuide()
        : base("Home Assistant", "Control lights, scenes and other smart home devices", MaterialIconKind.HomeAssistant, Color.FromRgb(0x18, 0xBC, 0xF2))
    {
        var s1 = AddStep("Find your address",
            "Open Home Assistant in your browser and note the address you use. Most installs answer on port 8123.");
        AddCopy(s1, "Default address", DefaultUrl);
        AddNote(s1, "If that name doesn't work, use the IP address instead, like http://192.168.1.50:8123.");

        var s2 = AddStep("Create an access token",
            "In Home Assistant, click your user name at the bottom left, open the Security tab, scroll to Long-lived access tokens and click Create token. Name it \"Amp Up\".");
        AddLink(s2, "Help with tokens", TokenDocsUrl);
        AddNote(s2, "Copy the token right away. Home Assistant only shows it once.");

        var s3 = AddStep("Enter your details",
            "Click Finish and Settings saves them and tests the connection.");
        _url = AddField(s3, "Address", DefaultUrl, DefaultUrl);
        _token = AddField(s3, "Long-lived access token", "Paste the token", password: true);

        Init();
    }

    protected override Task<bool> TryFinishAsync()
    {
        var url = _url.Value.Trim();
        var token = _token.Value.Trim();
        if (url.Length == 0) return Task.FromResult(Reject(_url, "Enter the address of Home Assistant."));
        if (token.Length == 0) return Task.FromResult(Reject(_token, "Paste the access token."));
        Url = url;
        Token = token;
        return Task.FromResult(true);
    }
}
