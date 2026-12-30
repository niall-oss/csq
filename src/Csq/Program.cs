using System.Text;
using Csq;
using Csq.Background;
using Csq.Loading;
using Csq.Query;

try
{
    var command = CommandLine.Parse(args);
    return command.Verb switch
    {
        Verb.Help => Print(CommandLine.Help + "\n"),
        Verb.Version => Print(ProductVersion.Number + "\n"),
        Verb.Refs => await QueryAsync(command, new Request(ProductVersion.Current, Command.Refs, command.Refs)),
        Verb.Show => await QueryAsync(command, new Request(ProductVersion.Current, Command.Show, Source: command.Source)),
        Verb.Outline => await QueryAsync(command, new Request(ProductVersion.Current, Command.Outline, Source: WithFullPaths(command.Source!))),
        Verb.Impls => await QueryAsync(command, new Request(ProductVersion.Current, Command.Impls, Impls: command.Impls)),
        Verb.Status => await StatusAsync(),
        Verb.Stop => await StopAsync(command),
        Verb.Serve => await BackgroundServer.RunAsync(command.Solution!),
    };
}
catch (CsqException e)
{
    return Print(e.Message + "\n", e.ExitCode);
}

static async Task<int> QueryAsync(CommandLine command, Request request)
{
    var solution = SolutionLocator.Locate(Environment.CurrentDirectory, command.Solution);
    var response = await BackgroundClient.QueryAsync(solution, request, Console.Error.WriteLine);
    return Print(response.Text, response.ExitCode);
}

// The background process has its own working directory, so it can't resolve paths relative to this one.
static SourceOptions WithFullPaths(SourceOptions options) =>
    options with { Targets = options.Targets.Select(t => OutlineQuery.IsFile(t) && File.Exists(t) ? Path.GetFullPath(t) : t).ToList() };

static async Task<int> StatusAsync()
{
    var statuses = await BackgroundClient.StatusesAsync();
    return Print(statuses.Count == 0 ? "no background processes\n" : string.Concat(statuses.Select(Describe)));

    static string Describe(ProcessStatus status)
    {
        var state = !status.IsLoaded ? "loading" : status.IsBusy ? "busy" : $"idle {TimeSpan.FromSeconds(status.IdleSeconds):h\\:mm\\:ss}";
        return $"{status.Solution}  {state}, {status.MemoryMegabytes} MB, pid {status.ProcessId}\n";
    }
}

static async Task<int> StopAsync(CommandLine command)
{
    var pipes = command switch
    {
        { All: true } => ProcessRegistry.RegisteredPipes(),
        { Solution: { } path } => await BackgroundClient.PipesAtAsync(Path.GetFullPath(path)),
        _ => [ProcessRegistry.PipeNameFor(SolutionLocator.Locate(Environment.CurrentDirectory, null))],
    };
    var stopped = await Task.WhenAll(pipes.Select(BackgroundClient.StopAsync));
    return Print($"stopped {stopped.Count(s => s)}\n");
}

// Written as bytes because the Windows console encoding would garble non-ASCII source text in a pipe.
static int Print(string text, int exitCode = ExitCodes.Ok)
{
    if (!Console.IsOutputRedirected)
    {
        Console.Write(text);
        return exitCode;
    }
    using var output = Console.OpenStandardOutput();
    output.Write(Encoding.UTF8.GetBytes(text));
    return exitCode;
}
