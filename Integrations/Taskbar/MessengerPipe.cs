using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.UI.Dispatching;
using Microsoft.Win32.SafeHandles;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Messenger;

// The companion has no API credential. Bind the pipe to the signed-in shell lifetime,
// verify the process on both ends and never replay an old command on reconnect.
internal sealed partial class MessengerPipe(Guid owner, DispatcherQueue dispatcher, Action<ChatCommand> dispatch, Action detached)
{
    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeClientProcessId(SafePipeHandle pipe, out int processId);

    private readonly Channel<ChatState> _updates = Channel.CreateBounded<ChatState>(
        new BoundedChannelOptions(1) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
    private ChatState? _latest;
    internal bool Attached => Volatile.Read(ref _attached);
    private bool _attached;

    internal void Publish(ChatState state)
    {
        Volatile.Write(ref _latest, state);
        _updates.Writer.TryWrite(state);
    }

    private static bool Trusted(NamedPipeServerStream pipe)
    {
        if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int id) == 0) return false;
        using var process = Process.GetProcessById(id);
        return TaskbarProfileBridge.CompanionExecutable is { } path &&
            string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase);
    }

    internal async Task ServeAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(MessengerWire.Name(owner, Environment.ProcessId),
                    PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                if (!Trusted(server)) throw new UnauthorizedAccessException();
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(stop);
                Volatile.Write(ref _attached, true);
                var reader = ReceiveAsync(server, connection.Token);
                var writer = SendAsync(server, connection.Token);
                await Task.WhenAny(reader, writer).ConfigureAwait(false);
                connection.Cancel();
                await Task.WhenAll(reader, writer).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                if (error is not (EndOfStreamException or OperationCanceledException))
                    AppLog.Information($"Quick chat IPC closed ({error.GetType().Name}).");
            }
            finally
            {
                if (Attached)
                {
                    Volatile.Write(ref _attached, false);
                    dispatcher.TryEnqueue(() => detached());
                }
            }
            await Task.Delay(400, stop).ConfigureAwait(false);
        }
    }

    private async Task ReceiveAsync(PipeStream server, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var bytes = await MessengerWire.ReadAsync(server, MessengerWire.CommandLimit, token).ConfigureAwait(false);
            var command = JsonSerializer.Deserialize(bytes, MessengerJson.Default.ChatCommand);
            if (command is null) throw new InvalidDataException();
            if (!dispatcher.TryEnqueue(() => { if (!token.IsCancellationRequested) dispatch(command); })) return;
        }
    }

    private async Task SendAsync(PipeStream server, CancellationToken token)
    {
        ChatState? sent = null;
        do
        {
            while (_updates.Reader.TryRead(out _)) { }
            var state = Volatile.Read(ref _latest);
            if (state is null || ReferenceEquals(sent, state)) continue;
            await MessengerWire.WriteAsync(server, JsonSerializer.SerializeToUtf8Bytes(state, MessengerJson.Default.ChatState),
                MessengerWire.StateLimit, token).ConfigureAwait(false);
            sent = state;
        } while (await _updates.Reader.WaitToReadAsync(token).ConfigureAwait(false));
    }
}
