using Mizon.API;
using Mizon.Windows.Infrastructure.Diagnostics;
using System.Linq;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerSession
{
    private const int PageSize = 40;
    private const int WindowSize = 240;
    private CancellationTokenSource? _history;
    private int _typingRevision;

    internal bool Select(Guid peerId, bool open)
    {
        if (!Active || !_pipe.Attached || peerId == Guid.Empty || peerId == _owner) return false;
        if (open) return Open(peerId);
        if (peerId != State.SelectedPeerId) return false;
        CancelHistory();
        Publish(State with { SelectedPeerId = Guid.Empty, Messages = [], HasOlder = false, Loading = false, Typing = false, Error = null });
        return true;
    }

    private bool Open(Guid peer)
    {
        if (!State.Peers.Any(x => x.PeerId == peer)) return false;
        if (_inbox.FirstOrDefault(p => p.PeerId == peer) is { } row) EnsureAvatar(row);
        if (State.SelectedPeerId != peer)
        {
            CancelHistory();
            Publish(State with { SelectedPeerId = peer, Loading = Connected, Typing = false, Error = null, Messages = [], HasOlder = false });
        }
        if (Connected) LoadHistory(false);
        return true;
    }

    private void CancelHistory(bool keepPlayback = false)
    {
        ++_typingRevision;
        if (!keepPlayback)
        {
            _stopPlaybackWatch?.Invoke();
            _stopPlaybackWatch = null;
        }
        _coverLifetime?.Cancel();
        _coverLifetime?.Dispose();
        _coverLifetime = null;
        _requestedCovers.Clear();
        _history?.Cancel();
        _history = null;
    }

    private void LoadHistory(bool older)
    {
        if (State.SelectedPeerId == Guid.Empty || !Connected) return;
        if (older && (State.Loading || State.Messages.Length == 0 || !State.HasOlder)) return;
        _history?.Cancel();
        var request = CancellationTokenSource.CreateLinkedTokenSource(_token);
        _history = request;
        _ = LoadPageAsync(request, State.SelectedPeerId, older ? State.Messages[0].Sequence : 0);
    }

    private async Task LoadPageAsync(CancellationTokenSource request, Guid peer, long before)
    {
        Publish(State with { Loading = true, Error = null });
        try
        {
            var rows = await _socket.MessengerHistoryAsync(peer, before, PageSize + 1, request.Token);
            if (!Connected || _history != request) return;
            // A live message or a send acknowledgement can arrive before the page.
            var history = rows.Where(m => Belongs(m, peer)).TakeLast(PageSize).Select(ToLine);
            // Refresh replaces an old page window as a unit. Preserve only messages
            // received while the latest page was in flight, never stitch across a gap.
            var merged = history.Concat(before != 0 ? State.Messages :
                State.Messages.Where(m => m.Sequence > (rows.LastOrDefault()?.Sequence ?? 0)))
                .DistinctBy(m => m.Sequence).OrderBy(m => m.Sequence);
            var lines = (before == 0 ? merged.TakeLast(WindowSize) : merged.Take(WindowSize)).ToArray();
            Publish(State with { Loading = false, Messages = lines, HasOlder = rows.Length > PageSize });
        }
        catch (Exception error)
        {
            if (_history == request && Active) Fail("failed", error, loading: false);
        }
        finally
        {
            if (_history == request) _history = null;
            request.Dispose();
        }
    }

    private bool Belongs(DirectMessage message, Guid peer) => message.Sequence > 0 &&
        ((message.SenderId == peer && message.RecipientId == _owner) ||
         (message.RecipientId == peer && message.SenderId == _owner));

    private static ChatLine ToLine(DirectMessage m) => new(m.Sequence, m.MessageId, m.SenderId, m.RecipientId, m.Text, m.SentAt);
    private void OnMessage(DirectMessage message) => Post(() => Accept(message));

    private void Accept(DirectMessage message)
    {
        if (!Connected) return;
        Guid other = message.SenderId == _owner ? message.RecipientId : message.SenderId;
        if (!Belongs(message, other)) return;
        var index = Array.FindIndex(_inbox, p => p.PeerId == other);
        bool behind = index >= 0 && State.Messages.Length > 0 && State.Messages[^1].Sequence < _inbox[index].LastSequence;
        if (State.SelectedPeerId == other && behind && message.SenderId == _owner) LoadHistory(false);
        if (State.SelectedPeerId == other && !behind && State.Messages.All(x => x.Sequence != message.Sequence))
        {
            var lines = State.Messages.Append(ToLine(message)).OrderBy(x => x.Sequence).TakeLast(WindowSize).ToArray();
            Publish(State with { Messages = lines, HasOlder = State.HasOlder || State.Messages.Length == WindowSize,
                Typing = message.SenderId == _owner && State.Typing, Error = null });
        }
        if (index < 0) { Refresh(); return; }
        var peer = _inbox[index];
        if (message.Sequence <= peer.LastSequence) return;
        _inbox[index] = peer with
        {
            LastSequence = message.Sequence,
            Unread = peer.Unread + (message.RecipientId == _owner && message.Sequence > peer.ReadThrough ? 1 : 0)
        };
        Publish(State with { Peers = Peers() });
        if (_refreshing) _queuedRefresh = true;
    }

    private void OnTyping(Guid peerId, bool active) => Post(() =>
    {
        if (peerId != State.SelectedPeerId || !Connected) return;
        var version = ++_typingRevision;
        Publish(State with { Typing = active });
        if (active) _ = ExpireTypingAsync(version);
    });

    private async Task ExpireTypingAsync(int version)
    {
        try { await Task.Delay(5000, _token); }
        catch (OperationCanceledException) { return; }
        if (Active && version == _typingRevision && State.Typing) Publish(State with { Typing = false });
    }

    internal async Task<bool> PinAsync(Guid peer, bool pinned)
    {
        if (!Connected || peer == _owner || peer == Guid.Empty) return false;
        try
        {
            if (!await _socket.MessengerPinAsync(peer, pinned, _token) || !Connected) return false;
            await RefreshAsync();
            return Connected;
        }
        catch (Exception error) { Fail("failed", error); return false; }
    }

    private void Fail(string code, Exception error, bool? loading = null)
    {
        if (!Active) return;
        AppLog.Information($"Messenger {code} ({error.GetType().Name}).");
        Publish(State with { Error = code, Loading = loading ?? State.Loading });
    }

    private void OnCommand(ChatCommand command)
    {
        if (Active) _ = HandleAsync(command);
    }

    private async Task HandleAsync(ChatCommand command)
    {
        var peer = command.PeerId;
        try
        {
            if (command.Action == "visibility")
            {
                if (!command.Enabled || (peer != Guid.Empty && peer == State.SelectedPeerId))
                    _quickChatOpen?.Invoke(command.Enabled);
                return;
            }
            if (command.Action == "refresh") { Refresh(); LoadHistory(false); return; }
            if (peer == Guid.Empty || peer == _owner) return;
            if (command.Action is "open" or "close") { Select(peer, command.Action == "open"); return; }
            if (command.Action is "openMedia" or "playMedia" or "pauseMedia" or "seekMedia")
            {
                var line = State.Messages.FirstOrDefault(m => m.Sequence == command.Sequence && m.MessageId == command.MessageId);
                if (peer != State.SelectedPeerId || line == null || MessengerMediaLink.Parse(line.Text) is not { } media) return;
                if (command.Action == "seekMedia")
                {
                    if (media.Track is Guid id && State.Timeline is { } timeline && timeline.Track == id &&
                        command.PositionMs >= 0 && command.PositionMs <= timeline.DurationMs)
                        SeekTrack?.Invoke(id, command.PositionMs);
                    return;
                }
                if (command.Action != "openMedia")
                {
                    if (!media.IsTrack && !media.Playlist.HasValue) return;
                    bool pause = command.Action == "pauseMedia";
                    if (ControlCurrent is { } control && await control(media, pause, _token)) return;
                    if (pause || !Active || peer != State.SelectedPeerId) return;
                }
                if (command.Action == "playMedia" && media.Playlist is Guid playlist)
                    await StartPlaylistAsync(peer, playlist);
                else if (command.Action == "openMedia" || media.IsTrack)
                    OpenMedia?.Invoke(media, command.Action == "playMedia");
                return;
            }
            if (!Connected || !State.Peers.Any(p => p.PeerId == peer)) return;
            if (command.Action == "pin")
            {
                if (!await PinAsync(peer, command.Enabled)) Publish(State with { Error = "failed" });
                return;
            }
            if (peer != State.SelectedPeerId && !(command.Action == "typing" && !command.Enabled)) return;
            switch (command.Action)
            {
                case "send" when command.Text is not null:
                    var receipt = await _socket.MessengerSendAsync(peer, command.MessageId, command.Text, _token);
                    if (receipt.MessageId != command.MessageId || receipt.SenderId != _owner || receipt.RecipientId != peer)
                        throw new InvalidOperationException();
                    Accept(receipt);
                    break;
                case "older": LoadHistory(true); break;
                case "read" when State.Messages.Any(m => m.Sequence == command.Sequence && m.SenderId == peer):
                    await _socket.MessengerReadAsync(peer, command.Sequence, _token);
                    break;
                case "typing":
                    await _socket.MessengerTypingAsync(peer, command.Enabled, _token);
                    break;
                case "audio" or "video" or "accept" or "decline" or "end":
                    await CallCommandAsync(command);
                    break;
            }
        }
        catch (Exception error)
        {
            if (State.SelectedPeerId == peer && command.Action != "typing")
                Fail(command.Action == "send" ? "send" : "failed", error);
        }
    }
}
