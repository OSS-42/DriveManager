using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DriveManager.Core;

/// <summary>How many of the score's 100 points each part is worth. The <c>healthWeights</c>
/// key of <c>settings.json</c> can change them.</summary>
public sealed record HealthWeights
{
    [JsonPropertyName("freeSpace")] public double FreeSpace { get; init; } = 40;
    [JsonPropertyName("suggestions")] public double Suggestions { get; init; } = 30;
    [JsonPropertyName("trend")] public double Trend { get; init; } = 15;
    [JsonPropertyName("housekeeping")] public double Housekeeping { get; init; } = 15;

    public double Total => FreeSpace + Suggestions + Trend + Housekeeping;

    /// <summary>The weights in the settings file at <paramref name="path"/>, or the defaults.</summary>
    public static HealthWeights Load(string path)
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path))?["healthWeights"];
            return node?.Deserialize<HealthWeights>() ?? new HealthWeights();
        }
        catch (Exception)
        {
            return new HealthWeights();
        }
    }
}

/// <summary>What the health score is computed from.</summary>
public sealed record HealthInput(
    long Capacity,
    long Available, // free space on the drive
    IReadOnlyList<Suggestion> Suggestions,
    long Housekeeping, // space held by the Recycle Bin and the Downloads folder
    long? WeeklyGrowth); // how much used space grew per week since an earlier scan, if known

/// <summary>A 0-100 score of the disk's health, the parts it is made of, and one
/// sentence about what matters most.</summary>
public sealed class HealthScore
{
    public sealed record Part(string Name, double Points, double MaxPoints, string Help)
    {
        /// <summary>How full this part is, from 0 to 1.</summary>
        public double Ratio => MaxPoints > 0 ? Points / MaxPoints : 1;
    }

    public IReadOnlyList<Part> Parts { get; }
    public string Note { get; }
    public int Value => (int)Math.Round(ExactValue, MidpointRounding.AwayFromZero);
    private double ExactValue => Parts.Sum(p => p.Points);

    /// <summary>Free space at 20% of the disk or more earns all its points.</summary>
    internal const double ComfortableFreeShare = 0.20;
    /// <summary>Weighted junk at 10% of the disk or more earns no suggestion points.</summary>
    internal const double WorstJunkShare = 0.10;
    /// <summary>Recycle Bin and Downloads at 5% of the disk or more earn no housekeeping points.</summary>
    internal const double WorstHousekeepingShare = 0.05;
    /// <summary>Growth of 2% of the disk per week or more earns no trend points.</summary>
    internal const double WorstWeeklyGrowthShare = 0.02;

    /// <summary>How much each level's junk weighs: Careful items may well be wanted.</summary>
    internal static double Weight(SafetyLevel level) => level switch
    {
        SafetyLevel.Safe => 1,
        SafetyLevel.Review => 0.5,
        _ => 0.25,
    };

    public HealthScore(HealthInput input, HealthWeights? weights = null)
    {
        var w = weights ?? new HealthWeights();
        var capacity = (double)Math.Max(1, input.Capacity);
        var junk = input.Suggestions.Sum(s => s.Size * Weight(s.Rule.Level));
        var free = input.Available / capacity;

        var freePoints = w.FreeSpace * Math.Min(1, free / ComfortableFreeShare);
        var junkPoints = w.Suggestions * (1 - Math.Min(1, junk / (capacity * WorstJunkShare)));
        var housekeepingPoints = w.Housekeeping * (1 - Math.Min(1, input.Housekeeping / (capacity * WorstHousekeepingShare)));
        var trendPoints = input.WeeklyGrowth is { } growth
            ? w.Trend * (1 - Math.Min(1, Math.Max(0, growth) / (capacity * WorstWeeklyGrowthShare)))
            : w.Trend;

        Parts = new[]
        {
            new Part("Free space", freePoints, w.FreeSpace,
                "How much of the drive is free. Full points at 20% free or more."),
            new Part("Junk", junkPoints, w.Suggestions,
                "How much the suggestions below could free. Safe items count most."),
            new Part("Filling speed", trendPoints, w.Trend,
                "How fast used space goes up, compared with your scans of the last 30 days. Full points when the drive is not filling up, none at 2% of the drive per week."
                + (input.WeeklyGrowth == null ? " Not measured yet: it needs a scan of the whole drive from at least a day ago." : "")),
            new Part("Recycle Bin and Downloads", housekeepingPoints, w.Housekeeping,
                "How much sits in the Recycle Bin and Downloads. None left at 5% of the drive."),
        };
        Note = MakeNote(Parts, input);
    }

