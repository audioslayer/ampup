namespace AmpUp.Controls;

/// <summary>SignalRGB: install it, install the plugin, restart it. Finish means: turn it on and install the plugin.</summary>
public class SignalRgbSetupGuide : IntegrationSetupGuide
{
    private const string SignalRgbUrl = "https://www.signalrgb.com";

    public SignalRgbSetupGuide()
        : base("SignalRGB", "Show SignalRGB's colors on your knob lights", "signalrgb")
    {
        var s1 = AddStep("Install SignalRGB",
            "Install SignalRGB and open it once so it creates its plugin folder.");
        AddLink(s1, "Get SignalRGB", SignalRgbUrl);

        var s2 = AddStep("Install the Amp Up plugin",
            "When you click Finish, Settings turns on SignalRGB and installs the Amp Up plugin, which sends SignalRGB's colors to your knob lights.");
        AddNote(s2, "You can reinstall it later with Update plugin in Settings.");

        AddStep("Restart SignalRGB",
            "After Finish, restart SignalRGB or reload its devices so it picks up the plugin. The status in Settings changes to Receiving once colors arrive.");

        Init();
    }
}
