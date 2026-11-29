using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Mizon.Windows.Common;
using System;
using System.Numerics;
using Windows.UI;

namespace Mizon.Windows.Controls;

/// <summary>The local MusicPullSuggestion Canvas geometry and palette from Mizon.Apple.</summary>
internal sealed class MusicSuggestionSignal : IDisposable
{
    private static readonly Color Accent = Color.FromArgb(255, 203, 166, 247);
    private static readonly Color Ink = Color.FromArgb(255, 205, 214, 244);
    private static readonly Color ArmedGlow = Color.FromArgb(255, 139, 203, 226);
    private static readonly MusicSuggestionParticle[] Particles = CreateParticles();
    private readonly CanvasRadialGradientBrush _halo;
    private readonly CanvasRadialGradientBrush _aura;
    private readonly CanvasStrokeStyle _round = new()
    {
        StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round
    };

    internal MusicSuggestionSignal(ICanvasResourceCreator device)
    {
        var clear = Opacity(Accent, 0);
        _halo = new(device, [
            new() { Position = 0, Color = Accent },
            new() { Position = 1f / 25, Color = Accent },
            new() { Position = 1, Color = clear }
        ]);
        _aura = new(device, Accent, clear);
    }

    internal void Draw(CanvasDrawingSession drawing, Vector2 center, MusicSuggestionPull pull, double time)
    {
        var offset = pull.Offset;
        var leading = center + offset * 0.83f;
        var tension = Math.Clamp(pull.Strength, 0, 1);
        var distance = offset.Length();
        var glow = tension >= 0.99 ? ArmedGlow : Accent;
        _halo.Center = leading;
        _halo.RadiusX = _halo.RadiusY = 25;
        _halo.Opacity = (float)(0.14 + tension * 0.1);
        drawing.FillEllipse(leading, 26, 22, _halo);

        if (distance > 3)
            DrawFilaments(drawing, center, leading, new(-offset.Y / distance, offset.X / distance), time, glow);

        Span<Vector2> points = stackalloc Vector2[Particles.Length];
        for (var index = 0; index < points.Length; index++)
            points[index] = Particles[index].Position(center, offset, time);

        for (var index = 0; index < points.Length; index++)
        {
            var particle = Particles[index];
            var point = points[index];
            var shimmer = 0.8 + Math.Sin(time * 2.6 + particle.Phase) * 0.2;
            var alpha = (0.29 + 0.62 * particle.Lightness) * shimmer;
            var radius = (float)(particle.Diameter * (1 + tension * 0.33) / 2);
            if (index % 5 == 0)
            {
                var auraRadius = radius * 3;
                _aura.Center = point;
                _aura.RadiusX = _aura.RadiusY = auraRadius;
                _aura.Opacity = (float)(alpha * 0.42);
                drawing.FillCircle(point, auraRadius, _aura);
            }
            drawing.FillCircle(point, radius, Opacity(particle.Lightness > 0.68 ? Ink : Accent, alpha));

            var neighbor = points[(index + 11) % points.Length];
            var gap = Vector2.Distance(neighbor, point);
            if (gap < 11 && particle.Lightness > 0.65)
                drawing.DrawLine(point, neighbor, Opacity(glow, (1 - gap / 11) * (0.18 + tension * 0.38)), 0.45f);
        }
    }

    private void DrawFilaments(CanvasDrawingSession drawing, Vector2 rest, Vector2 leading, Vector2 normal,
        double time, Color color)
    {
        for (var strand = 0; strand < 3; strand++)
        {
            var scale = 3.0 + strand * 2.4;
            using var path = new CanvasPathBuilder(drawing);
            path.BeginFigure(rest);
            for (var step = 1; step <= 19; step++)
            {
                var position = step / 19d;
                var ripple = Math.Sin(Math.PI * position) * Math.Sin(position * 22 - time * 14 + strand * 2.3);
                path.AddLine(Vector2.Lerp(rest, leading, (float)position) + normal * (float)(ripple * scale));
            }
            path.EndFigure(CanvasFigureLoop.Open);
            using var geometry = CanvasGeometry.CreatePath(path);
            drawing.DrawGeometry(geometry, Opacity(color, strand == 0 ? 0.56 : 0.22),
                strand == 0 ? 0.85f : 0.5f, _round);
        }
    }

    private static MusicSuggestionParticle[] CreateParticles()
    {
        var particles = new MusicSuggestionParticle[56];
        for (var index = 0; index < particles.Length; index++)
            particles[index] = MusicSuggestionParticle.Create(index);
        return particles;
    }

    private static Color Opacity(Color color, double opacity) =>
        Color.FromArgb((byte)Math.Round(opacity * 255), color.R, color.G, color.B);

    public void Dispose()
    {
        _halo.Dispose();
        _aura.Dispose();
        _round.Dispose();
    }
}
