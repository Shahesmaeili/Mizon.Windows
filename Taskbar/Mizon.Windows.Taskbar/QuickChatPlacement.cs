using Windows.Graphics;

namespace Mizon.Windows.Taskbar;

// All coordinates passed to AppWindow are pixels on the monitor containing the avatar.
internal readonly record struct QuickChatPlacement(RectInt32 Window, int AnchorX, int AnchorY, int Radius)
{
    internal const int Slot = 40;
    internal const int Spacing = 4;

    internal static (int Width, int Height) Strip(int count, bool vertical, double scale)
    {
        var length = (int)Math.Round((count * Slot + (count - 1) * Spacing) * scale);
        var cross = (int)Math.Round(Slot * scale);
        return vertical ? (cross, length) : (length, cross);
    }

    internal static bool TryCreate(Native.Rect monitor, Native.Rect taskbar, PointInt32 center, double scale,
        out QuickChatPlacement result)
    {
        result = default;
        if (!double.IsFinite(scale) || scale < 1 || scale > 8 || center.X < taskbar.Left || center.X >= taskbar.Right
            || center.Y < taskbar.Top || center.Y >= taskbar.Bottom) return false;
        int Pixels(double value) => (int)Math.Round(value * scale);
        var gap = Pixels(8);
        var left = monitor.Left + gap;
        var right = monitor.Right - gap;
        var top = monitor.Top + gap;
        var bottom = monitor.Bottom - gap;
        var horizontal = taskbar.Right - taskbar.Left >= taskbar.Bottom - taskbar.Top;
        var above = taskbar.Top - top >= bottom - taskbar.Bottom;
        var before = taskbar.Left - left >= right - taskbar.Right;
        if (horizontal)
        {
            if (above) bottom = taskbar.Top - gap;
            else top = taskbar.Bottom + gap;
        }
        else if (before) right = taskbar.Left - gap;
        else left = taskbar.Right + gap;

        var width = Math.Min(Pixels(364), right - left);
        var height = Math.Min(Pixels(516), bottom - top);
        if (width < Pixels(280) || height < Pixels(300)) return false;
        // Shrink within reason near the screen edge before giving up exact centering.
        if (horizontal)
            width = Math.Min(width, Math.Max(Pixels(280), 2 * Math.Min(center.X - left, right - center.X)));
        var x = horizontal ? Math.Clamp(center.X - width / 2, left, right - width) : before ? right - width : left;
        var y = horizontal ? above ? bottom - height : top : Math.Clamp(center.Y - height / 2, top, bottom - height);
        result = new(new(x, y, width, height), Math.Clamp(center.X - x, 0, width),
            Math.Clamp(center.Y - y, 0, height), Pixels(18));
        return true;
    }

    // Clip the acrylic and content together from the physical edge closest to this contact.
    internal RectInt32 Reveal(double fraction)
    {
        var width = Math.Clamp((int)Math.Round(Window.Width * fraction), 1, Window.Width);
        var height = Math.Clamp((int)Math.Round(Window.Height * fraction), 1, Window.Height);
        var left = (int)Math.Round((Window.Width - width) * (double)AnchorX / Window.Width);
        var top = (int)Math.Round((Window.Height - height) * (double)AnchorY / Window.Height);
        return new(left, top, width, height);
    }
}
