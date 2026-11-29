using System;
using System.Numerics;

namespace Mizon.Windows.Common;

internal readonly record struct MusicSuggestionPull(Vector2 Offset, double Strength)
{
    internal const double ActivationDistance = 92;
    internal const int ReleaseDelayMilliseconds = 180;
    internal bool IsArmed => Strength >= 1;

    internal static MusicSuggestionPull FromTranslation(double x, double y)
    {
        var distance = double.Hypot(x, y);
        var scale = 112 / (112 + distance);
        return new(new((float)(x * scale), (float)(y * scale)), Math.Min(1, distance / ActivationDistance));
    }

    internal MusicSuggestionPull SettledAt(double seconds)
    {
        // Match the reference spring's response and damping ratio.
        const double damping = 0.64;
        var naturalFrequency = 2 * Math.PI / 0.39;
        var dampedFrequency = naturalFrequency * Math.Sqrt(1 - damping * damping);
        var phase = dampedFrequency * seconds;
        var decay = Math.Exp(-damping * naturalFrequency * seconds);
        var remaining = decay * (Math.Cos(phase) + damping * naturalFrequency / dampedFrequency * Math.Sin(phase));
        return new(Offset * (float)remaining, Strength * remaining);
    }
}

internal readonly record struct MusicSuggestionParticle(Vector2 Base, double Phase, double Diameter, double Lightness)
{
    internal static MusicSuggestionParticle Create(int index)
    {
        var seed = index + 1d;
        double Unit(double channel)
        {
            var value = Math.Sin(seed * 12.9898 + channel * 78.233) * 43758.5453;
            return value - Math.Floor(value);
        }

        var angle = Unit(1) * 2 * Math.PI;
        var radius = Math.Sqrt(Unit(2));
        return new(new((float)(Math.Cos(angle) * radius * 25), (float)(Math.Sin(angle) * radius * 18)),
            Unit(3) * 2 * Math.PI, 0.55 + Unit(4) * 1.62, Unit(5));
    }

    internal Vector2 Position(Vector2 center, Vector2 offset, double time)
    {
        var pull = 0.48 + Lightness * 0.49;
        return center + Base + offset * (float)pull +
            new Vector2((float)(2 * Math.Sin(time * 2.1 + Phase)), (float)(1.7 * Math.Cos(time * 1.7 + Phase)));
    }
}
