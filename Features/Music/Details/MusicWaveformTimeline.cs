
using System;
namespace Mizon.Windows.Features.Music.Details;

internal enum WaveformBarLane
{
    None,
    Seek,
    Comment
}

internal static class MusicWaveformTimeline
{
    internal const double Width = 1500d;
    internal const double Height = 110d;
    internal const double MarkerSize = 28d;
    internal const double SeekLaneClearance = 1d;
    internal const double CommentLaneClearance = 7d;
    private const double BarStrokeWidth = 2d;
    private const double MarkerTop = Height * 2 / 3 + 6;
    private const int MarkerStackLevels = 5;

    internal static WaveformBarLane GetBarLane(double offsetFromSeekRowBottom) => offsetFromSeekRowBottom switch
    {
        < -SeekLaneClearance => WaveformBarLane.Seek,
        >= CommentLaneClearance => WaveformBarLane.Comment,
        _ => WaveformBarLane.None
    };

    internal static int GetBarIndex(double contentX, int barCount) =>
        !double.IsFinite(contentX) || contentX < 0 || contentX > Width || barCount <= 0
            ? -1
            : Math.Min(barCount - 1, (int)(contentX * barCount / Width));

    internal static (int Index, double Fraction) GetPlaybackBar(double trackFraction, int barCount)
    {
        if (barCount <= 0 || !double.IsFinite(trackFraction)) return (-1, 0);
        var position = Math.Clamp(trackFraction, 0d, 1d) * barCount;
        var index = Math.Min((int)position, barCount - 1);
        return (index, position - index);
    }

    internal static int GetHoverBarIndex(double contentX, int barCount)
    {
        if (barCount <= 0 || contentX > Width) return -1;

        // Each stroke is centered in its slot. Change the highlight at the
        // leading edge of the stroke, beyond the space between bars.
        var leadingGap = (Width / barCount - BarStrokeWidth) / 2;
        return GetBarIndex(contentX - leadingGap, barCount);
    }

    internal static double GetCommentMarkerTop(int stackIndex)
    {
        const double step = (Height - MarkerSize - MarkerTop) / (MarkerStackLevels - 1);
        return MarkerTop + stackIndex % MarkerStackLevels * step;
    }

    internal static bool IsOwnComment(Guid authorId, Guid? currentClientId) =>
        authorId != Guid.Empty && authorId == currentClientId;

    internal static TimeSpan? GetTimestamp(double contentX, TimeSpan duration, double width = Width)
    {
        if (duration <= TimeSpan.Zero || !double.IsFinite(contentX) || !double.IsFinite(width) || width <= 0)
            return null;

        var ratio = Math.Clamp(contentX / width, 0d, 1d);
        return TimeSpan.FromTicks((long)Math.Round(duration.Ticks * ratio));
    }

    internal static (double Left, double Width)? GetSegmentSpan(int startMilliseconds, int endMilliseconds, TimeSpan duration)
    {
        var durationMilliseconds = duration.TotalMilliseconds;
        if (startMilliseconds < 0 || endMilliseconds <= startMilliseconds || durationMilliseconds <= startMilliseconds)
            return null;

        var left = startMilliseconds / durationMilliseconds * Width;
        var end = Math.Min(endMilliseconds, durationMilliseconds) / durationMilliseconds * Width;
        return (left, end - left);
    }

    internal static double GetMarkerLeft(TimeSpan? timestamp, TimeSpan duration, int fallbackIndex)
    {
        if (timestamp is null)
            return 16 + fallbackIndex * 32d;
        if (duration <= TimeSpan.Zero)
            return 16;

        var ratio = Math.Clamp((double)timestamp.Value.Ticks / duration.Ticks, 0d, 1d);
        return ratio * Width - MarkerSize / 2;
    }
}
