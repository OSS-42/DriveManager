using System.Diagnostics;
using System.Security.Principal;
using System.Windows;

namespace DriveManager;

/// <summary>Administrator rights: needed to read some system folders and to move Windows files.
/// DriveManager starts without them, as Windows apps should, and restarts with them on request.</summary>
internal static class Elevation
{
    public static bool IsAdministrator { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Starts DriveManager again as administrator, scanning <paramref name="scanPath"/>,
    /// and closes this copy. Windows asks the user first; if they say no, nothing changes.</summary>
    public static void RestartAsAdministrator(string? scanPath)
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        if (scanPath != null)
        {
            start.ArgumentList.Add("--scan");
            start.ArgumentList.Add(scanPath.TrimEnd('\\') + (scanPath.Length <= 3 ? "\\" : ""));
        }
        try
        {
            Process.Start(start);
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The user said no to the Windows prompt.
        }
    }
}
