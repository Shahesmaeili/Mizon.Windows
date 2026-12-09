using Microsoft.Extensions.DependencyInjection;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Navigation;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _lyricHeaderPlayback;

    private void RefreshLyricHeader() =>
        CurrentLyricText.Update(ViewModel.LyricHeader, ViewModel.ActiveLyricHeaderGrapheme, Text("PlayFromLyricLetter"));

    private async void LyricHeader_GraphemeInvoked(LyricHeaderTimeline line, int index)
    {
        if (!ReferenceEquals(ViewModel.LyricHeader, line))
            return;

        var track = MusicPublicId;
        try
        {
            if (await PlayLyricHeaderGraphemeAsync(track, line.LineOrder, index, CancellationToken.None))
                return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            AppLog.Error("Unable to play from the selected lyric letter.", error);
        }

        if (IsMusicDetailsActive && MusicPublicId == track)
            ((App)App.Current).Services.GetRequiredService<TeachingTipService>()
                .ShowMessage(Text("PlayFromLyricLetter"), Text("LyricLetterPlaybackFailed"), Text("Dismiss"));
    }

    private async Task<bool> PlayLyricHeaderGraphemeAsync(Guid track, int lineOrder, int index, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || _isCoverPreviewOpen || MusicPublicId != track ||
            ViewModel.LyricHeader is not { } line || line.LineOrder != lineOrder || (uint)index >= (uint)line.Graphemes.Length)
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _lyricHeaderPlayback?.Cancel();
        _lyricHeaderPlayback = request;
        try
        {
            return await ViewModel.ActivateMusicAsync(track, MusicActivationAction.Play, request.Token,
                TimeSpan.FromMilliseconds(line.Graphemes[index].Start));
        }
        finally
        {
            if (ReferenceEquals(_lyricHeaderPlayback, request))
                _lyricHeaderPlayback = null;
        }
    }
}
