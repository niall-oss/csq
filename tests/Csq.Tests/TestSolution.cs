using Csq.Loading;
using Csq.Query;

namespace Csq.Tests;

/// <summary>A private copy of the fixture solution, loaded in this process.</summary>
public sealed class TestSolution : IDisposable
{
    private readonly SolutionHost host;
    private readonly RefsQuery refs = new(new IncompleteAnswerWarnings());
    private readonly ImplsQuery impls = new(new IncompleteAnswerWarnings());

    public TestSolution()
        : this(RestoredFixture.CopyTo)
    {
    }

    private TestSolution(Action<string> copyFixtureTo)
    {
        Directory = Path.Combine(Path.GetTempPath(), "csq-tests", Guid.NewGuid().ToString("N")[..8]);
        copyFixtureTo(Directory);
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, ".git"));
        host = new SolutionHost(SolutionPath);
    }

    public static TestSolution Unrestored() => new(RestoredFixture.CopySourceTo);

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

    /// <summary>Makes restore output look current after a project file edit, so that the load is what meets the edit.</summary>
    public void MarkRestored()
    {
        foreach (var assets in System.IO.Directory.EnumerateFiles(Directory, "project.assets.json", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(assets, DateTime.UtcNow.AddMinutes(1));
    }

    internal Task<CurrentSolution> CurrentAsync() => host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken);

    internal async Task<string> RefsAsync(string symbol, RefsOptions? options = null, bool? othersInRepository = null)
    {
        var current = await host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken);
        current = current with { OthersInRepository = othersInRepository ?? current.OthersInRepository };
        return await refs.RunAsync(current, (options ?? new RefsOptions(symbol)) with { Symbol = symbol }, TestContext.Current.CancellationToken);
    }

    internal async Task<string> ImplsAsync(string symbol, bool all = false) =>
        await impls.RunAsync(await host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken), new ImplsOptions(symbol, All: all), TestContext.Current.CancellationToken);

    internal Task<Answer> ShowAsync(params string[] symbols) => ShowAsync(new SourceOptions(symbols));

    internal async Task<Answer> ShowAsync(SourceOptions options) =>
        await ShowQuery.RunAsync(await host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken), options, TestContext.Current.CancellationToken);

    internal async Task<Answer> OutlineAsync(params string[] targets) =>
        await OutlineQuery.RunAsync(await host.GetCurrentAsync(Progress.Add, TestContext.Current.CancellationToken), new SourceOptions(targets), TestContext.Current.CancellationToken);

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
