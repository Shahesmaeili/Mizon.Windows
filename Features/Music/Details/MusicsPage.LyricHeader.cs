using Microsoft.Extensions.DependencyInjection;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Navigation;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _lyricHeaderPlayback;

    private void RefreshLyricHeader()
    {
        CurrentLyricText.Update(ViewModel.LyricHeader, ViewModel.ActiveLyricHeaderGrapheme, Text("PlayFromLyricWord"));
        RefreshLyricArchive();
    }

    private async void LyricHeader_WordInvoked(LyricHeaderTimeline line, int index)
    {
        if (!ReferenceEquals(ViewModel.LyricHeader, line))
            return;

        var track = MusicPublicId;
        try
        {
            if (await PlayLyricHeaderWordAsync(track, line.LineOrder, index, CancellationToken.None))
                return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            AppLog.Error("Unable to play from the selected lyric word.", error);
        }

        if (IsMusicDetailsActive && MusicPublicId == track)
            ((App)App.Current).Services.GetRequiredService<TeachingTipService>()
                .ShowMessage(Text("PlayFromLyricWord"), Text("LyricWordPlaybackFailed"), Text("Dismiss"));
    }

    private Task<bool> PlayLyricHeaderWordAsync(Guid track, int lineOrder, int index, CancellationToken token) =>
        PlayLyricHeaderAsync(track, lineOrder, ViewModel.LyricHeader?.GetWordStart(index), token);

    private Task<bool> PlayLyricHeaderGraphemeAsync(Guid track, int lineOrder, int index, CancellationToken token) =>
        PlayLyricHeaderAsync(track, lineOrder,
            ViewModel.LyricHeader is { } line && (uint)index < (uint)line.Graphemes.Length ? line.Graphemes[index].Start : null, token);

    private async Task<bool> PlayLyricHeaderAsync(Guid track, int lineOrder, int? start, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || _isCoverPreviewOpen || MusicPublicId != track ||
            ViewModel.LyricHeader?.LineOrder != lineOrder || start is not int positionMs)
            return false;

        return await PlayLyricPositionAsync(track, positionMs, token);
    }

    private async Task<bool> PlayLyricPositionAsync(Guid track, int positionMs, CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _lyricHeaderPlayback?.Cancel();
        _lyricHeaderPlayback = request;
        try
        {
            return await ViewModel.ActivateMusicAsync(track, MusicActivationAction.Play, request.Token,
                TimeSpan.FromMilliseconds(positionMs));
        }
        finally
        {
            if (ReferenceEquals(_lyricHeaderPlayback, request))
                _lyricHeaderPlayback = null;
        }
    }
}
