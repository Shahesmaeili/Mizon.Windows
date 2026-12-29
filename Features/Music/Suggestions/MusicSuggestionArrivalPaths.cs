using System;
using System.Numerics;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Suggestions;

internal sealed class MusicSuggestionArrivalPaths
{
    internal const int StrandCount = 38;
    private const int CurvePointCount = 21;
    private readonly Vector2[] _curves = new Vector2[StrandCount * 2 * CurvePointCount];
    private Vector2 _cloud, _pointer;
    private Rect _bounds;
    internal double[] Depths { get; } = new double[StrandCount];
    internal Vector2[] Outline { get; } = new Vector2[53];
    internal float OutlineLength { get; private set; }
    internal float[] Lengths { get; } = new float[StrandCount * 2];

    internal Span<Vector2> Curve(int index) => _curves.AsSpan(index * CurvePointCount, CurvePointCount);

    internal void Update(Vector2 cloud, Vector2 pointer, Rect bounds)
    {
        if (cloud == _cloud && pointer == _pointer && bounds.Equals(_bounds)) return;
        _cloud = cloud;
        _pointer = pointer;
        _bounds = bounds;
        RoundedOutline(bounds, Outline);
        OutlineLength = Length(Outline);
        for (var index = 0; index < StrandCount; index++)
        {
            var spread = Math.Sin(index * 12.71);
            var depth = Depths[index] = (Math.Cos(index * 2.43) + 1) / 2;
            var origin = cloud + MusicCloudActivity.Direction(index * 2.4) * (float)(12 + depth * 28);
            var tip = pointer + new Vector2((float)(spread * 10), (float)(Math.Cos(index * 2.2) * 8));
            var edge = PointAt(Outline, OutlineLength, (index + 0.5) / StrandCount);
            var first = Curve(index * 2);
            var second = Curve(index * 2 + 1);
            WriteCurve(origin, tip, 15 * spread, first);
            WriteCurve(tip, edge, spread * Math.Min(bounds.Width / 5, 58), second);
            Lengths[index * 2] = Length(first);
            Lengths[index * 2 + 1] = Length(second);
        }
    }

    private static void WriteCurve(Vector2 start, Vector2 end, double spread, Span<Vector2> points)
    {
        var delta = end - start;
        var normal = new Vector2(-delta.Y, delta.X) * (float)(spread / Math.Max(1, delta.Length()));
        var a = start + delta * new Vector2(0.32f, 0.18f) + normal;
        var b = end - delta * new Vector2(0.18f, 0.44f) - normal;
        for (var i = 0; i < points.Length; i++)
        {
            var t = (float)i / (points.Length - 1);
            var s = 1 - t;
            points[i] = start * (s * s * s) + 3 * a * (s * s * t) + 3 * b * (s * t * t) + end * (t * t * t);
        }
    }

    private static Vector2 PointAt(ReadOnlySpan<Vector2> points, float length, double fraction)
    {
        var target = (float)(length * fraction);
        for (var i = 1; i < points.Length; i++)
        {
            var step = Vector2.Distance(points[i - 1], points[i]);
            if (target <= step && step > 0) return Vector2.Lerp(points[i - 1], points[i], target / step);
            target -= step;
        }
        return points[^1];
    }

    private static int RoundedOutline(Rect rect, Span<Vector2> points)
    {
        var radius = (float)Math.Min(20, Math.Min(rect.Width, rect.Height) / 2);
        Span<Vector2> corners = [
            new((float)rect.Right - radius, (float)rect.Top + radius),
            new((float)rect.Right - radius, (float)rect.Bottom - radius),
            new((float)rect.Left + radius, (float)rect.Bottom - radius),
            new((float)rect.Left + radius, (float)rect.Top + radius)
        ];
        var count = 0;
        for (var corner = 0; corner < corners.Length; corner++)
        {
            for (var step = 0; step <= 12; step++)
            {
                var angle = (corner - 1 + step / 12d) * Math.PI / 2;
                points[count++] = corners[corner] + MusicCloudActivity.Direction(angle) * radius;
            }
        }
        points[count++] = points[0];
        return count;
    }

    private static float Length(ReadOnlySpan<Vector2> points)
    {
        var length = 0f;
        for (var i = 1; i < points.Length; i++) length += Vector2.Distance(points[i - 1], points[i]);
        return length;
    }

    // Only the visible interval of each curve changes during arrival. Keep the
    // sampled points and lengths until the cloud or card changes coordinates.
}
