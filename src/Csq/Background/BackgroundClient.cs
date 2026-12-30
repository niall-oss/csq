using System.Diagnostics;
using Csq.Query;

namespace Csq.Background;

/// <summary>Sends queries to the solution's background process, starting it when needed.</summary>
internal static class BackgroundClient
{
    private const int MaxStarts = 3;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

    public static async Task<Response> QueryAsync(string solutionPath, RefsOptions options, Action<string> progress)
    {
        var pipeName = ProcessRegistry.PipeNameFor(solutionPath);
        var request = new Request(ProductVersion.Current, Command.Refs, options);
        var waiting = Stopwatch.StartNew();
        Process? started = null;
        var starts = 0;

        while (waiting.Elapsed < StartTimeout)
        {
            var response = await PipeClient.SendAsync(pipeName, request, ConnectTimeout, message =>
            {
                progress(message);
                waiting.Restart();
            });
            if (response is { Kind: ResponseKind.Result })
                return response;

            if (started is not { HasExited: false })
            {
                if (starts++ == MaxStarts)
                    break;
                started = Start(solutionPath);
            }
        }

        throw new CsqException($"error: the csq background process didn't stay up; see {ProcessRegistry.LogPathFor(pipeName)}");
    }

    public static async Task<IReadOnlyList<ProcessStatus>> StatusesAsync()
    {
        var responses = await Task.WhenAll(ProcessRegistry.RegisteredPipes().Select(pipe =>
            PipeClient.SendAsync(pipe, new Request(ProductVersion.Current, Command.Status), ConnectTimeout)));
        return responses.Select(r => r?.Status).OfType<ProcessStatus>().OrderBy(s => s.Solution, StringComparer.Ordinal).ToList();
    }

    public static async Task<bool> StopAsync(string pipeName) =>
        await PipeClient.SendAsync(pipeName, new Request(ProductVersion.Current, Command.Stop), ConnectTimeout) is not null;

    private static Process Start(string solutionPath)
    {
        var executable = Environment.ProcessPath!;
        string[] arguments = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [typeof(BackgroundClient).Assembly.Location, CommandLine.ServeCommand, solutionPath]
            : [CommandLine.ServeCommand, solutionPath];

        Directory.CreateDirectory(ProcessRegistry.Home);
        var start = new ProcessStartInfo(executable, arguments)
        {
            // An inherited output handle would keep the caller's shell waiting until this process exits.
            StartDetached = true,
            InheritedHandles = [],
            // Windows can't delete a folder that a process is running in, and worktrees get deleted.
            WorkingDirectory = ProcessRegistry.Home,
        };
        // Set when csq runs inside a build, and they would point the loader at that build's MSBuild.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
            start.Environment.Remove(name);
        return Process.Start(start)!;
    }
}
