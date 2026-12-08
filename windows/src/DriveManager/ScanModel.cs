using System.Diagnostics;
using System.IO;
using System.Windows;
using DriveManager.Core;

namespace DriveManager;

/// <summary>
/// The state of the window: the current scan and what is selected in it. The folder tree and
/// the sunburst both read and change the selection here, which keeps them in sync: an item
/// selected in one is highlighted in the other.
/// </summary>
public sealed class ScanModel
{
    public enum Phase { Idle, Scanning, Done }

    /// <summary>Items moved to the Recycle Bin in one go, kept so the move can be undone.</summary>
    public sealed record TrashBatch(IReadOnlyList<TrashBatch.Item> Items, IReadOnlyList<SkippedItem> Skipped)
    {
        public sealed record Item(TrashRecord Record, FileNode Node, FileNode Parent);
        public long Size => Items.Sum(i => i.Record.Size);
    }

    /// <summary>A visible line of the folder tree. Kept per node so the list keeps its selection.</summary>
    public sealed class Row
    {
        public FileNode Node { get; }
        public int Depth { get; set; }
        public Row(FileNode node) => Node = node;
    }

    /// <summary>How many rings the sunburst draws around its center.</summary>
    public const int Rings = 4;

    /// <summary>The scan, the tree or the suggestions changed: everything redraws.</summary>
    public event Action? ContentChanged;
    /// <summary>The selection, the focus or the sunburst's center changed.</summary>
    public event Action? SelectionChanged;
    /// <summary>Files counted so far while scanning.</summary>
    public event Action<int>? ScanProgress;

    public Phase State { get; private set; } = Phase.Idle;
    public string? ScanningPath { get; private set; }
    public ScanResult? Result { get; private set; }
    /// <summary>The drive or folder scanned last, for Refresh.</summary>
    public string? LastScanPath { get; private set; }

    private readonly HashSet<FileNode> selection = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<FileNode> expanded = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FileNode, Row> rowCache = new(ReferenceEqualityComparer.Instance);

    /// <summary>The item clicked last. The path bar and the sunburst's label show it.</summary>
    public FileNode? Focus { get; private set; }
    /// <summary>The folder at the middle of the sunburst.</summary>
    public FileNode? Center { get; private set; }
    /// <summary>The last move to the Recycle Bin, until it is undone or dismissed.</summary>
    public TrashBatch? LastTrash { get; private set; }

    /// <summary>Junk found by the cleanup rules, largest first.</summary>
    public IReadOnlyList<Suggestion> Suggestions { get; private set; } = Array.Empty<Suggestion>();
    /// <summary>Windows files found by "Check Windows files", null until it has run.</summary>
    public IReadOnlyList<Suggestion>? SystemSuggestions { get; private set; }
    public IReadOnlyList<CommandItem> CommandItems { get; private set; } = Array.Empty<CommandItem>();
    public bool IsCheckingSystem { get; private set; }
    public HealthScore? Health { get; private set; }
    private HealthInput? healthInput;
    private long? weeklyGrowth;

    public SettingsStore Settings { get; } = new();
    public PathContext Context { get; } = PathContext.Current();
    private readonly Cleaner cleaner;

    public ScanModel()
    {
        cleaner = new Cleaner(new WindowsRecycleBin(), Context);
        Settings.Changed += RefreshInsights;
    }

    public bool IsScanning => State == Phase.Scanning;

    /// <summary>Selected items, without those inside another selected folder, so nothing is
    /// listed or counted twice.</summary>
    public IReadOnlyList<FileNode> SelectedItems => selection
        .Where(node => !node.Ancestors.Any(selection.Contains))
        .OrderByDescending(n => n.Size)
        .ToList();

    public bool HasSelection => selection.Count > 0;
    public bool IsSelected(FileNode node) => selection.Contains(node);

