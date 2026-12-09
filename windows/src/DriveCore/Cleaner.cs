using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriveManager.Core;

/// <summary>An item moved to the Recycle Bin, kept so the move can be undone.</summary>
/// <param name="OriginalPath">Where the item was.</param>
/// <param name="TrashedPath">Where it is in the Recycle Bin, such as <c>C:\$Recycle.Bin\S-1-5-…\$RAB12CD.log</c>.</param>
public sealed record TrashRecord(
    [property: JsonPropertyName("originalPath")] string OriginalPath,
    [property: JsonPropertyName("trashedPath")] string TrashedPath,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("date")] DateTime Date);

/// <summary>An item that was not moved, and why.</summary>
public sealed record SkippedItem(string Path, string Reason);

public sealed record TrashOutcome(IReadOnlyList<TrashRecord> Moved, IReadOnlyList<SkippedItem> Skipped)
{
    public long MovedSize => Moved.Sum(r => r.Size);
}

/// <summary>What happened to one item handed to the Recycle Bin.</summary>
public abstract record RecycleResult
{
    /// <summary>In the Recycle Bin at <paramref name="TrashedPath"/>.</summary>
    public sealed record Recycled(string TrashedPath) : RecycleResult;
    /// <summary>Gone from its place, but not found in the Recycle Bin: either Windows asked and the
    /// user chose to delete it for good because it was too big, or it cannot be matched to undo.</summary>
    public sealed record RemovedWithoutUndo : RecycleResult;
    public sealed record Failed(string Reason) : RecycleResult;
}

/// <summary>Where removed items go. Windows' own Recycle Bin in the app, a plain folder in tests.</summary>
public interface IRecycleBin
{
    RecycleResult Recycle(string path);
    /// <summary>Moves the item back to its old place. False when it is gone from the
    /// Recycle Bin or its old place is taken.</summary>
    bool Restore(TrashRecord record);
}

/// <summary>
/// Moves items to the Recycle Bin and puts them back. Never deletes anything itself: the
/// Recycle Bin keeps every item until you empty it, and a log of each move lets DriveManager
/// undo it.
/// </summary>
public sealed class Cleaner
{
    public static string DefaultLogPath => AppFolder.File("trash-log.json");

    // Attributes of OneDrive files that are only in the cloud.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    private readonly string logPath;
    private readonly PathContext context;
    private readonly IRecycleBin bin;
    private readonly object gate = new();

    private static readonly JsonSerializerOptions LogJson = new() { WriteIndented = true };

    public Cleaner(IRecycleBin bin, PathContext context, string? logPath = null)
    {
        this.bin = bin;
        this.context = context;
        this.logPath = logPath ?? DefaultLogPath;
    }

    /// <summary>Moves each item to the Recycle Bin, skipping protected items, items that are
    /// gone and OneDrive files that are not on this PC.</summary>
    public TrashOutcome MoveToRecycleBin(IEnumerable<(string Path, long Size)> items)
    {
        var moved = new List<TrashRecord>();
        var skipped = new List<SkippedItem>();
        foreach (var (path, size) in items)
        {
            if (Protection.Reason(path, context) is { } reason)
            {
                skipped.Add(new SkippedItem(path, reason));
                continue;
            }
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (Exception) when (!File.Exists(path) && !Directory.Exists(path))
            {
                skipped.Add(new SkippedItem(path, "No longer there"));
                continue;
            }
            catch (Exception error)
            {
                skipped.Add(new SkippedItem(path, error.Message));
                continue;
            }
            if ((attributes & (RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline)) != 0)
            {
                skipped.Add(new SkippedItem(path, "Stored in OneDrive, not on this PC"));
                continue;
            }
            switch (bin.Recycle(path))
            {
                case RecycleResult.Recycled recycled:
                    moved.Add(new TrashRecord(path, recycled.TrashedPath, size, DateTime.UtcNow));
                    break;
                case RecycleResult.RemovedWithoutUndo:
                    skipped.Add(new SkippedItem(path, "Removed, but it cannot be undone here: if it was too big for the Recycle Bin, Windows deleted it as you confirmed; otherwise restore it from the Recycle Bin"));
                    break;
                case RecycleResult.Failed failed:
                    skipped.Add(new SkippedItem(path, failed.Reason));
                    break;
            }
        }
        if (moved.Count > 0) UpdateLog(log => log.AddRange(moved));
        return new TrashOutcome(moved, skipped);
    }

    /// <summary>Puts items back where they were. Returns the ones put back.</summary>
    public IReadOnlyList<TrashRecord> PutBack(IEnumerable<TrashRecord> records)
    {
        var restored = records.Where(r => r.TrashedPath.Length > 0 && bin.Restore(r)).ToList();
        if (restored.Count > 0)
        {
            var paths = restored.Select(r => r.TrashedPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            UpdateLog(log => log.RemoveAll(r => paths.Contains(r.TrashedPath)));
        }
        return restored;
    }

    /// <summary>Every move still in the log, oldest first.</summary>
    public IReadOnlyList<TrashRecord> History()
    {
        lock (gate) return ReadLog();
    }

    private void UpdateLog(Action<List<TrashRecord>> change)
    {
        lock (gate)
        {
            var log = ReadLog();
            change(log);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                var temporary = logPath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(log, LogJson));
                File.Move(temporary, logPath, overwrite: true);
            }
            catch (Exception)
            {
                // The move itself worked; only undo across restarts is lost.
            }
        }
    }

    private List<TrashRecord> ReadLog()
    {
        try
        {
            return JsonSerializer.Deserialize<List<TrashRecord>>(File.ReadAllText(logPath)) ?? new List<TrashRecord>();
        }
        catch (Exception)
        {
            return new List<TrashRecord>();
        }
    }
}

