using System.Diagnostics;
using System.Runtime.CompilerServices;
using Csq.Background;

namespace Csq.Tests;

/// <summary>Runs the real executable, each test with its own registry of background processes.</summary>
public abstract class BackgroundTestBase : IAsyncDisposable
{
    private protected static readonly string TestHome = Path.Combine(Path.GetTempPath(), "csq-tests", $"home-{Guid.NewGuid():N}"[..13]);

    private protected readonly TestSolution solution = new();
    private protected string home = Path.Combine(Path.GetTempPath(), "csq-tests", $"home-{Guid.NewGuid():N}"[..13]);

    [ModuleInitializer]
    internal static void UseTestHome() => Environment.SetEnvironmentVariable("CSQ_HOME", TestHome);

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await RunAsync(solution, ["stop", "--all"]);
        await WaitUntilNoneRunAsync();
        if (home != TestHome && Directory.Exists(home))
            Directory.Delete(home, recursive: true);
        solution.Dispose();
    }

    private protected sealed record Run(string Output, string Errors, int ExitCode);

    private protected async Task<Run> RunAsync(TestSolution target, string[] arguments, params (string Name, string Value)[] environment)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "csq.exe" : "csq");
        var start = new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = target.Directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["CSQ_HOME"] = home;
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
        return new Run(await output, await errors, process.ExitCode);
    }

    private protected async Task<string[]> RunningAsync() =>
        (await RunAsync(solution, ["status"])).Output.Split('\n').Where(line => line.Contains("pid ")).ToArray();

    private protected static string ProcessIdIn(string status) => status[status.IndexOf("pid ", StringComparison.Ordinal)..];

    private protected async Task WaitUntilNoneRunAsync()
    {
        for (var attempt = 0; (await RunningAsync()).Length > 0; attempt++)
        {
            Assert.True(attempt < 50, "the background process kept running");
            await Task.Delay(100);
        }
    }
}

public sealed class BackgroundClientTests : BackgroundTestBase
{
    [Fact]
    public async Task ClientsStartingTogether_ShareOneProcess_WhichStopEnds()
    {
        var runs = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => RunAsync(solution, ["refs", "Order.Submit"])));
        Assert.All(runs, run =>
        {
            Assert.StartsWith("Order.Submit()  2 uses\n", run.Output);
            Assert.Equal(0, run.ExitCode);
        });
        var first = Assert.Single(await RunningAsync());

        Assert.Equal(ExitCodes.SymbolNotResolved, (await RunAsync(solution, ["refs", "Nothing"])).ExitCode);
        Assert.StartsWith("Order.Submit()  Core/Order.cs:12\n", (await RunAsync(solution, ["show", "Order.Submit"])).Output);
        Assert.StartsWith("Core/Order.cs\n", (await RunAsync(solution, ["outline", "./Core/Order.cs"])).Output);
        Assert.StartsWith("Shape.Describe()  2 implementations\n", (await RunAsync(solution, ["impls", "Shape.Describe"])).Output);
        Assert.Equal(ProcessIdIn(first), ProcessIdIn(Assert.Single(await RunningAsync())));

        Assert.Equal("stopped 1\n", (await RunAsync(solution, ["stop"])).Output);
        await WaitUntilNoneRunAsync();
    }

    [Fact]
    public async Task UsageErrors_HaveTheirOwnExitCode()
    {
        Assert.Equal(ExitCodes.Failed, (await RunAsync(solution, ["refs"])).ExitCode);
        Assert.Equal(ExitCodes.Failed, (await RunAsync(solution, ["show", "--all"])).ExitCode);
        Assert.Equal(ExitCodes.Failed, (await RunAsync(solution, ["outline", "X", "--all"])).ExitCode);
        Assert.Equal(ExitCodes.Failed, (await RunAsync(solution, ["refs", "X", "--solution", "none.sln"])).ExitCode);
    }

    [Fact]
    public async Task ClientOfAnotherVersion_ReplacesTheProcess()
    {
        home = TestHome;
        await RunAsync(solution, ["refs", "Order.Submit"]);
        var before = (await RunningAsync()).Single(p => p.Contains(solution.SolutionPath, StringComparison.OrdinalIgnoreCase));

        var pipe = ProcessRegistry.PipeNameFor(solution.SolutionPath);
        var response = await PipeClient.SendAsync(
            pipe, new Request("other", Command.Refs, new("Order.Submit")), TimeSpan.FromSeconds(5), cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(ResponseKind.Restarting, response!.Kind);

        Assert.StartsWith("Order.Submit()  2 uses\n", (await RunAsync(solution, ["refs", "Order.Submit"])).Output);
        var after = (await RunningAsync()).Single(p => p.Contains(solution.SolutionPath, StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(ProcessIdIn(before), ProcessIdIn(after));
    }
}

public sealed class BackgroundLifetimeTests : BackgroundTestBase
{
    [Fact]
    public async Task OverTheLimit_StopsTheLeastRecentlyUsed()
    {
        using var other = new TestSolution();
        await RunAsync(solution, ["refs", "Order.Submit"], (BackgroundSettings.MaxProcessesVariable, "1"));
        await RunAsync(other, ["refs", "Order.Submit"], (BackgroundSettings.MaxProcessesVariable, "1"));
        Assert.Contains(other.SolutionPath, Assert.Single(await RunningAsync()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnusedProcess_Exits()
    {
        await RunAsync(solution, ["refs", "Order.Submit"], (BackgroundSettings.IdleMinutesVariable, "0.02"));
        await WaitUntilNoneRunAsync();
    }

    [Fact]
    public async Task LoadedCheckout_CanBeDeleted()
    {
        await RunAsync(solution, ["refs", "Order.Submit"]);
        Directory.Delete(solution.Directory, recursive: true);
        Assert.False(Directory.Exists(solution.Directory));
        Directory.CreateDirectory(solution.Directory);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("Shop.slnx")]
    public async Task ProcessOfADeletedSolution_CanBeStopped(string path)
    {
        using var other = new TestSolution();
        await RunAsync(solution, ["refs", "Order.Submit"]);
        await RunAsync(other, ["refs", "Order.Submit"]);
        Directory.Delete(solution.Directory, recursive: true);

        Assert.Equal("stopped 1\n", (await RunAsync(other, ["stop", "--solution", solution.PathOf(path)])).Output);
        Assert.Equal("stopped 0\n", (await RunAsync(other, ["stop", "--solution", other.PathOf("Core")])).Output);
        Directory.CreateDirectory(solution.Directory);
        Assert.Contains(other.SolutionPath, Assert.Single(await RunningAsync()), StringComparison.OrdinalIgnoreCase);
    }
}