    /// <summary>Whether the last scan covered the system drive, where Windows files are.</summary>
    public bool ScannedSystemDrive =>
        Result != null && PathText.Same(PathText.Normalize(Result.Root.Name), PathText.Normalize(Context.SystemDrive + @"\"));

    /// <summary>Scans the last drive or folder again, to see the effect of changes made
    /// outside DriveManager, such as emptying the Recycle Bin.</summary>
    public void Rescan()
    {
        if (LastScanPath != null && !IsScanning) Scan(LastScanPath);
    }

    public async void Scan(string path)
    {
        if (IsScanning) return;
        LastScanPath = path;
        State = Phase.Scanning;
        ScanningPath = path;
        Result = null;
        selection.Clear();
        expanded.Clear();
        rowCache.Clear();
        Focus = null;
        Center = null;
        LastTrash = null;
        Suggestions = Array.Empty<Suggestion>();
        SystemSuggestions = null;
        CommandItems = Array.Empty<CommandItem>();
        Health = null;
        healthInput = null;
        ContentChanged?.Invoke();

        var scanner = new Scanner();
        var dispatcher = Application.Current.Dispatcher;
        scanner.Progress += count => dispatcher.BeginInvoke(() => ScanProgress?.Invoke(count));
        ScanResult result;
        try
        {
            result = await Task.Run(() => scanner.Scan(path));
        }
        catch (Exception error)
        {
            State = Result == null ? Phase.Idle : Phase.Done;
            ContentChanged?.Invoke();
            MessageBox.Show($"Could not scan {path}: {error.Message}", "DriveManager", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Result = result;
        Center = result.Root;
        expanded.Add(result.Root);
        weeklyGrowth = null;
        if (result.ScannedWholeVolume && result.Volume is { } volume)
        {
            weeklyGrowth = new ScanHistory(AppFolder.File("scan-history.json")).Record(volume.Used);
        }
        State = Phase.Done;
        RefreshInsights();
    }

    /// <summary>Selects an item, or with <paramref name="adding"/> adds it to the selection (or
    /// takes it out if it is already in). The tree opens down to the item and the sunburst moves
    /// only if the item is outside the rings it shows.</summary>
    public void Select(FileNode node, bool adding = false)
    {
        if (adding)
        {
            if (!selection.Remove(node)) selection.Add(node);
        }
        else
        {
            selection.Clear();
            selection.Add(node);
        }
        Focus = node;
        var opened = RevealInTree(node);
        if (!IsShownInSunburst(node)) Center = node.Parent ?? node;
        if (opened) ContentChanged?.Invoke(); else SelectionChanged?.Invoke();
    }

    /// <summary>Takes the tree's selection and shows the newly picked item in the sunburst.</summary>
    public void SetSelection(IReadOnlyCollection<FileNode> nodes)
    {
        var added = nodes.FirstOrDefault(n => !selection.Contains(n));
        selection.Clear();
        selection.UnionWith(nodes);
        if (added != null)
        {
            Focus = added;
            if (!IsShownInSunburst(added)) Center = added.Parent ?? added;
        }
        else if (Focus != null && !selection.Contains(Focus))
        {
            Focus = nodes.FirstOrDefault();
        }
        SelectionChanged?.Invoke();
    }

    /// <summary>Puts a folder at the middle of the sunburst and opens it in the tree.</summary>
    public void ZoomInto(FileNode node)
    {
        if (!node.IsDirectory) return;
        Center = node;
        Focus = node;
        RevealInTree(node);
        expanded.Add(node);
        ContentChanged?.Invoke();
    }

    /// <summary>Centers the sunburst one folder up.</summary>
    public void GoUp()
    {
        if (Center?.Parent is { } parent) ZoomInto(parent);
    }

    public void ClearSelection()
    {
        selection.Clear();
        SelectionChanged?.Invoke();
    }

    public void Deselect(FileNode node)
    {
        selection.Remove(node);
        SelectionChanged?.Invoke();
    }

    /// <summary>Adds every item of a suggestion to the selection, or takes them all out when
    /// they are all in already.</summary>
    public void ToggleSelection(Suggestion suggestion)
    {
        if (suggestion.Items.All(selection.Contains))
        {
            foreach (var item in suggestion.Items) selection.Remove(item);
        }
        else
        {
            selection.UnionWith(suggestion.Items);
            Focus = suggestion.Items.FirstOrDefault();
        }
        SelectionChanged?.Invoke();
    }

    /// <summary>Score points gained by removing a suggestion's items.</summary>
    public int Points(Suggestion suggestion) =>
        healthInput == null ? 0 : HealthScore.Points(suggestion, healthInput, Settings.Weights);

    public IReadOnlyList<FileNode> SafeItems =>
        Suggestions.Where(s => s.Rule.Level == SafetyLevel.Safe).SelectMany(s => s.Items).ToList();

    public void MoveSelectionToRecycleBin() => MoveToRecycleBin(SelectedItems);

    public void CleanAllSafe() => MoveToRecycleBin(SafeItems);

    /// <summary>Moves items to the Recycle Bin and takes them out of the tree. Protected items
    /// stay where they are and are listed as skipped.</summary>
    private void MoveToRecycleBin(IReadOnlyList<FileNode> items)
    {
        var byPath = new Dictionary<string, FileNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items) byPath.TryAdd(item.Path, item);
        TrashOutcome outcome;
        using (new WaitCursor())
        {
            outcome = cleaner.MoveToRecycleBin(items.Select(i => (i.Path, i.Size)).ToList());
        }
        var moved = new List<TrashBatch.Item>();
        foreach (var record in outcome.Moved)
        {
            if (!byPath.TryGetValue(record.OriginalPath, out var node) || node.Parent is not { } parent) continue;
            if (Center != null && (Center == node || Center.Ancestors.Contains(node))) Center = parent;
            if (Focus != null && (Focus == node || Focus.Ancestors.Contains(node))) Focus = parent;
            node.Detach();
            moved.Add(new TrashBatch.Item(record, node, parent));
        }
        // Drop what left the tree, including items inside a moved folder.
        if (Result?.Root is { } root)
        {
            selection.RemoveWhere(node => node != root && node.Root != root);
        }
        LastTrash = new TrashBatch(moved, outcome.Skipped);
        RefreshInsights();
    }

    /// <summary>Puts the last batch back from the Recycle Bin and into the tree.</summary>
    public void UndoLastTrash()
    {
        if (LastTrash is not { } batch) return;
        var restored = cleaner.PutBack(batch.Items.Select(i => i.Record).ToList()).ToHashSet();
        foreach (var item in batch.Items.Where(i => restored.Contains(i.Record)))
        {
            item.Parent.Reattach(item.Node);
        }
        LastTrash = null;
        RefreshInsights();
    }

    public void DismissLastTrash()
    {
        LastTrash = null;
        ContentChanged?.Invoke();
    }

    /// <summary>Looks for Windows files worth removing: the system rules over the scanned tree,
    /// plus items that only Windows' own tools should remove.</summary>
    public async void CheckSystemFiles()
    {
        if (Result is not { } result || IsCheckingSystem) return;
        IsCheckingSystem = true;
        SystemSuggestions = SuggestionEngine.Suggestions(result.Root, Settings.ActiveSystemRules, Context);
        ContentChanged?.Invoke();
        var usage = await Task.Run(() => SystemChecks.RestorePointUsage(Context));
        CommandItems = SystemChecks.Find(result.Root, Context, usage);
        IsCheckingSystem = false;
        ContentChanged?.Invoke();
    }

    /// <summary>Runs the cleanup rules over the tree and scores the drive.</summary>
    private void RefreshInsights()
    {
        if (Result is not { } result)
        {
            ContentChanged?.Invoke();
            return;
        }
        Suggestions = SuggestionEngine.Suggestions(result.Root, Settings.ActiveRules, Context);
        if (SystemSuggestions != null)
        {
            SystemSuggestions = SuggestionEngine.Suggestions(result.Root, Settings.ActiveSystemRules, Context);
        }
        if (result.Volume is { } volume)
        {
            var drive = PathText.Normalize(Path.GetPathRoot(result.Root.Name) ?? Context.SystemDrive + @"\");
            var housekeeping = new[] { PathText.Join(drive, "$Recycle.Bin"), Context.Home + @"\Downloads" }
                .Select(p => result.Root.Descendant(p)?.Size ?? 0)
                .Sum();
            var input = new HealthInput(volume.TotalCapacity, volume.Available, Suggestions, housekeeping, weeklyGrowth);
            healthInput = input;
            Health = new HealthScore(input, Settings.Weights);
        }
        else
        {
            healthInput = null;
            Health = null;
        }
        ContentChanged?.Invoke();
    }

    /// <summary>Opens the parents of an item in the tree. True when one was closed.</summary>
    private bool RevealInTree(FileNode node)
    {
        var opened = false;
        foreach (var ancestor in node.Ancestors) opened |= expanded.Add(ancestor);
        return opened;
    }

    /// <summary>True when the item is one of the sunburst's rings around its center.</summary>
    private bool IsShownInSunburst(FileNode node)
    {
        if (Center == null) return false;
        var depth = 0;
        for (FileNode? item = node; item != null; item = item.Parent)
        {
            if (item == Center) return depth is >= 1 and <= Rings;
            depth++;
        }
        return false;
    }

    public bool IsExpanded(FileNode node) => expanded.Contains(node);

    public void Toggle(FileNode node)
    {
        if (!expanded.Remove(node)) expanded.Add(node);
        ContentChanged?.Invoke();
    }

    /// <summary>The tree's visible lines: the root, then the children of every open folder,
    /// largest first.</summary>
    public List<Row> Rows()
    {
        var rows = new List<Row>();
        if (Result?.Root is { } root) AddRows(root, 0, rows);
        return rows;
    }

    private void AddRows(FileNode node, int depth, List<Row> rows)
    {
        if (!rowCache.TryGetValue(node, out var row)) rowCache[node] = row = new Row(node);
        row.Depth = depth;
        rows.Add(row);
        if (!expanded.Contains(node)) return;
        foreach (var child in node.Children) AddRows(child, depth + 1, rows);
    }

    /// <summary>Shows items in File Explorer, one window per folder.</summary>
    public static void ShowInExplorer(IEnumerable<FileNode> nodes)
    {
        foreach (var node in nodes.GroupBy(n => n.Parent).Select(g => g.First()).Take(5))
        {
            try
            {
                var path = node.Path;
                Process.Start(new ProcessStartInfo("explorer.exe", node.Parent == null ? $"\"{path}\"" : $"/select,\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
            catch (Exception)
            {
                // Explorer not reachable: nothing more to do.
            }
        }
    }
}

/// <summary>Shows the busy cursor while it lives.</summary>
internal sealed class WaitCursor : IDisposable
{
    private readonly System.Windows.Input.Cursor? previous = System.Windows.Input.Mouse.OverrideCursor;

    public WaitCursor() => System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;

    public void Dispose() => System.Windows.Input.Mouse.OverrideCursor = previous;
}
