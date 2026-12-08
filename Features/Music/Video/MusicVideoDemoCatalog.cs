
using System;
namespace Mizon.Windows.Features.Music.Video;

internal sealed record MusicVideoDemo(string Id, string TitleKey, string GenreKey, int Seconds)
{
    internal Uri PosterUri => new($"ms-appx:///Assets/MusicVideos/{Id}.jpg");
    internal Uri VideoUri => new($"ms-appx:///Assets/MusicVideos/{Id}.mp4");
    internal string McpId => "video:" + Id;
}

internal static class MusicVideoDemoCatalog
{
    internal static ReadOnlySpan<MusicVideoDemo> Items => Clips;

    private static readonly MusicVideoDemo[] Clips =
    [
        new("neon-run", "MusicVideosNeonRun", "MusicVideosElectronic", 12),
        new("afterglow", "MusicVideosAfterglow", "MusicVideosDowntempo", 14),
        new("blue-hour", "MusicVideosBlueHour", "MusicVideosAmbient", 16)
    ];

    internal static MusicVideoDemo? Find(string id)
    {
        foreach (var clip in Clips)
        {
            if (clip.Id == id) return clip;
        }
        return null;
    }

    internal static int FindMcpIndex(string id)
    {
        for (var index = 0; index < Clips.Length; index++)
        {
            if (Clips[index].McpId == id) return index;
        }
        return -1;
    }
}
