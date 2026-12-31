using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Csq.Loading;
using Csq.Query;

namespace Csq.Background;

/// <summary>The background process: keeps one solution loaded and answers queries about it.</summary>
internal sealed class BackgroundServer
{
    private static readonly TimeSpan RegisterTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TrimAfter = TimeSpan.FromSeconds(30);

    private readonly string solutionPath;
    private readonly BackgroundSettings settings;
    private readonly string pipeName;
    private readonly SolutionHost host;
    private readonly RefsQuery refs;
    private readonly ImplsQuery impls;
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock activity = new();
    private int activeQueries;
    private DateTime lastUsed = DateTime.UtcNow;
    private bool trimmed = true;

    private BackgroundServer(string solutionPath, BackgroundSettings settings)
    {
        this.solutionPath = solutionPath;
        this.settings = settings;
        pipeName = ProcessRegistry.PipeNameFor(solutionPath);
        host = new SolutionHost(solutionPath);
        var warnings = new IncompleteAnswerWarnings();
        refs = new RefsQuery(warnings);
        impls = new ImplsQuery(warnings);
    }

    public static async Task<int> RunAsync(string solutionPath)
    {
        var server = new BackgroundServer(solutionPath, BackgroundSettings.FromEnvironment());
        try
        {
            await server.ServeAsync();
            return ExitCodes.Ok;
        }
        catch (Exception e)
        {
            server.Log(e);
            return ExitCodes.Failed;
        }
    }

