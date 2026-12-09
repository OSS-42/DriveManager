using Xunit;

namespace DriveManager.Core.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("DriveCoreTests").FullName;

    public string Write(string relative, int bytes)
    {
        var path = System.IO.Path.Combine(Path, relative.Replace('\\', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

public class ScannerTests
{
    [Fact]
    public void TotalsMatchTheFilesOnDisk()
    {
        using var folder = new TempFolder();
        folder.Write(@"a\one.bin", 1000);
        folder.Write(@"a\b\two.bin", 3000);
        folder.Write(@"three.bin", 10);
        Directory.CreateDirectory(System.IO.Path.Combine(folder.Path, "empty"));

        var result = new Scanner(new ScanOptions { ClusterSize = 1 }).Scan(folder.Path);

        Assert.Equal(4010, result.TotalSize);
        Assert.Equal(3, result.FileCount);
        Assert.Equal("a", result.Root.Children[0].Name);
        Assert.Equal(4000, result.Root.Child("a")!.Size);
        Assert.NotNull(result.Root.Child("empty"));
        Assert.Empty(result.UnreadablePaths);
    }

    [Fact]
    public void SizesRoundUpToWholeClusters()
    {
        using var folder = new TempFolder();
        folder.Write("small.bin", 10);
        folder.Write("exact.bin", 4096);
        folder.Write("zero.bin", 0);
        var result = new Scanner(new ScanOptions { ClusterSize = 4096 }).Scan(folder.Path);
        Assert.Equal(8192, result.TotalSize);
    }

    [Fact]
    public void ExcludedFoldersAndLinksAreSkipped()
    {
        using var folder = new TempFolder();
        folder.Write(@"keep\a.bin", 100);
        folder.Write(@"skip\b.bin", 100);
        var link = System.IO.Path.Combine(folder.Path, "link");
        Directory.CreateSymbolicLink(link, System.IO.Path.Combine(folder.Path, "keep"));

        var result = new Scanner(new ScanOptions { ClusterSize = 1, ExcludedPaths = new[] { System.IO.Path.Combine(folder.Path, "skip") } })
            .Scan(folder.Path);

        Assert.Equal(100, result.TotalSize);
        Assert.Null(result.Root.Child("skip"));
        Assert.Null(result.Root.Child("link"));
        Assert.Equal(new[] { link }, result.LinkedPaths);
    }

    [Fact]
    public void ScanningAFileGivesOneNode()
    {
        using var folder = new TempFolder();
        var file = folder.Write("one.bin", 123);
        var result = new Scanner(new ScanOptions { ClusterSize = 1 }).Scan(file);
        Assert.False(result.Root.IsDirectory);
        Assert.Equal(123, result.TotalSize);
    }
}

/// <summary>A Recycle Bin that is a plain folder, so moves can be tested anywhere.</summary>
internal sealed class FolderRecycleBin : IRecycleBin
{
    private readonly string folder;
    private int next;

    public FolderRecycleBin(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(folder);
    }

    public RecycleResult Recycle(string path)
    {
        var target = System.IO.Path.Combine(folder, "$R" + (++next) + System.IO.Path.GetExtension(path));
        if (Directory.Exists(path)) Directory.Move(path, target); else File.Move(path, target);
        return new RecycleResult.Recycled(target);
    }

    public bool Restore(TrashRecord record)
    {
        if (!File.Exists(record.TrashedPath) || File.Exists(record.OriginalPath)) return false;
        File.Move(record.TrashedPath, record.OriginalPath);
        return true;
    }
}

public class CleanerTests
{
    private static Cleaner MakeCleaner(TempFolder folder) =>
        new(new FolderRecycleBin(System.IO.Path.Combine(folder.Path, "bin")), new PathContext(@"C:\Users\Eric"),
            System.IO.Path.Combine(folder.Path, "log", "trash-log.json"));

    [Fact]
    public void MovedItemCanBePutBack()
    {
        using var folder = new TempFolder();
        var file = folder.Write(@"junk\old.bin", 1000);

        var outcome = MakeCleaner(folder).MoveToRecycleBin(new[] { (file, 1000L) });
        var record = Assert.Single(outcome.Moved);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(record.TrashedPath));
        Assert.Equal(1000, outcome.MovedSize);
        Assert.Equal(new[] { record }, MakeCleaner(folder).History());

        var restored = MakeCleaner(folder).PutBack(new[] { record });
        Assert.Equal(new[] { record }, restored);
        Assert.True(File.Exists(file));
        Assert.Empty(MakeCleaner(folder).History());
    }

    [Fact]
    public void ProtectedAndMissingItemsAreSkipped()
    {
        using var folder = new TempFolder();
        var outcome = MakeCleaner(folder).MoveToRecycleBin(new[]
        {
            (@"C:\Windows\System32", 1L),
            (System.IO.Path.Combine(folder.Path, "gone.bin"), 1L),
        });
        Assert.Empty(outcome.Moved);
        Assert.Equal("Part of Windows", outcome.Skipped[0].Reason);
        Assert.Equal("No longer there", outcome.Skipped[1].Reason);
    }

    [Fact]
    public void ItemIsNotPutBackOverANewFile()
    {
        using var folder = new TempFolder();
        var file = folder.Write("a.bin", 10);
        var record = MakeCleaner(folder).MoveToRecycleBin(new[] { (file, 10L) }).Moved.Single();
        folder.Write("a.bin", 20);
        Assert.Empty(MakeCleaner(folder).PutBack(new[] { record }));
        Assert.Single(MakeCleaner(folder).History());
    }
}

public class RecycleBinInfoTests
{
    [Fact]
    public void ReadsWindows10InfoFiles()
    {
        var when = new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc);
        var entry = RecycleBinInfo.Parse(RecycleBinInfo.Build(@"C:\Users\Eric\Downloads\setup.exe", 12345, when));
        Assert.NotNull(entry);
        Assert.Equal(@"C:\Users\Eric\Downloads\setup.exe", entry!.OriginalPath);
        Assert.Equal(12345, entry.Size);
        Assert.Equal(when, entry.DeletedAt);
    }

    [Fact]
    public void ReadsWindows7InfoFiles()
    {
        var data = new byte[24 + 520];
        BitConverter.GetBytes(1L).CopyTo(data, 0);
        BitConverter.GetBytes(99L).CopyTo(data, 8);
        System.Text.Encoding.Unicode.GetBytes(@"D:\old.txt").CopyTo(data, 24);
        Assert.Equal(@"D:\old.txt", RecycleBinInfo.Parse(data)!.OriginalPath);
        Assert.Null(RecycleBinInfo.Parse(new byte[5]));
    }

    [Fact]
    public void PairsInfoAndItemNames()
    {
        var sep = System.IO.Path.DirectorySeparatorChar;
        var info = $"bin{sep}$IAB12CD.exe";
        Assert.Equal($"bin{sep}$RAB12CD.exe", RecycleBinInfo.ItemPathFor(info));
        Assert.Equal(info, RecycleBinInfo.InfoPathFor($"bin{sep}$RAB12CD.exe"));
    }
}

/// <summary>Moves a file through Windows' real Recycle Bin and back. Passes trivially away from
/// Windows, where there is no Recycle Bin.</summary>
public class WindowsRecycleBinTests
{
    [Fact]
    public void FileGoesToTheRecycleBinAndComesBack()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempFolder();
        var file = folder.Write(@"junk\old.log", 5000);
        var bin = new WindowsRecycleBin();

        var result = bin.Recycle(file);

        var recycled = Assert.IsType<RecycleResult.Recycled>(result);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(recycled.TrashedPath));
        var info = RecycleBinInfo.Read(RecycleBinInfo.InfoPathFor(recycled.TrashedPath));
        Assert.NotNull(info);

        var record = new TrashRecord(info!.OriginalPath, recycled.TrashedPath, 5000, DateTime.UtcNow);
        Assert.True(bin.Restore(record));
        Assert.True(File.Exists(record.OriginalPath));
        Assert.False(File.Exists(RecycleBinInfo.InfoPathFor(recycled.TrashedPath)));
    }

    [Fact]
    public void FolderGoesToTheRecycleBinAndComesBack()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempFolder();
        folder.Write(@"cache\a.bin", 100);
        folder.Write(@"cache\sub\b.bin", 100);
        var cache = System.IO.Path.Combine(folder.Path, "cache");
        var cleaner = new Cleaner(new WindowsRecycleBin(), new PathContext(@"C:\Users\Nobody"), System.IO.Path.Combine(folder.Path, "log.json"));

        var outcome = cleaner.MoveToRecycleBin(new[] { (cache, 200L) });

        var record = Assert.Single(outcome.Moved);
        Assert.False(Directory.Exists(cache));
        Assert.Single(cleaner.PutBack(new[] { record }));
        Assert.True(File.Exists(System.IO.Path.Combine(cache, "sub", "b.bin")));
    }
}
