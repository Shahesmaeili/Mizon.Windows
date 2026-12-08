
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell.Navigation;
namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    private Task _musicLoadTask = Task.CompletedTask;
    private Task _musicFileReadyTask = Task.CompletedTask;
    private Task<bool> _musicDetailsTask = Task.FromResult(false);
    public bool IsTrackMetadataLoading { get => field; private set => SetField(ref field, value); }
    public bool TrackMetadataLoadFailed { get => field; private set => SetField(ref field, value); }
    public bool IsTrackWaveformLoading { get => field; private set => SetField(ref field, value); }
    public bool IsTrackCommentsLoading { get => field; private set => SetField(ref field, value); }

    internal void SwitchDisplayedTrack(Guid musicPublicId)
    {
        BeginMusicLoad(musicPublicId, retainRelatedTab: true);
        LeaveMusicPresence();
    }

    private void BeginMusicLoad(Guid musicPublicId, bool retainRelatedTab = false)
    {
        _musicLoadCancellationTokenSource?.Cancel();
        _musicLoadCancellationTokenSource?.Dispose();
        _musicLoadCancellationTokenSource = new CancellationTokenSource();
        IsTrackMetadataLoading = true;
        TrackMetadataLoadFailed = false;
        IsTrackWaveformLoading = true;
        IsTrackCommentsLoading = true;
        ResetMusicPresentation(retainRelatedTab);
        _musicPublicId = musicPublicId;
        UpdateTrackPlaybackPresentation();
        if (HasCurrentTrackSource)
            _lastMusicPosition = _audioPlayerService.Position;
        var details = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _musicDetailsTask = details.Task;
        var fileReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _musicFileReadyTask = fileReady.Task;
        _musicLoadTask = LoadMusicAfterNavigationAsync(musicPublicId, _musicLoadCancellationTokenSource.Token, details, fileReady);
    }

    private async Task LoadMusicAfterNavigationAsync(Guid musicPublicId, CancellationToken token,
        TaskCompletionSource<bool> details, TaskCompletionSource fileReady)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ready.TrySetResult()))
        {
            fileReady.TrySetResult();
            details.TrySetResult(false);
            FinishTrackMetadataLoad(musicPublicId, token, loaded: false);
            FinishTrackTimelineLoad(musicPublicId, token);
            return;
        }
        try
        {
            // Give navigation/layout/input a turn before starting all detail requests.
            await ready.Task.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            fileReady.TrySetResult();
            details.TrySetResult(false);
            return;
        }
        if (!IsCurrentMusicLoad(musicPublicId, token))
        {
            fileReady.TrySetResult();
            details.TrySetResult(false);
            return;
        }

        // Related reads only need the new track ID, so a retained tab can
        // load alongside the metadata that will resolve album availability.
        if (RelatedLoad is { HasFailed: false }) _ = LoadSelectedRelatedTracksAsync(default);
        _ = LoadMusicDetailsAsync(musicPublicId, token, details);
        await LoadMusicAsync(musicPublicId, token, fileReady);
    }

    private async Task LoadMusicDetailsAsync(Guid musicPublicId, CancellationToken token, TaskCompletionSource<bool> details)
    {
        var loaded = false;
        try { loaded = await GetMusicAsync(musicPublicId, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            AppLog.Error("Music details could not be loaded.", error);
        }
        finally
        {
            details.TrySetResult(loaded);
            FinishTrackMetadataLoad(musicPublicId, token, loaded);
        }
    }

    private void FinishTrackMetadataLoad(Guid musicPublicId, CancellationToken token, bool loaded)
    {
        if (!IsCurrentMusicLoad(musicPublicId, token)) return;
        TrackMetadataLoadFailed = !loaded;
        IsTrackMetadataLoading = false;
        if (!loaded && AlbumDetailsTabVisible && !HasMusicAlbum)
        {
            ApplyDetailsTabs(_detailsTabs.ResolveAlbum(available: false));
            if (RelatedLoad is { HasFailed: false }) _ = LoadSelectedRelatedTracksAsync(default);
        }
        NotifyRelatedState();
    }

    private void FinishTrackTimelineLoad(Guid musicPublicId, CancellationToken token)
    {
        if (!IsCurrentMusicLoad(musicPublicId, token)) return;
        IsTrackWaveformLoading = false;
        IsTrackCommentsLoading = false;
    }

    internal async Task<bool> WaitForMusicDetailsAsync(Guid musicPublicId, CancellationToken token)
    {
        if (!IsCurrentMusicLoad(musicPublicId, token) || _musicLoadCancellationTokenSource is not { } load) return false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(load.Token, token);
        var currentDetails = _musicDetailsTask;
        var loaded = await currentDetails.WaitAsync(cancellation.Token);
        return loaded && ReferenceEquals(currentDetails, _musicDetailsTask) && IsCurrentMusicLoad(musicPublicId, token);
    }

    internal async Task<bool> PlayFromPlaylistAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_musicPublicId != musicPublicId || _musicLoadCancellationTokenSource?.IsCancellationRequested != false)
            BeginMusicLoad(musicPublicId);

        await _musicLoadTask.WaitAsync(cancellationToken);
        if (!IsCurrentMusicLoad(musicPublicId, cancellationToken) || _musicMediaResponse is null || _isPlaybackTransitioning)
            return false;

        // Stop first so PlayAsync cannot accidentally pause the old song or resume its position.
        await _audioPlayerService.StopAsync();
        if (!IsCurrentMusicLoad(musicPublicId, cancellationToken)) return false;
        await PlayAsync(null, cancellationToken);
        if (!IsCurrentMusicLoad(musicPublicId, cancellationToken))
        {
            // AudioGraph's create-node API is not cancellable. If cancellation arrived
            // during it, release this source before the next queued start acquires playback.
            if (_musicPublicId == musicPublicId) await _audioPlayerService.StopAsync();
            return false;
        }

        // Background queue advances share the player, but do not leave page-only presence timers running.
        if (NavigationService.CurrentInternalPage is not MusicsPage)
        {
            StopAudioRenderWatching();
            _musicListenerPositionTimer.Stop();
            _ = MizonSocket.LeaveEntityAsync();
        }
        return _audioPlayerService.AudioPlayerState == AudioPlayerState.Playing;
    }
}
