using System.Windows.Media;
using Material.Icons;

namespace AmpUp.Controls;

/// <summary>
/// Discord's voice controls only work for approved testers, so this explains how to get invited.
/// Finish means the invite was accepted: the caller connects.
/// </summary>
public class DiscordSetupGuide : IntegrationSetupGuide
{
    public const string OwnerUsername = "aud10sayer";
    private const string OwnerProfileUrl = "https://discord.com/users/233463503950839826";

    public DiscordSetupGuide()
        : base("Discord", "Mute, deafen and more in voice channels", MaterialIconKind.Headset, Color.FromRgb(0x58, 0x65, 0xF2))
    {
        var s1 = AddStep("Add audio on Discord",
            "Discord only lets approved testers use Amp Up's Discord controls for now. Send a friend request to audio and mention you want Amp Up Discord tester access.");
        AddCopy(s1, "Discord username", OwnerUsername);
        AddLink(s1, "Open audio's Discord profile", OwnerProfileUrl);
        AddNote(s1, "In Discord: Add Friend, paste the username, then send a short message saying you'd like Amp Up Discord tester access.");

        var s2 = AddStep("Wait for your invite",
            "Once audio accepts your request, they'll add you as a tester and Discord will send you an invite. This is done by hand, so it can take a little while.");
        AddNote(s2, "You can close this guide and come back to it any time from Settings.");

        var s3 = AddStep("Accept and connect",
            "Accept the tester invite from Discord. Then keep the Discord desktop app open and click Finish: Amp Up connects, and Discord asks you to authorize it.");
        AddNote(s3, "If Discord says access isn't allowed yet, your invite hasn't been accepted. Try Connect again later.");

        Init();
    }
}
