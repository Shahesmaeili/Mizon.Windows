using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Features.Music.Suggestions;

internal static class SuggestionLaunchPipe
{
    private const int MaximumUriLength = 96;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private static readonly string Name = GetName();

    internal static async Task<bool> TrySendAsync(SuggestionLaunch request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(120));
        using var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, Options);
        try
        {
            await client.ConnectAsync(timeout.Token).ConfigureAwait(false);
            if (GetNamedPipeServerProcessId(client.SafePipeHandle, out var processId))
                AllowSetForegroundWindow(processId);

            var uri = request.ToUri().OriginalString;
            var frame = new byte[uri.Length + 1];
            frame[0] = (byte)uri.Length;
            Encoding.ASCII.GetBytes(uri, frame.AsSpan(1));
            await client.WriteAsync(frame, timeout.Token).ConfigureAwait(false);
            var acknowledgement = new byte[1];
            await client.ReadExactlyAsync(acknowledgement, timeout.Token).ConfigureAwait(false);
            return acknowledgement[0] == 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
    }

    internal static async Task ListenAsync(Func<SuggestionLaunch, bool> receive, CancellationToken shutdown)
    {
        var length = new byte[1];
        var payload = new byte[MaximumUriLength];
        while (!shutdown.IsCancellationRequested)
        {
            using var server = new NamedPipeServerStream(Name, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, Options);
            try
            {
                await server.WaitForConnectionAsync(shutdown).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
                await server.ReadExactlyAsync(length, timeout.Token).ConfigureAwait(false);
                if (length[0] is 0 or > MaximumUriLength) continue;
                await server.ReadExactlyAsync(payload.AsMemory(0, length[0]), timeout.Token).ConfigureAwait(false);
                var text = Encoding.ASCII.GetString(payload, 0, length[0]);
                var accepted = Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
                    SuggestionLaunch.TryParse(uri, out var request) && receive(request);
                length[0] = accepted ? (byte)1 : (byte)0;
                await server.WriteAsync(length, timeout.Token).ConfigureAwait(false);
            }
            catch (IOException) { }
            catch (OperationCanceledException) { }
        }
    }

    private static string GetName()
    {
        using var process = Process.GetCurrentProcess();
        return $"Mizon.StartCompanion.Suggestions.v2.{process.SessionId}";
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
