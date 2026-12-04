using Mizon.API.Client.Responses.Media;
using Mizon.Windows.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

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
        await _musicLoadTask.WaitAsync(token);
        var media = _musicMediaResponse;
        if (!IsCurrentMusicLoad(musicPublicId, token) || media is null) return false;

        if (action == MusicActivationAction.Download)
        {
            await EnsureMusicDownloadAsync(media, musicPublicId).WaitAsync(token);
            return IsCurrentMusicLoad(musicPublicId, token);
        }
        if (action != MusicActivationAction.Play) return true;
        if (startPosition is TimeSpan position && (position < TimeSpan.Zero || position > _musicDuration)) return false;

        // A pending on-page AudioGraph transition must finish before a protocol action.
        while (_isPlaybackTransitioning || _isStemMixerSwitching) await Task.Delay(25, token);
        token.ThrowIfCancellationRequested();
        if (_playingMusicPublicId == musicPublicId)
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
                return IsCurrentMusicLoad(musicPublicId, token);
            }
        }
        // Hold the same guard as the on-page toggle across stop AND startup. In particular,
        // never let a toggle resume the previous source while AudioGraph is replacing it.
        _isPlaybackTransitioning = true;
        try
        {
            token.ThrowIfCancellationRequested();
            var mixed = IsStemMixerEnabled && IsStemMixAvailable
                && await TryStartStemMixAsync(musicPublicId, token, startPosition);
            if (!mixed)
            {
                token.ThrowIfCancellationRequested();
                await PlayMainTrackAsync(media, musicPublicId, startPosition ?? TimeSpan.Zero);
            }
            // Native AudioGraph node creation itself cannot be cancelled. Retire a late
            // source before a newer activation gets the playback guard.
            if (token.IsCancellationRequested || _musicPublicId != musicPublicId)
            {
                await _audioPlayerService.StopAsync();
                token.ThrowIfCancellationRequested();
                return false;
            }
            _playingMusicPublicId = musicPublicId;
            if (_audioPlayerService.AudioPlayerState == AudioPlayerState.Playing)
                _playbackActivity.RecordStarted(musicPublicId);
            UpdateTrackPlaybackPresentation();
            return _audioPlayerService.AudioPlayerState == AudioPlayerState.Playing;
        }
        finally { _isPlaybackTransitioning = false; }
    }

    private async Task PlayMainTrackAsync(MediaResponse media, Guid musicId, TimeSpan position)
    {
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
