using System.IO;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Shell.Navigation;
using Mizon.API.Client.Responses.Media;

namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    private Guid _playingMusicPublicId;
    private (Guid MusicId, MediaResponse Media)? _cacheAfterStreaming;
    internal Guid CurrentMusicPublicId => _musicPublicId;

    // An explicit "play" activation is idempotent. The on-page button remains a toggle.
    internal async Task<bool> ActivateMusicAsync(Guid musicPublicId, MusicActivationAction action,
        CancellationToken cancellationToken, TimeSpan? startPosition = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_musicPublicId != musicPublicId || _musicLoadCancellationTokenSource?.IsCancellationRequested != false)
            BeginMusicLoad(musicPublicId);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _musicLoadCancellationTokenSource!.Token);
        var token = linked.Token;
        var timedPlayback = action == MusicActivationAction.Play && startPosition.HasValue;
        if (!timedPlayback)
        {
            await _musicLoadTask.WaitAsync(token);
            if (!IsCurrentMusicLoad(musicPublicId, token) || _musicMediaResponse is not { } loadedMedia) return false;
            if (action == MusicActivationAction.Download)
            {
                await EnsureMusicDownloadAsync(loadedMedia, musicPublicId).WaitAsync(token);
                return IsCurrentMusicLoad(musicPublicId, token);
            }
            if (action != MusicActivationAction.Play) return true;
        }

        bool hasLiveSource;
        // Already playing or paused tracks can seek without waiting for any detail request.
        while (true)
        {
            while (_isPlaybackTransitioning || _isStemMixerSwitching) await Task.Delay(25, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentMusicLoad(musicPublicId, token)) return false;
            hasLiveSource = HasLoadedTrackSource;
            if (hasLiveSource || _musicMediaResponse is not null || _musicFileReadyTask.IsCompleted) break;
            await _musicFileReadyTask.WaitAsync(token);
        }

        var duration = hasLiveSource ? _audioPlayerService.TrackDuration : _musicDuration;
        if (startPosition is TimeSpan position && (position < TimeSpan.Zero || position > duration)) return false;
        if (hasLiveSource)
        {
            if (_audioPlayerService.AudioPlayerState == AudioPlayerState.Playing)
            {
                if (startPosition.HasValue) ApplyMusicSeek(startPosition.Value);
                return true;
            }
            if (_audioPlayerService.AudioPlayerState == AudioPlayerState.Paused)
            {
                _isPlaybackTransitioning = true;
                try
                {
                    if (startPosition.HasValue) ApplyMusicSeek(startPosition.Value);
                    await SetCurrentTrackPlayStateAsync(musicPublicId, true);
                }
                finally { _isPlaybackTransitioning = false; }
                token.ThrowIfCancellationRequested();
                return IsCurrentMusicLoad(musicPublicId, token) && _audioPlayerService.AudioPlayerState == AudioPlayerState.Playing;
            }
        }
        if (_musicMediaResponse is not { } media) return false;
        // Hold the same guard as the on-page toggle across stop AND startup. In particular,
        // never let a toggle resume the previous source while AudioGraph is replacing it.
        _isPlaybackTransitioning = true;
        try
        {
            token.ThrowIfCancellationRequested();
            var playbackStart = _playbackSelection.GetStartPosition(startPosition);
            var mixed = IsStemMixerEnabled && IsStemMixAvailable
                && await TryStartStemMixAsync(musicPublicId, token, playbackStart);
            if (!mixed)
            {
                token.ThrowIfCancellationRequested();
                await PlayMainTrackAsync(media, musicPublicId, playbackStart, token);
            }
            // Native AudioGraph node creation itself cannot be cancelled. Retire a late
            // source before a newer activation gets the playback guard.
            if (token.IsCancellationRequested || _musicPublicId != musicPublicId)
            {
                await _audioPlayerService.StopAsync();
                token.ThrowIfCancellationRequested();
                return false;
            }
            if (_audioPlayerService.AudioPlayerState != AudioPlayerState.Playing)
                return false;

            OnTrackPlaybackStarted(musicPublicId);
            return true;
        }
        finally { _isPlaybackTransitioning = false; }
    }

    private void OnTrackPlaybackStarted(Guid musicPublicId)
    {
        _playingMusicPublicId = musicPublicId;
        RememberPlayingVoiceVariant(musicPublicId);
        if (HasCurrentTrackSource) _playbackSelection.Clear();
        UpdateTrackPlaybackPresentation();
        UpdatePlaybackPosition(_audioPlayerService.Position, forceLyrics: true);
        _playbackActivity.RecordStarted(musicPublicId);
    }

    private async Task PlayMainTrackAsync(MediaResponse media, Guid musicId, TimeSpan position, CancellationToken token)
    {
        if (SelectedVoiceVariant is { } variant)
        {
            var cachedPath = _selectedVoiceMixPath;
            if (cachedPath is null || !File.Exists(cachedPath))
                cachedPath = await DownloadStemAsync(variant.MixMediaPublicId, token);
            if (!IsCurrentMusicLoad(musicId, token)) return;
            _selectedVoiceMixPath = cachedPath;
            if (_selectedVoiceMixPath is { } variantPath)
                await _audioPlayerService.PlayAsync(variantPath, position);
            else
                VoiceLoadFailed(musicId, token);
            return;
        }

        var source = ResolveTrackSource(media);
        await _audioPlayerService.PlayAsync(source.PlaybackPath, position);
        if (_audioPlayerService.AudioPlayerState != AudioPlayerState.Playing) return;
        FinishStreamingCache(musicId);
        if (source.IsStreaming)
            _cacheAfterStreaming = (musicId, media);
        else if (!source.IsCached)
            _ = EnsureMusicDownloadAsync(media, musicId);
        else if (_musicPublicId == musicId)
            MusicDownloadProgress = 100;
    }

    private TrackAudioSource ResolveTrackSource(MediaResponse media) =>
        TrackAudioSource.Resolve(media.StoragePath, _mediaDownloader.GetCachedFilePath(media), media.FileSize);

    // Let the decoder use the available bandwidth for an uncached network source.
    // Explicit downloads still start immediately. Only one playing track can be pending.
    private void FinishStreamingCache(Guid? keepPlayingId = null)
    {
        if (_cacheAfterStreaming is not { } pending || pending.MusicId == keepPlayingId) return;
        _cacheAfterStreaming = null;
        _ = EnsureMusicDownloadAsync(pending.Media, pending.MusicId);
    }
}
