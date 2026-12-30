using Csq.Loading;

namespace Csq.Tests;

/// <summary>The fixture solution, restored once per test run so that each copy of it doesn't have to be.</summary>
internal static class RestoredFixture
{
    private static readonly string Source = Path.Combine(AppContext.BaseDirectory, "Fixture");
    private static readonly Lazy<string> Restored = new(() => Task.Run(RestoreAsync).GetAwaiter().GetResult());

    public static void CopySourceTo(string directory) => Copy(Source, directory, File.ReadAllText);

    // Restore output holds absolute paths, some of them escaped for JSON.
    public static void CopyTo(string directory) => Copy(Restored.Value, directory, file => File.ReadAllText(file)
        .Replace(Restored.Value, directory)
        .Replace(EscapeForJson(Restored.Value), EscapeForJson(directory)));

    private static async Task<string> RestoreAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "csq-tests", $"restored-{Environment.ProcessId}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(directory, recursive: true);
        CopySourceTo(directory);
        var solution = Path.Combine(directory, "Shop.slnx");
        var projects = await SolutionLoader.ReadProjectPathsAsync(solution, CancellationToken.None);
        await PackageRestorer.RestoreIfNeededAsync(solution, directory, projects, new DiskScan(), _ => { }, CancellationToken.None);
        return directory;
    }

    private static void Copy(string from, string to, Func<string, string> read)
    {
        // Restore output has to end up newer than the project files, or it looks out of date.
        var files = Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)
            .OrderBy(file => file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        foreach (var file in files)
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, read(file));
        }
    }

    private static string EscapeForJson(string path) => path.Replace("\\", "\\\\");
}
