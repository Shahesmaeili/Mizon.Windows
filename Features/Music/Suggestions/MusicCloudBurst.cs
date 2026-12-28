using System;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Suggestions;

internal sealed class MusicCloudBurst
{
    private const int TrailLength = 13;
    private const int StrandCount = 150;
    private readonly Mote[] _motes;
    private readonly Filament[] _filaments;
    private readonly Vector2[] _trails;
    private Vector2 _origin;

    internal struct Mote
    {
        internal Vector2 Position, Velocity;
        internal int Target;
        internal double Delay, Life, Size, Shade;
    }

    internal struct Filament
    {
        internal Vector2 Position, Velocity;
        internal double Start, Width, Shade, CaptureTime;
        internal int Target, Next, Samples;
        internal bool Finished;
    }

    internal int ImpactNode { get; private set; }
    internal double Age { get; private set; }
    internal ReadOnlySpan<Mote> Motes => _motes;
    internal ReadOnlySpan<Filament> Filaments => _filaments;

    internal MusicCloudBurst(Vector2? pointer, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudActivity random)
    {
        _filaments = pointer.HasValue ? new Filament[StrandCount] : [];
        _trails = new Vector2[_filaments.Length * TrailLength];
        _motes = new Mote[4 * dots.Length + 440];
        Restart(pointer, dots, random);
    }

    internal bool TryRestart(Vector2? pointer, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudActivity random)
    {
        if (pointer.HasValue != (_filaments.Length != 0) || _motes.Length != 4 * dots.Length + 440) return false;
        Restart(pointer, dots, random);
        return true;
    }

    private void Restart(Vector2? pointer, ReadOnlySpan<MusicCloudProjection.Dot> dots,
        MusicCloudActivity random)
    {
        Age = 0;
        _origin = pointer.GetValueOrDefault();
        var hubs = MusicCloudProjection.Hubs;
        ImpactNode = hubs[(int)(random.Unit() * hubs.Length)];
        var returning = 4 * dots.Length;
        for (var index = 0; index < _motes.Length; index++)
        {
            var target = index < returning ? index % dots.Length : -1;
            var angle = random.Unit() * Math.Tau;
            var speed = target < 0 ? 90 + 1150 * Math.Pow(random.Unit(), 1.6)
                : 105 + 825 * Math.Pow(random.Unit(), 1.6);
            _motes[index] = new()
            {
                Velocity = MusicCloudActivity.Direction(angle) * (float)(speed * 0.7),
                Target = target,
                Delay = 0.16 + (target >= 0 ? dots[target].Point.Length() / 1100 : 0) + 0.05 * random.Unit(),
                Life = 0.5 + 0.75 * random.Unit(),
                Size = target < 0 ? 0.5 + 1.1 * random.Unit() : 0.55 + 0.45 * random.Unit(),
                Shade = random.Unit() < 0.34 ? 0.55 : 1
            };
        }

        // Resetting Samples and Next in each new filament makes old trail
        // coordinates inaccessible until overwritten by AppendTrail.
        if (!pointer.HasValue) return;
        var distance = _origin.Length();
        var outward = distance > 1 ? _origin / distance : Vector2.UnitX;
        var tangent = new Vector2(-outward.Y, outward.X) * (random.Unit() < 0.5 ? -1 : 1);
        var speedAtTip = (float)(Math.Sqrt(46 * 300_000_000d * 0.55) / Math.Max(distance, 46));
        for (var index = 0; index < _filaments.Length; index++)
        {
            var spread = Math.Pow(random.Unit(), 1.3);
            var heading = MusicCloudActivity.Direction(random.Unit() * Math.Tau);
            var velocity = tangent * (0.22f * speedAtTip) + heading * (speedAtTip * (float)(0.75 * (0.15 + 0.85 * spread)));
            _filaments[index] = new()
            {
                Start = 0.02 + 0.14 * Math.Pow(random.Unit(), 1.3),
                Target = (int)(random.Unit() * returning),
                Width = 0.3 + 0.38 * random.Unit(),
                Shade = random.Unit() < 0.3 ? 0.55 : 1,
                Position = _origin,
                Velocity = velocity
            };
        }
    }

    internal void Step(double time, ReadOnlySpan<MusicCloudProjection.Dot> nodes, Vector2? pointer)
    {
        var elapsed = Math.Min(0.05, time - Age);
        if (elapsed <= 0) return;
        Age = time;
        var fullFollow = (float)(1 - Math.Exp(-16 * elapsed));
        for (var index = 0; index < _motes.Length; index++)
        {
            ref var mote = ref _motes[index];
            if (mote.Target < 0 && time >= mote.Life) continue;
            var velocity = mote.Velocity * (float)Math.Exp(-(2.4 + 0.011 * mote.Velocity.Length()) * elapsed);
            if (mote.Target >= 0 && time > mote.Delay)
            {
                var weight = Smooth((time - mote.Delay) * 2);
                var target = (nodes[mote.Target].Point - mote.Position) * (float)(13 * weight);
                var follow = weight == 1 ? fullFollow : (float)(1 - Math.Exp(-16 * elapsed * weight));
                velocity += (target - velocity) * follow;
            }
            mote.Velocity = velocity;
            mote.Position += velocity * (float)elapsed;
        }

        var steps = Math.Max(1, (int)Math.Ceiling(elapsed / 0.0045));
        var dt = elapsed / steps;
        for (var index = 0; index < _filaments.Length; index++)
        {
            ref var filament = ref _filaments[index];
            if (filament.Finished || time < filament.Start) continue;
            if (filament.Samples == 0)
            {
                filament.Position = pointer ?? _origin;
                AppendTrail(index, ref filament);
            }
            ref readonly var target = ref _motes[filament.Target];
            for (var step = 0; step < steps; step++)
            {
                var delta = filament.Position - target.Position;
                var distanceSquared = delta.LengthSquared();
                var distance = Math.Sqrt(distanceSquared);
                var proximity = Math.Max(0, 1 - distance / 46);
                if (proximity > 0 || filament.CaptureTime > 0 || time > 0.85) filament.CaptureTime += dt;
                var capture = Smooth((filament.CaptureTime - 0.05) / 0.13);
                var softened = distanceSquared + 18 * 18;
                var pull = 150_000_000 / (softened * Math.Sqrt(softened));
                var velocity = filament.Velocity - delta * (float)(pull * (1 - capture) * dt);
                velocity += (target.Velocity - velocity) * (float)Math.Min(1, (0.6 + 20 * proximity) * dt);
                if (capture > 0)
                {
                    var follow = target.Velocity - delta * (float)(18 * capture);
                    velocity += (follow - velocity) * (float)Math.Min(1, 24 * dt * capture);
                }
                filament.Velocity = velocity;
                filament.Position += velocity * (float)dt;
                AppendTrail(index, ref filament);
                if (time > 1.1 || (filament.CaptureTime > 0.18 && distance < 4))
                {
                    filament.Finished = true;
                    break;
                }
            }
        }
    }

    private void AppendTrail(int index, ref Filament filament)
    {
        _trails[index * TrailLength + filament.Next] = filament.Position;
        filament.Next = (filament.Next + 1) % TrailLength;
        filament.Samples = Math.Min(filament.Samples + 1, TrailLength);
    }

    internal Vector2 TrailPoint(int index, int step)
    {
        ref readonly var filament = ref _filaments[index];
        return _trails[index * TrailLength + (filament.Next + TrailLength - filament.Samples + step) % TrailLength];
    }

    internal static double Smooth(double value)
    {
        var t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
