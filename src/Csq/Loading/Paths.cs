namespace Csq.Loading;

internal static class Paths
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static StringComparison Comparison { get; } =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public static bool IsUnder(string path, string directory) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, Comparison);

    /// <summary>Whether a path is the given one, or ends in it from the start of a folder or file name.</summary>
    public static bool EndsWith(string path, string end)
    {
        var native = end.Replace('/', Path.DirectorySeparatorChar);
        return Comparer.Equals(path, native) || path.EndsWith(Path.DirectorySeparatorChar + native, Comparison);
    }

    public static string ForDisplay(string path, string baseDirectory) =>
        Path.GetRelativePath(baseDirectory, path).Replace('\\', '/');

    public static string? FindGitRoot(string directory)
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            var git = Path.Combine(current.FullName, ".git");
            // In a linked worktree .git is a file.
            if (Directory.Exists(git) || File.Exists(git))
                return current.FullName;
        }
        return null;
    }
}
