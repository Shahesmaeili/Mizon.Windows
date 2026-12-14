using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private void TrackLyrics_Expanding(Expander sender, ExpanderExpandingEventArgs args) =>
        DispatcherQueue.TryEnqueue(RefreshLyricArchive);

    private void TrackLyrics_Collapsed(Expander sender, ExpanderCollapsedEventArgs args) => ResetLyricArchive();

    private void TrackLyricArchive_Loaded(object sender, RoutedEventArgs args) => RefreshLyricArchive();

    private void ResetLyricArchive()
    {
        TrackLyricArchive.LineInvoked -= TrackLyricLineInvoked;
        TrackLyricArchive.SetLines(null);
    }

    private void RefreshLyricArchive()
    {
        if (!_pageActive || !TrackLyricsExpander.IsExpanded || !TrackLyricArchive.IsLoaded) return;
        TrackLyricArchive.LineInvoked -= TrackLyricLineInvoked;
        TrackLyricArchive.LineInvoked += TrackLyricLineInvoked;
        TrackLyricArchive.SelectPlaybackLine(ViewModel.ActiveLyricLineOrder);
        TrackLyricArchive.SetLines(ViewModel.Lyrics);
    }

    internal Task<bool> PlayArchiveLineAsync(Guid track, int order, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || _isCoverPreviewOpen || MusicPublicId != track ||
            ViewModel.Lyrics.FirstOrDefault(line => line.LineOrder == order) is not { StartTimeInMilliseconds: >= 0 } row)
            return Task.FromResult(false);
        return PlayLyricPositionAsync(track, row.StartTimeInMilliseconds, token);
    }

    private async void TrackLyricLineInvoked(MusicLyricLineItemViewModel row)
    {
        if (!ViewModel.Lyrics.Contains(row)) return;
        try { await PlayArchiveLineAsync(MusicPublicId, row.LineOrder, CancellationToken.None); }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Error("Could not play from the selected lyric line.", error); }
    }
}
