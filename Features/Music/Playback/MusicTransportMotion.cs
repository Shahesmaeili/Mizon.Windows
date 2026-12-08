
using System;
namespace Mizon.Windows.Features.Music.Playback;

internal readonly record struct MusicTransportMotion(Guid TrackId, bool Playing)
{
    internal static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(500);

    internal static bool ResolvePlaying(Guid displayedTrack, bool confirmedPlaying, MusicTransportMotion? intent) =>
        intent is { } pending && pending.TrackId == displayedTrack ? pending.Playing : confirmedPlaying;
}
