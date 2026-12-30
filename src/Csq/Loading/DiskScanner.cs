namespace Csq.Loading;

internal readonly record struct FileStamp(long WriteTicks, long Length)
{
    public static FileStamp? Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc.Ticks, info.Length) : null;
    }
}

/// <summary>The files on disk that decide what a solution contains.</summary>
internal sealed class DiskScan
{
    public HashSet<string> Sources { get; } = new(Paths.Comparer);
    public HashSet<string> Markup { get; } = new(Paths.Comparer);
    public Dictionary<string, FileStamp> BuildInputs { get; } = new(Paths.Comparer);
}

internal static class DiskScanner
{
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = true };

    public static DiskScan Scan(IEnumerable<string> roots)
    {
        var scan = new DiskScan();
        var pending = new Stack<string>(roots);
        while (pending.TryPop(out var directory))
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", Everything))
                Classify(file, scan);
            foreach (var child in SourceDirectoriesIn(directory))
                pending.Push(child);
        }
        return scan;
    }

    /// <summary>Child directories that can hold source: not hidden, not packages, not build output.</summary>
    public static IEnumerable<string> SourceDirectoriesIn(string directory)
    {
        var isProjectDirectory = Directory.EnumerateFiles(directory, "*.*proj", Everything).Any();
        foreach (var child in new DirectoryInfo(directory).EnumerateDirectories("*", Everything))
        {
            if (child.Name.StartsWith('.') || child.Name == "node_modules" || child.LinkTarget is not null)
                continue;
            if (isProjectDirectory && child.Name.ToLowerInvariant() is "bin" or "obj")
                continue;
            yield return child.FullName;
        }
    }

    private static void Classify(FileInfo file, DiskScan scan)
    {
        var extension = file.Extension.ToLowerInvariant();
        if (extension is ".cs")
            scan.Sources.Add(file.FullName);
        else if (extension is ".razor" or ".cshtml")
            scan.Markup.Add(file.FullName);
        else if (IsBuildInput(file.Name.ToLowerInvariant(), extension) && FileStamp.Of(file.FullName) is { } stamp)
            scan.BuildInputs[file.FullName] = stamp;
    }

    private static bool IsBuildInput(string name, string extension) =>
        extension is ".csproj" or ".props" or ".targets" or ".projitems" or ".editorconfig" or ".globalconfig"
        || name is "global.json" or "nuget.config";
}
