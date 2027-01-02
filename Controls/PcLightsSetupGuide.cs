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

        var s2 = AddStep("Before you play online",
            "These lights need PawnIO, a small driver that lets programs talk to chips on the motherboard. Some anti-cheats block it: FACEIT does, and others may too. If you play games with a strict anti-cheat, think twice, or remove PawnIO before you play.");
        AddNote(s2, "You can remove it at any time in Settings > Integrations > RAM and motherboard.");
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
