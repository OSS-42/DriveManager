using System.Runtime.InteropServices;

namespace DriveManager.Core;

/// <summary>Windows calls .NET does not offer. Each one returns null away from Windows or
/// when the call fails, so callers fall back to plain .NET values.</summary>
internal static class NativeMethods
{
    /// <summary>The size of one allocation unit on the drive holding <paramref name="path"/>.</summary>
    public static long? ClusterSize(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return null;
        return GetDiskFreeSpaceW(root, out var sectorsPerCluster, out var bytesPerSector, out _, out _)
            ? (long)sectorsPerCluster * bytesPerSector
            : null;
    }

    /// <summary>Bytes a compressed, sparse or cloud file really takes on disk.</summary>
    public static long? CompressedSize(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var low = GetCompressedFileSizeW(@"\\?\" + path, out var high);
        if (low == uint.MaxValue && Marshal.GetLastWin32Error() != 0) return null;
        return ((long)high << 32) | low;
    }

    /// <summary>The drive serial number and file index of a file that has more than one hard
    /// link, so it can be counted once. Null for a file with a single link.</summary>
    public static (uint Volume, ulong Index)? HardLinkIdentity(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        const uint FileReadAttributes = 0x80;
        const uint ShareAll = 0x1 | 0x2 | 0x4;
        const uint OpenExisting = 3;
        const uint BackupSemantics = 0x0200_0000;
        const uint OpenReparsePoint = 0x0020_0000;
        var handle = CreateFileW(@"\\?\" + path, FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle == new IntPtr(-1)) return null;
        try
        {
            if (!GetFileInformationByHandle(handle, out var info) || info.NumberOfLinks <= 1) return null;
            return (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector,
        out uint freeClusters, out uint totalClusters);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string path, out uint high);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(IntPtr handle, out ByHandleFileInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>The path with short 8.3 names, such as <c>RUNNER~1</c>, spelled out in full.</summary>
    public static string LongPath(string path)
    {
        if (!OperatingSystem.IsWindows()) return path;
        var buffer = new char[32_768];
        var length = GetLongPathNameW(path, buffer, (uint)buffer.Length);
        return length > 0 && length < buffer.Length ? new string(buffer, 0, (int)length) : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, [Out] char[] longPath, uint length);

    // Moving to the Recycle Bin.

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOpStruct operation);

    /// <summary>Asks Windows to move one item to the Recycle Bin, as File Explorer's Delete
    /// key does. Windows warns and asks first if the item is too big for the Recycle Bin and
    /// would be deleted for good. Returns the error code (0 when done) and whether the user
    /// cancelled.</summary>
    public static (int Code, bool Aborted) Recycle(string path)
    {
        if (!OperatingSystem.IsWindows()) return (-1, false);
        var operation = new ShFileOpStruct
        {
            Function = FO_DELETE,
            From = path + "\0\0",
            Flags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_SILENT | FOF_NOERRORUI),
        };
        var code = SHFileOperationW(ref operation);
        return (code, operation.AnyOperationsAborted);
    }
}
