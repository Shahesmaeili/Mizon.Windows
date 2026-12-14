using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Mizon.Windows.Infrastructure.Diagnostics;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly Color[] LyricArchiveColors =
    [
        Color.FromArgb(26, 82, 127, 226), Color.FromArgb(26, 187, 87, 190),
        Color.FromArgb(26, 39, 177, 154), Color.FromArgb(26, 242, 141, 64),
        Color.FromArgb(26, 226, 85, 125), Color.FromArgb(26, 118, 100, 235)
    ];

    private MusicLyricLineItemViewModel? _archiveLine;
    private Storyboard? _archiveTintMotion;
    private int _archiveColor;

    private void TrackLyrics_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        _archiveLine = null;
        DispatcherQueue.TryEnqueue(RefreshLyricArchive);
    }

    private void TrackLyrics_Collapsed(Expander sender, ExpanderCollapsedEventArgs args) => ResetLyricArchive();

    private void TrackLyricsRows_Loaded(object sender, RoutedEventArgs args) => RefreshLyricArchive();

    private void ResetLyricArchive()
    {
        _archiveTintMotion?.Stop();
        _archiveTintMotion = null;
        _archiveLine = null;
    }

    private void RefreshLyricArchive()
    {
        if (!_pageActive || !TrackLyricsExpander.IsExpanded || !TrackLyricsRows.IsLoaded) return;
        var line = ViewModel.Lyrics.FirstOrDefault(row => row.LineOrder == ViewModel.ActiveLyricLineOrder);
        if (ReferenceEquals(line, _archiveLine)) return;
        _archiveLine = line;
        if (line is null) return;

        var from = TrackLyricsTint.Color;
        _archiveTintMotion?.Stop();
        var paletteIndex = Random.Shared.Next(LyricArchiveColors.Length - 1);
        _archiveColor = paletteIndex >= _archiveColor ? paletteIndex + 1 : paletteIndex;
        var target = LyricArchiveColors[_archiveColor];
        TrackLyricsTint.Color = target;
        var animate = _waveformAnimations.AnimationsEnabled;
        if (animate)
        {
            var color = new ColorAnimation
            {
                From = from, To = target, Duration = new Duration(TimeSpan.FromMilliseconds(360)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(color, TrackLyricsTint);
            Storyboard.SetTargetProperty(color, "Color");
            _archiveTintMotion = new Storyboard();
            _archiveTintMotion.Children.Add(color);
            _archiveTintMotion.Begin();
        }

        // Keep the selected row visible for keyboard and controller navigation.
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Button
            { FocusState: FocusState.Keyboard, DataContext: MusicLyricLineItemViewModel }) return;
        var index = ViewModel.Lyrics.IndexOf(line);
        if (index >= 0)
            TrackLyricsRows.GetOrCreateElement(index).StartBringIntoView(new BringIntoViewOptions
            {
                VerticalAlignmentRatio = .5,
                AnimationDesired = animate
            });
    }

    internal Task<bool> PlayArchiveLineAsync(Guid track, int order, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || _isCoverPreviewOpen || MusicPublicId != track ||
            ViewModel.Lyrics.FirstOrDefault(line => line.LineOrder == order) is not { StartTimeInMilliseconds: >= 0 } row)
            return Task.FromResult(false);
        return PlayLyricPositionAsync(track, row.StartTimeInMilliseconds, token);
    }

    private async void TrackLyricLine_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: MusicLyricLineItemViewModel row } || !ViewModel.Lyrics.Contains(row)) return;
        try { await PlayArchiveLineAsync(MusicPublicId, row.LineOrder, CancellationToken.None); }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Error("Could not play from the selected lyric line.", error); }
    }
}
