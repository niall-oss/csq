using System.Security.Cryptography;
using System.Text;

namespace Csq.Background;

/// <summary>Where background processes record themselves, so that clients and each other can find them.</summary>
internal static class ProcessRegistry
{
    private const string PipePrefix = "csq-";

    public static string Home { get; } = Environment.GetEnvironmentVariable("CSQ_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".csq");

    private static string ProcessDirectory => Path.Combine(Home, "processes");

    public static string PipeNameFor(string solutionPath)
    {
        var identity = OperatingSystem.IsLinux() ? solutionPath : solutionPath.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{Home}|{identity}"));
        return PipePrefix + Convert.ToHexStringLower(hash)[..16];
    }

    public static string LogPathFor(string pipeName) => Path.Combine(ProcessDirectory, pipeName + ".log");

    public static IReadOnlyList<string> RegisteredPipes() =>
        Directory.Exists(ProcessDirectory)
            ? Directory.EnumerateFiles(ProcessDirectory, PipePrefix + "*.lock").Select(f => Path.GetFileNameWithoutExtension(f)!).ToList()
            : [];

    /// <summary>Held for a process's lifetime, which is what keeps it the only one for its solution.</summary>
    /// <returns>Null when another process still holds it after the timeout.</returns>
    public static Task<FileStream?> TryRegisterAsync(string pipeName, TimeSpan timeout) => TryLockAsync(pipeName + ".lock", timeout);

    /// <summary>Held while making room, so processes that start together don't miscount each other.</summary>
    public static Task<FileStream?> TryLockStartupAsync(TimeSpan timeout) => TryLockAsync("startup", timeout);

    private static async Task<FileStream?> TryLockAsync(string fileName, TimeSpan timeout)
    {
        Directory.CreateDirectory(ProcessDirectory);
        var path = Path.Combine(ProcessDirectory, fileName);
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= deadline)
                    return null;
                await Task.Delay(50);
            }
        }
    }
}
