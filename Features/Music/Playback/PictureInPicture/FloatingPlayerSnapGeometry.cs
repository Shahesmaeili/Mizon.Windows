using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

internal enum FloatingPlayerCorner { TopLeft, TopRight, BottomLeft, BottomRight }

internal readonly record struct FloatingPlayerSnapTarget(Point Position, FloatingPlayerCorner Corner);

internal static class FloatingPlayerSnapGeometry
{
    internal const int Margin = 12;
    internal const int SnapDistance = 72;
    internal const int DurationMilliseconds = 190;

    // The monitor's work area is monitor-local. Both window rectangles and the
    // output are physical pixels in the shared virtual desktop coordinate space.
    internal static FloatingPlayerSnapTarget? FindTarget(Rectangle monitorBounds, Rectangle workArea,
        Rectangle window, Rectangle visibleFrame, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0 || window.Width <= 0 || window.Height <= 0) return null;
        var frame = visibleFrame.Width > 0 && visibleFrame.Height > 0 && window.Contains(visibleFrame)
            ? visibleFrame : window;
        var margin = Scale(Margin, scale);
        var threshold = Scale(SnapDistance, scale);
        var left = monitorBounds.X + workArea.X + margin;
        var top = monitorBounds.Y + workArea.Y + margin;
        var right = left + workArea.Width - 2 * margin - frame.Width;
        var bottom = top + workArea.Height - 2 * margin - frame.Height;
        if (right < left || bottom < top) return null;

        var onRight = Math.Abs(right - frame.X) < Math.Abs(left - frame.X);
        var onBottom = Math.Abs(bottom - frame.Y) < Math.Abs(top - frame.Y);
        var x = onRight ? right : left;
        var y = onBottom ? bottom : top;
        if (Math.Abs(x - frame.X) > threshold || Math.Abs(y - frame.Y) > threshold) return null;

        var corner = (onRight, onBottom) switch
        {
            (false, false) => FloatingPlayerCorner.TopLeft,
            (true, false) => FloatingPlayerCorner.TopRight,
            (false, true) => FloatingPlayerCorner.BottomLeft,
            _ => FloatingPlayerCorner.BottomRight
        };
        return new(new Point(x - (frame.X - window.X), y - (frame.Y - window.Y)), corner);
    }

    internal static Point Ease(Point from, Point to, double elapsedMilliseconds)
    {
        var progress = Math.Clamp(elapsedMilliseconds / DurationMilliseconds, 0, 1);
        var remaining = 1 - progress;
        var eased = 1 - remaining * remaining * remaining;
        return new((int)Math.Round(from.X + (to.X - from.X) * eased),
            (int)Math.Round(from.Y + (to.Y - from.Y) * eased));
    }

    private static int Scale(int units, double scale) => (int)Math.Round(units * scale, MidpointRounding.AwayFromZero);
}
