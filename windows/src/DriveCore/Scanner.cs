using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;

namespace DriveManager.Core;

/// <summary>Settings for a scan.</summary>
public sealed record ScanOptions
{
    /// <summary>Absolute paths that are skipped along with everything inside them.</summary>
    public IReadOnlyCollection<string> ExcludedPaths { get; init; } = Array.Empty<string>();
    /// <summary>The drive's allocation unit. Null asks Windows; elsewhere 4 KB is used.</summary>
    public long? ClusterSize { get; init; }
    /// <summary>Counts files with several hard links once. Windows keeps most of them in its
    /// own folder (WinSxS and System32 share files), so only that folder is checked, which
    /// keeps scans fast.</summary>
    public bool CountHardLinksOnce { get; init; } = true;
}

/// <summary>What a scan found.</summary>
public sealed class ScanResult
{
    public required FileNode Root { get; init; }
    public required TimeSpan Duration { get; init; }
    /// <summary>Folders that could not be read, usually for lack of administrator rights.</summary>
    public required IReadOnlyList<string> UnreadablePaths { get; init; }
    /// <summary>Junctions, folder links and drives mounted in a folder. They are skipped: their
    /// content is stored elsewhere and is often counted already.</summary>
    public required IReadOnlyList<string> LinkedPaths { get; init; }
    /// <summary>The drive the scan ran on, when Windows reports it.</summary>
    public VolumeInfo? Volume { get; init; }

    public long TotalSize => Root.Size;
    public int FileCount => Root.FileCount;

    /// <summary>True when the scan started at the drive's root, such as <c>C:\</c>.</summary>
    public bool ScannedWholeVolume =>
        Volume != null && PathText.Same(PathText.Normalize(Volume.RootPath, Root.Separator), PathText.Normalize(Root.Name, Root.Separator));

    /// <summary>Used space the scan did not find in any file: restore points, the file system's
    /// own records and unreadable folders. Only known for a whole-drive scan.</summary>
    public long? HiddenSize => ScannedWholeVolume && Volume != null ? Math.Max(0, Volume.Used - TotalSize) : null;
}

/// <summary>Capacity and free space of the drive a scan ran on.</summary>
public sealed record VolumeInfo(string Name, string RootPath, long TotalCapacity, long Available, long TotalFree)
{
    public long Used => TotalCapacity - TotalFree;

    public static VolumeInfo? For(string path)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return null;
            var letter = drive.Name.TrimEnd('\\', '/');
            var label = OperatingSystem.IsWindows()
                ? $"{(string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel)} ({letter})"
                : drive.Name;
            return new VolumeInfo(label, drive.RootDirectory.FullName, drive.TotalSize, drive.AvailableFreeSpace, drive.TotalFreeSpace);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>
/// Walks a folder and builds a tree of sizes. Sizes are the space allocated on disk, as
/// File Explorer's "Size on disk". Junctions and links are not followed, except OneDrive
/// folders. Folders near the root are read in parallel.
/// </summary>
public sealed class Scanner
{
    /// <summary>Folders less than this many levels below the root are split across threads.</summary>
    private const int ParallelDepth = 5;

    // Attributes .NET does not name.
    private const FileAttributes Pinned = (FileAttributes)0x0008_0000;
    private const FileAttributes Unpinned = (FileAttributes)0x0010_0000;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;
    private const FileAttributes CloudAttributes = Pinned | Unpinned | RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline;

    private readonly ScanOptions options;
    private readonly HashSet<string> excluded;
    private ConcurrentBag<string> unreadable = new();
    private ConcurrentBag<string> linked = new();
    private ConcurrentDictionary<(uint, ulong), byte> seenLinks = new();
    private long clusterSize = 4096;
    private string? hardLinkFolder;
    private int progress;

    /// <summary>Raised now and then from scan threads with the number of files found so far.</summary>
    public event Action<int>? Progress;

