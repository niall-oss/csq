using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Csq.Background;

internal static class PipeClient
{
    /// <returns>Null when no process is listening, or it exited without answering.</returns>
    public static async Task<Response?> SendAsync(
        string pipeName, Request request, TimeSpan connectTimeout, Action<string>? progress = null, CancellationToken cancellation = default)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(connectTimeout, cancellation);
            await MessageChannel.SendAsync(pipe, request, cancellation);
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            while (await MessageChannel.ReadResponseAsync(reader, cancellation) is { } response)
            {
                if (response.Kind != ResponseKind.Progress)
                    return response;
                progress?.Invoke(response.Text);
            }
            return null;
        }
        catch (Exception e) when (e is TimeoutException or IOException or JsonException)
        {
            return null;
        }
    }
}
