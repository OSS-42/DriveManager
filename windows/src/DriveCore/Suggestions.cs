using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriveManager.Core;

/// <summary>How sure DriveManager is that removing an item is harmless.</summary>
[JsonConverter(typeof(SafetyLevelConverter))]
public enum SafetyLevel
{
    /// <summary>Rebuilt or downloaded again on demand, such as caches and logs.</summary>
    Safe,
    /// <summary>Usually not needed any more, but worth a look first.</summary>
    Review,
    /// <summary>Possibly important to you: look at each item before removing it.</summary>
    Careful,
}

/// <summary>Reads and writes levels as "safe", "review" and "careful", as in the Mac rules files.</summary>
public sealed class SafetyLevelConverter : JsonStringEnumConverter<SafetyLevel>
{
    public SafetyLevelConverter() : base(JsonNamingPolicy.CamelCase, allowIntegerValues: false) { }
}

/// <summary>A plain-language explanation, shown behind the "?" button.</summary>
public sealed record Explanation(
    [property: JsonPropertyName("what")] string What,
    [property: JsonPropertyName("why")] string Why,
    [property: JsonPropertyName("how")] string How);

/// <summary>
/// One kind of junk: where to look for it and how safe it is to remove.
/// Each path may start with <c>~</c> for the user's folder or use variables such as
/// <c>%LOCALAPPDATA%</c>, and any part of it may use <c>*</c> and <c>?</c> wildcards.
/// A <c>**</c> part stands for any number of folders, hidden ones aside, as in <c>~/**/*.apk</c>.
/// Paths may use <c>/</c> or <c>\</c>, and compare without case.
/// </summary>
public sealed record CleanupRule
{
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
    [JsonPropertyName("detail")] public required string Detail { get; init; }
    [JsonPropertyName("level")] public required SafetyLevel Level { get; init; }
    [JsonPropertyName("paths")] public required IReadOnlyList<string> Paths { get; init; }
    /// <summary>Items smaller than this are left out.</summary>
    [JsonPropertyName("minSize")] public long? MinSize { get; init; }
    /// <summary>Items changed more recently than this many days ago are left out.</summary>
    [JsonPropertyName("minAgeDays")] public int? MinAgeDays { get; init; }
    /// <summary>Paths, in the same form as <see cref="Paths"/>, whose contents this rule skips.</summary>
    [JsonPropertyName("exceptPaths")] public IReadOnlyList<string>? ExceptPaths { get; init; }
    /// <summary>Leaves out the most recently changed item of each kind in each folder.</summary>
    [JsonPropertyName("keepNewest")] public bool? KeepNewest { get; init; }
    [JsonPropertyName("explain")] public Explanation? Explain { get; init; }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IReadOnlyList<CleanupRule> ParseList(string json) =>
        JsonSerializer.Deserialize<List<CleanupRule>>(json, JsonOptions) ?? new List<CleanupRule>();
}

/// <summary>Items one rule found, and their total size.</summary>
public sealed class Suggestion
{
    public CleanupRule Rule { get; }
    public IReadOnlyList<FileNode> Items { get; }
    public string Id => Rule.Id;
    public long Size => Items.Sum(item => item.Size);

    public Suggestion(CleanupRule rule, IReadOnlyList<FileNode> items)
    {
        Rule = rule;
        Items = items;
    }
}

