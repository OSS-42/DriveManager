namespace DriveManager.Core.Tests;

/// <summary>Builds fake scanned trees from a list of file paths and sizes, so rules can be
/// tested without touching the disk.</summary>
internal static class TreeBuilder
{
    public const string Home = @"C:\Users\Eric";
    public static readonly PathContext Context = new(Home);

    private sealed class Folder
    {
        public readonly Dictionary<string, Folder> Folders = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<(string Name, long Size)> Files = new();
    }

    /// <summary>A tree rooted at <paramref name="root"/>. Paths are relative to the root; a path
    /// ending in a backslash is an empty folder.</summary>
    public static FileNode Build(string root, params (string Path, long Size)[] files)
    {
        var top = new Folder();
        foreach (var (path, size) in files)
        {
            var parts = path.Split('\\');
            var folder = top;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (!folder.Folders.TryGetValue(parts[i], out var next)) folder.Folders[parts[i]] = next = new Folder();
                folder = next;
            }
            if (parts[^1].Length > 0) folder.Files.Add((parts[^1], size));
        }
        var node = FileNode.Create(root, true);
        Fill(node, top);
        Sort(node);
        return node;
    }

    private static void Fill(FileNode node, Folder folder)
    {
        foreach (var (name, child) in folder.Folders)
        {
            var childNode = FileNode.Create(name, true);
            Fill(childNode, child);
            node.Add(childNode);
        }
        foreach (var (name, size) in folder.Files) node.Add(FileNode.Create(name, false, size));
    }

    private static void Sort(FileNode node) => node.SortBySize();

    /// <summary>A home-folder tree on drive C:.</summary>
    public static FileNode Home_(params (string Path, long Size)[] files) =>
        Build(@"C:\", files.Select(f => (@"Users\Eric\" + f.Path, f.Size)).ToArray());

    public static List<Suggestion> Run(FileNode root, string? onlyRule = null, Func<string, DateTime?>? dates = null, DateTime? now = null,
        IEnumerable<CleanupRule>? rules = null)
    {
        var chosen = rules ?? SuggestionEngine.DefaultRules.Where(r => onlyRule == null || r.Id == onlyRule);
        return SuggestionEngine.Suggestions(root, chosen, Context, now ?? new DateTime(2026, 12, 1), dates ?? (_ => new DateTime(2020, 1, 1))).ToList();
    }

    public static List<string> Paths(Suggestion? suggestion) =>
        suggestion?.Items.Select(i => i.Path).Order(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>();

    public const long MB = 1_000_000;
}
