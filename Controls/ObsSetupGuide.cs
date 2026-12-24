namespace AmpUp.Controls;

/// <summary>
/// OBS Studio's built-in WebSocket server: turn it on, read the connect info, enter it.
/// The caller saves <see cref="Host"/>, <see cref="Port"/> and <see cref="Password"/> and tests the connection.
/// </summary>
public class ObsSetupGuide : IntegrationSetupGuide
{
    public string Host { get; private set; } = DefaultHost;
    public int Port { get; private set; } = DefaultPort;
    public string Password { get; private set; } = "";

    public const string DefaultHost = "localhost";
    public const int DefaultPort = 4455;
    private const string ObsUrl = "https://obsproject.com";

    private readonly DialogField _host;
    private readonly DialogField _port;
    private readonly DialogField _password;

    public ObsSetupGuide()
        : base("OBS Studio", "Control scenes, sources, recording and streaming", "obs")
    {
        var s1 = AddStep("Install OBS Studio",
            "Amp Up talks to OBS through the WebSocket server that is built into OBS Studio 28 and newer. Install or update OBS, then open it.");
        AddLink(s1, "Get OBS Studio", ObsUrl);

        var s2 = AddStep("Turn on the WebSocket server",
            "In OBS, open Tools > WebSocket Server Settings and tick Enable WebSocket server. Click Apply.");
        AddCopy(s2, "Default port", DefaultPort.ToString());
        AddNote(s2, "Leave the port at 4455 unless something else already uses it.");

        var s3 = AddStep("Copy the connect info",
            "In the same window, click Show Connect Info. Note the port and copy the server password.");
        AddNote(s3, "OBS on another PC? Use that PC's IP address as the host and allow the port through its firewall.");

        var s4 = AddStep("Enter the connection",
            "Click Finish and Settings saves it and tests the connection.");
        _host = AddField(s4, "Host", DefaultHost, DefaultHost);
        _port = AddField(s4, "Port", DefaultPort.ToString(), DefaultPort.ToString());
        _password = AddField(s4, "Password", "Leave empty if OBS doesn't ask for one", password: true);

        Init();
    }

    protected override Task<bool> TryFinishAsync()
    {
        var host = _host.Value.Trim();
        if (host.Length == 0) return Task.FromResult(Reject(_host, "Enter the host, usually localhost."));
        if (!int.TryParse(_port.Value.Trim(), out var port) || port < 1 || port > 65535)
            return Task.FromResult(Reject(_port, "The port is a number from 1 to 65535."));
        Host = host;
        Port = port;
        Password = _password.Value;
        return Task.FromResult(true);
    }
}
