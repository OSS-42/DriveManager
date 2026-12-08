using System.Text.RegularExpressions;

namespace DriveManager.Core;

/// <summary>Path helpers that compare without case, as Windows does.</summary>
public static class PathText
{
    public const StringComparison Comparison = StringComparison.OrdinalIgnoreCase;

    /// <summary>The path with every <c>/</c> and <c>\</c> turned into <paramref name="separator"/>
    /// and no trailing separator, except for a drive root such as <c>C:\</c> or <c>/</c>.</summary>
    public static string Normalize(string path, char separator = '\\')
    {
        var text = path.Replace('/', separator).Replace('\\', separator);
        while (text.Length > 1 && text.EndsWith(separator) && !IsDriveRoot(text, separator))
        {
            text = text[..^1];
        }
        return text;
    }

    private static bool IsDriveRoot(string path, char separator) =>
        path.Length == 3 && path[1] == ':' && path[2] == separator;

    public static bool Same(string a, string b) => string.Equals(a, b, Comparison);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool IsAtOrInside(string path, string folder, char separator = '\\')
    {
        path = Normalize(path, separator);
        folder = Normalize(folder, separator);
        if (Same(path, folder)) return true;
        var prefix = folder.EndsWith(separator) ? folder : folder + separator;
        return path.StartsWith(prefix, Comparison);
    }

    public static string Join(string parent, string name, char separator = '\\') =>
        parent.EndsWith(separator) ? parent + name : parent + separator + name;

    /// <summary>The part after the last separator.</summary>
    public static string LastComponent(string path)
    {
        var index = path.TrimEnd('\\', '/').LastIndexOfAny(new[] { '\\', '/' });
        return index < 0 ? path : path.TrimEnd('\\', '/')[(index + 1)..];
    }

    /// <summary>Whether <paramref name="name"/> matches a pattern with <c>*</c> and <c>?</c>
    /// wildcards, without case.</summary>
    public static bool Matches(string pattern, string name)
    {
        if (!HasWildcard(pattern)) return Same(pattern, name);
        var regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static bool HasWildcard(string part) => part.Contains('*') || part.Contains('?');
}

/// <summary>Where the user's folders are, so rules and protection can name them.
/// Rule paths may start with <c>~</c> for the user's folder and may use
/// <c>%LOCALAPPDATA%</c>-style variables.</summary>
public sealed class PathContext
{
    /// <summary>The user's folder, such as <c>C:\Users\Eric</c>.</summary>
    public string Home { get; }
    private readonly Dictionary<string, string> variables;

    public PathContext(string home, IDictionary<string, string>? variables = null)
    {
        Home = PathText.Normalize(home);
        this.variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (variables != null)
        {
            foreach (var (key, value) in variables) this.variables[key] = value;
        }
        // Fill in what a test or a stripped environment leaves out.
        Set("USERPROFILE", Home);
        Set("LOCALAPPDATA", Home + @"\AppData\Local");
        Set("APPDATA", Home + @"\AppData\Roaming");
        Set("TEMP", Variable("LOCALAPPDATA") + @"\Temp");
        Set("SystemDrive", Home.Length >= 2 && Home[1] == ':' ? Home[..2] : "C:");
        Set("SystemRoot", Variable("SystemDrive") + @"\Windows");
        Set("ProgramData", Variable("SystemDrive") + @"\ProgramData");
        Set("ProgramFiles", Variable("SystemDrive") + @"\Program Files");
        Set("ProgramFiles(x86)", Variable("SystemDrive") + @"\Program Files (x86)");
    }

    private void Set(string key, string value)
    {
        if (!variables.TryGetValue(key, out var existing) || string.IsNullOrEmpty(existing))
        {
            variables[key] = value;
        }
    }

    public string Variable(string name) => variables.TryGetValue(name, out var value) ? PathText.Normalize(value) : "";

    public string SystemDrive => Variable("SystemDrive");
    public string SystemRoot => Variable("SystemRoot");

    /// <summary>The folders of the user running DriveManager.</summary>
    public static PathContext Current()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "USERPROFILE", "LOCALAPPDATA", "APPDATA", "TEMP", "SystemDrive", "SystemRoot", "ProgramData", "ProgramFiles", "ProgramFiles(x86)" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value)) values[name] = value;
        }
        return new PathContext(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), values);
    }

    /// <summary>The pattern with <c>~</c> and variables replaced, using <c>\</c> as separator.</summary>
    public string Expand(string pattern)
    {
        var text = pattern;
        if (text == "~") text = Home;
        else if (text.StartsWith("~/") || text.StartsWith("~\\")) text = Home + text[1..];
        text = Regex.Replace(text, "%([^%]+)%", match =>
        {
            var value = Variable(match.Groups[1].Value);
            return value.Length > 0 ? value : match.Value;
        });
        return PathText.Normalize(text);
    }
}
