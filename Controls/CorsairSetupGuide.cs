namespace AmpUp.Controls;

/// <summary>Corsair iCUE: install iCUE, turn on its SDK. Finish means: turn the integration on.</summary>
public class CorsairSetupGuide : IntegrationSetupGuide
{
    private const string IcueUrl = "https://www.corsair.com/icue";

    public CorsairSetupGuide()
        : base("Corsair iCUE", "Sync your Corsair lights with Amp Up", "corsair")
    {
        var s1 = AddStep("Install iCUE",
            "Amp Up controls Corsair lighting through iCUE 5 or newer. Install it and make sure it is running.");
        AddLink(s1, "Get iCUE", IcueUrl);

        var s2 = AddStep("Turn on the iCUE SDK",
            "In iCUE, open Settings and turn on the SDK option that lets third-party apps control lighting.");
        AddNote(s2, "Without it, Settings shows \"iCUE not detected\".");

        var s3 = AddStep("Turn on Corsair in Amp Up",
            "Click Finish to turn on Corsair iCUE in Settings. Your Corsair devices appear in the list below the switch.");
        AddNote(s3, "No devices? Check that they show up in iCUE first.");

        Init();
    }
}
