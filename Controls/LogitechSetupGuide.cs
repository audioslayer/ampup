namespace AmpUp.Controls;

/// <summary>Logitech: nothing to install. Finish means: turn the integration on.</summary>
public class LogitechSetupGuide : IntegrationSetupGuide
{
    public LogitechSetupGuide()
        : base("Logitech", "Your mouse, keyboard or headset joins the room", "logitech")
    {
        var s1 = AddStep("Connect it",
            "Plug in the cable or receiver and switch the device on. Amp Up talks to it directly, so you don't need G HUB.");
        AddNote(s1, "Tested with the G502 Lightspeed. Other G series devices with color lights should work too.");

        var s2 = AddStep("Keep other light apps away",
            "If you have G HUB, close it. In Windows Settings > Personalization > Dynamic Lighting, turn the device off if it's listed there.");
        AddNote(s2, "Two apps setting the same light make it flicker.");

        var s3 = AddStep("Turn on Logitech in Amp Up",
            "Click Finish. Your devices appear in the list and under Room > Devices.");
        AddNote(s3, "Turn it off again and each device gets its own lighting back.");

        Init();
    }
}
