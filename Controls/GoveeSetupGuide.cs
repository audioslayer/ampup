namespace AmpUp.Controls;

/// <summary>
/// Govee: how to get an API key, then paste it. The key is tried with <see cref="ValidateKeyAsync"/>
/// before the guide closes; the caller saves <see cref="ApiKey"/>.
/// </summary>
public class GoveeSetupGuide : IntegrationSetupGuide
{
    public string ApiKey { get; private set; } = "";
    public Func<string, Task<bool>>? ValidateKeyAsync { get; set; }

    private readonly DialogField _key;

    public GoveeSetupGuide()
        : base("Govee", "Sync your Govee lights with Amp Up", "govee", finishLabel: "Connect")
    {
        var s1 = AddStep("Open the Govee app", "Open the Govee Home app on your phone.");
        AddNote(s1, "If you don't have it, get it from the App Store or Google Play.");

        AddStep("Go to its settings", "Tap your profile icon at the bottom right, then the gear at the top right.");

        var s3 = AddStep("Request an API key", "Tap \"Apply for API Key\" and fill out the short form.");
        AddNote(s3, "Govee emails you the key, usually within minutes.");

        var s4 = AddStep("Paste your key", "Paste the API key from the email to connect Amp Up to your Govee lights.");
        _key = AddField(s4, "API key", "Paste the API key");

        Init();
    }

    protected override async Task<bool> TryFinishAsync()
    {
        var key = _key.Value.Trim();
        if (key.Length == 0) return Reject(_key, "Paste your API key first.");
        ShowMessage("Connecting\u2026");
        bool ok = false;
        try { ok = ValidateKeyAsync == null || await ValidateKeyAsync(key); }
        catch (Exception ex) { Logger.Log($"Govee key check failed: {ex.Message}"); }
        if (!ok) return Reject(_key, "Couldn't connect. Check your API key and try again.");
        ApiKey = key;
        ShowMessage("Connected. Your Govee lights are ready.", "SuccessGrnBrush");
        await Task.Delay(900); // long enough to read
        return true;
    }
}