/// <summary>Finds junk in a scanned tree by matching it against cleanup rules.</summary>
public static class SuggestionEngine
{
    /// <summary>Parts of the user's folder that hold their own work. Nothing in
    /// them is ever suggested, whatever a rule says.</summary>
    internal static IEnumerable<string> NeverSuggested(PathContext context, FileNode? root)
    {
        var home = context.Home;
        var folders = new List<string>
        {
            home + @"\Documents", home + @"\Desktop", home + @"\Pictures", home + @"\Videos", home + @"\Music",
            home + @"\OneDrive", home + @"\AppData\Local\Microsoft\Outlook", home + @"\AppData\Roaming\Microsoft\Outlook",
        };
        // Work and school OneDrive folders are named "OneDrive - Company".
        if (root?.Descendant(home) is { } homeNode)
        {
            folders.AddRange(homeNode.Children
                .Where(c => c.IsDirectory && c.Name.StartsWith("OneDrive", PathText.Comparison))
                .Select(c => home + @"\" + c.Name));
        }
        return folders;
    }

    /// <summary>The built-in rules.</summary>
    public static IReadOnlyList<CleanupRule> DefaultRules { get; } = CleanupRule.ParseList(BuiltInRules.UserRulesJson);

    /// <summary>Rules for files that belong to Windows, checked only on request.</summary>
    public static IReadOnlyList<CleanupRule> SystemRules { get; } = CleanupRule.ParseList(BuiltInRules.SystemRulesJson);

    /// <summary>The built-in rules, with any in the file at <paramref name="path"/> added.
    /// A rule in the file replaces the built-in rule with the same id.</summary>
    public static IReadOnlyList<CleanupRule> RulesWithOverrides(string path)
    {
        IReadOnlyList<CleanupRule> extra;
        try
        {
            if (!File.Exists(path)) return DefaultRules;
            extra = CleanupRule.ParseList(File.ReadAllText(path));
        }
        catch (Exception)
        {
            return DefaultRules;
        }
        var ids = extra.Select(r => r.Id).ToHashSet();
        return DefaultRules.Where(r => !ids.Contains(r.Id)).Concat(extra).ToList();
    }

    /// <summary>Suggestions for the tree under <paramref name="root"/>, largest first.
    /// An item matched by several rules goes to the first of them.</summary>
    public static IReadOnlyList<Suggestion> Suggestions(
        FileNode root,
        IEnumerable<CleanupRule> rules,
        PathContext context,
        DateTime? now = null,
        Func<string, DateTime?>? modificationDate = null)
    {
        var when = now ?? DateTime.UtcNow;
        var changed = modificationDate ?? ModificationDate;
        var separator = root.Separator;
        var blocked = NeverSuggested(context, root).Select(p => PathText.Normalize(p, separator)).ToList();
        var claimed = new HashSet<FileNode>(ReferenceEqualityComparer.Instance);
        var suggestions = new List<Suggestion>();

        foreach (var rule in rules)
        {
            var excepted = new HashSet<FileNode>(
                (rule.ExceptPaths ?? Array.Empty<string>()).SelectMany(p => Matches(context.Expand(p), root)),
                ReferenceEqualityComparer.Instance);
            var items = new List<FileNode>();
            var found = new HashSet<FileNode>(ReferenceEqualityComparer.Instance);
            foreach (var pattern in rule.Paths)
            {
                foreach (var node in Matches(context.Expand(pattern), root))
                {
                    var path = node.Path;
                    if (node.Size <= 0 || node.Size < (rule.MinSize ?? 0)) continue;
                    if (claimed.Contains(node) || found.Contains(node) || IsInside(node, claimed)) continue;
                    if (excepted.Contains(node) || IsInside(node, excepted)) continue;
                    if (Protection.Reason(path, context) != null) continue;
                    if (blocked.Any(folder => PathText.IsAtOrInside(path, folder, separator))) continue;
                    if (rule.MinAgeDays is { } days)
                    {
                        if (changed(path) is not { } date || (when - date).TotalDays < days) continue;
                    }
                    found.Add(node);
                    items.Add(node);
                }
            }
            if (rule.KeepNewest == true) items = WithoutNewest(items, changed);
            foreach (var node in items) claimed.Add(node);
            if (items.Count > 0)
            {
                suggestions.Add(new Suggestion(rule, items.OrderByDescending(i => i.Size).ToList()));
            }
        }
        return suggestions.OrderByDescending(s => s.Size).ToList();
    }

    public static DateTime? ModificationDate(string path)
    {
        try
        {
            if (File.Exists(path)) return File.GetLastWriteTimeUtc(path);
            if (Directory.Exists(path)) return Directory.GetLastWriteTimeUtc(path);
        }
        catch (Exception)
        {
            // Unreadable: treated as unknown.
        }
        return null;
    }

    /// <summary>Nodes under <paramref name="root"/> whose path matches <paramref name="pattern"/>.</summary>
    internal static List<FileNode> Matches(string pattern, FileNode root)
    {
        var separator = root.Separator;
        pattern = PathText.Normalize(pattern, separator);
        var rootPath = root.Name;
        var prefix = rootPath.EndsWith(separator) ? rootPath : rootPath + separator;
        if (!pattern.StartsWith(prefix, PathText.Comparison)) return new List<FileNode>();
        var parts = pattern[prefix.Length..].Split(separator, StringSplitOptions.RemoveEmptyEntries);
        var level = new List<FileNode> { root };
        foreach (var part in parts)
        {
            if (part == "**")
            {
                level = level.SelectMany(folder => new[] { folder }.Concat(VisibleFolders(folder))).ToList();
                continue;
            }
            level = level.SelectMany(folder => folder.Children.Where(child => PathText.Matches(part, child.Name))).ToList();
            if (level.Count == 0) break;
        }
        return level;
    }

    /// <summary>Every folder below <paramref name="folder"/>, leaving out hidden ones
    /// (names starting with a dot) and what is in them.</summary>
    private static IEnumerable<FileNode> VisibleFolders(FileNode folder) =>
        folder.Children
            .Where(c => c.IsDirectory && !c.Name.StartsWith('.'))
            .SelectMany(c => new[] { c }.Concat(VisibleFolders(c)));

    /// <summary><paramref name="items"/> without the most recently changed one of each
    /// extension in each folder.</summary>
    private static List<FileNode> WithoutNewest(List<FileNode> items, Func<string, DateTime?> modificationDate)
    {
        var newest = new HashSet<FileNode>(ReferenceEqualityComparer.Instance);
        foreach (var group in items.GroupBy(n => (n.Parent, System.IO.Path.GetExtension(n.Name).ToLowerInvariant())))
        {
            var latest = group.MaxBy(n => modificationDate(n.Path) ?? DateTime.MinValue);
            if (latest != null) newest.Add(latest);
        }
        return items.Where(n => !newest.Contains(n)).ToList();
    }

    private static bool IsInside(FileNode node, HashSet<FileNode> folders) => node.Ancestors.Any(folders.Contains);
}
