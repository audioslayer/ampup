using AmpUp.Services;

namespace AmpUp.Controls;

/// <summary>Memory and motherboard lights: what PawnIO is, what it can mean for games, and installing it.</summary>
public class PcLightsSetupGuide : IntegrationSetupGuide
{
    public PcLightsSetupGuide()
        : base("RAM and motherboard", "The lights inside your PC join the room", "pclights", "Install and turn on")
    {
        var s1 = AddStep("What works",
            "RGB memory shows your room effects on every light: T-Force Xtreem and Delta, G.Skill Trident Z RGB and others with the same light chip. Motherboards show one color: ASRock Polychrome, and older ASUS boards with Aura.");
        AddNote(s1, "Tested with T-Force Xtreem memory and an ASRock B450M Steel Legend. The others follow their documentation but haven't been tried yet. Anything Amp Up doesn't recognize is left alone.");

        var s2 = AddStep("What gets installed",
            "These lights need PawnIO, a free driver that lets programs talk to chips on the motherboard. It doesn't come with Amp Up and is only installed if you continue here. Everything else in Amp Up works without it.");
        AddNote(s2, "Do you play online? FACEIT doesn't start while PawnIO is installed. We don't know of other anti-cheats that block it, but can't promise it for every game. Turning the lights off doesn't remove it: use Remove PawnIO in Settings > Integrations > RAM and motherboard.");
        AddLink(s2, "About PawnIO", "https://pawnio.eu");

        var s3 = AddStep("Install PawnIO",
            "Amp Up downloads the original PawnIO, checks it and installs it. Windows asks for your permission once.");
        AddNote(s3, "Close other programs that set these lights, such as Polychrome, Armoury Crate or OpenRGB.");

        Init();
    }

    protected override async Task<bool> TryFinishAsync()
    {
        string? problem = await PcLightsSetup.InstallAsync(text => ShowMessage(text));
        if (problem == null) return true;
        ShowMessage(problem, "DangerRedBrush");
        return false;
    }
}
