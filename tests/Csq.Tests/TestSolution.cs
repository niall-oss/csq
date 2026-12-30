using Csq.Loading;
using Csq.Query;

namespace Csq.Tests;

/// <summary>A private copy of the fixture solution, loaded in this process.</summary>
public sealed class TestSolution : IDisposable
{
    private readonly SolutionHost host;
    private readonly RefsQuery refs = new();

    public TestSolution()
    {
        Directory = Path.Combine(Path.GetTempPath(), "csq-tests", Guid.NewGuid().ToString("N")[..8]);
        var source = Path.Combine(AppContext.BaseDirectory, "Fixture");
        foreach (var file in System.IO.Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(Directory, Path.GetRelativePath(source, file));
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, ".git"));
        host = new SolutionHost(SolutionPath);
    }

    public string Directory { get; }

    public string SolutionPath => Path.Combine(Directory, "Shop.slnx");

    public List<string> Progress { get; } = [];

    public int LoadCount => host.LoadCount;

    public string PathOf(string relative) => Path.Combine(Directory, relative);

    public void Write(string relative, string content)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(PathOf(relative))!);
        File.WriteAllText(PathOf(relative), content);
    }

    public void Replace(string relative, string old, string @new)
    {
        var text = File.ReadAllText(PathOf(relative));
        Assert.Contains(old, text);
        File.WriteAllText(PathOf(relative), text.Replace(old, @new));
    }

    internal async Task<string> RefsAsync(string symbol, RefsOptions? options = null)
    {
        var current = await host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken);
        return await refs.RunAsync(current, (options ?? new RefsOptions(symbol)) with { Symbol = symbol }, TestContext.Current.CancellationToken);
    }

    internal async Task<string> RefsErrorAsync(string symbol) =>
        (await Assert.ThrowsAsync<CsqException>(() => RefsAsync(symbol))).Message;

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left in the temp folder.
        }
    }
}
