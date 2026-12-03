using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Responses.Media;
using Mizon.Windows.Services;
using Microsoft.UI.Dispatching;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private readonly Dictionary<Guid, Task<string>> _activeMusicDownloads = [];

    internal async Task<string> DownloadCurrentMusicAsync()
    {
        var musicId = _musicPublicId;
        var loadToken = _musicLoadCancellationTokenSource?.Token ?? CancellationToken.None;
        if (musicId == Guid.Empty) throw new InvalidOperationException("هنوز آهنگی انتخاب نشده است.");
        await _musicLoadTask.WaitAsync(loadToken);
        loadToken.ThrowIfCancellationRequested();
        if (!IsCurrentMusicLoad(musicId, loadToken)) throw new OperationCanceledException(loadToken);
        var media = await GetMusicMediaAsync(loadToken)
            ?? throw new InvalidOperationException("فایل این آهنگ در دسترس نیست.");
        if (!IsCurrentMusicLoad(musicId, loadToken)) throw new OperationCanceledException(loadToken);

        var path = await EnsureMusicDownloadAsync(media, musicId, loadToken).WaitAsync(loadToken);
        if (!IsCurrentMusicLoad(musicId, loadToken)) throw new OperationCanceledException(loadToken);
        return path;
    }

    private Task<string> EnsureMusicDownloadAsync(MediaResponse media, Guid musicId, CancellationToken token = default)
    {
        if (_activeMusicDownloads.TryGetValue(media.MediaPublicId, out var existing)) return existing;
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activeMusicDownloads.Add(media.MediaPublicId, completion.Task);
        _ = DownloadMusicAndCompleteAsync(media, musicId, completion, token);
        return completion.Task;
    }

    private async Task DownloadMusicAndCompleteAsync(MediaResponse media, Guid musicId,
        TaskCompletionSource<string> completion, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var source = ResolveTrackSource(media);
            var path = source.CachePath;
            if (!source.IsCached)
            {
                if (_musicPublicId == musicId)
                {
                    IsMusicDownloading = true;
                    MusicDownloadProgress = 0;
                }
                var progress = new TrackDownloadProgress(this, musicId, media.MediaPublicId, completion.Task);
                path = await _mediaDownloader.DownloadToCacheAsync(media, source.Origin, progress: progress, cancellationToken: token);
            }
            if (_musicPublicId == musicId) MusicDownloadProgress = 100;
            completion.TrySetResult(path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            completion.TrySetCanceled(token);
        }
        catch (Exception error)
        {
            AppLog.Error($"Music cache download failed. MusicPublicId='{musicId}'.", error);
            completion.TrySetException(error);
            // Opportunistic playback caching may have no waiter. Explicit downloads
            // await this same task and still receive the failure.
            _ = completion.Task.Exception;
        }
        finally
        {
            _activeMusicDownloads.Remove(media.MediaPublicId);
            if (_musicPublicId == musicId) IsMusicDownloading = false;
        }
    }

    private sealed class TrackDownloadProgress(MusicPageViewModel owner, Guid musicId, Guid mediaId, Task<string> transfer)
        : IProgress<MediaDownloader.MediaDownloadProgress>
    {
        private int _percentage = -1;
        private int _queued;

        public void Report(MediaDownloader.MediaDownloadProgress value)
        {
            var percent = (int)value.Percentage;
            if (Interlocked.Exchange(ref _percentage, percent) == percent || Interlocked.Exchange(ref _queued, 1) != 0) return;
            owner._dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ReportOnDispatcher);
        }

        private void ReportOnDispatcher()
        {
            Interlocked.Exchange(ref _queued, 0);
            if (owner._musicPublicId == musicId && owner._activeMusicDownloads.TryGetValue(mediaId, out var active)
                && ReferenceEquals(active, transfer))
                owner.MusicDownloadProgress = Volatile.Read(ref _percentage);
        }
    }
}
