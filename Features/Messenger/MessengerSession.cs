using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.UI.Dispatching;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Requests.Media;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using System.Linq;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerSession : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly MizonApi _api;
    private readonly MediaDownloader _downloader;
    private readonly MizonSocket _socket;
    private readonly Guid _owner;
    private readonly long _session;
    private readonly MessengerPipe _pipe;
    private readonly Action<bool>? _quickChatOpen;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _token;
    private readonly Dictionary<Guid, string> _avatars = [];
    private readonly HashSet<Guid> _fetching = [];
    private readonly SemaphoreSlim _downloads = new(3);
    private MessengerPeer[] _inbox = [];
    private bool _refreshing, _queuedRefresh, _retryPending, _online;
    private int _epoch;
    internal ChatState State { get; private set; }
    internal ChatState? CurrentState => Active ? State : null;
    internal event Action? ContactsChanged;

    internal MessengerSession(DispatcherQueue dispatcher, MizonApi api, MediaDownloader downloader,
        MizonSocket socket, Guid owner, long session, Action<bool>? quickChatOpen = null)
    {
        _dispatcher = dispatcher;
        _api = api;
        _downloader = downloader;
        _socket = socket;
        _owner = owner;
        _session = session;
        _token = _lifetime.Token;
        _quickChatOpen = quickChatOpen;
        _pipe = new(owner, dispatcher, OnCommand, () => { if (Active) _quickChatOpen?.Invoke(false); });
        State = new(owner, false, [], Guid.Empty, [], false, false, null, null, false);
    }

    internal bool Owns(Guid owner, long session) => owner == _owner && session == _session && !_token.IsCancellationRequested;
    private bool Active => !_token.IsCancellationRequested && TaskbarProfileBridge.CurrentSession == _session
        && _socket.CurrentClientPublicId == _owner;
    private bool Connected => Active && _socket.MessengerAccountId == _owner;
    private void Post(Action action) => _dispatcher.TryEnqueue(() => { if (Active) action(); });

    internal void Start()
    {
        _socket.HubConnectionStateChanged += ConnectionChanged;
        _socket.MessengerMessage += OnMessage;
        _socket.MessengerChanged += OnChanged;
        _socket.MessengerTyping += OnTyping;
        _socket.MessengerPresence += OnPresence;
        _socket.MessengerCall += OnCall;
        _socket.MessengerMedia += OnPacket;
        _ = Task.Run(() => _pipe.ServeAsync(_token), _token);
        UpdateConnection();
    }

    private void Publish(ChatState snapshot)
    {
        if (!Active) return;
        if (snapshot.CallIssue is { } issue && (!snapshot.Connected || snapshot.Call is not null ||
            snapshot.SelectedPeerId != issue.PeerId))
            snapshot = snapshot with { CallIssue = null };
        var notify = State.Connected != snapshot.Connected || State.Peers != snapshot.Peers;
        bool changed = State.Messages != snapshot.Messages;
        if (State.SelectedPeerId != snapshot.SelectedPeerId)
            snapshot = snapshot with { MediaCovers = null, PlayingTrack = default, PlayingPlaylist = default, Timeline = null, PlaylistFailed = false };
        State = snapshot;
        _pipe.Publish(snapshot);
        if (changed && snapshot.Messages.Length > 0) QueueMediaCovers(snapshot);
        if (notify) ContactsChanged?.Invoke();
    }

    private void ConnectionChanged(object? sender, HubConnectionState status) => Post(() =>
    {
        if (status != HubConnectionState.Connected && _online) Disconnect();
        UpdateConnection();
    });

    private void UpdateConnection()
    {
        if (!Connected)
        {
            if (_online) Disconnect();
            return;
        }
        if (_online) return;
        _online = true;
        ++_epoch;
        _ = RefreshAsync();
    }

    private void Disconnect()
    {
        _online = false;
        ++_epoch;
        StopMedia();
        CancelHistory(keepPlayback: true);
        Publish(State with
        {
            Peers = State.Peers.Select(p => p with { Online = false }).ToArray(),
            Connected = false, Typing = false, Call = null, Loading = false, Error = "offline"
        });
    }

    private void OnChanged(Guid _) => Post(Refresh);
    private void Refresh() => _ = RefreshAsync();

    private void OnPresence(Guid peerId, bool online) => Post(() =>
    {
        if (!Connected) return;
        if (_refreshing) _queuedRefresh = true;
        int index = Array.FindIndex(_inbox, x => x.PeerId == peerId);
        if (index < 0 || _inbox[index].Online == online) return;
        _inbox[index] = _inbox[index] with { Online = online };
        if (!online) Refresh();
        Publish(State with { Peers = Peers() });
    });

    private ChatPeer[] Peers() => _inbox.Select(p => new ChatPeer(p.PeerId, p.DisplayName,
        p.ProfileMediaId is { } id ? _avatars.GetValueOrDefault(id) : null, p.Online, p.Unread,
        p.Pinned, p.LastSequence, p.ReadThrough, p.PeerReadThrough, p.LastSeen)).ToArray();

    private async Task RefreshAsync()
    {
        if (!Connected) return;
        if (_refreshing) { _queuedRefresh = true; return; }
        _refreshing = true;
        var epoch = _epoch;
        try
        {
            var inbox = await _socket.MessengerInboxAsync(cancellation: _token);
            if (!Connected || epoch != _epoch) return;
            _inbox = inbox.Where(p => p.PeerId != Guid.Empty && p.PeerId != _owner).DistinctBy(p => p.PeerId).Take(101).ToArray();
            var reconnect = !State.Connected;
            var next = State with { Peers = Peers(), Connected = true, Error = State.Error == "offline" ? null : State.Error,
                UnreadOutsideInbox = inbox.FirstOrDefault()?.UnreadOutsideInbox ?? 0 };
            if (next.SelectedPeerId != Guid.Empty && !next.Peers.Any(p => p.PeerId == next.SelectedPeerId))
            {
                CancelHistory();
                next = next with { SelectedPeerId = Guid.Empty, Messages = [], Loading = false, Typing = false, HasOlder = false };
            }
            Publish(next);
            if (reconnect && next.SelectedPeerId != Guid.Empty) LoadHistory(false);
            if (State.Call is { State: "incoming" } call && State.SelectedPeerId != call.PeerId) Open(call.PeerId);
            foreach (var p in _inbox)
                if (p.Pinned || p.PeerId == State.SelectedPeerId || p.PeerId == State.Call?.PeerId)
                    EnsureAvatar(p);
        }
        catch (Exception error) when (Active)
        {
            if (epoch != _epoch) return;
            AppLog.Information($"Messenger inbox unavailable ({error.GetType().Name}).");
            Publish(State with { Error = "failed" });
            if (!_retryPending) _ = RetryAsync();
        }
        catch (Exception) when (!Active) { }
        finally
        {
            _refreshing = false;
            if (_queuedRefresh) { _queuedRefresh = false; Refresh(); }
        }
    }

    private async Task RetryAsync()
    {
        _retryPending = true;
        try { await Task.Delay(TimeSpan.FromSeconds(12), _token); }
        catch (OperationCanceledException) { return; }
        finally { _retryPending = false; }
        if (Connected && (!State.Connected || State.Error == "failed")) Refresh();
    }

    private void EnsureAvatar(MessengerPeer row)
    {
        if (row.ProfileMediaId is Guid id && id != Guid.Empty && !_avatars.ContainsKey(id) && _fetching.Add(id))
            _ = LoadAvatarAsync(id);
    }

    private async Task LoadAvatarAsync(Guid id)
    {
        try
        {
            await _downloads.WaitAsync(_token);
            try
            {
                if (!Active) return;
                var result = await _api.SendRequestAsync(new MediaOperation(new MediaRequest { MediaPublicId = id }), _token);
                if (!result.IsSuccess || result.Content is not { } content || !Active) return;
                var path = await _downloader.DownloadToCacheAsync(content, new Uri(content.StoragePath), cancellationToken: _token);
                if (Active && !string.IsNullOrEmpty(path))
                {
                    _avatars[id] = path;
                    if (_inbox.Any(peer => peer.ProfileMediaId == id)) Publish(State with { Peers = Peers() });
                }
            }
            finally { _downloads.Release(); }
        }
        catch (Exception error) { if (Active) AppLog.Information($"Messenger avatar unavailable ({error.GetType().Name})."); }
        finally { _fetching.Remove(id); }
    }

    public void Dispose()
    {
        _quickChatOpen?.Invoke(false);
        _socket.HubConnectionStateChanged -= ConnectionChanged;
        _socket.MessengerMessage -= OnMessage;
        _socket.MessengerChanged -= OnChanged;
        _socket.MessengerTyping -= OnTyping;
        _socket.MessengerPresence -= OnPresence;
        _socket.MessengerCall -= OnCall;
        _socket.MessengerMedia -= OnPacket;
        CancelHistory();
        StopMedia();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
