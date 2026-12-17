using Mizon.Windows.Features.Music.Playback.PictureInPicture;
using System.Drawing;

internal static partial class Program
{
    private static void FloatingPlayerSnapTargets()
    {
        foreach (var (monitor, workArea, scale, margin) in new (Rectangle, Rectangle, double, int)[]
        {
            (new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 1, 12),
            (new(-2560, 100, 2560, 1440), new(64, 0, 2496, 1440), 1.25, 15),
            (new(1920, -1800, 3200, 1800), new(0, 70, 3200, 1730), 1.5, 18),
            (new(-3000, -2000, 3000, 2000), new(0, 0, 3000, 1940), 2, 24)
        })
        {
            const int width = 300, height = 172;
            var left = monitor.Left + workArea.Left + margin;
            var right = monitor.Left + workArea.Right - margin - width;
            var top = monitor.Top + workArea.Top + margin;
            var bottom = monitor.Top + workArea.Bottom - margin - height;
            foreach (var (x, y, corner) in new[]
            {
                (left, top, FloatingPlayerCorner.TopLeft), (right, top, FloatingPlayerCorner.TopRight),
                (left, bottom, FloatingPlayerCorner.BottomLeft), (right, bottom, FloatingPlayerCorner.BottomRight)
            })
            {
                var window = new Rectangle(x + 24, y + 26, width, height);
                var actual = FloatingPlayerSnapGeometry.FindTarget(monitor, workArea, window, default, scale);
                Assert(actual == new FloatingPlayerSnapTarget(new(x, y), corner),
                    "A drop near either corner axis uses the work area, physical monitor origin and per-monitor inset");
            }

            var middleOfEdge = new Rectangle(left, (top + bottom) / 2, width, height);
            Assert(FloatingPlayerSnapGeometry.FindTarget(monitor, workArea, middleOfEdge, default, scale) is null,
                "A release near just one edge stays where the user dropped it");
            var partlyOutside = new Rectangle(left - 20, bottom + 20, width, height);
            Assert(FloatingPlayerSnapGeometry.FindTarget(monitor, workArea, partlyOutside, default, scale)?.Position == new Point(left, bottom),
                "A small overshoot settles inside both work-area edges");
            var outerFrame = new Rectangle(left - 4, top - 8, width + 8, height + 12);
            var visibleFrame = new Rectangle(left + 6, top - 3, width - 8, height - 4);
            Assert(FloatingPlayerSnapGeometry.FindTarget(monitor, workArea, outerFrame, visibleFrame, scale)?.Position == new Point(left - 10, top - 5),
                "The 12-DIP gap is measured from the visible frame and preserves its offset from AppWindow.Position");
        }

        Assert(FloatingPlayerSnapGeometry.FindTarget(new(0, 0, 260, 100), new(0, 0, 260, 100),
            new(0, 0, 280, 150), default, 1) is null, "A floating window that cannot fit is left alone");
        var from = new Point(-2600, 50);
        var to = new Point(-2500, 150);
        Assert(FloatingPlayerSnapGeometry.Ease(from, to, 0) == from &&
            FloatingPlayerSnapGeometry.Ease(from, to, 95) == new Point(-2512, 138) &&
            FloatingPlayerSnapGeometry.Ease(from, to, 400) == to,
            "The animation eases out with no overshoot, including across negative screen coordinates");
    }
}
