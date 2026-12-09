using Xunit;
using static DriveManager.Core.Tests.TreeBuilder;

namespace DriveManager.Core.Tests;

public class FileNodeTests
{
    [Fact]
    public void PathsSizesAndLookup()
    {
        var root = Build(@"C:\", (@"Users\Eric\a.bin", 10), (@"Users\Eric\b\c.bin", 5));
        var file = root.Descendant(@"c:\users\eric\B\C.BIN");
        Assert.NotNull(file);
        Assert.Equal(@"C:\Users\Eric\b\c.bin", file!.Path);
        Assert.Equal(15, root.Size);
        Assert.Equal(2, root.FileCount);
        Assert.Same(root, root.Descendant(@"C:\"));
        Assert.Null(root.Descendant(@"D:\x"));
    }

    [Fact]
    public void DetachAndReattachKeepTotals()
    {
        var root = Build(@"C:\", (@"Data\big.bin", 100), (@"Data\small.bin", 1), (@"Data\mid.bin", 50));
        var data = root.Child("Data")!;
        var mid = data.Child("mid.bin")!;
        mid.Detach();
        Assert.Equal(101, root.Size);
        Assert.Equal(2, root.FileCount);
        Assert.Null(mid.Parent);
        data.Reattach(mid);
        Assert.Equal(151, root.Size);
        Assert.Equal(new[] { "big.bin", "mid.bin", "small.bin" }, data.Children.Select(c => c.Name));
    }
}

public class ProtectionTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\drivers", "Part of Windows")]
    [InlineData(@"C:\Windows\WinSxS", "Part of Windows")]
    [InlineData(@"C:\Windows\Installer\abc.msi", "Part of Windows")]
    [InlineData(@"C:\Windows", "Part of Windows")]
    [InlineData(@"C:\pagefile.sys", "Used by Windows as memory")]
    [InlineData(@"C:\Program Files\App", "Installed programs: uninstall them in Settings > Apps")]
    [InlineData(@"C:\", "A whole drive; pick what is inside instead")]
    [InlineData(@"D:\", "A whole drive; pick what is inside instead")]
    [InlineData(@"C:\Users\Eric\Documents", "Holds other files; pick what is inside instead")]
    [InlineData(@"c:\users\eric\appdata\local", "Holds other files; pick what is inside instead")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21\$R1.txt", "The Recycle Bin: empty it instead")]
    public void ProtectedItems(string path, string reason) =>
        Assert.Equal(reason, Protection.Reason(path, Context));

    [Theory]
    [InlineData(@"C:\Users\Eric\AppData\Local\Temp\x.tmp")]
    [InlineData(@"C:\Users\Eric\Documents\old.zip")]
    [InlineData(@"C:\Windows\Temp\x.tmp")]
    [InlineData(@"C:\Windows\SoftwareDistribution\Download\abc")]
    [InlineData(@"D:\Games\old")]
    public void MovableItems(string path) => Assert.Null(Protection.Reason(path, Context));
}

public class HealthScoreTests
{
    private static Suggestion Junk(long size, SafetyLevel level, string id = "junk")
    {
        var root = Build(@"C:\", (@"junk\" + id, size));
        var rule = new CleanupRule { Id = id, Title = id, Detail = "", Level = level, Paths = new[] { "x" } };
        return new Suggestion(rule, new[] { root.Child("junk")!.Child(id)! });
    }

    [Fact]
    public void EmptyHealthyDriveScoresFull()
    {
        var score = new HealthScore(new HealthInput(1000, 500, Array.Empty<Suggestion>(), 0, null));
        Assert.Equal(100, score.Value);
        Assert.Equal("Your drive is in good shape.", score.Note);
    }

    [Fact]
    public void FullDriveLosesFreeSpacePoints()
    {
        var score = new HealthScore(new HealthInput(1000, 50, Array.Empty<Suggestion>(), 0, null));
        Assert.Equal(10, (int)score.Parts[0].Points);
        Assert.Equal(70, score.Value);
        Assert.StartsWith("Your drive is nearly full", score.Note);
    }

    [Fact]
    public void JunkIsWeightedByLevelAndShowsPoints()
    {
        var safe = Junk(50, SafetyLevel.Safe, "a");
        var careful = Junk(50, SafetyLevel.Careful, "b");
        var input = new HealthInput(1000, 500, new[] { safe, careful }, 0, null);
        var score = new HealthScore(input);
        // 62.5 weighted bytes of a 100-byte allowance: 30 * 0.375 points left.
        Assert.Equal(11.25, score.Parts[1].Points, 3);
        Assert.Equal(15, HealthScore.Points(safe, input));
        Assert.Equal(4, HealthScore.Points(careful, input));
    }

    [Fact]
    public void FillingSpeedAndHousekeeping()
    {
        var score = new HealthScore(new HealthInput(1000, 500, Array.Empty<Suggestion>(), 50, 20));
        Assert.Equal(0, score.Parts[2].Points);
        Assert.Equal(0, score.Parts[3].Points);
        Assert.Equal("Recycle Bin and Downloads", score.Parts[3].Name);
    }

    [Fact]
    public void WeightsLoadFromSettings()
    {
        var folder = Directory.CreateTempSubdirectory("DriveCoreSettings").FullName;
        try
        {
            var store = new SettingsStore(folder);
            Assert.Equal(40, store.Weights.FreeSpace);
            var changed = 0;
            store.Changed += () => changed++;
            store.SetWeights(store.Weights with { FreeSpace = 50, Suggestions = 20 });
            store.SetEnabled("logs", false);
            store.SetEnabled("temp-files", false);
            store.SetEnabled("logs", true);
            Assert.Equal(4, changed);

            var again = new SettingsStore(folder);
            Assert.Equal(50, again.Weights.FreeSpace);
            Assert.Equal(15, again.Weights.Trend);
            Assert.Equal(new[] { "temp-files" }, again.DisabledRules);
            Assert.DoesNotContain(again.ActiveRules, r => r.Id == "temp-files");
            Assert.Equal(50, HealthWeights.Load(again.SettingsPath).FreeSpace);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void ScanHistoryMeasuresWeeklyGrowth()
    {
        var folder = Directory.CreateTempSubdirectory("DriveCoreHistory").FullName;
        try
        {
            var history = new ScanHistory(Path.Combine(folder, "h.json"));
            var start = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
            Assert.Null(history.Record(1000, start));
            Assert.Null(history.Record(1100, start.AddHours(5)));
            Assert.Equal(7000, history.Record(3000, start.AddDays(2)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData(0, "Zero KB")]
    [InlineData(500, "500 bytes")]
    [InlineData(2048, "2 KB")]
    [InlineData(1_610_612_736, "1.5 GB")]
    [InlineData(500L * 1024 * 1024 * 1024, "500 GB")]
    public void BytesReadLikeFileExplorer(long count, string text) => Assert.Equal(text, Format.Bytes(count));
}

public class SunburstLayoutTests
{
    [Fact]
    public void SegmentsSplitTheTurnBySize()
    {
        var root = Build(@"C:\", (@"a\x", 60), (@"a\y", 20), (@"b", 20));
        var segments = SunburstLayout.Segments(root);
        var a = segments.Single(s => s.Node.Name == "a");
        Assert.Equal((0.0, 0.8, 1, 0), (a.Start, a.End, a.Depth, a.Branch));
        var y = segments.Single(s => s.Node.Name == "y");
        Assert.Equal(2, y.Depth);
        Assert.Equal(0.6, y.Start, 6);
        Assert.Equal(1, segments.Single(s => s.Node.Name == "b").Branch);
    }

    [Fact]
    public void TinyItemsAndDeepRingsAreLeftOut()
    {
        var root = Build(@"C:\", (@"big\1\2\3\4\5", 100_000), (@"tiny", 1));
        var segments = SunburstLayout.Segments(root, maxDepth: 3);
        Assert.Equal(3, segments.Max(s => s.Depth));
        Assert.DoesNotContain(segments, s => s.Node.Name == "tiny");
    }
}

public class SystemChecksTests
{
    [Fact]
    public void FindsWindowsToolItemsInTheTree()
    {
        var root = Build(@"C:\", (@"Windows.old\Windows\x", 20_000), (@"hiberfil.sys", 8_000), (@"Windows\WinSxS\amd64_x\y.dll", 9_000),
            (@"$Windows.~BT\Sources\z", 3_000), (@"Windows\System32\k.dll", 1));
        var items = SystemChecks.Find(root, Context, "2.1 GB (1%)");
        Assert.Equal(new[] { "previous-windows", "component-store", "hibernation", "upgrade-leftovers", "restore-points" }, items.Select(i => i.Id));
        Assert.Equal("powercfg /hibernate off", items.Single(i => i.Id == "hibernation").Command);
        Assert.Contains("2.1 GB (1%)", items.Single(i => i.Id == "restore-points").Detail);
    }

    [Fact]
    public void NothingFoundOnACleanTree()
    {
        var root = Build(@"C:\", (@"Users\Eric\a", 10));
        Assert.Empty(SystemChecks.Find(root, Context));
    }

    [Fact]
    public void ReadsRestorePointUsage()
    {
        const string output = """
        vssadmin 1.1 - Volume Shadow Copy Service administrative command-line tool

        Shadow Copy Storage association
           For volume: (C:)\\?\Volume{1234}\
           Shadow Copy Storage volume: (C:)\\?\Volume{1234}\
           Used Shadow Copy Storage space: 3.24 GB (1%)
           Allocated Shadow Copy Storage space: 3.9 GB (1%)
           Maximum Shadow Copy Storage space: 47.6 GB (10%)
        """;
        Assert.Equal("3.24 GB (1%)", SystemChecks.ParseShadowStorage(output));
        Assert.Null(SystemChecks.ParseShadowStorage(output.Replace("3.24 GB", "0 bytes")));
        Assert.Null(SystemChecks.ParseShadowStorage("No items found that satisfy the query."));
        Assert.Equal("1,5 GB (1%)", SystemChecks.ParseShadowStorage("Espace utilisé : 1,5 GB (1%)\nEspace alloué : 2 GB (1%)"));
    }
}