    public Scanner(ScanOptions? options = null)
    {
        this.options = options ?? new ScanOptions();
        excluded = new HashSet<string>(this.options.ExcludedPaths.Select(p => PathText.Normalize(p, System.IO.Path.DirectorySeparatorChar)),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Scans a drive or folder. Runs on the calling thread and the thread pool.</summary>
    public ScanResult Scan(string path, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        unreadable = new();
        linked = new();
        seenLinks = new();
        progress = 0;

        var separator = System.IO.Path.DirectorySeparatorChar;
        var rootPath = System.IO.Path.GetFullPath(path.Length == 2 && path[1] == ':' ? path + separator : path);
        rootPath = PathText.Normalize(rootPath, separator);
        clusterSize = options.ClusterSize ?? NativeMethods.ClusterSize(rootPath) ?? 4096;
        hardLinkFolder = options.CountHardLinksOnce && OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            : null;

        FileNode root;
        if (File.Exists(rootPath))
        {
            var info = new FileInfo(rootPath);
            root = new FileNode(rootPath, false, Allocated(rootPath, info.Length, info.Attributes), 1);
        }
        else
        {
            root = new FileNode(rootPath, true);
            ScanFolder(rootPath, root, 0, cancel);
            root.SortBySize();
        }

        return new ScanResult
        {
            Root = root,
            Duration = clock.Elapsed,
            UnreadablePaths = unreadable.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            LinkedPaths = linked.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            Volume = VolumeInfo.For(rootPath),
        };
    }

    private void ScanFolder(string path, FileNode folder, int depth, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var subfolders = ReadFolder(path, folder);
        if (subfolders.Count > 1 && depth < ParallelDepth)
        {
            Parallel.ForEach(subfolders, new ParallelOptions { CancellationToken = cancel },
                sub => ScanFolder(sub.Path, sub.Node, depth + 1, cancel));
        }
        else
        {
            foreach (var sub in subfolders) ScanFolder(sub.Path, sub.Node, depth + 1, cancel);
        }
        // Added once their totals are known, so each folder's sum is right.
        foreach (var sub in subfolders) folder.Add(sub.Node);
    }

    private readonly record struct Entry(string Name, bool IsDirectory, long Length, FileAttributes Attributes);

    /// <summary>Adds the folder's files to it and returns its subfolders, still empty, for the
    /// caller to scan and add.</summary>
    private List<(string Path, FileNode Node)> ReadFolder(string path, FileNode folder)
    {
        var subfolders = new List<(string, FileNode)>();
        var separator = System.IO.Path.DirectorySeparatorChar;
        var entries = new List<Entry>();
        try
        {
            var enumeration = new FileSystemEnumerable<Entry>(path,
                (ref FileSystemEntry e) => new Entry(e.FileName.ToString(), e.IsDirectory, e.Length, e.Attributes),
                new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false, ReturnSpecialDirectories = false });
            entries.AddRange(enumeration);
        }
        catch (Exception) when (entries.Count == 0)
        {
            unreadable.Add(path);
            return subfolders;
        }
        catch (Exception)
        {
            // Read part of the folder before an error: keep what was read.
            unreadable.Add(path);
        }

        var checkLinks = hardLinkFolder != null && PathText.IsAtOrInside(path, hardLinkFolder, separator);
        foreach (var entry in entries)
        {
            var childPath = PathText.Join(path, entry.Name, separator);
            if (excluded.Contains(childPath)) continue;
            var isLink = entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && (entry.Attributes & CloudAttributes) == 0;
            if (entry.IsDirectory)
            {
                if (isLink)
                {
                    linked.Add(childPath);
                    continue;
                }
                subfolders.Add((childPath, new FileNode(entry.Name, true)));
                continue;
            }
            var size = Allocated(childPath, entry.Length, entry.Attributes);
            if (checkLinks && size > 0 && NativeMethods.HardLinkIdentity(childPath) is { } identity
                && !seenLinks.TryAdd(identity, 0))
            {
                size = 0;
            }
            folder.Add(new FileNode(entry.Name, false, size, 1));
        }
        var count = Interlocked.Add(ref progress, entries.Count);
        if (count / 20_000 != (count - entries.Count) / 20_000) Progress?.Invoke(count);
        return subfolders;
    }

    /// <summary>The space a file takes on disk: its length rounded up to whole clusters, or what
    /// Windows reports for compressed, sparse and cloud files.</summary>
    private long Allocated(string path, long length, FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.Compressed | FileAttributes.SparseFile | CloudAttributes)) != 0
            && NativeMethods.CompressedSize(path) is { } onDisk)
        {
            return onDisk;
        }
        if (length <= 0) return 0;
        return (length + clusterSize - 1) / clusterSize * clusterSize;
    }
}