    /// <summary>How many points the score gains when a suggestion's items are removed
    /// (and the Recycle Bin emptied).</summary>
    public static int Points(Suggestion suggestion, HealthInput input, HealthWeights? weights = null)
    {
        var after = input with
        {
            Suggestions = input.Suggestions.Where(s => s.Id != suggestion.Id).ToList(),
            Available = input.Available + suggestion.Size,
        };
        var gain = new HealthScore(after, weights).ExactValue - new HealthScore(input, weights).ExactValue;
        return Math.Max(0, (int)Math.Round(gain, MidpointRounding.AwayFromZero));
    }

    private static string MakeNote(IReadOnlyList<Part> parts, HealthInput input)
    {
        var weakest = parts.MinBy(p => p.Ratio);
        if (weakest == null || weakest.Ratio >= 0.8) return "Your drive is in good shape.";
        return weakest.Name switch
        {
            "Free space" => $"Your drive is nearly full: only {Format.Bytes(input.Available)} free.",
            "Junk" => $"{Format.Bytes(input.Suggestions.Sum(s => s.Size))} of junk could go. Start with the Safe suggestions.",
            "Filling speed" => $"Your drive is filling up fast: {Format.Bytes(input.WeeklyGrowth ?? 0)} more used in a week.",
            _ => $"The Recycle Bin and Downloads hold {Format.Bytes(input.Housekeeping)}. Empty the Recycle Bin and sort Downloads.",
        };
    }
}

/// <summary>Used space recorded at each whole-drive scan, to tell how fast it grows.</summary>
public sealed class ScanHistory
{
    public sealed record Entry([property: JsonPropertyName("date")] DateTime Date, [property: JsonPropertyName("used")] long Used);

    private readonly string path;

    public ScanHistory(string path) => this.path = path;

    /// <summary>Adds today's figure and returns how much used space grew per week
    /// since the oldest scan of the last 30 days that is at least a day old.</summary>
    public long? Record(long used, DateTime? now = null)
    {
        var when = now ?? DateTime.UtcNow;
        var entries = Load().Where(e => (when - e.Date).TotalDays < 30).ToList();
        var reference = entries.FirstOrDefault(e => (when - e.Date).TotalDays >= 1);
        entries.Add(new Entry(when, used));
        Save(entries);
        if (reference == null) return null;
        var days = (when - reference.Date).TotalDays;
        return (long)((used - reference.Used) / days * 7);
    }

    private List<Entry> Load()
    {
        try
        {
            return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new List<Entry>();
        }
        catch (Exception)
        {
            return new List<Entry>();
        }
    }

    private void Save(List<Entry> entries)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(entries));
        }
        catch (Exception)
        {
            // History is a nicety: a scan still works without it.
        }
    }
}

/// <summary>Sizes and counts as people read them.</summary>
public static class Format
{
    /// <summary>Bytes the way File Explorer shows them: 1 KB is 1,024 bytes, so sizes
    /// match what Windows reports for the same files and drives.</summary>
    public static string Bytes(long count)
    {
        string[] units = { "bytes", "KB", "MB", "GB", "TB", "PB" };
        double value = Math.Abs(count);
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        var sign = count < 0 ? "-" : "";
        if (unit == 0) return count == 0 ? "Zero KB" : $"{sign}{value:0} bytes";
        var text = value >= 100 || unit == 1 ? value.ToString("0") : value.ToString("0.#");
        return $"{sign}{text} {units[unit]}";
    }

    public static string Number(long value) => value.ToString("N0");
}
