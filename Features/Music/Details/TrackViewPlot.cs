using System;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Details;

internal readonly record struct TrackViewPlot(double Width, double Height)
{
    internal double Left => Math.Min(5, Width / 2);
    internal double Right => Width - Left;
    internal double Top => 25;
    internal double Bottom => Math.Max(Top, Height - 8);
    internal bool CanPlot => Right > Left && Bottom > Top;

    internal Point Position(int index, int count, long views, long maximum)
    {
        var fraction = count == 1 ? 0.5 : index / (count - 1d);
        return new(Left + (Right - Left) * fraction,
            Bottom - (Bottom - Top) * (views / (double)Math.Max(1L, maximum)));
    }

    internal int BucketAt(double x, int count)
    {
        if (!CanPlot || count == 0) return -1;
        var fraction = Math.Clamp((x - Left) / (Right - Left), 0, 1);
        return (int)Math.Round(fraction * (count - 1), MidpointRounding.AwayFromZero);
    }

    internal static int StepBucket(int index, int count, int direction)
    {
        var next = index + direction;
        return next >= 0 && next < count ? next : -1;
    }
}