    private async Task ServeAsync()
    {
        using var registration = await RegisterAsync();
        if (registration is null)
            return;
        File.Delete(ProcessRegistry.LogPathFor(pipeName));

        await MakeRoomAsync();
        _ = WatchIdleAsync();
        var connections = new List<Task>();
        while (!stopping.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(
                pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(stopping.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException)
            {
                await pipe.DisposeAsync();
                continue;
            }
            connections.RemoveAll(c => c.IsCompleted);
            connections.Add(HandleAsync(pipe));
        }
        await Task.WhenAny(Task.WhenAll(connections), Task.Delay(TimeSpan.FromSeconds(2)));
    }

    /// <returns>Null when another process already serves this solution.</returns>
    private async Task<FileStream?> RegisterAsync()
    {
        var waiting = Stopwatch.StartNew();
        while (waiting.Elapsed < RegisterTimeout)
        {
            if (await ProcessRegistry.TryRegisterAsync(pipeName, TimeSpan.FromMilliseconds(100)) is { } registration)
                return registration;

            // The holder may be on its way out, so only one that answers is a reason to give up.
            var status = new Request(ProductVersion.Current, Command.Status);
            if (await PipeClient.SendAsync(pipeName, status, TimeSpan.FromMilliseconds(250)) is not null)
                return null;
        }
        return null;
    }

    private async Task MakeRoomAsync()
    {
        using var startup = await ProcessRegistry.TryLockStartupAsync(RegisterTimeout);
        var status = new Request(ProductVersion.Current, Command.Status);
        var others = ProcessRegistry.RegisteredPipes().Where(p => p != pipeName).ToList();
        var running = await Task.WhenAll(others.Select(async pipe =>
            (Pipe: pipe, (await PipeClient.SendAsync(pipe, status, TimeSpan.FromSeconds(1)))?.Status)));

        var excess = running.Count(r => r.Status is not null) + 1 - settings.MaxProcesses;
        foreach (var (pipe, _) in running.Where(r => r.Status is { IsBusy: false }).OrderByDescending(r => r.Status!.IdleSeconds))
        {
            if (excess <= 0)
                return;
            var retired = await PipeClient.SendAsync(pipe, new Request(ProductVersion.Current, Command.Retire), TimeSpan.FromSeconds(1));
            if (retired is { Kind: ResponseKind.Result })
                excess--;
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe)
    {
        await using var connection = pipe;
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            if (await MessageChannel.ReadRequestAsync(reader, stopping.Token) is not { } request)
                return;
            var response = request.Command switch
            {
                Command.Refs or Command.Show or Command.Outline or Command.Impls => await QueryAsync(pipe, request),
                Command.Status => new Response(ResponseKind.Status, Status: DescribeStatus()),
                Command.Stop => new Response(ResponseKind.Result),
                Command.Retire => new Response(TryBeginStopping(onlyIfUnused: true) ? ResponseKind.Result : ResponseKind.Status),
            };
            await MessageChannel.SendAsync(pipe, response, CancellationToken.None);
            if (request.Command == Command.Stop || response.Kind == ResponseKind.Restarting)
                await stopping.CancelAsync();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client went away, or this process is stopping: nobody is left to answer.
        }
        catch (Exception e)
        {
            Log(e);
        }
    }

    private async Task<Response> QueryAsync(Stream pipe, Request request)
    {
        if (request.Version != ProductVersion.Current)
            return new Response(ResponseKind.Restarting);

        lock (activity)
        {
            if (stopping.IsCancellationRequested)
                return new Response(ResponseKind.Restarting);
            activeQueries++;
        }

        try
        {
            var current = await host.GetCurrentAsync(ReportProgress, stopping.Token);
            var answer = request switch
            {
                { Command: Command.Show, Source: { } show } => await ShowQuery.RunAsync(current, show, stopping.Token),
                { Command: Command.Outline, Source: { } outline } => await OutlineQuery.RunAsync(current, outline, stopping.Token),
                { Command: Command.Impls, Impls: { } options } => new Answer(await impls.RunAsync(current, options, stopping.Token)),
                _ => new Answer(await refs.RunAsync(current, request.Refs!, stopping.Token)),
            };
            return new Response(ResponseKind.Result, answer.Text, answer.ExitCode);
        }
        catch (CsqException e)
        {
            return new Response(ResponseKind.Result, e.Message + "\n", e.ExitCode);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log(e);
            return new Response(ResponseKind.Result, $"error: csq failed: {e.Message}; see {ProcessRegistry.LogPathFor(pipeName)}\n", ExitCodes.Failed);
        }
        finally
        {
            lock (activity)
            {
                activeQueries--;
                lastUsed = DateTime.UtcNow;
                trimmed = false;
            }
        }

        void ReportProgress(string message)
        {
            try
            {
                MessageChannel.SendAsync(pipe, new Response(ResponseKind.Progress, message), stopping.Token).GetAwaiter().GetResult();
            }
            catch (IOException)
            {
                // The load is still worth finishing for the next client.
            }
        }
    }

    private bool TryBeginStopping(bool onlyIfUnused)
    {
        lock (activity)
        {
            if (onlyIfUnused && activeQueries > 0)
                return false;
            stopping.Cancel();
            return true;
        }
    }

    private async Task WatchIdleAsync()
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(settings.IdleTimeout.TotalSeconds / 4, 0.25, 15));
        while (!stopping.IsCancellationRequested)
        {
            await Task.Delay(interval);
            var idle = DescribeIdle();
            if (idle > settings.IdleTimeout || !File.Exists(solutionPath))
                TryBeginStopping(onlyIfUnused: true);
            else if (idle > TrimAfter && !trimmed)
                Trim();
        }
    }

    private void Trim()
    {
        trimmed = true;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    private TimeSpan DescribeIdle()
    {
        lock (activity)
            return activeQueries > 0 ? TimeSpan.Zero : DateTime.UtcNow - lastUsed;
    }

    private ProcessStatus DescribeStatus()
    {
        using var process = Process.GetCurrentProcess();
        bool isBusy;
        lock (activity)
            isBusy = activeQueries > 0;
        return new ProcessStatus(
            solutionPath, process.Id, host.IsLoaded, isBusy, process.WorkingSet64 >> 20, (long)DescribeIdle().TotalSeconds);
    }

    private void Log(Exception exception) =>
        File.AppendAllText(ProcessRegistry.LogPathFor(pipeName), $"{DateTime.UtcNow:O} {exception}\n");
}
