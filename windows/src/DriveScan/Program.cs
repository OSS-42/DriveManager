using System.Globalization;
using System.Security.Principal;
using System.Text.Json;
using DriveManager.Core;

const string Usage = """
Usage: drive-scan [path] [--depth N] [--top N] [--json]

Scans a folder (the whole system drive by default) and lists what takes the most space.
Run it from a Terminal opened as administrator to include folders only administrators can read.

  --depth N   how many folder levels to show (default 2)
  --top N     how many items to show per folder (default 10)
  --json      print the tree as JSON instead of a table
""";

static int Fail(string message)
{
    Console.Error.WriteLine(message + "\n\n" + Usage);
    return 2;
}

var path = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + Path.DirectorySeparatorChar;
if (!OperatingSystem.IsWindows()) path = "/";
var depth = 2;
var top = 10;
var json = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--depth":
            if (++i >= args.Length || !int.TryParse(args[i], out depth) || depth < 0) return Fail("--depth needs a number");
            break;
        case "--top":
            if (++i >= args.Length || !int.TryParse(args[i], out top) || top <= 0) return Fail("--top needs a number above 0");
            break;
        case "--json":
            json = true;
            break;
        case "-h" or "--help" or "/?":
            Console.WriteLine(Usage);
            return 0;
        default:
            if (args[i].StartsWith('-')) return Fail($"Unknown option {args[i]}");
            path = args[i] == "~" || args[i].StartsWith("~/") || args[i].StartsWith("~\\")
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + args[i][1..]
                : args[i];
            break;
    }
}

var result = new Scanner().Scan(path);
Console.WriteLine(json ? Report.Json(result, depth, top) : Report.Text(result, depth, top));
return 0;

/// <summary>Formats a scan result for the terminal.</summary>
static class Report
{
    public static string Text(ScanResult result, int depth, int top)
    {
        var lines = new List<string>
        {
            $"Scanned {result.Root.Name} in {result.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s",
            $"{Format.Bytes(result.TotalSize)} in {Format.Number(result.FileCount)} files",
        };
        if (result.Volume is { } volume)
        {
            lines.Add($"Drive {volume.Name}: {Format.Bytes(volume.TotalCapacity)} total, {Format.Bytes(volume.Used)} used, {Format.Bytes(volume.TotalFree)} free");
        }
        if (result.HiddenSize is { } hidden)
        {
            lines.Add($"{Format.Bytes(hidden)} used but not found in any file (restore points, file system records, unreadable folders)");
        }
        lines.Add("");
        lines.Add(Pad("Size", 10) + "  " + Pad("Share", 6) + "  " + Pad("Files", 10) + "  Name");
        AddRows(result.Root, 0, depth, top, result.TotalSize, lines);

        if (result.LinkedPaths.Count > 0)
        {
            lines.Add("");
            lines.Add($"Skipped {Format.Number(result.LinkedPaths.Count)} junctions, links and mounted drives (their content lives elsewhere).");
        }
        if (result.UnreadablePaths.Count > 0)
        {
            lines.Add("");
            lines.Add($"{Format.Number(result.UnreadablePaths.Count)} folders could not be read, so the totals are low.");
            if (OperatingSystem.IsWindows() && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                lines.Add("Run drive-scan from a Terminal opened as administrator (right-click Terminal, Run as administrator) to read them.");
            }
            foreach (var unreadable in result.UnreadablePaths.Take(5)) lines.Add("  " + unreadable);
            if (result.UnreadablePaths.Count > 5) lines.Add($"  and {Format.Number(result.UnreadablePaths.Count - 5)} more");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static void AddRows(FileNode node, int level, int depth, int top, long total, List<string> lines)
    {
        if (level >= depth) return;
        var indent = new string(' ', level * 2);
        foreach (var child in node.Children.Take(top))
        {
            var share = total > 0 ? (double)child.Size / total * 100 : 0;
            var name = child.IsDirectory ? child.Name + Path.DirectorySeparatorChar : child.Name;
            lines.Add(Pad(Format.Bytes(child.Size), 10, true) + "  "
                + Pad(share.ToString("0.0", CultureInfo.InvariantCulture) + "%", 6, true) + "  "
                + Pad(Format.Number(child.FileCount), 10, true) + "  " + indent + name);
            if (child.IsDirectory) AddRows(child, level + 1, depth, top, total, lines);
        }
        var rest = node.Children.Skip(top).ToList();
        if (rest.Count > 0)
        {
            lines.Add(Pad(Format.Bytes(rest.Sum(c => c.Size)), 10, true) + "  " + Pad("", 6) + "  " + Pad("", 10) + "  " + indent + $"({rest.Count} more)");
        }
    }

    private static string Pad(string text, int width, bool right = false) =>
        right ? text.PadLeft(width) : text.PadRight(width);

    private sealed record JsonNode(string Name, long Size, int Files, bool IsDirectory, List<JsonNode>? Children);

    private static JsonNode Node(FileNode node, int level, int depth, int top) =>
        new(node.Name, node.Size, node.FileCount, node.IsDirectory,
            node.IsDirectory && level < depth ? node.Children.Take(top).Select(c => Node(c, level + 1, depth, top)).ToList() : null);

    public static string Json(ScanResult result, int depth, int top) => JsonSerializer.Serialize(new
    {
        seconds = result.Duration.TotalSeconds,
        volumeTotal = result.Volume?.TotalCapacity,
        volumeUsed = result.Volume?.Used,
        volumeFree = result.Volume?.TotalFree,
        hiddenSize = result.HiddenSize,
        unreadablePaths = result.UnreadablePaths,
        linkedPaths = result.LinkedPaths,
        root = Node(result.Root, 0, depth, top),
    }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
}
