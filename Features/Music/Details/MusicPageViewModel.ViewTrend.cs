using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;

namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    private (Guid Track, Task Write)? _viewRecording;

    internal async ValueTask<MusicViewHistoryResponse?> ReadViewHistoryAsync(Guid musicId, string period, CancellationToken token)
    {
        if (_viewRecording is { } recording && recording.Track == musicId && !recording.Write.IsCompletedSuccessfully)
            await recording.Write.WaitAsync(token);
        var response = await MizonApi.SendRequestAsync(new MusicViewHistoryOperation(new()
        {
            MusicPublicId = musicId,
            Period = period
        }), token);
        return response.Content is { Buckets.Length: > 0 and <= 30 } history && history.Period == period ? history : null;
    }

    internal async ValueTask<MusicCommentInsightsResponse?> ReadCommentInsightsAsync(Guid track, CancellationToken token) =>
        (await MizonApi.SendRequestAsync(new MusicCommentInsightsOperation(new() { MusicPublicId = track }), token)).Content;

    internal async ValueTask<MusicPlaylistInsightsResponse?> ReadPlaylistInsightsAsync(Guid track, CancellationToken token) =>
        (await MizonApi.SendRequestAsync(new MusicPlaylistInsightsOperation(new() { MusicPublicId = track }), token)).Content;

    internal bool OpenInsightPlaylist(Guid track, Guid playlist)
    {
        if (track == Guid.Empty || track != CurrentMusicPublicId || playlist == Guid.Empty || NavigationService.CurrentInternalPage is not MusicsPage)
            return false;

        NavigationService.OpenMusicPlaylist(playlist);
        return true;
    }

    internal async ValueTask<MusicPulseInsightsResponse?> ReadPulseInsightsAsync(Guid track, CancellationToken token) =>
        (await MizonApi.SendRequestAsync(new MusicPulseInsightsOperation(new() { MusicPublicId = track }), token)).Content;
}
