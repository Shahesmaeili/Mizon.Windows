
using System;
namespace Mizon.Windows.Features.Music.Details;

// One instance per open popup. WinUI can raise layout events from inside
// Measure/Arrange, including while its separate popup window is closing.
internal sealed class AudioOutputPopupPlacement(Func<Action, bool> tryEnqueue, Action update)
{
    private bool _queued;
    private bool _closed;

    internal void RequestUpdate()
    {
        if (_closed || _queued) return;
        _queued = true;
        if (!tryEnqueue(ApplyQueuedUpdate)) _queued = false;
    }

    private void ApplyQueuedUpdate()
    {
        _queued = false;
        if (!_closed) update();
    }

    internal void Close() => _closed = true;

    internal static bool SamePixel(double first, double second, double scale) =>
        Math.Round(first * scale) == Math.Round(second * scale);

    // All coordinates are XAML-root DIPs. Height is deliberately absent:
    // a tall accessory panel grows downward without choosing another side.
    internal static (double X, double Y) Below(double anchorX, double anchorBottom, double anchorWidth,
        double popupWidth, double rootWidth, double scale)
    {
        var left = Math.Clamp(anchorX + (anchorWidth - popupWidth) / 2, 0, Math.Max(0, rootWidth - popupWidth));
        return (Math.Round(left * scale) / scale, Math.Round((anchorBottom + 4) * scale) / scale);
    }
}
