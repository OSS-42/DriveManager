using System.Text.Json;
using System.Text.Json.Nodes;

namespace DriveManager.Core;

/// <summary>
/// Where DriveManager keeps its files: <c>%LOCALAPPDATA%\DriveManager</c>, holding
/// <c>settings.json</c>, <c>rules.json</c>, <c>trash-log.json</c> and <c>scan-history.json</c>.
/// </summary>
public static class AppFolder
{
    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DriveManager");

    public static string File(string name) => System.IO.Path.Combine(Path, name);
}

/// <summary>What the Settings window changes, kept in <c>settings.json</c>, next to
/// <c>rules.json</c>. Keys this class does not know are kept when it saves.</summary>
public sealed class SettingsStore
{
    public string SettingsPath { get; }
    public string RulesPath { get; }

    public HealthWeights Weights { get; private set; }
    /// <summary>Ids of the cleanup rules turned off.</summary>
    public IReadOnlySet<string> DisabledRules => disabled;
    private HashSet<string> disabled;

    /// <summary>Raised after every change, so the window can redo its suggestions.</summary>
    public event Action? Changed;

    public SettingsStore(string? folder = null)
    {
        var root = folder ?? AppFolder.Path;
        SettingsPath = System.IO.Path.Combine(root, "settings.json");
        RulesPath = System.IO.Path.Combine(root, "rules.json");
        Weights = HealthWeights.Load(SettingsPath);
        disabled = new HashSet<string>(ReadStored()?["disabledRules"]?.AsArray()
            .Select(n => n?.GetValue<string>() ?? "").Where(s => s.Length > 0) ?? Enumerable.Empty<string>());
    }

    /// <summary>Custom rules from rules.json, with the built-in ones they don't replace,
    /// minus the rules turned off.</summary>
    public IReadOnlyList<CleanupRule> ActiveRules =>
        SuggestionEngine.RulesWithOverrides(RulesPath).Where(r => !disabled.Contains(r.Id)).ToList();

    public IReadOnlyList<CleanupRule> ActiveSystemRules =>
        SuggestionEngine.SystemRules.Where(r => !disabled.Contains(r.Id)).ToList();

    public void SetWeights(HealthWeights weights)
    {
        Weights = weights;
        Save();
    }

    public void SetEnabled(string ruleId, bool enabled)
    {
        if (enabled) disabled.Remove(ruleId); else disabled.Add(ruleId);
        Save();
    }

    /// <summary>Asks listeners to read rules.json again after it was edited.</summary>
    public void ReloadRules() => Changed?.Invoke();

    /// <summary>The path of rules.json, creating it with an empty list first.</summary>
    public string EnsureRulesFile()
    {
        if (!System.IO.File.Exists(RulesPath))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RulesPath)!);
            System.IO.File.WriteAllText(RulesPath, "[]\n");
        }
        return RulesPath;
    }

    private JsonObject? ReadStored()
    {
        try
        {
            return JsonNode.Parse(System.IO.File.ReadAllText(SettingsPath)) as JsonObject;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Save()
    {
        var stored = ReadStored() ?? new JsonObject();
        stored["healthWeights"] = JsonSerializer.SerializeToNode(Weights);
        stored["disabledRules"] = new JsonArray(disabled.Order(StringComparer.Ordinal).Select(id => (JsonNode)JsonValue.Create(id)!).ToArray());
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsPath)!);
        System.IO.File.WriteAllText(SettingsPath, stored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Changed?.Invoke();
    }
}
