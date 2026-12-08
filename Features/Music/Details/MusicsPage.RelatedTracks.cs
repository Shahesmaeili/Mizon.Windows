using Mizon.Windows.Features.Music.Catalog;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Collections.Specialized;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private string RelatedSectionLabel(bool album, int revision) => Text(album ? "RelatedAlbum" : "ArtistTracks", revision);

    private string RelatedStatusText(bool failed, int revision) =>
        Text(failed ? "RelatedFailed" : "RelatedEmpty", revision);

    private bool _detailsPresentationQueued;
    private bool _discussionRowsReplaced;
    private string? _presentedDetailsTab;
    private Guid _presentedDetailsTrack;

    private RadioButton? SelectedDetailsButton(string? section) => section switch
    {
        "album" => AlbumDetailsTab,
        "artists" => ContributorDetailsTab,
        "comments" => CommentsDetailsTab,
        _ => null
    };

    private void DetailsTabLayout_Changed(object sender, SizeChangedEventArgs args) =>
        DetailsTabSelection?.InvalidatePlacement();

    private void UpdateDetailsTabSelection() =>
        DetailsTabSelection.SelectedElement = SelectedDetailsButton(ViewModel.SelectedDetailsSection);

    private void DiscussionRows_Changed(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.Action != NotifyCollectionChangedAction.Reset) return;
        _discussionRowsReplaced = true;
        QueueDetailsTabPresentation();
    }

    private void QueueDetailsTabPresentation()
    {
        if (!_pageActive || _detailsPresentationQueued) return;
        _detailsPresentationQueued = DispatcherQueue.TryEnqueue(RefreshDetailsTabPresentation);
    }

    private void RefreshDetailsTabPresentation()
    {
        _detailsPresentationQueued = false;
        if (!IsMusicDetailsActive) return;
        var section = ViewModel.SelectedDetailsSection;
        var changed = _presentedDetailsTrack != MusicPublicId || _presentedDetailsTab != section;
        _presentedDetailsTrack = MusicPublicId;
        _presentedDetailsTab = section;
        if (changed && section != "comments") StopDiscussionPortraitLoads();

        if (section is "album" or "artists")
        {
            var loading = ViewModel.RelatedLoading;
            var reset = changed || loading && !RelatedTracksLoadHost.IsLoading;
            RelatedTracksLoadHost.IsLoading = loading;
            if (reset) RelatedTracksLoadHost.ResetPresentation();
        }
        else if (section == "comments")
        {
            DiscussionLoadHost.IsLoading = ViewModel.DiscussionLoading;
            if (changed || _discussionRowsReplaced) DiscussionLoadHost.ResetPresentation();
            if (changed)
                foreach (var comment in _visibleDiscussionRows.Values) RequestDiscussionPortrait(comment);
        }
        _discussionRowsReplaced = false;
    }

    private void ResetDetailsTabPresentation()
    {
        _presentedDetailsTrack = Guid.Empty;
        _presentedDetailsTab = null;
        _discussionRowsReplaced = false;
        DetailsTabSelection.SelectedElement = null;
    }

    private async void DetailsTab_Checked(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive || sender is not RadioButton { Tag: string section } ||
            section == ViewModel.SelectedDetailsSection) return;
        await SelectTrackSectionAsync(section);
    }

    private async Task<bool> SelectTrackSectionAsync(string section, CancellationToken token = default)
    {
        if (!IsMusicDetailsActive) return false;
        if (section != ViewModel.SelectedDetailsSection)
        {
            CancelCommentNavigation();
            CommentNavigationNotice.IsOpen = false;
        }
        try { return await ViewModel.SelectTrackDetailsSectionAsync(section, token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AppLog.Error("Track details tab could not be loaded.", error);
            return false;
        }
    }

    private async void DetailsTab_Retry(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive) return;
        if (XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), sender)
            && SelectedDetailsButton(ViewModel.SelectedDetailsSection) is { } tab)
        {
            var bringIntoView = DetailsScroller.BringIntoViewOnFocusChange;
            DetailsScroller.BringIntoViewOnFocusChange = false;
            try { tab.Focus(FocusState.Programmatic); }
            finally { DetailsScroller.BringIntoViewOnFocusChange = bringIntoView; }
        }

        await ViewModel.RetrySelectedDetailsSectionAsync();
    }

    private void RelatedTrack_Requested(object? sender, DiscoveryMusicItemViewModel item) =>
        OpenRelatedTrack(item.PublicId, moveFocusToCover: true);

    private bool OpenRelatedTrack(Guid id, bool moveFocusToCover = false)
    {
        if (!IsMusicDetailsActive || id == Guid.Empty || _trackNavigationParameters is not { } parameters
            || ViewModel.RelatedTracks?.FirstOrDefault(track => track.PublicId == id) is not { } track) return false;
        if (id == MusicPublicId) return true;

        // Snapshot the realized card before scrolling or replacing the rail's items.
        var transition = MusicCoverTransition.Prepare(RelatedTracksRail.GetRealizedCover(track),
            previewFilePath: track.CoverImagePath);

        MusicPublicId = id;
        // The frame keeps one entry for the details page. Reentering it after
        // another page should restore the selected song and leave old comments behind.
        parameters[PageConstants.MUSIC_ID] = id;
        parameters.Remove(PageConstants.MUSIC_COMMENT_ID);
        _pendingCommentPublicId = Guid.Empty;
        CommentNavigationNotice.IsOpen = false;

        CloseTrackAudience();
        CloseWaveformCommentPreview();
        ClearWaveformCommentEmphasis();
        ViewModel.ClearWaveformHover();
        ResetDiscussionComposer();
        CancelCommentNavigation();
        CloseTrackStorySurfaces();
        ResetCoverPreview();
        ClearCoverTransition();

        if (moveFocusToCover) RestoreCoverFocus(suppressScroll: true);
        ((App)App.Current).Services.GetRequiredService<MusicPlaylistPlaybackService>().TrackDisplayed(id);
        ViewModel.SwitchDisplayedTrack(id);
        TrackInsights.Attach(id, ViewModel);
        RefreshTrackTitle();
        RefreshTrackLoadingPresentation();
        ViewModel.GetCompletedMusicDownloadPath();
        RefreshTrackDownloadButton();

        // The rail is below the fold. Align the existing viewport with the
        // destination before letting ConnectedAnimation take over its cover.
        if (transition is not null) BeginCoverTransition(transition, waitForScrollTop: true);
        DetailsScroller.ChangeView(null, 0, null, disableAnimation: true);
        return true;
    }
}
