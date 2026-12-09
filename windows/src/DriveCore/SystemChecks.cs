using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DriveManager.Core;

/// <summary>Windows space that is removed with a Windows tool rather than the Recycle Bin.
/// DriveManager shows the command to copy; it never runs it.</summary>
/// <param name="Command">What to paste in a Terminal opened as administrator, or null.</param>
public sealed record CommandItem(string Id, string Title, string Detail, long? Size, string? Command, Explanation Explain);

/// <summary>Finds space that only Windows' own tools should free: the component store,
/// a previous Windows installation, the hibernation file, upgrade leftovers, restore points
/// and Delivery Optimization files.</summary>
public static class SystemChecks
{
    /// <summary>The items found in a scanned tree, largest first. Pure, so it can be tested.</summary>
    public static List<CommandItem> Find(FileNode root, PathContext context, string? restorePointUsage = null)
    {
        var items = new List<CommandItem>();
        var drive = context.SystemDrive;
        long? SizeOf(string path) => root.Descendant(path) is { Size: > 0 } node ? node.Size : null;

        if (SizeOf(drive + @"\Windows.old") is { } old)
        {
            items.Add(new CommandItem("previous-windows", "Previous Windows installation",
                "Windows.old, kept after an upgrade so you can go back. Windows removes it by itself after 10 days.", old,
                $"cleanmgr /d {drive}",
                new Explanation(
                    "A full copy of the Windows you had before the last big upgrade, in the Windows.old folder.",
                    "Windows keeps it so you can go back in Settings > System > Recovery. It weighs 10 to 30 GB.",
                    "If the new version works well, remove it in Settings > System > Storage > Temporary files > Previous Windows installation(s), or with Disk Cleanup (the command opens it; click \"Clean up system files\"). You can no longer go back afterwards.")));
        }

        var leftovers = new[] { @"\$Windows.~BT", @"\$Windows.~WS", @"\$WinREAgent", @"\ESD" }
            .Select(name => SizeOf(drive + name) ?? 0).Sum();
        if (leftovers > 0)
        {
            items.Add(new CommandItem("upgrade-leftovers", "Windows upgrade leftovers",
                "Setup files left by a Windows upgrade or a recovery update.", leftovers,
                $"cleanmgr /d {drive}",
                new Explanation(
                    "Hidden folders such as $Windows.~BT and $WinREAgent that Windows Setup uses while it upgrades.",
                    "They should go once the upgrade is done, but a failed or interrupted upgrade leaves them behind.",
                    "Remove them in Settings > System > Storage > Temporary files (\"Temporary Windows installation files\"), or with Disk Cleanup's \"Clean up system files\". Don't remove them while an upgrade is waiting for a restart.")));
        }

        if (SizeOf(context.SystemRoot + @"\WinSxS") is { } components)
        {
            items.Add(new CommandItem("component-store", "Old Windows components",
                "Earlier versions of system files that updates replaced. Shown at full size; cleanup usually frees a part of it.", components,
                "Dism.exe /Online /Cleanup-Image /StartComponentCleanup",
                new Explanation(
                    "The WinSxS folder, where Windows keeps every system file and the versions that updates replaced, so an update can be uninstalled.",
                    "Each monthly update adds new versions. Many files there are also in System32, so the folder looks bigger than it is.",
                    "Never delete files from it by hand. Run the command in Terminal (Admin) to remove versions no update needs any more. It can take a while; updates installed before it can no longer be uninstalled.")));
        }

        if (SizeOf(drive + @"\hiberfil.sys") is { } hibernation)
        {
            items.Add(new CommandItem("hibernation", "Hibernation file",
                "Lets the PC hibernate and start quickly. Its size follows your memory.", hibernation,
                "powercfg /hibernate off",
                new Explanation(
                    "hiberfil.sys, where Windows writes the contents of memory when the PC hibernates. Fast Startup uses it too.",
                    "Windows keeps it as long as hibernation is on, sized to a good part of your memory.",
                    "If you never hibernate, run the command in Terminal (Admin): the file goes away and Fast Startup turns off, so a cold start takes a few seconds longer. \"powercfg /hibernate on\" brings it back.")));
        }

        var delivery = SizeOf(context.SystemRoot + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")
            ?? SizeOf(context.SystemRoot + @"\SoftwareDistribution\DeliveryOptimization");
        if (delivery is { } shared)
        {
            items.Add(new CommandItem("delivery-optimization", "Delivery Optimization files",
                "Update pieces Windows keeps to share with other PCs.", shared,
                "Delete-DeliveryOptimizationCache -Force",
                new Explanation(
                    "Pieces of Windows and Store updates that Windows keeps to send to other PCs on your network, or on the internet if you allowed it.",
                    "Windows keeps them for a few days after downloading updates, up to a share of the drive.",
                    "Run the command in PowerShell or Terminal (Admin), or remove them in Settings > System > Storage > Temporary files. Nothing on this PC stops working.")));
        }

        if (restorePointUsage != null)
        {
            items.Add(new CommandItem("restore-points", "System restore points",
                $"Copies of system files System Restore keeps to undo changes. Using {restorePointUsage}.", null,
                $"vssadmin delete shadows /for={drive} /oldest",
                new Explanation(
                    "Restore points: copies of system files and settings from before updates and installs, kept by System Protection. They are not files you can see, so they count as hidden space.",
                    "Windows makes one before each update or install and keeps them up to the limit set in System Protection.",
                    "Run the command in Terminal (Admin) to delete the oldest one; repeat to delete more. To remove all but the latest, use Disk Cleanup > More Options > System Restore. To use less space, lower the limit in System Properties > System Protection > Configure.")));
        }

        return items.OrderByDescending(i => i.Size ?? 0).ToList();
    }

    /// <summary>How much space restore points use on the system drive, such as "3.2 GB (1%)",
    /// or null when there are none or the check needs administrator rights.</summary>
    public static string? RestorePointUsage(PathContext context)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var output = Run("vssadmin.exe", $"list shadowstorage /for={context.SystemDrive}");
        return output == null ? null : ParseShadowStorage(output);
    }

    /// <summary>Reads the "Used Shadow Copy Storage space" line of <c>vssadmin list shadowstorage</c>.
    /// In other languages the first of the three size lines, which is the used space, is taken.</summary>
    internal static string? ParseShadowStorage(string output)
    {
        var used = Regex.Match(output, @"Used Shadow Copy Storage space:\s*(.+)", RegexOptions.IgnoreCase);
        if (!used.Success)
        {
            // Other languages: the first of the three size lines is the used space.
            var sizes = Regex.Matches(output, @":\s*([\d.,]+\s*[KMGTP]?B\s*\(\d+%\))", RegexOptions.IgnoreCase);
            if (sizes.Count == 0) return null;
            return sizes[0].Groups[1].Value.Trim();
        }
        var value = used.Groups[1].Value.Trim();
        var number = Regex.Match(value, @"^[\d.,]+");
        if (number.Success && double.TryParse(number.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount == 0)
        {
            return null;
        }
        return value;
    }

    /// <summary>The output of a command, or null when it fails.</summary>
    private static string? Run(string file, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(15_000)) return null;
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
