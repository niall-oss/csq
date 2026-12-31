using Csq.Loading;

namespace Csq.Query;

/// <summary>The parts that every list of search results has in common.</summary>
internal static class Listing
{
    public const int MaxShown = 20;

    public static string Heading(CurrentSolution current, string symbol, int count, string noun)
    {
        var place = current.OthersInRepository ? $" in {Path.GetFileName(current.SolutionPath)}" : "";
        return $"{symbol}  {count} {noun}{(count == 1 ? "" : "s")}{place}\n";
    }

    /// <param name="projectNames">The project of each result that wasn't shown.</param>
    public static string Rest(IReadOnlyCollection<string> projectNames)
    {
        if (projectNames.Count == 0)
            return "";
        var byProject = projectNames.GroupBy(name => name)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {g.Count()}");
        return $"+{projectNames.Count} more (--all): {string.Join(", ", byProject)}\n";
    }
}
