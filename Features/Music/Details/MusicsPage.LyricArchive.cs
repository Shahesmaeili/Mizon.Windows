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
        if (_lyricTranslationTrack != MusicPublicId)
            PresentLyricTranslation(MusicPublicId, null, null);
        TrackLyricArchive.LineInvoked -= TrackLyricLineInvoked;
        TrackLyricArchive.LineInvoked += TrackLyricLineInvoked;
        TrackLyricArchive.SelectPlaybackLine(ViewModel.ActiveLyricLineOrder);
        TrackLyricArchive.SetLines(ViewModel.Lyrics);
    }

    private CancellationTokenSource? _lyricTranslationLoad;
    private Guid? _selectedLyricTranslation;
    private bool _syncingLyricTranslation;
    private Guid _lyricTranslationTrack;

    private async void TrackLyricTranslation_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (TrackLyricTranslation is null) return;
        var id = (TrackLyricTranslation.SelectedItem as LyricTranslationOption)?.PublicId;
        if (_syncingLyricTranslation) return;
        var track = MusicPublicId;
        if (!await SelectLyricTranslationAsync(track, id == Guid.Empty ? null : id, CancellationToken.None) &&
            IsMusicDetailsActive && MusicPublicId == track && _lyricTranslationLoad is null &&
            (TrackLyricTranslation.SelectedItem as LyricTranslationOption)?.PublicId == id)
            SyncLyricTranslationSelection(_selectedLyricTranslation);
    }

    public async Task<bool> SelectLyricTranslationAsync(Guid musicId, Guid? lyricId, CancellationToken token)
    {
        if (!IsMusicDetailsActive || MusicPublicId != musicId || token.IsCancellationRequested ||
            (lyricId.HasValue && !ViewModel.LyricTranslations.Any(option => option.PublicId == lyricId))) return false;

        _lyricTranslationLoad?.Cancel();
        if (lyricId is null)
        {
            PresentLyricTranslation(musicId, null, null);
            return true;
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _lyricTranslationLoad = request;
        try
        {
            var translation = await ViewModel.ReadLyricTranslationAsync(musicId, lyricId.Value, request.Token);
            if (request.IsCancellationRequested || !IsMusicDetailsActive || MusicPublicId != musicId || translation is null)
                return false;

            PresentLyricTranslation(musicId, lyricId, translation);
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            AppLog.Error("Could not load the selected lyric translation.", error);
            return false;
        }
        finally
        {
            if (ReferenceEquals(_lyricTranslationLoad, request)) _lyricTranslationLoad = null;
        }
    }

    private void PresentLyricTranslation(Guid track, Guid? id, IReadOnlyDictionary<int, string>? lines)
    {
        _lyricTranslationTrack = track;
        _selectedLyricTranslation = id;
        TrackLyricArchive.SetTranslation(lines);
        SyncLyricTranslationSelection(id);
    }

    private void SyncLyricTranslationSelection(Guid? id)
    {
        _syncingLyricTranslation = true;
        try
        {
            TrackLyricTranslation.SelectedItem = ViewModel.LyricTranslations
                .FirstOrDefault(option => option.PublicId == (id ?? Guid.Empty));
        }
        finally { _syncingLyricTranslation = false; }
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
