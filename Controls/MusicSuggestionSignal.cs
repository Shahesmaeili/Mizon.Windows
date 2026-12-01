using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Mizon.Windows.Common;
using System;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Mizon.Windows.Controls;

internal sealed class MusicSuggestionSignal : IDisposable
{
    private static readonly Color DarkInk = Color.FromArgb(255, 255, 255, 255);
    private static readonly Color LightInk = Color.FromArgb(255, 0, 0, 0);
    private static ReadOnlySpan<float> FieldStops => [0, .10f, .20f, .30f, .40f, .50f, .64f, .78f, .90f, 1];
    private static ReadOnlySpan<float> FieldRest => [1, 1, .98f, .86f, .73f, .60f, .405f, .21f, .07f, 0];
    private static ReadOnlySpan<float> FieldStretch => [0, .06f, .14f, .14f, .18f, .23f, .225f, .12f, .045f, 0];
    private readonly ICanvasResourceCreator _device;
    private readonly CanvasRadialGradientBrush _darkDot;
    private readonly CanvasRadialGradientBrush _lightDot;
    private readonly CanvasRadialGradientBrush _darkGlow;
    private readonly CanvasRadialGradientBrush _lightGlow;
    private readonly CanvasRadialGradientBrush?[] _fields = new CanvasRadialGradientBrush[66];
    private readonly CanvasStrokeStyle _round = new()
    {
        StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round
    };

    internal MusicSuggestionSignal(ICanvasResourceCreator device)
    {
        _device = device;
        _darkDot = DotBrush(device, DarkInk);
        _lightDot = DotBrush(device, LightInk);
        _darkGlow = new(device, DarkInk, Opacity(DarkInk, 0));
        _lightGlow = new(device, LightInk, Opacity(LightInk, 0));
    }

    internal void Draw(CanvasDrawingSession drawing, Vector2 center, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudActivity activity, double time, double level, bool dark, bool reduced, double burstAge = -1)
    {
        var ink = dark ? DarkInk : LightInk;
        var dotBrush = dark ? _darkDot : _lightDot;
        var glow = dark ? _darkGlow : _lightGlow;
        var compression = !reduced && burstAge is >= 0 and < MusicSuggestionPull.CollapseSeconds
            ? burstAge / MusicSuggestionPull.CollapseSeconds : 0;
        var fieldLevel = compression > 0 ? 1 : level;
        var field = FieldBrush(fieldLevel, dark, ink);
        var fieldRadius = (float)((57 + 16 * fieldLevel) * (1 - 0.63 * compression));
        var fieldAlpha = (dark ? 0.108 + 0.205 * fieldLevel : 0.09 + 0.173 * fieldLevel) + 0.32 * compression;
        DrawGlow(drawing, center, fieldRadius, fieldAlpha, field);
        foreach (var dot in dots) DrawGlow(drawing, center + dot.Point, dot.Radius * 3, dot.Opacity, dotBrush);
        if (reduced) return;

        foreach (var strike in activity.Strikes)
        {
            var head = center + dots[strike.Source].Point;
            var tip = center + dots[strike.Target].Point;
            var age = time - strike.Birth;
            DrawStrike(drawing, head, tip, age, strike.Seed, ink, glow);
            if (!strike.ToGrab && age - 0.045 is >= 0 and < 0.7)
            {
                var progress = (age - 0.045) / 0.7;
                var energy = strike.Intensity * (1 - progress);
                DrawGlow(drawing, tip, (float)(3.5 + 5 * progress), 0.3 * energy, glow);
                Ripple(drawing, tip, 1.8 + 20 * progress, 0.22 * energy, strike.Seed, ink);
            }
            if (strike.Echo >= 0)
                DrawStrike(drawing, tip, center + dots[strike.EchoTarget].Point, age - strike.Echo, strike.Seed + 12, ink, glow);
        }
        if (activity.Motes.Count > 0) DrawMotes(drawing, center, activity.Motes, time, ink);
        if (activity.Burst is { } burst)
        {
            if (burst.Age < 0.92)
            {
                var radius = (float)(6 + 150 * (1 - Math.Exp(-3.5 * burst.Age)));
                var gain = Math.Exp(-4.3 * burst.Age);
                drawing.DrawCircle(center, radius, Opacity(ink, 0.19 * gain), 4.6f);
                drawing.DrawCircle(center, radius, Opacity(ink, 0.28 * gain), 3);
                drawing.DrawCircle(center, radius, Opacity(ink, 0.54 * gain), 0.95f);
            }
            DrawBurst(drawing, center, burst, ink);
            var progress = (burst.Age - 0.9) / 0.7;
            if (progress is >= 0 and < 1)
            {
                var tip = center + dots[burst.ImpactNode].Point;
                DrawGlow(drawing, tip, (float)(3 + 3 * progress), (1 - progress) * 0.4, glow);
                Ripple(drawing, tip, 1.8 + 20 * progress, 0.19 * (1 - progress), burst.ImpactNode, ink);
            }
        }
    }

