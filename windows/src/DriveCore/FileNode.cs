namespace DriveManager.Core;

/// <summary>
/// A file or folder found by a scan, with the space it takes on disk.
/// A folder's <see cref="Size"/> and <see cref="FileCount"/> include everything inside it.
/// Nodes are built by <see cref="Scanner"/> and are not changed after the scan returns,
/// except by <see cref="Detach"/> and <see cref="Reattach"/> after a move to the Recycle Bin.
/// </summary>
public sealed class FileNode
{
    private readonly List<FileNode> children = new();

    /// <summary>The item's name. For the scan's root this is the full path, such as <c>C:\</c>.</summary>
    public string Name { get; }
    public bool IsDirectory { get; }
    /// <summary>Bytes allocated on disk. For a folder, the total of everything inside it.</summary>
    public long Size { get; private set; }
    /// <summary>Number of files inside a folder, or 1 for a file.</summary>
    public int FileCount { get; private set; }
    /// <summary>Children, largest first once the scan has finished.</summary>
    public IReadOnlyList<FileNode> Children => children;
    public FileNode? Parent { get; private set; }

    internal FileNode(string name, bool isDirectory, long size = 0, int fileCount = 0)
    {
        Name = name;
        IsDirectory = isDirectory;
        Size = size;
        FileCount = fileCount;
    }

    /// <summary>A folder or file for building trees in tests and tools.</summary>
    public static FileNode Create(string name, bool isDirectory, long size = 0) =>
        new(name, isDirectory, size, isDirectory ? 0 : 1);

    /// <summary>The path separator of this tree: <c>\</c> for Windows paths, <c>/</c> otherwise.</summary>
    public char Separator => Root.Name.Contains('\\') ? '\\' : '/';

    public FileNode Root
    {
        get
        {
            var node = this;
            while (node.Parent is { } parent) node = parent;
            return node;
        }
    }

    /// <summary>Adds a finished child and adds its totals to this node.</summary>
    public void Add(FileNode child)
    {
        child.Parent = this;
        children.Add(child);
        Size += child.Size;
        FileCount += child.FileCount;
    }

    internal void SortBySize()
    {
        children.Sort((a, b) => b.Size.CompareTo(a.Size));
        foreach (var child in children)
        {
            if (child.IsDirectory) child.SortBySize();
        }
    }

    /// <summary>The child with this name, if any. Names compare without case, as on Windows.</summary>
    public FileNode? Child(string name) =>
        children.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The item at <paramref name="path"/> inside this tree, if the scan found it.
    /// <paramref name="path"/> is a full path starting with the root's own path.</summary>
    public FileNode? Descendant(string path)
    {
        var separator = Separator;
        path = PathText.Normalize(path, separator);
        if (string.Equals(path.TrimEnd(separator), Name.TrimEnd(separator), StringComparison.OrdinalIgnoreCase)) return this;
        var prefix = Name.EndsWith(separator) ? Name : Name + separator;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        FileNode? node = this;
        foreach (var part in path[prefix.Length..].Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            node = node?.Child(part);
        }
        return node;
    }

    /// <summary>The item's full path, built from the scan's root.</summary>
    public string Path
    {
        get
        {
            var names = new List<string>();
            for (FileNode? node = this; node != null; node = node.Parent) names.Add(node.Name);
            names.Reverse();
            var rootPath = names[0];
            if (names.Count == 1) return rootPath;
            var separator = Separator;
            var rest = string.Join(separator, names.Skip(1));
            return rootPath.EndsWith(separator) ? rootPath + rest : rootPath + separator + rest;
        }
    }

    /// <summary>Every folder above this item, nearest first.</summary>
    public IEnumerable<FileNode> Ancestors
    {
        get
        {
            for (var node = Parent; node != null; node = node.Parent) yield return node;
        }
    }

    /// <summary>Takes this item out of its folder, as after moving it to the Recycle Bin,
    /// and takes its size and file count off every folder above it.</summary>
    public void Detach()
    {
        if (Parent is not { } parent) return;
        parent.children.Remove(this);
        for (FileNode? folder = parent; folder != null; folder = folder.Parent)
        {
            folder.Size -= Size;
            folder.FileCount -= FileCount;
        }
        Parent = null;
    }

    /// <summary>Puts a detached item back into this folder, as after an undo, keeping
    /// the children sorted and adding its totals to every folder above.</summary>
    public void Reattach(FileNode child)
    {
        child.Parent = this;
        var index = children.FindIndex(c => c.Size < child.Size);
        children.Insert(index < 0 ? children.Count : index, child);
        for (FileNode? folder = this; folder != null; folder = folder.Parent)
        {
            folder.Size += child.Size;
            folder.FileCount += child.FileCount;
        }
    }

    public override string ToString() => Path;
}
