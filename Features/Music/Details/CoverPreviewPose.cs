using System;
using System.Numerics;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Details;

internal readonly record struct CoverPreviewPose(Vector3 Translation, Vector3 Scale)
{
    internal static readonly CoverPreviewPose AtRest = new(Vector3.Zero, Vector3.One);

    // Both endpoints are measured in the same XAML root, in effective pixels.
    // Scale around the fitted frame's top-left, then translate that point to the thumbnail.
    internal static bool TryMatch(Rect frame, Rect thumbnail, Rect viewport, out CoverPreviewPose pose)
    {
        pose = AtRest;
        if (!HasArea(frame) || !IsVisible(thumbnail, viewport)) return false;

        pose = new(
            new((float)(thumbnail.X - frame.X), (float)(thumbnail.Y - frame.Y), 0),
            new((float)(thumbnail.Width / frame.Width), (float)(thumbnail.Height / frame.Height), 1));
        return true;
    }

    internal static bool IsVisible(Rect bounds, Rect viewport) =>
        HasArea(bounds) && HasArea(viewport)
        && bounds.Left < viewport.Right && bounds.Right > viewport.Left
        && bounds.Top < viewport.Bottom && bounds.Bottom > viewport.Top;

    private static bool HasArea(Rect rectangle) =>
        rectangle.Width > 0 && rectangle.Height > 0
        && double.IsFinite(rectangle.Left) && double.IsFinite(rectangle.Top)
        && double.IsFinite(rectangle.Right) && double.IsFinite(rectangle.Bottom);
}
