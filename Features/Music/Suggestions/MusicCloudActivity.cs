using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Mizon.Windows.Features.Music.Suggestions;

internal sealed class MusicCloudActivity
{
    internal readonly record struct Strike(double Birth, int Source, int Target, int EchoTarget, double Echo,
        double Intensity, int Seed, bool ToGrab);
    internal readonly record struct Mote(double Birth, Vector2 Start, Vector2 Velocity, double Life, double Radius, double Opacity)
    {
        internal const double Drag = 2.6;
        internal Vector2 PositionAtDecay(double decay) => Start + Velocity * (float)((1 - decay) / Drag);
    }

    private readonly List<Strike> _strikes = new(20);
    private readonly List<Mote> _motes = new(900);
    private double _lastTime = -1;
    private double _nextStrike = -1;
    private double _moteRemainder;
    private double _burstStart = -1;
    private double _tearStart = -1;
    private MusicCloudBurst? _burstBuffer;
    private Vector2? _lastPointer;
    private ulong _randomState = 0x4c8e_91da_134b_1527;

    internal MusicCloudDynamics Motion { get; } = new();
    internal ReadOnlySpan<Strike> Strikes => CollectionsMarshal.AsSpan(_strikes);
    internal ReadOnlySpan<Mote> Motes => CollectionsMarshal.AsSpan(_motes);
    internal MusicCloudBurst? Burst { get; private set; }

    internal void Reset()
    {
        Motion.Reset();
        ResetTransient();
    }

    private void ResetTransient()
    {
        _strikes.Clear();
        _motes.Clear();
        Burst = null;
        _lastTime = _burstStart = _tearStart = -1;
        _nextStrike = -1;
        _lastPointer = null;
        _moteRemainder = 0;
    }

    internal void Advance(double time, double age, Vector2 rest, Vector2 resistedTip, Vector2? pointer,
        ReadOnlySpan<MusicCloudProjection.Dot> dots, double burstDuration = MusicSuggestionPull.BurstSeconds)
    {
        if (!double.IsFinite(time)) return;
        if (time < _lastTime || (_lastTime >= 0 && time - _lastTime > 1)) ResetTransient();
        var bursting = age >= 0 && age < burstDuration;
        if (pointer.HasValue || !bursting) _lastPointer = pointer;
        var previousTime = _lastTime < 0 ? time : _lastTime;
        var elapsed = Math.Min(0.05, time - previousTime);
        _lastTime = time;
        if (elapsed <= 0) return;

        if (_motes.Count != 0) ExpireMotes(time);
        for (var index = _strikes.Count - 1; index >= 0; index--)
            if (time - _strikes[index].Birth >= (_strikes[index].ToGrab ? 0.36 : 0.745)) _strikes.RemoveAt(index);
        foreach (ref readonly var strike in Strikes)
        {
            if (strike.ToGrab) continue;
            var arrival = strike.Birth + 0.045;
            if (previousTime < arrival && time >= arrival) Motion.LandStrike(strike.Target, arrival, strike.Intensity);
            if (strike.Echo < 0) continue;
            var echo = strike.Birth + strike.Echo;
            if (previousTime < echo && time >= echo) Motion.LightStrikeSource(strike.Target);
            if (previousTime < echo + 0.045 && time >= echo + 0.045)
                Motion.LandStrike(strike.EchoTarget, echo + 0.045, strike.Intensity);
        }

        var tension = Motion.Tension;
        if (!bursting) Burst = null;
        var pace = Math.Pow(tension, 0.6);
        var deadline = _nextStrike < 0 ? previousTime + 1.8 : _nextStrike;
        if (Motion.Grabbed >= 0 && tension > 0.05)
            deadline = Math.Min(deadline, time + 0.06 + 0.9 * (1 - pace));
        if (!bursting && time >= deadline)
        {
            var idleInterval = 1.5 + 2.3 * Unit();
            var rapidInterval = 0.03 + 0.05 * Unit();
            deadline = time + idleInterval + (rapidInterval - idleInterval) * pace;
            var live = 0;
            foreach (ref readonly var strike in Strikes)
                if (time - strike.Birth < 0.36) live++;
            if (live < 1 + (int)(tension * 10)) AddStrike(time, tension, Motion.Grabbed, dots);
        }
        _nextStrike = deadline;

        if (bursting)
        {
            var start = time - age;
            if (Math.Abs(_tearStart - start) > 0.001)
            {
                _strikes.Clear();
                Burst = null;
                if (age < 0.56) EmitTear(rest, resistedTip, start);
                _tearStart = start;
            }
            if (age >= MusicSuggestionPull.CollapseSeconds)
            {
                if (Math.Abs(_burstStart - start) > 0.001)
                {
                    // The drawing session consumes the burst synchronously. Keep
                    // its bounded storage for the next pull while the widget is live.
                    if (_burstBuffer is null || !_burstBuffer.TryRestart(_lastPointer, dots, this))
                        _burstBuffer = new(_lastPointer, dots, this);
                    Burst = _burstBuffer;
                    _burstStart = start;
                }
                Burst?.Step(age - MusicSuggestionPull.CollapseSeconds, dots, _lastPointer);
            }
        }

        var emission = !bursting ? tension : age < MusicSuggestionPull.CollapseSeconds
            ? 1 + age / MusicSuggestionPull.CollapseSeconds : 0;
        if (emission <= 0.01)
        {
            _moteRemainder = 0;
            return;
        }

        var rate = 16 * Math.Min(1, 5 * emission) + 420 * Math.Pow(Math.Min(1, emission), 2.2) + 900 * Math.Max(0, emission - 1);
        _moteRemainder += elapsed * rate;
        var births = Math.Min(900 - _motes.Count, (int)_moteRemainder);
        _moteRemainder %= 1;
        for (var i = 0; i < births; i++)
        {
            var point = dots[(int)(Unit() * dots.Length)].Point;
            var angle = Math.Atan2(point.Y, point.X) + (Unit() - 0.5) * 2.4;
            var speed = (30 + 190 * Math.Pow(Unit(), 1.5)) * (0.7 + 0.9 * Math.Min(1, emission));
            var birth = time - Unit() * elapsed;
            _motes.Add(new(birth, point, Direction(angle) * (float)speed, 0.22 + 0.45 * Unit(),
                0.4 + 0.75 * Unit(), Unit() < 0.34 ? 0.55 : 1));
        }
    }

