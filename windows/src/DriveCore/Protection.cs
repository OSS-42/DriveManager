namespace DriveManager.Core;

/// <summary>Decides which items must never be moved to the Recycle Bin.</summary>
public static class Protection
{
    /// <summary>Parts of the Windows folder that hold junk the system rules may suggest.
    /// Everything else under the Windows folder is never touched.</summary>
    internal static string[] CleanableSystemFolders(PathContext context) => new[]
    {
        context.SystemRoot + @"\Temp",
        context.SystemRoot + @"\SoftwareDistribution\Download",
        context.SystemRoot + @"\Logs",
        context.SystemRoot + @"\Minidump",
        context.SystemRoot + @"\LiveKernelReports",
        context.SystemRoot + @"\MEMORY.DMP",
    };

    /// <summary>Folders and files that belong to Windows itself, with the reason shown to the user.</summary>
    internal static (string Path, string Reason)[] SystemItems(PathContext context)
    {
        var drive = context.SystemDrive;
        return new[]
        {
            (drive + @"\pagefile.sys", "Used by Windows as memory"),
            (drive + @"\swapfile.sys", "Used by Windows as memory"),
            (drive + @"\hiberfil.sys", "Used by Windows to hibernate. Turn hibernation off to remove it"),
            (drive + @"\System Volume Information", "Part of Windows"),
            (drive + @"\$Recycle.Bin", "The Recycle Bin: empty it instead"),
            (drive + @"\Recovery", "Part of Windows"),
            (drive + @"\Boot", "Part of Windows"),
            (drive + @"\EFI", "Part of Windows"),
            (drive + @"\$WinREAgent", "Part of Windows"),
            (drive + @"\$SysReset", "Part of Windows"),
            (drive + @"\$Windows.~BT", "Used by Windows Update. Use Disk Cleanup to remove it"),
            (drive + @"\$Windows.~WS", "Used by Windows Update. Use Disk Cleanup to remove it"),
            (drive + @"\Windows.old", "A previous Windows installation. Remove it with Disk Cleanup"),
            (drive + @"\bootmgr", "Part of Windows"),
            (drive + @"\BOOTNXT", "Part of Windows"),
            (context.Variable("ProgramFiles"), "Installed programs: uninstall them in Settings > Apps"),
            (context.Variable("ProgramFiles(x86)"), "Installed programs: uninstall them in Settings > Apps"),
            (context.Variable("ProgramData") + @"\Microsoft", "Part of Windows"),
            (context.Variable("ProgramData") + @"\Package Cache", "Needed to repair and uninstall programs"),
            (context.Home + @"\NTUSER.DAT", "Your Windows settings"),
            (context.Home + @"\AppData\Local\Microsoft\Windows\UsrClass.dat", "Your Windows settings"),
        };
    }

    /// <summary>Folders that may hold items to clean, but must not go as a whole.</summary>
    internal static string[] ContainerFolders(PathContext context)
    {
        var drive = context.SystemDrive;
        var home = context.Home;
        return new[]
        {
            drive + @"\", drive + @"\Users", drive + @"\ProgramData", drive + @"\Users\Public",
            home, home + @"\AppData", home + @"\AppData\Local", home + @"\AppData\Roaming", home + @"\AppData\LocalLow",
            home + @"\AppData\Local\Temp", home + @"\AppData\Local\Microsoft", home + @"\AppData\Roaming\Microsoft",
            home + @"\Desktop", home + @"\Documents", home + @"\Downloads", home + @"\Music",
            home + @"\Pictures", home + @"\Videos", home + @"\OneDrive", home + @"\Favorites", home + @"\Contacts",
            context.SystemRoot + @"\Temp", context.SystemRoot + @"\Logs", context.SystemRoot + @"\Minidump",
            context.SystemRoot + @"\SoftwareDistribution\Download", context.SystemRoot + @"\LiveKernelReports",
        };
    }

    /// <summary>Why the item at <paramref name="path"/> must not be moved to the Recycle Bin,
    /// or null when it may be.</summary>
    public static string? Reason(string path, PathContext context)
    {
        path = PathText.Normalize(path);
        if (path.Length <= 3 && path.Length >= 2 && path[1] == ':')
        {
            return "A whole drive; pick what is inside instead";
        }
        if (ContainerFolders(context).Any(folder => PathText.Same(path, PathText.Normalize(folder))))
        {
            return "Holds other files; pick what is inside instead";
        }
        foreach (var (item, reason) in SystemItems(context))
        {
            if (item.Length > 0 && PathText.IsAtOrInside(path, item)) return reason;
        }
        if (PathText.IsAtOrInside(path, context.SystemRoot)
            && !CleanableSystemFolders(context).Any(folder => PathText.IsAtOrInside(path, folder)))
        {
            return "Part of Windows";
        }
        return null;
    }
}
