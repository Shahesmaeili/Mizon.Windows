using Mizon.API;
using Mizon.Windows.Features.Messenger.Media;
using Mizon.Windows.Infrastructure.Diagnostics;
using System.Linq;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerSession
{
    private sealed record ActiveCall(Guid Id, MessengerCallWindow Window);
    private ActiveCall? _media;
    private Guid _acceptedLocally;

    private async Task CallCommandAsync(ChatCommand command)
    {
        var action = command.Action;
        var call = State.Call;
        if (action is "audio" or "video")
        {
            if (call != null) return;
            call = new(command.PeerId, Guid.NewGuid(), "outgoing", action == "video");
            Publish(State with { Call = call, Error = null });
            action = "invite";
        }
        else
        {
            if (call == null || command.MessageId != call.CallId || command.PeerId != call.PeerId) return;
            if (action is "accept" or "decline" && call.State != "incoming") return;
            if (action == "accept") _acceptedLocally = call.CallId;
            else EndLocal(call.CallId, null);
        }
        try
        {
            if (!await _socket.MessengerCallAsync(call.PeerId, call.CallId, action, call.Video, _token))
                EndLocal(call.CallId, action == "invite" ? "offline" : "failed");
        }
        catch
        {
            EndLocal(call.CallId, "failed");
            throw;
        }
    }

    private void OnCall(DirectCall signal) => Post(() =>
    {
        if (!Connected) return;
        if (signal.State == "incoming")
        {
            if (State.Call is not null) return;
            Publish(State with { Call = new(signal.PeerId, signal.CallId, "incoming", signal.Video), Error = null });
            if (!Open(signal.PeerId)) Refresh();
            return;
        }
        if (State.Call is not { } current || current.PeerId != signal.PeerId || current.CallId != signal.CallId) return;
        if (signal.State != "accepted")
        {
            EndLocal(signal.CallId, signal.State == "ended" ? null : signal.State);
            return;
        }
        if (current.State == "accepted" || signal.Video != current.Video ||
            (current.State == "incoming" && _acceptedLocally != current.CallId)) return;
        try
        {
            var name = State.Peers.First(p => p.PeerId == current.PeerId).DisplayName;
            var window = new MessengerCallWindow(name, current.Video,
                (bytes, token) => SendPacketAsync(current.CallId, bytes, token),
                failed => Post(() => HangUp(current, failed)));
            Volatile.Write(ref _media, new(current.CallId, window));
            Publish(State with { Call = current with { State = "accepted" }, Error = null });
            window.Start();
        }
        catch (Exception error)
        {
            AppLog.Information($"Messenger media unavailable ({error.GetType().Name}).");
            HangUp(current, true);
        }
    });

    private Task SendPacketAsync(Guid id, byte[] bytes, CancellationToken token)
        => Volatile.Read(ref _media)?.Id == id && !_token.IsCancellationRequested && _socket.MessengerAccountId == _owner
            ? _socket.MessengerMediaAsync(id, bytes, token) : Task.CompletedTask;

    private void OnPacket(Guid callId, byte[] bytes)
    {
        if (Volatile.Read(ref _media) is { } call && call.Id == callId && !_token.IsCancellationRequested)
            call.Window.Receive(bytes);
    }

    private void HangUp(ChatCall call, bool failed)
    {
        if (State.Call?.CallId != call.CallId) return;
        EndLocal(call.CallId, failed ? "media" : null);
        if (Connected) _ = EndRemoteAsync(call);
    }

    private async Task EndRemoteAsync(ChatCall call)
    {
        try { await _socket.MessengerCallAsync(call.PeerId, call.CallId, "end", call.Video, _token); }
        catch (Exception error) { if (Active) AppLog.Information($"Messenger hangup ({error.GetType().Name})."); }
    }

    private void EndLocal(Guid id, string? error)
    {
        if (State.Call?.CallId != id) return;
        StopMedia();
        var temporary = State.Peers.Any(p => p.PeerId == State.Call.PeerId && !p.Pinned && p.LastSequence == 0);
        Publish(State with { Call = null, Error = error });
        if (temporary && Connected) Refresh();
    }

    private void StopMedia()
    {
        _acceptedLocally = Guid.Empty;
        if (Interlocked.Exchange(ref _media, null) is { } call) _ = ReleaseAsync(call.Window);
    }

    private static async Task ReleaseAsync(MessengerCallWindow window)
    {
        try { await window.DisposeAsync(); }
        catch (Exception error) { AppLog.Information($"Messenger media cleanup ({error.GetType().Name})."); }
    }
}