    private CanvasRadialGradientBrush FieldBrush(double level, bool dark, Color ink)
    {
        var step = (int)Math.Round(level * 32);
        var index = step + (dark ? 0 : 33);
        if (_fields[index] is { } existing) return existing;
        var stops = new CanvasGradientStop[FieldStops.Length];
        for (var i = 0; i < stops.Length; i++)
            stops[i] = new() { Position = FieldStops[i], Color = Opacity(ink, FieldRest[i] - FieldStretch[i] * step / 32) };
        return _fields[index] = new(_device, stops);
    }

    private static CanvasRadialGradientBrush DotBrush(ICanvasResourceCreator device, Color ink) => new(device,
        [
            new() { Position = 0, Color = ink },
            new() { Position = 1f / 6, Color = Opacity(ink, 0.78) },
            new() { Position = 1f / 3, Color = Opacity(ink, 0.368) },
            new() { Position = 0.50f, Color = Opacity(ink, 0.105) },
            new() { Position = 2f / 3, Color = Opacity(ink, 0.018) },
            new() { Position = 1, Color = Opacity(ink, 0) }
        ]);

    private static void DrawGlow(CanvasDrawingSession drawing, Vector2 point, float radius, double alpha,
        CanvasRadialGradientBrush brush)
    {
        brush.Center = point;
        brush.RadiusX = brush.RadiusY = radius;
        brush.Opacity = (float)alpha;
        drawing.FillCircle(point, radius, brush);
    }

    private void DrawStrike(CanvasDrawingSession drawing, Vector2 head, Vector2 tip, double age, int seed,
        Color ink, CanvasRadialGradientBrush glow)
    {
        if (age is < 0 or >= 0.36) return;
        var difference = tip - head;
        var perpendicular = new Vector2(-difference.Y, difference.X);
        var knee = head + difference * 0.49f + perpendicular * 0.13f;
        var branch = knee + difference * 0.26f + perpendicular * 0.29f;
        var alpha = Math.Min(1, age / 0.024) * Math.Exp(-Math.Max(0, age - 0.08) * 12);
        Span<Vector2> points = stackalloc Vector2[43];
        var length = Bolt(head, knee, seed, 1, points);
        length += Bolt(knee, tip, seed + 23, 1.15, points[(length - 1)..]) - 1;
        var portion = Math.Min(1, age / 0.045);
        using var path = new CanvasPathBuilder(drawing);
        if (AppendSegment(path, points[..length], 0, portion, out _))
        {
            using var geometry = CanvasGeometry.CreatePath(path);
            drawing.DrawGeometry(geometry, Opacity(ink, 0.13 * alpha), 4, _round);
            drawing.DrawGeometry(geometry, Opacity(ink, 0.25 * alpha), 2.8f, _round);
            drawing.DrawGeometry(geometry, Opacity(ink, 0.96 * alpha), 1.12f, _round);
        }
        if (age >= 0.022)
        {
            var count = Bolt(knee, branch, seed + 11, 0.75, points);
            Stroke(drawing, points[..count], 0, 1, Opacity(ink, 0.72 * alpha), 0.68f);
        }
        DrawGlow(drawing, head, 4.2f, alpha * 0.54, glow);
        if (age >= 0.045) drawing.FillCircle(tip, 1.45f, Opacity(ink, alpha));
    }

    private static int Bolt(Vector2 start, Vector2 end, int seed, double roughness, Span<Vector2> points)
    {
        var delta = end - start;
        var length = Math.Max(1, delta.Length());
        var normal = new Vector2(-delta.Y, delta.X) / length;
        var count = Math.Clamp((int)(length / 3.2), 4, 21);
        points[0] = start;
        for (var i = 1; i < count; i++)
        {
            var t = (double)i / count;
            var jag = (MusicCloudProjection.Hash(seed * 19 + i, 143) - 0.5) * 5.1 * Math.Sin(Math.PI * t) * roughness;
            points[i] = Vector2.Lerp(start, end, (float)t) + normal * (float)jag;
        }
        points[count] = end;
        return count + 1;
    }

    private void Ripple(CanvasDrawingSession drawing, Vector2 center, double radius, double alpha, int seed, Color ink)
    {
        Span<Vector2> points = stackalloc Vector2[43];
        var phase = MusicCloudProjection.Hash(seed, 909) * Math.Tau;
        for (var i = 0; i < points.Length; i++)
        {
            var angle = Math.Tau * i / (points.Length - 1);
            var wobble = 1 + 0.09 * Math.Sin(3 * angle + phase) + 0.06 * Math.Cos(5 * angle - phase);
            points[i] = center + MusicCloudActivity.Direction(angle) * (float)(radius * wobble);
        }
        Stroke(drawing, points, 0, 1, Opacity(ink, alpha * .64), 1.6f);
        Stroke(drawing, points, 0, 1, Opacity(ink, alpha), 0.64f);
    }

