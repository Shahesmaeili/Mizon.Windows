using System.Linq;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Requests.Media;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerSession
{
    internal Func<Guid, CancellationToken, Task<bool>>? PlayPlaylist { get; set; }
    private bool _startingPlaylist;
    private CancellationTokenSource? _coverLifetime;
    private readonly HashSet<Guid> _requestedCovers = [];

    private async Task StartPlaylistAsync(Guid peer, Guid id)
    {
        if (_startingPlaylist || PlayPlaylist is not { } start) return;
        _startingPlaylist = true;
        bool started = false;
        try
        {
            if (State.PlaylistFailed) Publish(State with { PlaylistFailed = false });
            started = await start(id, _token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) { AppLog.Information($"Unable to start shared playlist ({error.GetType().Name})."); }
        finally { _startingPlaylist = false; }
        if (!started && Active && State.SelectedPeerId == peer) Publish(State with { PlaylistFailed = true });
    }

    private void QueuePlaylistCovers(ChatState snapshot)
    {
        foreach (var line in snapshot.Messages.Reverse())
        {
            if (!line.Text.Contains("mizon://playlist/", StringComparison.Ordinal) ||
                MessengerMediaLink.Parse(line.Text)?.Playlist is not Guid id || !_requestedCovers.Add(id)) continue;
            _coverLifetime ??= CancellationTokenSource.CreateLinkedTokenSource(_token);
            _ = FetchCoverAsync(id, _coverLifetime.Token);
        }
    }

    private async Task FetchCoverAsync(Guid id, CancellationToken token)
    {
        try
        {
            await Task.Yield();
            await _downloads.WaitAsync(token);
            try
            {
                // Resolve artwork using the viewer's access, never a path or URL from the message.
                var response = await _api.SendRequestAsync(new MusicPlaylistDetailsOperation(new()
                    { MusicPlaylistPublicId = id, PageSize = 1 }), token);
                if (!response.IsSuccess || response.Content?.Musics.FirstOrDefault()?.CoverMediaPublicId is not Guid cover) return;
                var result = await _api.SendRequestAsync(new MediaOperation(new MediaRequest { MediaPublicId = cover }), token);
                if (!result.IsSuccess || result.Content is not { } content) return;
                var path = await _downloader.DownloadToCacheAsync(content, new Uri(content.StoragePath), cancellationToken: token);
                if (!Active || token.IsCancellationRequested || string.IsNullOrEmpty(path)) return;
                var covers = State.PlaylistCovers is { } current ? new Dictionary<Guid, string>(current) : new();
                covers[id] = path;
                Publish(State with { PlaylistCovers = covers });
            }
            finally { _downloads.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Information($"Playlist artwork unavailable ({error.GetType().Name})."); }
    }

    internal Action<MessengerMediaLink, bool>? OpenMedia { get; set; }

    internal async Task<ChatPeer[]> RecipientsAsync(int offset, CancellationToken token)
    {
        if (!Connected) throw new InvalidOperationException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_token, token);
        var rows = await _socket.MessengerShareTargetsAsync(offset, linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (!Connected) throw new OperationCanceledException();
        if (offset == 0) _recipientPhotos.Clear();
        foreach (var row in rows) if (row.ProfileMediaId is Guid id) _recipientPhotos[row.PeerId] = id;
        return rows.Select(p => new ChatPeer(p.PeerId, p.DisplayName,
            p.ProfileMediaId is { } id ? _avatars.GetValueOrDefault(id) : null, p.Online, 0,
            false, p.LastSequence, 0, 0, p.LastSeen)).ToArray();
    }

    internal async Task<string?> RecipientPhotoAsync(Guid peer, CancellationToken token)
    {
        if (!Active || token.IsCancellationRequested) return null;
        if (!_recipientPhotos.TryGetValue(peer, out var id)) return null;
        if (!_avatars.ContainsKey(id) && _fetching.Add(id)) await LoadAvatarAsync(id);
        return Active && !token.IsCancellationRequested ? _avatars.GetValueOrDefault(id) : null;
    }

    private readonly Dictionary<Guid, Guid> _recipientPhotos = new();

    internal async Task ShareAsync(Guid peer, Guid key, MessengerMediaLink item, CancellationToken token)
    {
        if (!Connected || MessengerMediaLink.Parse(item.Message) is null) throw new InvalidOperationException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_token, token);
        var result = await _socket.MessengerSendAsync(peer, key, item.Message, linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (!Connected || result.SenderId != _owner || result.RecipientId != peer || result.MessageId != key ||
            result.Text != item.Message) throw new InvalidOperationException();
        Accept(result);
    }
}
