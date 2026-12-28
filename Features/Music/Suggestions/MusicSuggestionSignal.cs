using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.Foundation;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Suggestions;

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
    private readonly GaussianBlurEffect _blur = new() { BorderMode = EffectBorderMode.Soft };
    private readonly RippleSample[]?[] _rippleProfiles = new RippleSample[MusicCloudProjection.Count][];
    private ArrivalPaths? _arrivalPaths;
    private Vector2 _coveredMin, _coveredMax;
    private bool _hasCover;
    private readonly CanvasStrokeStyle _round = new()
    {
        StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round
    };

    internal MusicSuggestionSignal(ICanvasResourceCreator device)
    {
        _device = device;
        _darkDot = DotBrush(device, DarkInk);
        _lightDot = DotBrush(device, LightInk);
        _darkGlow = SetUnitRadius(new(device, DarkInk, Opacity(DarkInk, 0)));
        _lightGlow = SetUnitRadius(new(device, LightInk, Opacity(LightInk, 0)));
    }

    // The popup is clipped to the area outside the page. Avoid recording geometry
    // that the clip would fully discard. Leave a guard band for antialiasing.
    internal void SetCoveredPage(Rect page)
    {
        _hasCover = !page.IsEmpty && page.Width > 4 && page.Height > 4;
        _coveredMin = new((float)page.Left + 2, (float)page.Top + 2);
        _coveredMax = new((float)page.Right - 2, (float)page.Bottom - 2);
    }

    private bool Covered(Vector2 point, float margin) =>
        _hasCover && Vector2.GreaterThanOrEqualAll(point - new Vector2(margin), _coveredMin)
            && Vector2.LessThanOrEqualAll(point + new Vector2(margin), _coveredMax);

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
        var fieldRadius = (float)((57 + 16 * level) * (1 - 0.63 * compression));
        var rest = (dark ? 0.058 : 0.054) * (1 + 0.52 * Math.Sin(time * (Math.Tau / 1.4)));
        var full = dark ? 0.313 : 0.263;
        var pullGlow = (dark ? 0.055 : 0.046) * tension * tension * tension;
        if (!Covered(center, fieldRadius))
            DrawGlow(drawing, center, fieldRadius, rest + (full - rest) * level + pullGlow + 0.32 * compression,
                FieldBrush(level, dark, ink));

        var charge = !reduced && motion.Grabbed >= 0 ? 1 : Math.Min(1, 2 * level);
        var radius = (float)(3 * (1.065 + 0.085 * charge));
        foreach (ref readonly var dot in dots)
        {
            var point = center + dot.Point;
            var size = dot.Radius * radius;
            if (!Covered(point, size)) DrawGlow(drawing, point, size, dot.Opacity, dotBrush);
        }
        if (reduced) return;

        DrawGrab(drawing, center, dots, motion, time, ink, glow);
        foreach (ref readonly var strike in activity.Strikes)
        {
            var head = center + dots[strike.Source].Point;
            var tip = center + dots[strike.Target].Point;
            var age = time - strike.Birth;
            DrawStrike(drawing, head, tip, age, strike.Seed, ink, glow);
            if (strike.Echo >= 0)
                DrawStrike(drawing, tip, center + dots[strike.EchoTarget].Point, age - strike.Echo, strike.Seed + 12, ink, glow);
        }
        if (!activity.Motes.IsEmpty && (!_hasCover || !MotesCovered(center, activity.Motes, time)))
            DrawMotes(drawing, center, activity.Motes, time, ink);
        DrawShockwave(drawing, center, burstAge - MusicCloudShockwave.Delay, ink, glow);
        if (activity.Burst is not { } burst) return;

        var burstOpacity = MusicCloudRecovery.BurstOpacity(burst.Age);
        if (burstOpacity <= 0.002) return;
        if (!_hasCover || !BurstCovered(center, burst)) DrawBurst(drawing, center, burst, ink, burstOpacity);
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
        if (Covered(center, radius + 24)) return;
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

    private void DrawBlur(CanvasDrawingSession drawing, CanvasCommandList source, float amount)
    {
        _blur.Source = source;
        try
        {
            _blur.BlurAmount = amount;
            drawing.DrawImage(_blur);
        }
        finally { _blur.Source = null; }
    }

    private void DrawGrab(CanvasDrawingSession drawing, Vector2 center, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudDynamics motion, double time, Color ink, CanvasRadialGradientBrush glow)
    {
        var highPull = Math.Clamp((motion.Tension - 0.6) / 0.35, 0, 1);
        var ringGain = 1 / Math.Sqrt(1 + highPull * Math.Max(0, motion.Impacts.Length - 1));
        var scale = MathF.Sqrt(116f / 20);
        foreach (ref readonly var impact in motion.Impacts)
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
        if (Covered(tip, 16) && Covered(rest, 16)) return;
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
        return _fields[index] = SetUnitRadius(new(_device, stops));
    }

    private static CanvasRadialGradientBrush DotBrush(ICanvasResourceCreator device, Color ink) => SetUnitRadius(new(device,
        [
            new() { Position = 0, Color = ink },
            new() { Position = 1f / 6, Color = Opacity(ink, 0.78) },
            new() { Position = 1f / 3, Color = Opacity(ink, 0.368) },
            new() { Position = 0.50f, Color = Opacity(ink, 0.105) },
            new() { Position = 2f / 3, Color = Opacity(ink, 0.018) },
            new() { Position = 1, Color = Opacity(ink, 0) }
        ]));

    private static CanvasRadialGradientBrush SetUnitRadius(CanvasRadialGradientBrush brush)
    {
        brush.Center = Vector2.Zero;
        brush.RadiusX = brush.RadiusY = 1;
        return brush;
    }

    private static void DrawGlow(CanvasDrawingSession drawing, Vector2 point, float radius, double alpha,
        CanvasRadialGradientBrush brush)
    {
        brush.Transform = new Matrix3x2(radius, 0, 0, radius, point.X, point.Y);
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
        // Lightning can branch by 19% of its span from an already bent point.
        var margin = span * 0.4f + 10;
        if (Covered(head, margin) && Covered(tip, margin)) return;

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
        if (Covered(center, (float)(1.4 * radius + 6))) return;
        var alpha = 1 - Math.Exp(-1.6 * 0.38 * strength * remaining * remaining);
        var width = (float)(0.55 + 0.088 * radius);
        var profile = _rippleProfiles[seed] ??= CreateRippleProfile(seed);
        var travel = 1.8 * age;
        using var list = new CanvasCommandList(_device);
        using (var source = list.CreateDrawingSession())
        {
            var before = profile[0].PointAt(center, radius, travel);
            foreach (ref readonly var sample in profile.AsSpan(1))
            {
                var point = sample.PointAt(center, radius, travel);
                source.DrawLine(before, point, Opacity(ink, alpha * sample.Shade), width, _round);
                before = point;
            }
        }
        DrawBlur(drawing, list, (float)(0.35 + radius * 0.033));
    }

    private readonly record struct RippleSample(Vector2 Direction, double Bend, double Phase, double Shade)
    {
        internal Vector2 PointAt(Vector2 center, double radius, double travel) =>
            center + Direction * (float)(radius * (1 + (Bend + 0.028 * Math.Sin(Phase + travel))));
    }

    private static RippleSample[] CreateRippleProfile(int seed)
    {
        var phase = MusicCloudProjection.Hash(seed, 909) * Math.Tau;
        ReadOnlySpan<double> density = [0.85, 0.34, 1, 0.45, 0.86, 0.23, 0.85];
        var samples = new RippleSample[73];
        for (var sample = 0; sample < samples.Length; sample++)
        {
            var angle = Math.Tau * sample / 72;
            var bend = 0.075 * Math.Sin(3 * angle + phase) + 0.055 * Math.Cos(5 * angle - phase);
            var fraction = ((angle - phase) / Math.Tau + 1) % 1;
            var band = fraction * (density.Length - 1);
            var index = (int)band;
            var shade = density[index] + (density[index + 1] - density[index]) * (band - index);
            samples[sample] = new(MusicCloudActivity.Direction(angle), bend, 8 * angle + phase, shade);
        }
        return samples;
    }

    [InlineArray(8)]
    private struct OpacityPaths
    {
        private CanvasPathBuilder? _path;
    }

    // Keep compound paths intact. Removing a figure from a visible path can
    // change Direct2D tessellation (including the edges of other figures).
    private bool MotesCovered(Vector2 center, ReadOnlySpan<MusicCloudActivity.Mote> motes, double time)
    {
        foreach (ref readonly var mote in motes)
        {
            var decay = Math.Exp(-MusicCloudActivity.Mote.Drag * Math.Max(0, time - mote.Birth));
            if (!Covered(center + mote.PositionAtDecay(decay), (float)(4 * mote.Radius))) return false;
        }
        return true;
    }

    private static void DrawMotes(CanvasDrawingSession drawing, Vector2 center,
        ReadOnlySpan<MusicCloudActivity.Mote> motes, double time, Color ink)
    {
        OpacityPaths paths = default;
        try
        {
            foreach (ref readonly var mote in motes)
            {
                var age = Math.Max(0, time - mote.Birth);
                var progress = age / mote.Life;
                var alpha = Math.Max(0, 1 - progress) * Math.Min(1, 8 * progress) * mote.Opacity;
                if (alpha < 0.015) continue;
                var launchSpeed = mote.Velocity.Length();
                if (launchSpeed <= 0) continue;
                var decay = Math.Exp(-MusicCloudActivity.Mote.Drag * age);
                var velocity = launchSpeed * decay;
                var length = (float)(mote.Radius * Math.Min(3, 1 + velocity / 120));
                var point = center + mote.PositionAtDecay(decay);
                AddEllipse(paths[Bucket(alpha)] ??= new(drawing), point,
                    mote.Velocity * (length / launchSpeed), (float)mote.Radius);
            }
            for (var bucket = 0; bucket < 8; bucket++)
                FillPath(drawing, paths[bucket], Opacity(ink, (bucket + 0.5) / 8));
        }
        finally { DisposePaths(paths); }
    }

    private bool BurstCovered(Vector2 center, MusicCloudBurst burst)
    {
        foreach (ref readonly var mote in burst.Motes)
        {
            // Even the longest streak is at most five times the initial size.
            if (burst.Age < mote.Life && !Covered(center + mote.Position, (float)(6 * mote.Size))) return false;
        }
        var filaments = burst.Filaments;
        for (var i = 0; i < filaments.Length; i++)
        {
            ref readonly var filament = ref filaments[i];
            if (filament.Finished || filament.Samples < 2) continue;
            for (var j = 0; j < filament.Samples; j++)
                if (!Covered(center + burst.TrailPoint(i, j), 2)) return false;
        }
        return true;
    }

    private void DrawBurst(CanvasDrawingSession drawing, Vector2 center, MusicCloudBurst burst, Color ink, double opacity)
    {
        OpacityPaths particles = default;
        OpacityPaths trails = default;
        try
        {
            // Classify each primitive once and retain the original draw order.
            foreach (ref readonly var mote in burst.Motes)
            {
                var fade = Math.Max(0, 1 - burst.Age / mote.Life);
                if (fade <= 0.02) continue;
                var speed = mote.Velocity.Length();
                var direction = speed > 0.001 ? mote.Velocity / speed : Vector2.UnitX;
                var size = (float)(mote.Size * (0.42 + 0.58 * fade));
                var point = center + mote.Position;
                var length = size * Math.Min(5, 1 + speed * 0.012f);
                AddEllipse(particles[Bucket(mote.Shade * fade)] ??= new(drawing), point, direction * length, size);
            }
            var filaments = burst.Filaments;
            for (var index = 0; index < filaments.Length; index++)
            {
                ref readonly var filament = ref filaments[index];
                if (filament.Finished || filament.Samples < 2) continue;
                var fade = Math.Min(1, (burst.Age - filament.Start) / 0.04)
                    * (1 - 0.7 * MusicCloudBurst.Smooth((filament.CaptureTime - 0.05) * 4));
                var shade = fade * filament.Shade;
                var previous = center + burst.TrailPoint(index, 0);
                for (var step = 1; step < filament.Samples; step++)
                {
                    var point = center + burst.TrailPoint(index, step);
                    var path = trails[Bucket(shade * step / (filament.Samples - 1))] ??= new(drawing);
                    path.BeginFigure(previous);
                    path.AddLine(point);
                    path.EndFigure(CanvasFigureLoop.Open);
                    previous = point;
                }
                var radius = (float)(filament.Width * 1.55);
                AddEllipse(particles[Bucket(shade)] ??= new(drawing), previous, new(radius, 0), radius);
            }
            for (var bucket = 0; bucket < 8; bucket++)
            {
                var alpha = (bucket + 0.5) / 8 * opacity;
                if (trails[bucket] is { } path)
                {
                    using var geometry = CanvasGeometry.CreatePath(path);
                    drawing.DrawGeometry(geometry, Opacity(ink, 0.91 * alpha), 0.82f, _round);
                }
                FillPath(drawing, particles[bucket], Opacity(ink, alpha));
            }
        }
        finally
        {
            DisposePaths(trails);
            DisposePaths(particles);
        }
    }

    private static void FillPath(CanvasDrawingSession drawing, CanvasPathBuilder? path, Color color)
    {
        if (path is null) return;
        using var geometry = CanvasGeometry.CreatePath(path);
        drawing.FillGeometry(geometry, color);
    }

    private static void DisposePaths(ReadOnlySpan<CanvasPathBuilder?> paths)
    {
        foreach (var path in paths) path?.Dispose();
    }

    internal static Rect ArrivalBounds(Vector2 cloud, Vector2 pointer, Rect card, double width, double height)
    {
        // Cubic control points extend at most 40 + 15 DIPs near the cloud,
        // or 10 + 58 around the pointer. Include the stroke, tip and AA.
        const double padding = 80;
        const double tile = 64;
        var left = Math.Min(card.Left, Math.Min(cloud.X, pointer.X));
        var top = Math.Min(card.Top, Math.Min(cloud.Y, pointer.Y));
        var right = Math.Max(card.Right, Math.Max(cloud.X, pointer.X));
        var bottom = Math.Max(card.Bottom, Math.Max(cloud.Y, pointer.Y));
        var x = Math.Max(0, Math.Floor((left - padding) / tile) * tile);
        var y = Math.Max(0, Math.Floor((top - padding) / tile) * tile);
        return new Rect(x, y, Math.Min(width, Math.Ceiling((right + padding) / tile) * tile) - x,
            Math.Min(height, Math.Ceiling((bottom + padding) / tile) * tile) - y);
    }

    internal void DrawArrival(CanvasDrawingSession drawing, Vector2 cloud, Vector2 pointer, Rect bounds, double age, bool dark)
    {
        if (age is < 0 or >= 1.12 || bounds.Width <= 0 || bounds.Height <= 0) return;
        var ink = dark ? DarkInk : LightInk;
        var paths = _arrivalPaths ??= new();
        paths.Update(cloud, pointer, bounds);
        for (var index = 0; index < ArrivalPaths.StrandCount; index++)
        {
            var depth = paths.Depths[index];
            var edgeFraction = (index + 0.5) / ArrivalPaths.StrandCount;
            var delay = 0.10 * depth;
            var alpha = 0.23 + 0.52 * depth;
            var color = Opacity(ink, alpha);
            Streak(drawing, paths.Curve(index * 2), paths.Lengths[index * 2],
                (age - delay) / 0.40, color, (float)(0.45 + 0.7 * depth));
            Streak(drawing, paths.Curve(index * 2 + 1), paths.Lengths[index * 2 + 1],
                (age - 0.18 - delay) / 0.48, color, (float)(0.38 + 0.6 * depth));
            var trace = (age - 0.40 - delay) / 0.66;
            if (trace is >= 0 and < 1)
                DrawSegment(drawing, paths.Outline, paths.OutlineLength, edgeFraction, Math.Min(1, edgeFraction + 0.12 * trace),
                    Opacity(ink, alpha * Math.Sin(Math.PI * trace)), 0.6f, showTip: false);
        }
    }

    private void Streak(CanvasDrawingSession drawing, ReadOnlySpan<Vector2> points, float length, double time, Color ink, float width)
    {
        if (time is < 0 or >= 1) return;
        DrawSegment(drawing, points, length, Math.Max(0, (time - 0.32) / 0.68), Math.Min(1, time * 1.55),
            ink, width, showTip: true);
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

    private void DrawSegment(CanvasDrawingSession drawing, ReadOnlySpan<Vector2> points, float length,
        double from, double to, Color ink, float width, bool showTip)
    {
        if (to <= from) return;
        // Defer Win2D allocations until we know the segment reaches this surface.
        Span<Vector2> segment = stackalloc Vector2[points.Length];
        var count = 0;
        var hidden = _hasCover;
        var lo = (float)(length * from);
        var hi = (float)(length * to);
        var total = 0f;
        for (var i = 1; i < points.Length && total < hi; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var step = Vector2.Distance(a, b);
            if (step <= 0) continue;
            if (total + step > lo)
            {
                if (count == 0)
                {
                    segment[count++] = Vector2.Lerp(a, b, Math.Max(0, (lo - total) / step));
                    hidden = Covered(segment[0], width);
                }
                var end = Vector2.Lerp(a, b, Math.Min(1, (hi - total) / step));
                segment[count++] = end;
                hidden = hidden && Covered(end, width);
            }
            total += step;
        }
        if (count == 0 || hidden) return;
        using var geometry = Polyline(drawing, segment[..count]);
        drawing.DrawGeometry(geometry, ink, width, _round);
        if (showTip) drawing.FillCircle(segment[count - 1], width, ink);
    }

    private static float Length(ReadOnlySpan<Vector2> points)
    {
        var length = 0f;
        for (var i = 1; i < points.Length; i++) length += Vector2.Distance(points[i - 1], points[i]);
        return length;
    }

    // Only the visible interval of each curve changes during arrival. Keep the
    // sampled points and lengths until the cloud or card changes coordinates.
    private sealed class ArrivalPaths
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
        _blur.Dispose();
        _round.Dispose();
    }
}