    private void DrawMotes(CanvasDrawingSession drawing, Vector2 center,
        System.Collections.Generic.IReadOnlyList<MusicCloudActivity.Mote> motes, double time, Color ink)
    {
        // Emit all trails with eight draw calls, independent of the number of motes.
        for (var bucket = 0; bucket < 8; bucket++)
        {
            using var path = new CanvasPathBuilder(drawing);
            var any = false;
            for (var i = 0; i < motes.Count; i++)
            {
                var mote = motes[i];
                var age = Math.Max(0, time - mote.Birth);
                var alpha = Math.Max(0, 1 - age / mote.Life) * Math.Min(1, age * 30) * mote.Opacity;
                if (alpha < 0.015 || Bucket(alpha) != bucket) continue;
                var head = mote.Position(age);
                var tail = mote.Position(Math.Max(0, age - 0.018));
                if (Vector2.DistanceSquared(head, tail) < 0.35f * 0.35f) tail.Y -= 0.35f;
                path.BeginFigure(center + tail);
                path.AddLine(center + head);
                path.EndFigure(CanvasFigureLoop.Open);
                any = true;
            }
            if (!any) continue;
            using var geometry = CanvasGeometry.CreatePath(path);
            drawing.DrawGeometry(geometry, Opacity(ink, (bucket + 0.5) / 8), 0.65f + bucket * 0.065f, _round);
        }
    }

    private void DrawBurst(CanvasDrawingSession drawing, Vector2 center, MusicCloudBurst burst, Color ink)
    {
        var strandFade = Math.Clamp((1.12 - burst.Age) / 0.18, 0, 1);
        for (var bucket = 0; bucket < 8; bucket++)
        {
            using var particles = new CanvasPathBuilder(drawing);
            using var trails = new CanvasPathBuilder(drawing);
            var hasParticles = false;
            var hasTrails = false;
            foreach (var mote in burst.Motes)
            {
                var fade = Math.Max(0, 1 - burst.Age / mote.Life);
                if (fade <= 0.02 || Bucket(mote.Shade * fade) != bucket) continue;
                var speed = mote.Velocity.Length();
                var direction = speed > 0.001 ? mote.Velocity / speed : Vector2.UnitX;
                var size = (float)(mote.Size * (0.42 + 0.58 * fade));
                AddEllipse(particles, center + mote.Position, direction * (size * Math.Min(5, 1 + speed * 0.012f)), size);
                hasParticles = true;
            }
            var filaments = burst.Filaments;
            for (var index = 0; index < filaments.Length; index++)
            {
                var filament = filaments[index];
                if (filament.Finished || filament.Samples < 2 || Bucket(strandFade * filament.Shade) != bucket) continue;
                trails.BeginFigure(center + burst.TrailPoint(index, 0));
                for (var step = 1; step < filament.Samples; step++)
                    trails.AddLine(center + burst.TrailPoint(index, step));
                trails.EndFigure(CanvasFigureLoop.Open);
                var radius = (float)(filament.Width * 1.55);
                AddEllipse(particles, center + filament.Position, new(radius, 0), radius);
                hasParticles = hasTrails = true;
            }
            var alpha = (bucket + 0.5) / 8;
            if (hasTrails)
            {
                using var geometry = CanvasGeometry.CreatePath(trails);
                drawing.DrawGeometry(geometry, Opacity(ink, 0.65 * alpha), 0.52f, _round);
            }
            if (hasParticles)
            {
                using var geometry = CanvasGeometry.CreatePath(particles);
                drawing.FillGeometry(geometry, Opacity(ink, alpha));
            }
        }
    }

