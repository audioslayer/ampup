namespace AmpUp.Controls;

/// <summary>VoiceMeeter: install it, and what to do when it isn't found. Finish means: turn the integration on.</summary>
public class VoiceMeeterSetupGuide : IntegrationSetupGuide
{
    public const string DefaultInstallFolder = @"C:\Program Files (x86)\VB\Voicemeeter";
    private const string DownloadUrl = "https://vb-audio.com/Voicemeeter/";

    public VoiceMeeterSetupGuide()
        : base("VoiceMeeter", "Control strips and buses with your knobs and buttons", "voicemeeter")
    {
        var s1 = AddStep("Install VoiceMeeter",
            "Install and open VoiceMeeter Basic, Banana, or Potato from VB-Audio.");
        AddLink(s1, "Get VoiceMeeter", DownloadUrl);

        AddStep("Turn on VoiceMeeter in Amp Up",
            "When you click Finish, Settings turns on VoiceMeeter. Amp Up checks for a connection every five seconds, so either app can start first.");

        var s3 = AddStep("If it isn't found",
            "After Finish, if the status says Remote API not found, click Browse in Settings and select the VoiceMeeter install folder. It's usually here:");
        AddCopy(s3, "Install folder", DefaultInstallFolder);
        AddNote(s3, "Once connected, open Mixer to give a knob a VoiceMeeter strip or bus.");

        Init();
    }
}
