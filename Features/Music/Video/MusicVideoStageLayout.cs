
using System;
namespace Mizon.Windows.Features.Music.Video;

internal readonly record struct MusicVideoStageLayout(bool HasSideRail, double RailWidth, double StageHeight,
    double TitleSize, double TileHeight, bool ShowTime)
{
    internal const double RailGap = 12;

    // Load the art up to one tall stage (including its heading) ahead of the
    // visible area. This must not change the preview's center-based play gate.
    internal static bool ShouldLoadPosters(double top, double height, double viewportHeight)
    {
        const double margin = 480;
        return height > 0 && viewportHeight > 0 && top <= viewportHeight + margin && top + height >= -margin;
    }

    internal static MusicVideoStageLayout ForWidth(double width, int tileCount)
    {
        var wide = width >= 820;
        var rail = wide ? Math.Clamp(width * .24, 188, 260) + RailGap : 0;
        var stageWidth = width - rail;
        var height = Math.Clamp(stageWidth * .53, 225, 412);
        var tileHeight = wide ? (height - (tileCount - 1) * 8) / tileCount : Math.Clamp(width * .24, 62, 92);
        return new(wide, rail, height, Math.Clamp(stageWidth * .085, 29, 76), tileHeight, stageWidth >= 285);
    }
}
