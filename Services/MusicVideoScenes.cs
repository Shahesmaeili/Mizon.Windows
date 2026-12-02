using System;

namespace Mizon.Windows.Services;

internal static class MusicVideoScenes
{
    internal const int Count = 4;

    internal static Uri FrameUri(MusicVideoDemo clip, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return new Uri($"ms-appx:///Assets/MusicVideos/Scenes/{clip.Id}-{index}.jpg");
    }

    internal static int StartSeconds(int durationSeconds, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return (int)((long)durationSeconds * index / Count);
    }

    internal static int SceneAt(int durationSeconds, double position)
    {
        for (var index = Count - 1; index > 0; index--)
        {
            if (position >= StartSeconds(durationSeconds, index)) return index;
        }
        return 0;
    }
}
