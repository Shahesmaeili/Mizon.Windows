using System.Linq;
using System.Diagnostics;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly TimeSpan LyricExpansionDuration = TimeSpan.FromMilliseconds(240);
    private long _lyricExpansionStarted;
    private double _lyricExpansionFrom, _lyricExpansionTarget;
    private bool _lyricExpansionTicking;
    private bool _lyricBodyOpen;

    private void TrackLyrics_Expanding(Expander sender, ExpanderExpandingEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_pageActive || !TrackLyricsExpander.IsExpanded) return;
            SetTrackLyricBodyOpen(true, animate: true);
            RefreshLyricArchive();
        });

    private void TrackLyrics_Collapsed(Expander sender, ExpanderCollapsedEventArgs args) =>
        SetTrackLyricBodyOpen(false, animate: true);

    private void SetTrackLyricBodyOpen(bool open, bool animate)
    {
        _lyricBodyOpen = open;
        TrackLyricTranslation.IsEnabled = TrackLyricArchive.IsEnabled = open;
        if (!open)
        {
            MoveTrackLyricViewport(0, animate);
            return;
        }

        TrackLyricViewport.Visibility = Visibility.Visible;
        var width = TrackLyricsExpander.ActualWidth;
        if (width <= 0) return;
        TrackLyricBody.Width = width;
        TrackLyricBody.Measure(new Size(width, double.PositiveInfinity));
        MoveTrackLyricViewport(TrackLyricBody.DesiredSize.Height, animate);
    }

    private void TrackLyricViewport_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        TrackLyricViewportClip.Rect = new Rect(0, 0, args.NewSize.Width, args.NewSize.Height);
        if (_lyricBodyOpen && args.NewSize.Width > 0 && args.NewSize.Width != args.PreviousSize.Width)
            TrackLyricBody.Width = args.NewSize.Width;
    }

    private void TrackLyricBody_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (_pageActive && _lyricBodyOpen)
            MoveTrackLyricViewport(args.NewSize.Height, animate: true);
    }

    private void MoveTrackLyricViewport(double height, bool animate)
    {
        if (!double.IsFinite(height) || height < 0) return;
        if (!animate || !CanAnimateTrackLoad || Math.Abs(TrackLyricViewport.Height - height) < .5)
        {
            FinishLyricExpansion(height);
            return;
        }
        if (_lyricExpansionTicking && Math.Abs(_lyricExpansionTarget - height) < .5) return;
        _lyricExpansionFrom = TrackLyricViewport.Height;
        _lyricExpansionTarget = height;
        _lyricExpansionStarted = Stopwatch.GetTimestamp();
        if (_lyricExpansionTicking) return;
        _lyricExpansionTicking = true;
        CompositionTarget.Rendering += RenderLyricExpansion;
    }

    private void RenderLyricExpansion(object? sender, object args)
    {
        var progress = CanAnimateTrackLoad
            ? Math.Clamp(Stopwatch.GetElapsedTime(_lyricExpansionStarted).TotalMilliseconds /
                LyricExpansionDuration.TotalMilliseconds, 0, 1)
            : 1;
        if (progress >= 1)
        {
            FinishLyricExpansion(_lyricExpansionTarget);
            return;
        }

        var eased = progress * progress * (3 - 2 * progress);
        TrackLyricViewport.Height = _lyricExpansionFrom + (_lyricExpansionTarget - _lyricExpansionFrom) * eased;
    }

    private void FinishLyricExpansion(double height)
    {
        if (_lyricExpansionTicking)
        {
            CompositionTarget.Rendering -= RenderLyricExpansion;
            _lyricExpansionTicking = false;
        }
        TrackLyricViewport.Height = height;
        if (_lyricBodyOpen) return;

        TrackLyricViewport.Visibility = Visibility.Collapsed;
        ResetLyricArchive();
    }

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
