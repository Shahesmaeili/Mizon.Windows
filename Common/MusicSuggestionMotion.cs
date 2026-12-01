using System;
using System.Numerics;

namespace Mizon.Windows.Common;

internal readonly record struct MusicSuggestionPull(Vector2 Offset, double Strength)
{
    internal const double Side = 116;
    internal const double ActivationDistance = Side * 0.36 * 4.4;
    internal const double CollapseSeconds = 0.32;
    internal const double BurstSeconds = 1.92;
    internal bool IsArmed => Strength >= 1;

    internal static MusicSuggestionPull FromTranslation(Vector2 translation)
    {
        var distance = translation.Length();
        const double resistance = Side * 0.36 * 0.75;
        var stretch = resistance * Math.Log(1 + Math.Min(distance, ActivationDistance) / resistance);
        return new(distance > 0 ? translation * (float)(stretch / distance) : Vector2.Zero,
            Math.Min(1, distance / ActivationDistance));
    }
}

internal struct MusicCloudSpring
{
    internal readonly record struct Sample(Vector2 Offset, Vector2 Velocity);

    private const double Stiffness = 280;
    private const double DecayRate = 7.5;
    private static readonly double Frequency = Math.Sqrt(Stiffness - DecayRate * DecayRate);
    private Sample _start;
    private Vector2 _target;
    private double _startTime;

    internal void Retarget(Vector2 target, double time)
    {
        if (time < _startTime || target == _target) return;
        _start = At(time);
        _target = target;
        _startTime = time;
    }

    internal readonly Sample At(double time)
    {
        var elapsed = time - _startTime;
        if (elapsed <= 0 || (_start.Offset == _target && _start.Velocity == Vector2.Zero)) return _start;

        var decay = (float)Math.Exp(-DecayRate * elapsed);
        var phase = Frequency * elapsed;
        var (sine, cosine) = Math.SinCos(phase);
        var position = (float)cosine;
        var velocity = (float)(sine / Frequency);
        var distance = _start.Offset - _target;
        return new(_target + decay * (distance * position + (_start.Velocity + (float)DecayRate * distance) * velocity),
            decay * (_start.Velocity * position - ((float)Stiffness * distance + (float)DecayRate * _start.Velocity) * velocity));
    }
}

internal static class MusicCloudProjection
{
    internal const int Count = 90;
    internal static ReadOnlySpan<int> Hubs => [3, 10, 18, 25, 33, 40, 48, 55, 63, 70, 78, 85];
    private static readonly Neuron[] Neurons = Create();
    private static readonly float RadiusFactor = MathF.Sqrt(116f / 20);

    internal readonly record struct Dot(Vector2 Point, float Radius, float Opacity);
    private readonly record struct Neuron(Vector3 Home, Vector3 Cross, Vector3 Axial,
        double Speed, double Phase, double Scale, bool Hub);

    internal static int FindNode(Vector2 point, double time)
    {
        Span<Dot> dots = stackalloc Dot[Count];
        Project(dots, time, -1, default, 0, -1);
        var index = -1;
        var shortest = 69.6f * 69.6f;
        for (var i = 0; i < dots.Length; i++)
        {
            var distance = Vector2.DistanceSquared(point, dots[i].Point);
            if (distance >= shortest) continue;
            shortest = distance;
            index = i;
        }
        return index;
    }

    internal static void Project(Span<Dot> dots, double time, int grabbed, Vector2 drag, double level, double burstAge)
    {
        var (tiltSin, tiltCos) = Math.SinCos(0.35 + 0.15 * Math.Sin(time * 0.31));
        var pulse = Math.Sin(time * (Math.Tau / 1.4));
        var collapse = burstAge switch
        {
            < 0 => 1,
            < MusicSuggestionPull.CollapseSeconds => 1 - 0.82 * Math.Pow(burstAge / MusicSuggestionPull.CollapseSeconds, 2),
            _ => 1 - 0.82 * Math.Exp(-(burstAge - MusicSuggestionPull.CollapseSeconds) * 15)
        };
        var radius = 41.76 * (1 + pulse * 0.06 + level * 0.08) * collapse;
        var lightPulse = 0.9 + 0.1 * pulse + 0.25 * level;
        for (var index = 0; index < Neurons.Length; index++)
        {
            var neuron = Neurons[index];
            var (sine, cosine) = Math.SinCos(neuron.Phase + time * neuron.Speed);
            var wave = neuron.Phase + time * 0.9;
            var position = neuron.Home * (float)cosine + neuron.Cross * (float)sine + neuron.Axial * (float)(1 - cosine)
                + 0.035f * new Vector3((float)Math.Sin(wave * 1.3), (float)Math.Cos(wave * 1.1), (float)Math.Sin(wave * 0.7));
            var y = position.Y * tiltCos - position.Z * tiltSin;
            var z = position.Y * tiltSin + position.Z * tiltCos;
            var perspective = radius / Math.Max(0.35, 1 - 0.25 * z);
            var influence = index == grabbed ? 1 : grabbed >= 0
                ? 0.6 * Math.Exp(-Vector3.DistanceSquared(neuron.Home, Neurons[grabbed].Home) / 0.3) : 0;
            var point = new Vector2((float)(position.X * perspective), (float)(-y * perspective)) + drag * (float)influence;
            var depth = (z + 1) * 0.5;
            var light = neuron.Hub ? 0.45 + 0.45 * depth
                : (0.2 + 0.55 * depth) * (0.7 + 0.3 * Math.Sin(3 * neuron.Phase + 3.3 * time));
            var size = neuron.Hub ? 0.30 + 0.20 * depth : (0.15 + 0.17 * depth) * neuron.Scale;
            dots[index] = new(point, RadiusFactor * (float)size, (float)(1 - Math.Exp(-3.7 * light * lightPulse)));
        }
    }

    internal static double Hash(int index, int salt)
    {
        unchecked
        {
            var bits = (uint)index * 0x9e3779b9 + (uint)salt;
            bits = (bits ^ (bits >> 16)) * 0x85ebca6b;
            bits = (bits ^ (bits >> 13)) * 0xc2b2ae35;
            return (bits ^ (bits >> 16)) / (double)uint.MaxValue;
        }
    }

    private static Neuron[] Create()
    {
        var nodes = new Neuron[Count];
        var goldenAngle = Math.PI * (3 - Math.Sqrt(5));
        for (var index = 0; index < nodes.Length; index++)
        {
            var hub = Hubs.Contains(index);
            var y = 1 - 2 * (index + 0.5) / Count;
            var ring = Math.Sqrt(1 - y * y);
            var (sine, cosine) = Math.SinCos(goldenAngle * index);
            var distribution = Hash(index, 51);
            var distance = hub ? 0.45 + 0.35 * distribution : 0.05 + 0.95 * Math.Pow(distribution, 0.45);
            var home = new Vector3((float)(ring * cosine), (float)y, (float)(ring * sine)) * (float)distance;
            var axis = Vector3.Normalize(new((float)(Hash(index, 53) - 0.5), (float)(Hash(index, 71) + 1.6),
                (float)(Hash(index, 87) - 0.5)));
            nodes[index] = new(home, Vector3.Cross(axis, home), axis * Vector3.Dot(axis, home),
                (0.35 + 0.75 * Hash(index, 221)) * (hub ? 0.55 : 1), Math.Tau * Hash(index, 91),
                0.65 + 0.7 * Hash(index, 103), hub);
        }
        return nodes;
    }
}
