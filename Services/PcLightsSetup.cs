using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace AmpUp.Services;

/// <summary>
/// Puts PawnIO on the PC and lets Windows start the helper with administrator rights without asking each time. Windows
/// asks once for both. Only ever after the user chose it, because some anti-cheats don't like PawnIO.
/// </summary>
internal static class PcLightsSetup
{
    public const string HelperArgument = "--pc-lights", SetupArgument = "--pc-lights-setup";
    private const string Task = "Amp Up PC lights";
    private const string Url = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    private const string Sha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    private static readonly string Uninstaller = Path.Combine(Path.GetDirectoryName(PcLightsBus.LibraryPath)!, "uninstall.exe");

    public static bool HasPawnIo => File.Exists(PcLightsBus.LibraryPath);

    /// <summary>A task that starts a program as administrator must point to a folder only administrators can change.</summary>
    private static bool InProgramFiles => Environment.ProcessPath is { } exe
        && exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>PawnIO may be there because of another program; Windows also has to know our helper.</summary>
    public static bool IsReady => HasPawnIo && (!InProgramFiles || Run(System32("schtasks.exe"), "/query", "/tn", Task) == 0);

    private static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    // ── From Amp Up ──────────────────────────────────────────────────

    /// <returns>Null when it's ready, otherwise what to tell the user.</returns>
    public static async Task<string?> InstallAsync(Action<string> progress)
    {
        string? setup = null;
        try
        {
            if (!HasPawnIo)
            {
                progress("Downloading PawnIO…");
                setup = Path.Combine(Directory.CreateTempSubdirectory("AmpUp-PawnIO-").FullName, "PawnIO_setup.exe");
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
                await File.WriteAllBytesAsync(setup, await http.GetByteArrayAsync(Url));
            }
            progress("Windows asks for your permission…");
            return await Elevated("install", setup ?? "-") switch
            {
                0 => null,
                DidNotMatch => "The download wasn't the original PawnIO, so it wasn't installed. Please try again.",
                Denied => "Without your permission it can't be installed.",
                _ => "PawnIO couldn't be installed. Please try again.",
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
        {
            Logger.Log($"PC lights: PawnIO download failed: {ex.Message}");
            return "PawnIO couldn't be downloaded. Check your internet connection.";
        }
        finally
        {
            if (setup != null) try { Directory.Delete(Path.GetDirectoryName(setup)!, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Takes PawnIO and the task off the PC again.</summary>
    public static async Task<bool> RemoveAsync() => await Elevated("remove", "-") == 0;

    private const int Denied = -1, DidNotMatch = 10;

    private static async Task<int> Elevated(string what, string file)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            foreach (var a in new[] { SetupArgument, what, file, WindowsIdentity.GetCurrent().User!.Value }) start.ArgumentList.Add(a);
            using var process = Process.Start(start);
            if (process == null) return 1;
            await process.WaitForExitAsync();
            Logger.Log($"PC lights: {what} ended with {process.ExitCode}");
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return Denied; }
    }

    /// <summary>Starts the helper: through the task, or with a question from Windows where there is none (test builds).</summary>
    public static bool StartHelper()
    {
        if (InProgramFiles) return Run(System32("schtasks.exe"), "/run", "/tn", Task) == 0;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, HelperArgument) { UseShellExecute = true, Verb = "runas" });
            return process != null;
        }
        catch (Win32Exception) { return false; }
    }

    private static int Run(string exe, params string[] arguments)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        if (process.WaitForExit(120_000)) return process.ExitCode;
        return 1;
    }

    // ── As administrator ─────────────────────────────────────────────

    public static int RunElevated(string[] args)
    {
        try
        {
            if (args is not [_, var what, var file, var user]) return 1;
            _ = new SecurityIdentifier(user); // throws on anything else
            if (what == "remove")
            {
                Run(System32("schtasks.exe"), "/end", "/tn", Task);
                Run(System32("schtasks.exe"), "/delete", "/tn", Task, "/f");
                return !File.Exists(Uninstaller) || Run(Uninstaller, "-uninstall", "-silent") == 0 ? 0 : 1;
            }
            if (what != "install") return 1;
            if (!HasPawnIo)
            {
                // Held open while it's checked and run, so nobody can swap it in between
                using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (Convert.ToHexString(SHA256.HashData(held)) != Sha256) return DidNotMatch;
                Run(file, "-install", "-silent");
                if (!HasPawnIo) return 1;
            }
            return InProgramFiles ? AddTask(user) : 0;
        }
        catch (Exception) { return 1; }
    }

    private static int AddTask(string user)
    {
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Lets Amp Up color the lights of the memory and the motherboard. Amp Up starts it when needed.</Description></RegistrationInfo>
              <Principals><Principal id="User"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="User"><Exec><Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command><Arguments>{HelperArgument}</Arguments></Exec></Actions>
            </Task>
            """;
        // Next to the program, where only administrators can write
        string file = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "pc-lights-task.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try { return Run(System32("schtasks.exe"), "/create", "/tn", Task, "/xml", file, "/f"); }
        finally { File.Delete(file); }
    }
}
