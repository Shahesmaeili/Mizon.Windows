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
    private readonly HashSet<string> _requestedCovers = [];
    internal Action<Guid, long>? SeekTrack { get; set; }
    internal Func<Action<Guid, Guid, ChatTimeline?>, Action>? WatchPlayback { get; set; }
    internal Func<MessengerMediaLink, bool, CancellationToken, Task<bool>>? ControlCurrent { get; set; }
    private Action? _stopPlaybackWatch;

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

    private void QueueMediaCovers(ChatState snapshot)
    {
        var peer = snapshot.SelectedPeerId;
        foreach (var line in snapshot.Messages.Reverse())
        {
            if (MessengerMediaLink.Parse(line.Text) is not { } media ||
                (!media.Playlist.HasValue && !media.IsTrack) || !_requestedCovers.Add(media.Link)) continue;
            _stopPlaybackWatch ??= WatchPlayback?.Invoke((track, playlist, sample) =>
            {
                if (!Active || State.SelectedPeerId != peer) return;
                var previous = State.Timeline;
                bool changed = State.PlayingTrack != track || State.PlayingPlaylist != playlist;
                if (!changed && previous?.Track == sample?.Track && previous?.DurationMs == sample?.DurationMs &&
                    (sample == null || Math.Abs(previous!.At(sample.SampleTick, track == sample.Track) - sample.PositionMs)
                        <= (track == sample.Track ? 180 : 0))) return;
                Publish(State with { PlayingTrack = track, PlayingPlaylist = playlist, Timeline = sample,
                    PlaylistFailed = !changed && State.PlaylistFailed });
            });
            _coverLifetime ??= CancellationTokenSource.CreateLinkedTokenSource(_token);
            _ = FetchCoverAsync(media, _coverLifetime.Token);
        }
    }

    private async Task FetchCoverAsync(MessengerMediaLink media, CancellationToken token)
    {
        try
        {
            await Task.Yield();
            await _downloads.WaitAsync(token);
            try
            {
                // Resolve artwork using the viewer's access, never a path or URL from the message.
                Guid? artwork;
                if (media.Playlist is Guid id)
                {
                    var response = await _api.SendRequestAsync(new MusicPlaylistDetailsOperation(new()
                        { MusicPlaylistPublicId = id, PageSize = 1 }), token);
                    artwork = response.IsSuccess ? response.Content?.Musics.FirstOrDefault()?.CoverMediaPublicId : null;
                }
                else if (media.Track is Guid track)
                {
                    var song = await _api.SendRequestAsync(new MusicOperation(new() { MusicPublicId = track }), token);
                    artwork = song.IsSuccess ? song.Content?.MusicCover?.MediaPublicId : null;
                }
                else return;
                if (artwork is not Guid cover || cover == Guid.Empty) return;
                var result = await _api.SendRequestAsync(new MediaOperation(new MediaRequest { MediaPublicId = cover }), token);
                if (!result.IsSuccess || result.Content is not { } content) return;
                var path = await _downloader.DownloadToCacheAsync(content, new Uri(content.StoragePath), cancellationToken: token);
                if (!Active || token.IsCancellationRequested || string.IsNullOrEmpty(path)) return;
                var covers = State.MediaCovers is { } current ? new Dictionary<string, string>(current) : new();
                covers[media.Link] = path;
                Publish(State with { MediaCovers = covers });
            }
            finally { _downloads.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Information($"Shared artwork unavailable ({error.GetType().Name})."); }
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
