using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private (Guid Track, Task Write)? _viewRecording;

    internal async Task<MusicViewTrendResponse?> ReadViewTrendAsync(Guid musicId, string period, CancellationToken token)
    {
        if (_viewRecording is { } recording && recording.Track == musicId && !recording.Write.IsCompletedSuccessfully)
            await recording.Write.WaitAsync(token);
        var response = await MizonApi.SendRequestAsync(new MusicViewTrendOperation(new()
        {
            MusicPublicId = musicId,
            Period = period
        }), token);
        return response.Content;
    }
}
