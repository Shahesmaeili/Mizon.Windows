using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Common;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private string RelatedSectionLabel(bool album, int revision) => Text(album ? "RelatedAlbum" : "ArtistTracks", revision);

    private string RelatedStatusText(bool loading, bool failed, int revision) =>
        loading ? Localization.GetString("MusicHome/LoadingMusic", revision)
            : Text(failed ? "RelatedFailed" : "RelatedEmpty", revision);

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

    private async void RelatedTracks_Retry(object sender, RoutedEventArgs args)
    {
        if (IsMusicDetailsActive) await ViewModel.RetryRelatedTracksAsync();
    }

    private void RelatedTrack_Requested(object? sender, DiscoveryMusicItemViewModel item) =>
        OpenRelatedTrack(item.PublicId);

    private bool OpenRelatedTrack(Guid id)
    {
        if (!IsMusicDetailsActive || id == Guid.Empty || ViewModel.RelatedTracks?.Any(track => track.PublicId == id) != true) return false;
        if (id == MusicPublicId) return true;
        ViewModel.NavigationService.InternalNavigate(typeof(MusicsPage), new() { [PageConstants.MUSIC_ID] = id });
        return true;
    }
}
