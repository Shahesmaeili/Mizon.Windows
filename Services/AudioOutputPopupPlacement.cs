using System;

namespace Mizon.Windows.Services;

internal static class AudioOutputPopupPlacement
{
    // All coordinates are XAML-root DIPs. Height is deliberately absent:
    // a tall accessory panel grows downward without choosing another side.
    internal static (double X, double Y) Below(double anchorX, double anchorBottom, double anchorWidth,
        double popupWidth, double rootWidth) =>
        (Math.Clamp(anchorX + (anchorWidth - popupWidth) / 2, 0, Math.Max(0, rootWidth - popupWidth)),
         anchorBottom + 4);
}
