namespace Csq.Loading;

internal static class SolutionLocator
{
    public static string Locate(string workingDirectory, string? explicitPath)
    {
        if (explicitPath is not null)
        {
            var full = Path.GetFullPath(explicitPath, workingDirectory);
            if (!File.Exists(full) || !IsSolution(full))
                throw new CsqException($"error: no .sln or .slnx file at {full}");
            return full;
        }

        var solutions = Paths.FindGitRoot(workingDirectory) is { } root
            ? FindShallowest(root)
            : FindNearestAbove(workingDirectory);

        return solutions switch
        {
            [] => throw new CsqException($"error: no .sln or .slnx found from {workingDirectory}; pass --solution <path>"),
            [var only] => only,
            _ => throw new CsqException(
                "error: several solutions at the same level; pass --solution <path>:\n" +
                string.Join('\n', solutions.Select(s => " " + Paths.ForDisplay(s, workingDirectory)))),
        };
    }

    public static bool HasSeveral(string root) => SolutionsByDepth(root).SelectMany(level => level).Skip(1).Any();

    private static List<string> FindShallowest(string root) => SolutionsByDepth(root).FirstOrDefault() ?? [];

    private static List<string> FindNearestAbove(string directory)
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            if (SolutionsIn(current.FullName) is { Count: > 0 } found)
                return found;
        }
        return [];
    }

    private static IEnumerable<List<string>> SolutionsByDepth(string root)
    {
        List<string> level = [root];
        while (level.Count > 0)
        {
            var solutions = level.SelectMany(SolutionsIn).Order(StringComparer.Ordinal).ToList();
            if (solutions.Count > 0)
                yield return solutions;
            level = level.SelectMany(DiskScanner.SourceDirectoriesIn).ToList();
        }
    }

    private static List<string> SolutionsIn(string directory) =>
        Directory.EnumerateFiles(directory, "*.sln*").Where(IsSolution).ToList();

    private static bool IsSolution(string path) => Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".slnx";
}
