using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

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

    internal async ValueTask<MusicListeningInsightsResponse?> ReadListeningInsightsAsync(Guid track, CancellationToken token) =>
        (await MizonApi.SendRequestAsync(new MusicListeningInsightsOperation(new() { MusicPublicId = track }), token)).Content;

    internal async ValueTask<MusicPulseInsightsResponse?> ReadPulseInsightsAsync(Guid track, CancellationToken token) =>
        (await MizonApi.SendRequestAsync(new MusicPulseInsightsOperation(new() { MusicPublicId = track }), token)).Content;
}
