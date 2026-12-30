using System.Diagnostics;

namespace Csq.Loading;

internal static class PackageRestorer
{
    public static async Task RestoreIfNeededAsync(
        string solutionPath, string repositoryRoot, IReadOnlyList<string> projectPaths, DiskScan scan, Action<string> progress, CancellationToken cancellation)
    {
        if (!IsNeeded(repositoryRoot, projectPaths, scan))
            return;
        progress("csq: restoring packages first, so this query is slower");
        await RestoreAsync(solutionPath, cancellation);
    }

    /// <summary>Where a project's restore output is, or where it would be by default when there is none yet.</summary>
    public static string AssetsFileOf(string projectPath, string repositoryRoot)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        string[] places =
        [
            Path.Combine(directory, "obj"),
            Path.Combine(directory, ".godot", "mono", "temp", "obj"),
            Path.Combine(repositoryRoot, "artifacts", "obj", Path.GetFileNameWithoutExtension(projectPath)),
        ];
        var files = places.Select(place => Path.Combine(place, "project.assets.json")).ToList();
        return files.Where(File.Exists).MaxBy(File.GetLastWriteTimeUtc) ?? files[0];
    }

    private static bool IsNeeded(string repositoryRoot, IReadOnlyList<string> projectPaths, DiskScan scan)
    {
        var newestInput = scan.BuildInputs
            .Where(input => !input.Key.EndsWith("config", StringComparison.OrdinalIgnoreCase) || input.Key.EndsWith("nuget.config", StringComparison.OrdinalIgnoreCase))
            .Select(input => input.Value.WriteTicks)
            .DefaultIfEmpty()
            .Max();
        return projectPaths
            .Where(File.Exists)
            .Any(project => FileStamp.Of(AssetsFileOf(project, repositoryRoot)) is not { } assets || assets.WriteTicks < newestInput);
    }

    private static async Task RestoreAsync(string solutionPath, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo("dotnet", ["restore", solutionPath, "--disable-build-servers", "-nodeReuse:false", "-v:quiet"])
        {
            WorkingDirectory = Path.GetDirectoryName(solutionPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var errors = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        if (process.ExitCode == 0)
            return;

        var lines = (await output + "\n" + await errors).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var relevant = lines.Where(line => line.Contains("error", StringComparison.OrdinalIgnoreCase)).Distinct().Take(5).ToList();
        throw new CsqException("error: dotnet restore failed, so nothing was searched:\n" +
            string.Join('\n', relevant.Count > 0 ? relevant : lines.TakeLast(5)));
    }
}
