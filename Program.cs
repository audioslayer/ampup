using AmpUp.Services;

namespace AmpUp;

/// <summary>Amp Up itself, or one of the two small jobs that need administrator rights and no window.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case PcLightsSetup.HelperArgument: return PcLightsHelper.Run();
            case PcLightsSetup.SetupArgument: return PcLightsSetup.RunElevated(args);
        }
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
