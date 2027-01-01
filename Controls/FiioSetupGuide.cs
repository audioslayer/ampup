namespace AmpUp.Controls;

/// <summary>FiiO: found over Bluetooth, nothing to pair. Finish means: turn the integration on.</summary>
public class FiioSetupGuide : IntegrationSetupGuide
{
    public FiioSetupGuide()
        : base("FiiO", "The lights of your DAC play along", "fiio")
    {
        var s1 = AddStep("Switch it on",
            "Turn on your K13 R2R and Bluetooth on this PC. You don't need to pair them: music keeps using the USB cable, and only the light colors go over Bluetooth.");
        AddNote(s1, "Made for the FiiO K13 R2R. Other FiiO models aren't supported yet.");

        var s2 = AddStep("Close the FiiO app",
            "If the FiiO Control app is open on your phone, close it. The DAC may only talk to one of them at a time.");

        var s3 = AddStep("Turn on FiiO in Amp Up",
            "Click Finish. Amp Up finds the DAC within about ten seconds and shows it under Room > Devices.");
        AddNote(s3, "Turn it off again and the DAC gets back the lights it had before.");

        Init();
    }
}
