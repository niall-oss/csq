using System.Text.Json;
using System.Text.Json.Serialization;
using Csq.Query;

namespace Csq.Background;

// Sent as numbers, and `status` and `stop` also reach processes of other versions: add new commands at the end.
internal enum Command
{
    Refs,
    Status,
    Stop,
    /// <summary>Stop unless a query is running, to make room for another solution.</summary>
    Retire,
    Show,
    Outline,
    Impls,
}

internal enum ResponseKind
{
    Progress,
    Result,
    Status,
    /// <summary>The process is exiting without having answered, so the client should start another.</summary>
    Restarting,
}

internal sealed record Request(string Version, Command Command, RefsOptions? Refs = null, SourceOptions? Source = null, ImplsOptions? Impls = null);

internal sealed record ProcessStatus(string Solution, int ProcessId, bool IsLoaded, bool IsBusy, long MemoryMegabytes, long IdleSeconds);

internal sealed record Response(ResponseKind Kind, string Text = "", int ExitCode = 0, ProcessStatus? Status = null);

[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Response))]
internal sealed partial class MessageContext : JsonSerializerContext;

/// <summary>One JSON message per line.</summary>
internal static class MessageChannel
{
    public static Task SendAsync(Stream stream, Request request, CancellationToken cancellation) =>
        WriteLineAsync(stream, JsonSerializer.SerializeToUtf8Bytes(request, MessageContext.Default.Request), cancellation);

    public static Task SendAsync(Stream stream, Response response, CancellationToken cancellation) =>
        WriteLineAsync(stream, JsonSerializer.SerializeToUtf8Bytes(response, MessageContext.Default.Response), cancellation);

    public static async Task<Request?> ReadRequestAsync(StreamReader reader, CancellationToken cancellation) =>
        await reader.ReadLineAsync(cancellation) is { } line ? JsonSerializer.Deserialize(line, MessageContext.Default.Request) : null;

    public static async Task<Response?> ReadResponseAsync(StreamReader reader, CancellationToken cancellation) =>
        await reader.ReadLineAsync(cancellation) is { } line ? JsonSerializer.Deserialize(line, MessageContext.Default.Response) : null;

    private static async Task WriteLineAsync(Stream stream, byte[] json, CancellationToken cancellation)
    {
        await stream.WriteAsync((byte[])[.. json, (byte)'\n'], cancellation);
        await stream.FlushAsync(cancellation);
    }
}
