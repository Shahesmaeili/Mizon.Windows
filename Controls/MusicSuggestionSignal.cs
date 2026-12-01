using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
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
        MusicCloudActivity activity, double time, bool dark, bool reduced, double burstAge = -1)
    {
        var ink = dark ? DarkInk : LightInk;
        var dotBrush = dark ? _darkDot : _lightDot;
        var glow = dark ? _darkGlow : _lightGlow;
        var motion = activity.Motion;
        var compression = reduced ? 0 : MusicCloudRecovery.Compression(burstAge);
        var tension = reduced ? 0 : motion.Tension;
        var ambient = reduced ? 0 : Math.Max(tension, motion.Energy);
        var level = ambient + (1 - ambient) * compression;
        var field = FieldBrush(level, dark, ink);
        var fieldRadius = (float)((57 + 16 * level) * (1 - 0.63 * compression));
        var rest = (dark ? 0.058 : 0.054) * (1 + 0.52 * Math.Sin(time * (Math.Tau / 1.4)));
        var full = dark ? 0.313 : 0.263;
        var pullGlow = (dark ? 0.055 : 0.046) * tension * tension * tension;
        DrawGlow(drawing, center, fieldRadius, rest + (full - rest) * level + pullGlow + 0.32 * compression, field);

        var charge = !reduced && motion.Grabbed >= 0 ? 1 : Math.Min(1, 2 * level);
        var radius = (float)(3 * (1.065 + 0.085 * charge));
        foreach (var dot in dots) DrawGlow(drawing, center + dot.Point, dot.Radius * radius, dot.Opacity, dotBrush);
        if (reduced) return;

        DrawGrab(drawing, center, dots, motion, time, ink, glow);
        foreach (var strike in activity.Strikes)
        {
            var head = center + dots[strike.Source].Point;
            var tip = center + dots[strike.Target].Point;
            var age = time - strike.Birth;
            DrawStrike(drawing, head, tip, age, strike.Seed, ink, glow);
            if (strike.Echo >= 0)
                DrawStrike(drawing, tip, center + dots[strike.EchoTarget].Point, age - strike.Echo, strike.Seed + 12, ink, glow);
        }
        if (activity.Motes.Count > 0) DrawMotes(drawing, center, activity.Motes, time, ink);
        DrawShockwave(drawing, center, burstAge - MusicCloudShockwave.Delay, ink, glow);
        if (activity.Burst is not { } burst) return;

        var burstOpacity = MusicCloudRecovery.BurstOpacity(burst.Age);
        if (burstOpacity <= 0.002) return;
        DrawBurst(drawing, center, burst, ink, burstOpacity);
        var impactAge = burst.Age - 0.9;
        if (impactAge is >= 0 and < 0.7)
        {
            var tip = center + dots[burst.ImpactNode].Point;
            var progress = impactAge / 0.7;
            DrawGlow(drawing, tip, (float)(3 + 3 * progress), (1 - progress) * 0.4 * burstOpacity, glow);
            Ripple(drawing, tip, impactAge, time, tension, 0.86 * burstOpacity, burst.ImpactNode, ink);
        }
    }

    private void DrawShockwave(CanvasDrawingSession drawing, Vector2 center, double age, Color ink,
        CanvasRadialGradientBrush glow)
    {
        if (age is < 0 or >= MusicCloudShockwave.Duration) return;
        var radius = (float)MusicCloudShockwave.Radius(age);
        var gain = MusicCloudShockwave.Gain(age);
        BlurCircle(drawing, center, radius, Opacity(ink, 0.58 * gain), 8, 3.2f);
        BlurCircle(drawing, center, radius, Opacity(ink, 0.82 * gain), 3.1f, 0.85f);
        DrawGlow(drawing, center, radius + 8, 0.55 * Math.Exp(-4.8 * age), glow);
    }

    private void BlurCircle(CanvasDrawingSession drawing, Vector2 center, float radius, Color ink, float width, float blur)
    {
        using var list = new CanvasCommandList(_device);
        using (var source = list.CreateDrawingSession())
            source.DrawCircle(center, radius, ink, width);
        DrawBlur(drawing, list, blur);
    }

    private static void DrawBlur(CanvasDrawingSession drawing, CanvasCommandList source, float amount)
    {
        using var effect = new GaussianBlurEffect { Source = source, BlurAmount = amount, BorderMode = EffectBorderMode.Soft };
        drawing.DrawImage(effect);
    }

    private void DrawGrab(CanvasDrawingSession drawing, Vector2 center, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudDynamics motion, double time, Color ink, CanvasRadialGradientBrush glow)
    {
        var highPull = Math.Clamp((motion.Tension - 0.6) / 0.35, 0, 1);
        var ringGain = 1 / Math.Sqrt(1 + highPull * Math.Max(0, motion.Impacts.Count - 1));
        var scale = MathF.Sqrt(116f / 20);
        foreach (var impact in motion.Impacts)
        {
            var age = time - impact.Birth;
            if (age is < 0 or >= 0.7) continue;
            var point = center + dots[impact.Node].Point;
            var progress = age / 0.7;
            if (progress < 0.22)
                DrawGlow(drawing, point, (float)(scale * (0.45 + 2.2 * progress) * 3),
                    Math.Min(1, (0.22 - progress) * 5), glow);
            Ripple(drawing, point, age, time, motion.Tension, impact.Strength * ringGain, impact.Node, ink);
        }

        if (motion.Grabbed < 0) return;
        var dot = dots[motion.Grabbed];
        var tip = center + dot.Point;
        var rest = center + dot.Rest;
        var delta = tip - rest;
        var span = delta.Length();
        var tension = motion.Tension;
        if (span > 2)
        {
            var normal = new Vector2(-delta.Y, delta.X) / span;
            Span<Vector2> tether = stackalloc Vector2[10];
            for (var index = 0; index < tether.Length; index++)
            {
                var t = index / 9d;
                var wave = 2.2 * scale * tension * Math.Sin(Math.PI * t) * Math.Sin(2 * motion.Phase + 5 * t);
                tether[index] = Vector2.Lerp(rest, tip, (float)t) + normal * (float)wave;
            }
            using var geometry = Polyline(drawing, tether);
            using var shadow = new CanvasCommandList(_device);
            using (var source = shadow.CreateDrawingSession())
                source.DrawGeometry(geometry, Opacity(ink, 0.13 + 0.23 * tension), scale * 1.1f, _round);
            DrawBlur(drawing, shadow, 1.1f);
            drawing.DrawGeometry(geometry, Opacity(ink, 0.2 + 0.5 * tension), scale * 0.5f, _round);
        }
        var radius = scale * (float)(0.6 + 0.6 * tension);
        var bead = Math.Min(1, tension * 2.4);
        DrawGlow(drawing, tip, 2.3f * radius, 0.09 + 0.43 * bead, glow);
        if (bead > 0.001)
            drawing.FillCircle(tip, radius * (float)(0.64 + 0.28 * bead), Opacity(ink, 0.95 * bead));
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
        var delta = tip - head;
        var span = delta.Length();
        var intensity = age < 0.03 ? age / 0.03 : Math.Exp(-3.2 * age / 0.36);
        var alpha = intensity * ((int)(age * 40) % 3 == 1 ? 0.4 : 1);
        if (span <= 0.001 || alpha <= 0.02) return;

        var normal = new Vector2(-delta.Y, delta.X) / span;
        var shape = seed + (int)(age * 22) * 31;
        Span<Vector2> points = stackalloc Vector2[7];
        for (var i = 0; i < points.Length; i++)
        {
            var t = i / 6d;
            var bend = (MusicCloudProjection.Hash(shape, i + 143) - 0.5) * span * 0.38 * Math.Sin(Math.PI * t);
            points[i] = Vector2.Lerp(head, tip, (float)t) + normal * (float)bend;
        }
        var light = 1 - Math.Exp(-1.85 * alpha);
        using var line = Polyline(drawing, points);
        using var shadow = new CanvasCommandList(_device);
        using (var source = shadow.CreateDrawingSession())
        {
            source.DrawGeometry(line, Opacity(ink, light), 2.8f, _round);
            if (MusicCloudProjection.Hash(shape, 257) < 0.6)
            {
                var start = points[1 + (int)(MusicCloudProjection.Hash(shape, 279) * 4)];
                var branch = normal * (span * (MusicCloudProjection.Hash(shape, 280) < 0.5 ? -1 : 1));
                Span<Vector2> twigPoints = [start, start + delta * 0.10f + branch * 0.12f, start + delta * 0.18f + branch * 0.19f];
                using var twig = Polyline(drawing, twigPoints);
                source.DrawGeometry(twig, Opacity(ink, 0.4 * light), 1.4f, _round);
                drawing.DrawGeometry(twig, Opacity(ink, 0.5 * light), 0.65f, _round);
            }
        }
        DrawBlur(drawing, shadow, 1.3f);
        drawing.DrawGeometry(line, Opacity(ink, light), 0.95f, _round);
        DrawGlow(drawing, head, 5.6f, alpha * 0.7, glow);
        DrawGlow(drawing, tip, 5.6f, alpha * 0.7, glow);
        var color = Opacity(ink, alpha);
        drawing.FillCircle(head, 1.85f, color);
        drawing.FillCircle(tip, 1.85f, color);
    }

    private static CanvasGeometry Polyline(ICanvasResourceCreator device, ReadOnlySpan<Vector2> points)
    {
        using var path = new CanvasPathBuilder(device);
        path.BeginFigure(points[0]);
        for (var i = 1; i < points.Length; i++) path.AddLine(points[i]);
        path.EndFigure(CanvasFigureLoop.Open);
        return CanvasGeometry.CreatePath(path);
    }

    private void Ripple(CanvasDrawingSession drawing, Vector2 center, double age, double time, double tension,
        double strength, int seed, Color ink)
    {
        var remaining = 1 - age / 0.7;
        var pulse = 1 + 0.06 * Math.Sin(time * (Math.Tau / 1.4)) + 0.08 * tension;
        var radius = Math.Max(0.5, 116 * 0.36 * 2.4 * age * pulse);
        var alpha = 1 - Math.Exp(-1.6 * 0.38 * strength * remaining * remaining);
        var phase = MusicCloudProjection.Hash(seed, 909) * Math.Tau;
        var width = (float)(0.55 + 0.088 * radius);
        ReadOnlySpan<double> density = [0.85, 0.34, 1, 0.45, 0.86, 0.23, 0.85];
        using var list = new CanvasCommandList(_device);
        using (var source = list.CreateDrawingSession())
        {
            var before = RipplePoint(center, radius, 0, phase, age);
            for (var i = 1; i <= 72; i++)
            {
                var angle = Math.Tau * i / 72;
                var point = RipplePoint(center, radius, angle, phase, age);
                var fraction = ((angle - phase) / Math.Tau + 1) % 1;
                var band = fraction * (density.Length - 1);
                var index = (int)band;
                var shade = density[index] + (density[index + 1] - density[index]) * (band - index);
                source.DrawLine(before, point, Opacity(ink, alpha * shade), width, _round);
                before = point;
            }
        }
        DrawBlur(drawing, list, (float)(0.35 + radius * 0.033));
    }

    private static Vector2 RipplePoint(Vector2 center, double radius, double angle, double phase, double age)
    {
        var bend = 0.075 * Math.Sin(3 * angle + phase) + 0.055 * Math.Cos(5 * angle - phase)
            + 0.028 * Math.Sin(8 * angle + phase + 1.8 * age);
        return center + MusicCloudActivity.Direction(angle) * (float)(radius * (1 + bend));
    }

    private static void DrawMotes(CanvasDrawingSession drawing, Vector2 center,
        System.Collections.Generic.IReadOnlyList<MusicCloudActivity.Mote> motes, double time, Color ink)
    {
        for (var bucket = 0; bucket < 8; bucket++)
        {
            using var path = new CanvasPathBuilder(drawing);
            var any = false;
            for (var i = 0; i < motes.Count; i++)
            {
                var mote = motes[i];
                var age = Math.Max(0, time - mote.Birth);
                var progress = age / mote.Life;
                var alpha = Math.Max(0, 1 - progress) * Math.Min(1, 8 * progress) * mote.Opacity;
                if (alpha < 0.015 || Bucket(alpha) != bucket) continue;
                var launchSpeed = mote.Velocity.Length();
                if (launchSpeed <= 0) continue;
                var velocity = launchSpeed * Math.Exp(-MusicCloudActivity.Mote.Drag * age);
                var length = (float)(mote.Radius * Math.Min(3, 1 + velocity / 120));
                AddEllipse(path, center + mote.Position(age), mote.Velocity * (length / launchSpeed), (float)mote.Radius);
                any = true;
            }
            if (!any) continue;
            using var geometry = CanvasGeometry.CreatePath(path);
            drawing.FillGeometry(geometry, Opacity(ink, (bucket + 0.5) / 8));
        }
    }

    private void DrawBurst(CanvasDrawingSession drawing, Vector2 center, MusicCloudBurst burst, Color ink, double opacity)
    {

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
                if (filament.Finished || filament.Samples < 2) continue;
                var fade = Math.Min(1, (burst.Age - filament.Start) / 0.04)
                    * (1 - 0.7 * MusicCloudBurst.Smooth((filament.CaptureTime - 0.05) * 4));
                var shade = fade * filament.Shade;
                for (var step = 1; step < filament.Samples; step++)
                {
                    if (Bucket(shade * step / (filament.Samples - 1)) != bucket) continue;
                    trails.BeginFigure(center + burst.TrailPoint(index, step - 1));
                    trails.AddLine(center + burst.TrailPoint(index, step));
                    trails.EndFigure(CanvasFigureLoop.Open);
                    hasTrails = true;
                }
                if (Bucket(shade) != bucket) continue;
                var radius = (float)(filament.Width * 1.55);
                AddEllipse(particles, center + filament.Position, new(radius, 0), radius);
                hasParticles = true;
            }
            var alpha = (bucket + 0.5) / 8 * opacity;
            if (hasTrails)
            {
                using var geometry = CanvasGeometry.CreatePath(trails);
                drawing.DrawGeometry(geometry, Opacity(ink, 0.91 * alpha), 0.82f, _round);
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
        DrawArrivalHalo(drawing, bounds, age, ink);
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

    private void DrawArrivalHalo(CanvasDrawingSession drawing, Rect bounds, double age, Color ink)
    {
        var phase = (age - 0.34) / 0.78;
        if (phase is <= 0 or >= 1) return;
        var spread = 42 * (1 - Math.Pow(1 - phase, 2));
        var radius = (float)(20 + spread * 0.42);
        var outer = new Rect(bounds.X - spread, bounds.Y - spread, bounds.Width + spread * 2, bounds.Height + spread * 2);
        var light = Math.Pow(Math.Sin(Math.PI * phase), 1.4);
        using var shadow = new CanvasCommandList(_device);
        using (var source = shadow.CreateDrawingSession())
            source.DrawRoundedRectangle(outer, radius, radius, Opacity(ink, 0.27 * light), 5f);
        DrawBlur(drawing, shadow, 5f);
        drawing.DrawRoundedRectangle(outer, radius, radius, Opacity(ink, 0.26 * light), 1.1f);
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
