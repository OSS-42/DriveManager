namespace DriveManager.Core;

/// <summary>One ring segment of a sunburst chart.</summary>
/// <param name="Node">The item the segment stands for.</param>
/// <param name="Depth">1 for the center's children, 2 for their children, and so on.</param>
/// <param name="Start">Where the segment starts, as a fraction of a full turn (0 to 1).</param>
/// <param name="End">Where the segment ends, as a fraction of a full turn.</param>
/// <param name="Branch">Index of the center's child this segment descends from, for coloring.</param>
public sealed record SunburstSegment(FileNode Node, int Depth, double Start, double End, int Branch);

/// <summary>Computes the rings of a sunburst chart around a folder.</summary>
public static class SunburstLayout
{
    /// <summary>Segments for everything below <paramref name="center"/>, down to
    /// <paramref name="maxDepth"/> rings. Items smaller than <paramref name="minFraction"/>
    /// of a full turn are left out, and so is everything inside them.</summary>
    public static List<SunburstSegment> Segments(FileNode center, int maxDepth = 4, double minFraction = 0.002)
    {
        var segments = new List<SunburstSegment>();
        if (center.Size <= 0 || maxDepth <= 0) return segments;
        var start = 0.0;
        for (var branch = 0; branch < center.Children.Count; branch++)
        {
            var child = center.Children[branch];
            var span = (double)child.Size / center.Size;
            // Children are sorted largest first, so the rest are smaller still.
            if (span < minFraction) break;
            Add(child, 1, start, span, branch, maxDepth, minFraction, segments);
            start += span;
        }
        return segments;
    }

    private static void Add(FileNode node, int depth, double start, double span, int branch,
        int maxDepth, double minFraction, List<SunburstSegment> segments)
    {
        segments.Add(new SunburstSegment(node, depth, start, start + span, branch));
        if (depth >= maxDepth || node.Size <= 0) return;
        var childStart = start;
        foreach (var child in node.Children)
        {
            var childSpan = span * child.Size / node.Size;
            if (childSpan < minFraction) break;
            Add(child, depth + 1, childStart, childSpan, branch, maxDepth, minFraction, segments);
            childStart += childSpan;
        }
    }
}
