using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Services;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private bool _usingTrackDownloadButton;

    private void RefreshTrackDownloadButton()
    {
        var downloading = ViewModel.IsMusicDownloading || (_usingTrackDownloadButton && !ViewModel.HasDownloadedMusic);
        var label = Text(downloading ? "DownloadInProgress" : ViewModel.HasDownloadedMusic ? "OpenDownloadFolder" : "Download");
        TrackDownloadIcon.Symbol = ViewModel.HasDownloadedMusic ? Symbol.FolderOpen : Symbol.ArrowDownload;
        TrackDownloadIcon.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
        TrackDownloadProgressRing.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        TrackDownloadProgressRing.IsActive = _pageActive && downloading;
        AutomationProperties.SetName(TrackDownloadButton, label);
        ToolTipService.SetToolTip(TrackDownloadButton, label);
    }

    private async void TrackDownloadButton_Click(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive || _usingTrackDownloadButton) return;
        var track = MusicPublicId;
        var reveal = ViewModel.GetCompletedMusicDownloadPath() is not null;
        _usingTrackDownloadButton = true;
        RefreshTrackDownloadButton();
        try
        {
            var completed = reveal
                ? await RevealDownloadedTrackAsync(default)
                : await ViewModel.DownloadCurrentMusicAsync();
            if (!IsMusicDetailsActive || MusicPublicId != track) return;
            if (!completed) await ShowTrackDownloadFailureAsync(reveal);
            else if (!reveal)
            {
                var peer = FrameworkElementAutomationPeer.FromElement(TrackDownloadButton)
                    ?? FrameworkElementAutomationPeer.CreatePeerForElement(TrackDownloadButton);
                peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
                    AutomationNotificationProcessing.ImportantMostRecent, Text("DownloadCompleted"), "MusicDownload");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            AppLog.Error("Track download action failed.", error);
            if (IsMusicDetailsActive && MusicPublicId == track) await ShowTrackDownloadFailureAsync(reveal);
        }
        finally
        {
            _usingTrackDownloadButton = false;
            if (_pageActive) RefreshTrackDownloadButton();
        }
    }

    private async Task<bool> RevealDownloadedTrackAsync(CancellationToken token)
    {
        if (!IsMusicDetailsActive || ViewModel.GetCompletedMusicDownloadPath() is not { } path) return false;
        var track = MusicPublicId;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(token);
            var folder = await file.GetParentAsync().AsTask(token);
            if (!IsMusicDetailsActive || MusicPublicId != track || folder is null) return false;
            var options = new FolderLauncherOptions();
            options.ItemsToSelect.Add(file);
            token.ThrowIfCancellationRequested();
            return await Launcher.LaunchFolderAsync(folder, options).AsTask(token);
        }
        catch (FileNotFoundException)
        {
            ViewModel.GetCompletedMusicDownloadPath();
            return false;
        }
    }

    private async Task ShowTrackDownloadFailureAsync(bool reveal)
    {
        try
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot };
            await ShowLocalizedTrackDialogAsync(dialog, () =>
            {
                dialog.Title = Text(reveal ? "DownloadFolderFailed" : "DownloadFailed");
                dialog.Content = reveal ? null : Text("DownloadRetry");
                dialog.CloseButtonText = Text("Close");
            });
        }
        catch (Exception error) { AppLog.Error("Download error dialog could not be displayed.", error); }
    }
}
