namespace Mizon.Windows.Features.Music.Discovery;

internal static class MusicHomeGeometry
{
    internal const double HeroWideWidth = 560;
    internal const double WidgetWideWidth = 560;
    internal const double SpotlightWideWidth = 640;
    internal const double SpotlightWideHeight = 220;
    internal const double SpotlightCompactHeight = 244;

    internal static double HeroHeight(double usableWidth) => Math.Clamp(usableWidth * 360d / 770d, 190, 340);
    internal static int PlaylistColumns(double width) => Math.Clamp((int)(Math.Max(1, width - 2) / 220), 1, 6);
    internal static double PlaylistColumnWidth(double width) => Math.Floor(Math.Max(1, width - 2) / PlaylistColumns(width));
}