    private void ExpireMotes(double time)
    {
        // Lifetimes overlap. Keep the draw order and move each survivor at most once.
        var motes = CollectionsMarshal.AsSpan(_motes);
        var write = 0;
        while (write < motes.Length && time - motes[write].Birth < motes[write].Life) write++;
        if (write == motes.Length) return;
        for (var read = write + 1; read < motes.Length; read++)
        {
            ref readonly var mote = ref motes[read];
            if (time - mote.Birth < mote.Life) motes[write++] = mote;
        }
        _motes.RemoveRange(write, motes.Length - write);
    }

    private void AddStrike(double time, double level, int grabbed, ReadOnlySpan<MusicCloudProjection.Dot> dots)
    {
        var hubs = MusicCloudProjection.Hubs;
        var source = hubs[(int)(Unit() * hubs.Length)];
        var seed = (int)(Unit() * 1_000_000);
        Motion.LightStrikeSource(source);
        if (grabbed >= 0 && source != grabbed && level > 0.2 && Unit() < 0.3 + 0.4 * level)
        {
            _strikes.Add(new(time, source, grabbed, grabbed, -1, 1, seed, true));
            return;
        }
        var target = Neighbor(source, dots);
        var pendingEchoes = 0;
        foreach (ref readonly var strike in Strikes)
            if (strike.Echo >= 0 && strike.Birth + strike.Echo > time) pendingEchoes++;
        var echo = pendingEchoes < 3 && Unit() < 0.62 ? 0.095 + 0.17 * Unit() : -1;
        _strikes.Add(new(time, source, target, Neighbor(target, dots), echo, 0.75 + 0.5 * Unit(), seed, false));
    }

    private int Neighbor(int node, ReadOnlySpan<MusicCloudProjection.Dot> dots)
    {
        Span<int> nearest = stackalloc int[4];
        Span<float> distances = stackalloc float[4];
        distances.Fill(float.PositiveInfinity);
        foreach (var hub in MusicCloudProjection.Hubs)
        {
            if (hub == node) continue;
            var distance = Vector2.DistanceSquared(dots[node].Point, dots[hub].Point);
            for (var index = 0; index < nearest.Length; index++)
            {
                if (distance >= distances[index]) continue;
                for (var next = nearest.Length - 1; next > index; next--)
                {
                    nearest[next] = nearest[next - 1];
                    distances[next] = distances[next - 1];
                }
                nearest[index] = hub;
                distances[index] = distance;
                break;
            }
        }
        return nearest[(int)(Unit() * nearest.Length)];
    }

    private void EmitTear(Vector2 rest, Vector2 tip, double time)
    {
        if (Vector2.DistanceSquared(rest, tip) <= 1) return;
        var angle = Math.Atan2(tip.Y - rest.Y, tip.X - rest.X);
        var count = Math.Min(36, 900 - _motes.Count);
        for (var i = 0; i < count; i++)
        {
            var point = Vector2.Lerp(rest, tip, (float)Unit());
            var heading = angle + (Unit() < 0.5 ? Math.PI : 0) + (Unit() - 0.5) * 1.5;
            var speed = 40 + 250 * Math.Pow(Unit(), 1.5);
            _motes.Add(new(time, point, Direction(heading) * (float)speed,
                0.2 + 0.36 * Unit(), 0.4 + 0.75 * Unit(), Unit() < 0.34 ? 0.55 : 1));
        }
    }

    internal double Unit()
    {
        unchecked
        {
            _randomState += 0x9e37_79b9_7f4a_7c15;
            var mixed = _randomState;
            mixed = (mixed ^ (mixed >> 30)) * 0xbf58_476d_1ce4_e5b9;
            mixed = (mixed ^ (mixed >> 27)) * 0x94d0_49bb_1331_11eb;
            return ((mixed ^ (mixed >> 31)) >> 11) / 9_007_199_254_740_992d;
        }
    }

    internal static Vector2 Direction(double angle)
    {
        var (sine, cosine) = Math.SinCos(angle);
        return new((float)cosine, (float)sine);
    }
}