/// <summary>
/// Windows' own Recycle Bin. Items go there exactly as with File Explorer's Delete key, so
/// they can also be restored from the Recycle Bin's window. Each drive keeps the items of each
/// user in <c>X:\$Recycle.Bin\&lt;user id&gt;</c>, as a <c>$R…</c> item with a <c>$I…</c> file
/// that records where it came from; that is how DriveManager finds an item again to undo.
/// </summary>
public sealed class WindowsRecycleBin : IRecycleBin
{
    private readonly string userId;

    public WindowsRecycleBin()
    {
        userId = OperatingSystem.IsWindows()
            ? System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? ""
            : "";
    }

    /// <summary>The Recycle Bin folder of this user on the drive holding <paramref name="path"/>.</summary>
    public string FolderFor(string path) =>
        Path.Combine(Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\", "$Recycle.Bin", userId);

    public RecycleResult Recycle(string path)
    {
        if (!OperatingSystem.IsWindows()) return new RecycleResult.Failed("Only works on Windows");
        // The Recycle Bin records the full long path; match it against the same spelling.
        path = NativeMethods.LongPath(path);
        var folder = FolderFor(path);
        var before = InfoFiles(folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (code, aborted) = NativeMethods.Recycle(path);
        if (aborted) return new RecycleResult.Failed("Cancelled");
        if (code != 0) return new RecycleResult.Failed(Describe(code));
        if (File.Exists(path) || Directory.Exists(path)) return new RecycleResult.Failed("Windows did not move it");

        foreach (var info in InfoFiles(folder).Where(f => !before.Contains(f)))
        {
            if (RecycleBinInfo.Read(info) is { } entry && PathText.Same(entry.OriginalPath, path))
            {
                return new RecycleResult.Recycled(RecycleBinInfo.ItemPathFor(info));
            }
        }
        return new RecycleResult.RemovedWithoutUndo();
    }

    public bool Restore(TrashRecord record)
    {
        var item = record.TrashedPath;
        var isFolder = Directory.Exists(item);
        if (!isFolder && !File.Exists(item)) return false;
        if (File.Exists(record.OriginalPath) || Directory.Exists(record.OriginalPath)) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(record.OriginalPath)!);
            if (isFolder) Directory.Move(item, record.OriginalPath);
            else File.Move(item, record.OriginalPath);
        }
        catch (Exception)
        {
            return false;
        }
        // Without its $R item the $I file would show as a broken entry in the Recycle Bin.
        try
        {
            File.Delete(RecycleBinInfo.InfoPathFor(item));
        }
        catch (Exception)
        {
            // Harmless: Windows ignores an orphaned $I file.
        }
        return true;
    }

    private static IEnumerable<string> InfoFiles(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "$I*").ToList();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    private static string Describe(int code) => code switch
    {
        5 or 0x78 => "Needs administrator rights: restart DriveManager as administrator",
        32 or 33 => "In use by an app: close it and try again",
        2 or 3 or 0x7C or 0x402 => "No longer there",
        0x4C7 or 1223 => "Cancelled",
        _ => $"Windows could not move it (error {code})",
    };
}

/// <summary>Reads the <c>$I</c> files the Recycle Bin keeps next to each removed item.</summary>
public static class RecycleBinInfo
{
    public sealed record Entry(string OriginalPath, long Size, DateTime DeletedAt);

    /// <summary>The <c>$R</c> item a <c>$I</c> file describes, in the same folder.</summary>
    public static string ItemPathFor(string infoPath) =>
        Path.Combine(Path.GetDirectoryName(infoPath)!, "$R" + Path.GetFileName(infoPath)[2..]);

    public static string InfoPathFor(string itemPath) =>
        Path.Combine(Path.GetDirectoryName(itemPath)!, "$I" + Path.GetFileName(itemPath)[2..]);

    public static Entry? Read(string infoPath)
    {
        try
        {
            return Parse(File.ReadAllBytes(infoPath));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Version 1 (Windows Vista to 8.1) holds the path in a fixed 520-byte field;
    /// version 2 (Windows 10 and later) gives its length first.</summary>
    public static Entry? Parse(byte[] data)
    {
        if (data.Length < 24) return null;
        var version = BitConverter.ToInt64(data, 0);
        var size = BitConverter.ToInt64(data, 8);
        var deleted = DateTime.FromFileTimeUtc(BitConverter.ToInt64(data, 16));
        string path;
        if (version == 1)
        {
            path = Encoding.Unicode.GetString(data, 24, Math.Min(520, data.Length - 24));
        }
        else if (version == 2 && data.Length >= 28)
        {
            var characters = BitConverter.ToInt32(data, 24);
            var bytes = Math.Min(characters * 2, data.Length - 28);
            if (bytes < 0) return null;
            path = Encoding.Unicode.GetString(data, 28, bytes);
        }
        else
        {
            return null;
        }
        var end = path.IndexOf('\0');
        return new Entry(end >= 0 ? path[..end] : path, size, deleted);
    }

    /// <summary>A version 2 <c>$I</c> file, as Windows 10 writes it. Used by tests.</summary>
    public static byte[] Build(string originalPath, long size, DateTime deletedAt)
    {
        var text = Encoding.Unicode.GetBytes(originalPath + "\0");
        var data = new byte[28 + text.Length];
        BitConverter.GetBytes(2L).CopyTo(data, 0);
        BitConverter.GetBytes(size).CopyTo(data, 8);
        BitConverter.GetBytes(deletedAt.ToFileTimeUtc()).CopyTo(data, 16);
        BitConverter.GetBytes(originalPath.Length + 1).CopyTo(data, 24);
        text.CopyTo(data, 28);
        return data;
    }
}
