using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using WinRT.Interop;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _trackShareRequest;

    private void TrackShareRequested(object sender, RoutedEventArgs args) => TryShareTrack();
    private async void TrackCopyRequested(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive || TrackShareActions.IsCopyPending) return;

        var track = MusicPublicId;
        TrackShareActions.SetCopyPending(true);
        try
        {
            await Task.Yield();
            if (MusicPublicId == track) TryCopyActiveTrack();
        }
        finally
        {
            TrackShareActions.SetCopyPending(false);
        }
    }

    private bool TryCopyActiveTrack()
    {
        if (!IsMusicDetailsActive) return false;
        try
        {
            return ViewModel.TryCopyTrackLink();
        }
        catch (Exception error)
        {
            AppLog.Error("Could not copy the track link.", error);
            return false;
        }
    }

    private bool TryShareTrack()
    {
        if (!IsMusicDetailsActive || MusicPublicId == Guid.Empty || _trackShareRequest != null) return false;
        var id = MusicPublicId;
        var item = new global::Mizon.Windows.Messenger.MessengerMediaLink(ViewModel.Title,
            string.Join(" · ", new[] { ViewModel.AlbumTitle, ViewModel.Duration }), $"mizon://music/{id:D}");
        _ = global::Mizon.Windows.Messenger.MediaShareDialog.ShowAsync(this, item, () => TryWindowsShare(),
            VisibleCoverSource, () => IsMusicDetailsActive && MusicPublicId == id);
        return true;
    }

    private bool TryWindowsShare()
    {
        if (_trackShareRequest is not null || !IsMusicDetailsActive || ViewModel.GetTrackLink() is not { } link ||
            App.MainMizonWindow is not { } window) return false;

        var track = MusicPublicId;
        var title = string.IsNullOrWhiteSpace(ViewModel.Title) ? Text("ShareTrack") : ViewModel.Title;

        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var manager = DataTransferManagerInterop.GetForWindow(hwnd);
            var pending = new CancellationTokenSource();
            _trackShareRequest = pending;
            manager.DataRequested += OnDataRequested;
            TrackShareActions.SetSharePending(true);
            _ = ExpireTrackShareAsync();
            try
            {
                DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
            }
            catch
            {
                pending.Cancel();
                throw;
            }
            return true;

            void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs eventArgs)
            {
                pending.Cancel();
                if (!IsMusicDetailsActive || MusicPublicId != track)
                {
                    eventArgs.Request.FailWithDisplayText(Text("ShareTrackFailed"));
                    return;
                }

                eventArgs.Request.Data.Properties.Title = title;
                eventArgs.Request.Data.SetText(link);
            }

            async Task ExpireTrackShareAsync()
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), pending.Token);
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested)
                {
                }
                finally
                {
                    manager.DataRequested -= OnDataRequested;
                    if (ReferenceEquals(_trackShareRequest, pending))
                    {
                        _trackShareRequest = null;
                        TrackShareActions.SetSharePending(false);
                    }
                    pending.Dispose();
                }
            }
        }
        catch (Exception error)
        {
            AppLog.Error("Could not open Windows Share for the track.", error);
            return false;
        }
    }
}
