using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Responses.Musics;
using System.Runtime.InteropServices;

namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    internal AudioPlayerState SuggestionPlaybackState(Guid id) =>
        id == _playingMusicPublicId ? _audioPlayerService.AudioPlayerState : AudioPlayerState.Idle;

    internal TimeSpan SuggestionPlaybackPosition(Guid id) =>
        SuggestionPlaybackState(id) != AudioPlayerState.Idle ? _audioPlayerService.Position : TimeSpan.Zero;

    internal bool SeekSuggestionPlayback(Guid id, TimeSpan position)
    {
        if (_isPlaybackTransitioning || _isStemMixerSwitching || SuggestionPlaybackState(id) == AudioPlayerState.Idle)
            return false;

        try
        {
            ApplyMusicSeek(position);
            return true;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            AppLog.Error("Unable to seek the suggested song.", error);
            return false;
        }
    }

    internal async Task<bool> SetSuggestionPlaybackAsync(MusicSuggestionResponse suggestion, bool play,
        string title, string? coverPath, TimeSpan startPosition, Action? leavePlaylist, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_isPlaybackTransitioning || _isStemMixerSwitching) return false;
        var id = suggestion.MusicPublicId;
        _isPlaybackTransitioning = true;
        try
        {
            var state = SuggestionPlaybackState(id);
            if (!play)
            {
                if (state == AudioPlayerState.Playing) await _audioPlayerService.PauseAsync();
                return state is AudioPlayerState.Playing or AudioPlayerState.Paused;
            }
            if (state == AudioPlayerState.Playing) return true;
            if (state == AudioPlayerState.Paused)
            {
                await _audioPlayerService.ResumeAsync();
                return _audioPlayerService.AudioPlayerState == AudioPlayerState.Playing;
            }

            var response = await MizonApi.SendRequestAsync(new MediaOperation(new()
            {
                MediaPublicId = suggestion.AudioMediaPublicId
            }), token);
            if (!response.IsSuccess || response.Content is not { } media ||
                !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out _)) return false;

            token.ThrowIfCancellationRequested();
            leavePlaylist?.Invoke();
            await _audioPlayerService.PlayAsync(ResolveTrackSource(media).PlaybackPath, startPosition);
            FinishStreamingCache(id);
            if (token.IsCancellationRequested)
            {
                await _audioPlayerService.StopAsync();
                token.ThrowIfCancellationRequested();
            }
            if (_audioPlayerService.AudioPlayerState != AudioPlayerState.Playing) return false;

            _playingMusicPublicId = id;
            UpdateTrackPlaybackPresentation();
            _playbackActivity.RecordStarted(id);
            try
            {
                await _audioPlayerService.UpdateNowPlayingAsync(new()
                {
                    Title = title, Artist = suggestion.Artist, ThumbnailPath = coverPath
                });
            }
            catch (Exception error) { AppLog.Error("Unable to update suggestion playback metadata.", error); }
            return true;
        }
        finally { _isPlaybackTransitioning = false; }
    }
}
