using Xunit;
using static DriveManager.Core.Tests.TreeBuilder;

namespace DriveManager.Core.Tests;

/// <summary>Each built-in rule against a fake folder tree.</summary>
public class RuleTests
{
    [Fact]
    public void BuiltInRulesLoadAndEachHasAnExplanation()
    {
        Assert.NotEmpty(SuggestionEngine.DefaultRules);
        Assert.NotEmpty(SuggestionEngine.SystemRules);
        foreach (var rule in SuggestionEngine.DefaultRules.Concat(SuggestionEngine.SystemRules))
        {
            Assert.NotNull(rule.Explain);
            Assert.False(string.IsNullOrWhiteSpace(rule.Explain!.What), rule.Id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Explain.Why), rule.Id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Explain.How), rule.Id);
        }
        var ids = SuggestionEngine.DefaultRules.Concat(SuggestionEngine.SystemRules).Select(r => r.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void TempFilesOlderThanTwoDays()
    {
        var root = Home_((@"AppData\Local\Temp\old.tmp", 5 * MB), (@"AppData\Local\Temp\new.tmp", 5 * MB),
            (@"AppData\Local\Temp\setup\big.cab", 50 * MB));
        var now = new DateTime(2026, 12, 1);
        var found = Run(root, "temp-files", dates: p => p.EndsWith("new.tmp") ? now.AddHours(-3) : now.AddDays(-10), now: now);
        Assert.Equal(new[] { @"C:\Users\Eric\AppData\Local\Temp\old.tmp", @"C:\Users\Eric\AppData\Local\Temp\setup" }, Paths(found.Single()));
    }

    [Fact]
    public void BrowserCachesPerProfile()
    {
        var root = Home_(
            (@"AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\f_0001", 200 * MB),
            (@"AppData\Local\Google\Chrome\User Data\Profile 1\Code Cache\js\a", 30 * MB),
            (@"AppData\Local\Google\Chrome\User Data\Default\Bookmarks", 1 * MB),
            (@"AppData\Local\Microsoft\Edge\User Data\Default\Cache\Cache_Data\x", 80 * MB),
            (@"AppData\Local\Mozilla\Firefox\Profiles\abc.default\cache2\entries\y", 40 * MB),
            (@"AppData\Local\Google\Chrome\User Data\Default\GPUCache\tiny", 1 * MB));
        var found = Run(root, "browser-caches").Single();
        Assert.Equal(new[]
        {
            @"C:\Users\Eric\AppData\Local\Google\Chrome\User Data\Default\Cache",
            @"C:\Users\Eric\AppData\Local\Google\Chrome\User Data\Profile 1\Code Cache",
            @"C:\Users\Eric\AppData\Local\Microsoft\Edge\User Data\Default\Cache",
            @"C:\Users\Eric\AppData\Local\Mozilla\Firefox\Profiles\abc.default\cache2",
        }, Paths(found));
        Assert.Equal(SafetyLevel.Safe, found.Rule.Level);
    }

    [Fact]
    public void AppCachesOfElectronApps()
    {
        var root = Home_(
            (@"AppData\Roaming\Slack\Cache\Cache_Data\a", 120 * MB),
            (@"AppData\Roaming\Code\CachedData\b", 60 * MB),
            (@"AppData\Roaming\Slack\storage\keep", 500 * MB),
            (@"AppData\Local\Packages\Microsoft.Teams_8wekyb\LocalCache\c", 90 * MB),
            (@"AppData\Roaming\discord\Cache\small", 2 * MB));
        var found = Run(root, "app-caches").Single();
        Assert.Equal(new[]
        {
            @"C:\Users\Eric\AppData\Local\Packages\Microsoft.Teams_8wekyb\LocalCache",
            @"C:\Users\Eric\AppData\Roaming\Code\CachedData",
            @"C:\Users\Eric\AppData\Roaming\Slack\Cache",
        }, Paths(found));
    }

    [Fact]
    public void BrowserCachesAreClaimedBeforeGenericAppCaches()
    {
        var root = Home_((@"AppData\Local\Google\Chrome\User Data\Default\Cache\x", 200 * MB));
        var found = Run(root);
        Assert.Equal("browser-caches", found.Single().Id);
    }

    [Fact]
    public void GraphicsCaches()
    {
        var root = Home_((@"AppData\Local\D3DSCache\0a1b\data", 300 * MB), (@"AppData\Local\NVIDIA\DXCache\c", 200 * MB),
            (@"AppData\Local\NVIDIA\Settings\s", 200 * MB));
        Assert.Equal(new[] { @"C:\Users\Eric\AppData\Local\D3DSCache\0a1b", @"C:\Users\Eric\AppData\Local\NVIDIA\DXCache" },
            Paths(Run(root, "graphics-caches").Single()));
    }

    [Fact]
    public void CrashReports()
    {
        var root = Home_((@"AppData\Local\CrashDumps\app.exe.1234.dmp", 400 * MB),
            (@"AppData\Local\Microsoft\Windows\WER\ReportArchive\AppCrash_x\Report.wer", 2 * MB));
        Assert.Equal(2, Run(root, "crash-reports").Single().Items.Count);
    }

    [Fact]
    public void ThumbnailCache()
    {
        var root = Home_((@"AppData\Local\Microsoft\Windows\Explorer\thumbcache_256.db", 90 * MB),
            (@"AppData\Local\Microsoft\Windows\Explorer\ExplorerStartupLog.etl", 9 * MB));
        Assert.Equal(new[] { @"C:\Users\Eric\AppData\Local\Microsoft\Windows\Explorer\thumbcache_256.db" },
            Paths(Run(root, "thumbnail-cache").Single()));
    }

    [Fact]
    public void PackageCaches()
    {
        var root = Home_((@"AppData\Local\npm-cache\_cacache\content\a", 300 * MB), (@".gradle\caches\modules\b", 900 * MB),
            (@".nuget\packages\newtonsoft.json\c", 200 * MB), (@".gradle\wrapper\dists\d", 300 * MB), (@".cache\tiny\e", 1 * MB));
        Assert.Equal(new[]
        {
            @"C:\Users\Eric\.gradle\caches",
            @"C:\Users\Eric\.nuget\packages",
            @"C:\Users\Eric\AppData\Local\npm-cache\_cacache",
        }, Paths(Run(root, "package-caches").Single()));
    }

    [Fact]
    public void OldDownloadsNeedAgeAndSize()
    {
        var root = Home_((@"Downloads\movie.mkv", 900 * MB), (@"Downloads\fresh.mkv", 900 * MB), (@"Downloads\note.pdf", 1 * MB));
        var now = new DateTime(2026, 12, 1);
        var found = Run(root, "old-downloads", dates: p => p.EndsWith("fresh.mkv") ? now.AddDays(-5) : now.AddDays(-200), now: now);
        Assert.Equal(new[] { @"C:\Users\Eric\Downloads\movie.mkv" }, Paths(found.Single()));
        Assert.Equal(SafetyLevel.Review, found.Single().Rule.Level);
    }

    [Fact]
    public void Installers()
    {
        var root = Home_((@"Downloads\ChromeSetup.EXE", 20 * MB), (@"Downloads\tool.msi", 30 * MB), (@"Downloads\win.iso", 5000 * MB),
            (@"Downloads\photo.jpg", 20 * MB));
        var now = new DateTime(2026, 12, 1);
        var found = Run(root, "installers", dates: _ => now, now: now).Single();
        Assert.Equal(3, found.Items.Count);
        Assert.DoesNotContain(found.Items, i => i.Name == "photo.jpg");
    }

    [Fact]
    public void OldAppBuildsKeepTheNewestAndSkipAppData()
    {
        var root = Home_((@"Projects\app\build\app-1.0.apk", 30 * MB), (@"Projects\app\build\app-1.1.apk", 30 * MB),
            (@"Projects\app\build\app-1.1.aab", 30 * MB), (@"AppData\Local\Android\cache\x.apk", 30 * MB),
            (@".hidden\old.apk", 30 * MB));
        var found = Run(root, "old-app-builds", dates: p => p.Contains("1.1") ? new DateTime(2026, 1, 1) : new DateTime(2025, 1, 1));
        Assert.Equal(new[] { @"C:\Users\Eric\Projects\app\build\app-1.0.apk" }, Paths(found.Single()));
    }

    [Fact]
    public void AndroidEmulatorsAreCareful()
    {
        var root = Home_((@".android\avd\Pixel_7.avd\userdata.img", 3000 * MB));
        var found = Run(root, "android-emulators").Single();
        Assert.Equal(SafetyLevel.Careful, found.Rule.Level);
    }

    [Fact]
    public void DeviceBackups()
    {
        var root = Home_((@"AppData\Roaming\Apple Computer\MobileSync\Backup\00008110-abc\Manifest.db", 8000 * MB),
            (@"Apple\MobileSync\Backup\00008120-def\Manifest.db", 6000 * MB));
        Assert.Equal(2, Run(root, "device-backups").Single().Items.Count);
    }

    [Fact]
    public void NothingInYourOwnFoldersIsSuggested()
    {
        var rule = new CleanupRule
        {
            Id = "everything", Title = "t", Detail = "d", Level = SafetyLevel.Safe,
            Paths = new[] { "~/*", "~/OneDrive - Contoso/*", "~/Documents/*" },
        };
        var root = Home_((@"Documents\thesis.docx", 5 * MB), (@"Desktop\a.txt", 5 * MB), (@"OneDrive - Contoso\b.xlsx", 5 * MB),
            (@"Pictures\c.jpg", 5 * MB), (@"Projects\d.bin", 5 * MB), (@"NTUSER.DAT", 5 * MB));
        var found = Run(root, rules: new[] { rule }).Single();
        Assert.Equal(new[] { @"C:\Users\Eric\Projects" }, Paths(found));
    }

    [Fact]
    public void RulesFileAddsAndReplacesRulesById()
    {
        var folder = Directory.CreateTempSubdirectory("DriveCoreRules").FullName;
        try
        {
            var path = Path.Combine(folder, "rules.json");
            File.WriteAllText(path, """
            [
              { "id": "logs", "title": "Mine", "detail": "d", "level": "review", "paths": ["~/logs/*"] },
              { "id": "installers", "title": "Replaced", "detail": "d", "level": "careful", "paths": ["~/Downloads/*.exe"] }
            ]
            """);
            var rules = SuggestionEngine.RulesWithOverrides(path);
            Assert.Equal(SuggestionEngine.DefaultRules.Count + 1, rules.Count);
            Assert.Equal("Replaced", rules.Single(r => r.Id == "installers").Title);
            Assert.Equal(SafetyLevel.Review, rules.Single(r => r.Id == "logs").Level);

            File.WriteAllText(path, "not json");
            Assert.Equal(SuggestionEngine.DefaultRules.Count, SuggestionEngine.RulesWithOverrides(path).Count);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void SystemRulesFindWindowsJunkButNeverWindowsItself()
    {
        var root = Build(@"C:\",
            (@"Windows\Temp\old.log", 20 * MB),
            (@"Windows\SoftwareDistribution\Download\abc123\update.cab", 800 * MB),
            (@"Windows\Logs\CBS\CBS.log", 40 * MB),
            (@"Windows\MEMORY.DMP", 2000 * MB),
            (@"Windows\Minidump\120126-1.dmp", 2 * MB),
            (@"Windows\System32\big.dll", 900 * MB),
            (@"Windows\Installer\x.msi", 900 * MB));
        var found = Run(root, rules: SuggestionEngine.SystemRules);
        var paths = found.SelectMany(s => s.Items).Select(i => i.Path).ToList();
        Assert.Contains(@"C:\Windows\Temp\old.log", paths);
        Assert.Contains(@"C:\Windows\SoftwareDistribution\Download\abc123", paths);
        Assert.Contains(@"C:\Windows\Logs\CBS", paths);
        Assert.Contains(@"C:\Windows\MEMORY.DMP", paths);
        Assert.Contains(@"C:\Windows\Minidump\120126-1.dmp", paths);
        Assert.DoesNotContain(paths, p => p.Contains("System32") || p.Contains("Installer"));
    }

    [Fact]
    public void PatternsUseEitherSlashAndIgnoreCase()
    {
        var root = Home_((@"APPDATA\LOCAL\crashdumps\A.DMP", 5 * MB));
        Assert.Single(Run(root, "crash-reports"));
        Assert.True(PathText.Matches("thumbcache_*.db", "THUMBCACHE_256.DB"));
        Assert.False(PathText.Matches("*.apk", "app.apks"));
        Assert.True(PathText.Matches("Install?.exe", "Install1.exe"));
        Assert.Equal(@"C:\Users\Eric\AppData\Local\Temp\x", Context.Expand("%LOCALAPPDATA%/Temp/x"));
        Assert.Equal(@"C:\Users\Eric\Downloads", Context.Expand("~/Downloads"));
    }
}
