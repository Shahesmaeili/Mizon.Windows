using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerClient(DispatcherQueue dispatcher, Guid accountId, int mainProcessId) : IDisposable
{
    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeServerProcessId(SafePipeHandle handle, out int pid);

    private readonly CancellationTokenSource _stop = new();
    private Channel<ChatCommand>? _requests;
    private int _started, _disposed;
    public event Action<ChatState>? Changed;

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0 && _disposed == 0)
            _ = Task.Run(ConnectAsync);
    }

    public void Send(ChatCommand command)
    {
        if (Volatile.Read(ref _requests)?.Writer.TryWrite(command) != true && command.Action == "send")
            ReportOffline();
    }

    private void Report(ChatState state) => dispatcher.TryEnqueue(() =>
    {
        if (_disposed == 0 && state.AccountId == accountId) Changed?.Invoke(state);
    });

    private void ReportOffline() => Report(new(accountId, false, [], Guid.Empty, [], false, false, null, "offline", false));

    private async Task ConnectAsync()
    {
        var token = _stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
                using var pipe = new NamedPipeClientStream(".", MessengerWire.Name(accountId, mainProcessId),
                    PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.ConnectAsync(1800, token);
                    if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) == 0 || pid != mainProcessId)
                        throw new UnauthorizedAccessException();
                    var channel = Channel.CreateBounded<ChatCommand>(32);
                    Volatile.Write(ref _requests, channel);
                    Task read = ReadAsync(pipe, session.Token), write = WriteAsync(pipe, channel.Reader, session.Token);
                    await Task.WhenAny(read, write);
                    session.Cancel();
                    await Task.WhenAll(read, write);
                }
                catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or
                    OperationCanceledException or JsonException or InvalidDataException or InvalidOperationException) { }
                finally
                {
                    Interlocked.Exchange(ref _requests, null)?.Writer.TryComplete();
                    if (!token.IsCancellationRequested) ReportOffline();
                }
                await Task.Delay(1400, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { _stop.Dispose(); }
    }

    private async Task ReadAsync(PipeStream pipe, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var bytes = await MessengerWire.ReadAsync(pipe, MessengerWire.StateLimit, token);
            var state = JsonSerializer.Deserialize(bytes, MessengerJson.Default.ChatState);
            if (state?.AccountId != accountId) throw new InvalidDataException();
            Report(state);
        }
    }

    private static async Task WriteAsync(PipeStream pipe, ChannelReader<ChatCommand> reader, CancellationToken token)
    {
        await foreach (var command in reader.ReadAllAsync(token))
            await MessengerWire.WriteAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(command, MessengerJson.Default.ChatCommand),
                MessengerWire.CommandLimit, token);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Changed = null;
        _stop.Cancel();
        if (_started == 0) _stop.Dispose();
    }
}