    internal void DrawArrival(CanvasDrawingSession drawing, Vector2 cloud, Vector2 pointer, Rect bounds, double age, bool dark)
    {
        if (age is < 0 or >= 1.12 || bounds.Width <= 0 || bounds.Height <= 0) return;
        var ink = dark ? DarkInk : LightInk;
        Span<Vector2> outline = stackalloc Vector2[53];
        var outlineLength = RoundedOutline(bounds, outline);
        var border = outline[..outlineLength];
        Span<Vector2> curve = stackalloc Vector2[21];
        for (var index = 0; index < 38; index++)
        {
            var spread = Math.Sin(index * 12.71);
            var depth = (Math.Cos(index * 2.43) + 1) / 2;
            var origin = cloud + MusicCloudActivity.Direction(index * 2.4) * (float)(12 + depth * 28);
            var tip = pointer + new Vector2((float)(spread * 10), (float)(Math.Cos(index * 2.2) * 8));
            var edgeFraction = (index + 0.5) / 38;
            var edge = PointAt(border, edgeFraction);
            var delay = 0.10 * depth;
            var alpha = 0.23 + 0.52 * depth;
            WriteCurve(origin, tip, 15 * spread, curve);
            Streak(drawing, curve, (age - delay) / 0.40, Opacity(ink, alpha), (float)(0.45 + 0.7 * depth));
            WriteCurve(tip, edge, spread * Math.Min(bounds.Width / 5, 58), curve);
            Streak(drawing, curve, (age - 0.18 - delay) / 0.48, Opacity(ink, alpha), (float)(0.38 + 0.6 * depth));
            var trace = (age - 0.40 - delay) / 0.66;
            if (trace is >= 0 and < 1)
                Stroke(drawing, border, edgeFraction, Math.Min(1, edgeFraction + 0.12 * trace),
                    Opacity(ink, alpha * Math.Sin(Math.PI * trace)), 0.6f);
        }
    }

    private void Streak(CanvasDrawingSession drawing, ReadOnlySpan<Vector2> points, double time, Color ink, float width)
    {
        if (time is < 0 or >= 1) return;
        using var path = new CanvasPathBuilder(drawing);
        if (!AppendSegment(path, points, Math.Max(0, (time - 0.32) / 0.68), Math.Min(1, time * 1.55), out var tip))
            return;
        using var geometry = CanvasGeometry.CreatePath(path);
        drawing.DrawGeometry(geometry, ink, width, _round);
        drawing.FillCircle(tip, width, ink);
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

    private static Vector2 PointAt(ReadOnlySpan<Vector2> points, double fraction)
    {
        var target = (float)(Length(points) * fraction);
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

    private void Stroke(CanvasDrawingSession drawing, ReadOnlySpan<Vector2> points, double from, double to, Color ink, float width)
    {
        using var path = new CanvasPathBuilder(drawing);
        if (!AppendSegment(path, points, from, to, out _)) return;
        using var geometry = CanvasGeometry.CreatePath(path);
        drawing.DrawGeometry(geometry, ink, width, _round);
    }

    private static bool AppendSegment(CanvasPathBuilder path, ReadOnlySpan<Vector2> points, double from, double to,
        out Vector2 end)
    {
        end = default;
        if (to <= from) return false;
        var length = Length(points);
        var lo = (float)(length * from);
        var hi = (float)(length * to);
        var total = 0f;
        var hasFigure = false;
        for (var i = 1; i < points.Length && total < hi; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var step = Vector2.Distance(a, b);
            if (step <= 0) continue;
            if (total + step > lo)
            {
                if (!hasFigure)
                {
                    path.BeginFigure(Vector2.Lerp(a, b, Math.Max(0, (lo - total) / step)));
                    hasFigure = true;
                }
                end = Vector2.Lerp(a, b, Math.Min(1, (hi - total) / step));
                path.AddLine(end);
            }
            total += step;
        }
        if (hasFigure) path.EndFigure(CanvasFigureLoop.Open);
        return hasFigure;
    }

    private static float Length(ReadOnlySpan<Vector2> points)
    {
        var length = 0f;
        for (var i = 1; i < points.Length; i++) length += Vector2.Distance(points[i - 1], points[i]);
        return length;
    }

    private static void AddEllipse(CanvasPathBuilder path, Vector2 center, Vector2 majorAxis, float radius)
    {
        var axis = Vector2.Normalize(majorAxis);
        var minorAxis = new Vector2(-axis.Y, axis.X) * radius;
        const float circleFactor = 0.55228475f;
        var u = majorAxis * circleFactor;
        var v = minorAxis * circleFactor;
        path.BeginFigure(center + majorAxis);
        path.AddCubicBezier(center + majorAxis + v, center + minorAxis + u, center + minorAxis);
        path.AddCubicBezier(center + minorAxis - u, center - majorAxis + v, center - majorAxis);
        path.AddCubicBezier(center - majorAxis - v, center - minorAxis - u, center - minorAxis);
        path.AddCubicBezier(center - minorAxis + u, center + majorAxis - v, center + majorAxis);
        path.EndFigure(CanvasFigureLoop.Closed);
    }

    private static int Bucket(double alpha) => Math.Min(7, (int)(alpha * 8));

    private static Color Opacity(Color color, double opacity) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B);

    public void Dispose()
    {
        _darkDot.Dispose();
        _lightDot.Dispose();
        _darkGlow.Dispose();
        _lightGlow.Dispose();
        foreach (var brush in _fields) brush?.Dispose();
        _round.Dispose();
    }
}
