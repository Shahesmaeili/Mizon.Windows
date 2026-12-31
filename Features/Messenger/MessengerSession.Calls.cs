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
            // A rejected invitation can simply mean there is no subscribed device
            // at the other end. Only the socket lifecycle can disconnect Messenger.
            if (!await _socket.MessengerCallAsync(call.PeerId, call.CallId, action, call.Video, _token)
                && Connected && State.Call == call)
                EndLocal(call.CallId, action == "invite" ? "unavailable" : "expired");
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!Active) return;
            AppLog.Information($"Messenger call {action} failed ({error.GetType().Name}).");
            if (Connected && State.Call == call) EndLocal(call.CallId, "failed");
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
        // SignalR can complete the invite before dispatching its more specific busy notice.
        if (signal.State == "busy" && State.CallIssue is { State: "unavailable" } issue &&
            issue.CallId == signal.CallId && issue.PeerId == signal.PeerId)
        {
            Publish(State with { CallIssue = issue with { State = "busy" } });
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
        if (State.Call is not { } current || current.CallId != id) return;
        StopMedia();
        var temporary = State.Peers.Any(p => p.PeerId == current.PeerId && !p.Pinned && p.LastSequence == 0);
        var issue = error is null ? null : current with { State = error };
        Publish(State with { Call = null, CallIssue = issue });
        if (State.CallIssue?.CallId == id) _ = ClearCallIssueAsync(id);
        if (temporary && Connected) Refresh();
    }

    private async Task ClearCallIssueAsync(Guid id)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(6), _token); }
        catch (OperationCanceledException) { return; }
        if (Active && State.CallIssue?.CallId == id) Publish(State with { CallIssue = null });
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
