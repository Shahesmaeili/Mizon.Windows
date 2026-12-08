
using System;
using System.Threading.Tasks;
using Mizon.Windows.Features.Music.Playback;
namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    private MusicTransportMotion? _transportIntent;
    public bool IsTransportVisuallyPlaying { get; private set; }

    private void RefreshTransportPresentation()
    {
        var playing = MusicTransportMotion.ResolvePlaying(_musicPublicId, IsPlaying, _transportIntent);
        if (playing == IsTransportVisuallyPlaying) return;
        IsTransportVisuallyPlaying = playing;
        OnPropertyChanged(nameof(IsTransportVisuallyPlaying));
    }

    private async Task SetCurrentTrackPlayStateAsync(Guid track, bool playing)
    {
        _transportIntent = new(track, playing);
        try
        {
            RefreshTransportPresentation();
            if (playing)
                await _audioPlayerService.ResumeAsync();
            else
                await _audioPlayerService.PauseAsync();
        }
        finally
        {
            // The audible state stays authoritative if the endpoint disappears or the track ends during the fade.
            _transportIntent = null;
            UpdateTrackPlaybackPresentation();
        }
    }
}
