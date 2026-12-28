using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Mizon.Windows.Features.Music.Suggestions;

/// <summary>State of the Mac cloud between display frames, in cloud coordinates.</summary>
internal sealed class MusicCloudDynamics
{
    internal readonly record struct Impact(int Node, double Birth, double Strength);
    private readonly record struct Wave(Vector3 Origin, double Front, double Remaining, double Strength);

    private readonly Vector3[] _offsets = new Vector3[MusicCloudProjection.Count];
    private readonly Vector3[] _velocities = new Vector3[MusicCloudProjection.Count];
    private readonly float[] _charge = new float[MusicCloudProjection.Count];
    private readonly List<Impact> _impacts = new(64);
    private double _lastTime = -1;
    private double _releasedAt = -1;
    private float _grabScale = 41.76f;
    private Vector2 _anchor;
    private bool _moving;
    private ulong _randomState = 0xba70_34af_4a38_201d;

    internal ReadOnlySpan<Vector3> Offsets => _offsets;
    internal ReadOnlySpan<float> Charge => _charge;
    internal ReadOnlySpan<Impact> Impacts => CollectionsMarshal.AsSpan(_impacts);
    internal int Grabbed { get; private set; } = -1;
    internal double Tension { get; private set; }
    internal double Energy { get; private set; }
    internal double Phase { get; private set; }
    internal double OrbitWarp { get; private set; }

    internal void Reset()
    {
        _lastTime = _releasedAt = -1;
        Grabbed = -1;
        _moving = false;
        Tension = Energy = Phase = OrbitWarp = 0;
        _impacts.Clear();
        Array.Clear(_offsets);
        Array.Clear(_velocities);
        Array.Clear(_charge);
    }

    internal void BeginGrab(int node, Vector2 anchor, double time)
    {
        if (time - _lastTime > 1) Reset();
        if (_lastTime < 0) _lastTime = time;
        Grabbed = node;
        _anchor = anchor;
        _releasedAt = -1;
        var hub = MusicCloudProjection.NearestHub(node);
        AddImpact(hub, time, 0.42, 0.5);
    }

    internal bool IsReturning(double time) => _releasedAt >= 0 && time - _releasedAt is >= 0 and < 1;

    internal void EndGrab()
    {
        Grabbed = -1;
    }

    internal void Release(double time, MusicCloudSpring.Sample sample)
    {
        if (Grabbed < 0) return;
        _offsets[Grabbed] += new Vector3(sample.Offset.X, -sample.Offset.Y, 0) / _grabScale;
        _velocities[Grabbed] += new Vector3(sample.Velocity.X, -sample.Velocity.Y, 0) / _grabScale;
        if (_offsets[Grabbed].LengthSquared() + _velocities[Grabbed].LengthSquared() > 1e-10)
        {
            _moving = true;
            _releasedAt = time;
        }
        if (Tension > 0.1)
            AddImpact(MusicCloudProjection.NearestHub(Grabbed), time, 0.5 + 0.7 * Tension, Tension);
        EndGrab();
    }

    internal void LightStrikeSource(int node) => _charge[node] = Math.Max(_charge[node], 0.5f);

    internal void LandStrike(int node, double time, double strength) =>
        AddImpact(node, time, strength, Math.Min(1, Energy + 0.6 * strength));

    private void AddImpact(int node, double time, double strength, double kick)
    {
        if (_impacts.Count == 64) _impacts.RemoveAt(0);
        _impacts.Add(new(node, time, strength));
        _charge[node] = 1;
        Energy = Math.Max(Energy, kick);
    }

    internal bool Advance(double time, double goal, Vector2 drag, Span<Vector3> rests)
    {
        if (!double.IsFinite(time)) return false;
        if (_lastTime >= 0 && (time - _lastTime > 1 || _lastTime - time > 0.05)) Reset();
        var elapsed = _lastTime >= 0 ? Math.Min(0.05, time - _lastTime) : 0;
        if (elapsed < 0) return false;
        _lastTime = time;
        if (elapsed == 0) return false;

        OrbitWarp += 3.2 * Tension * Tension * elapsed;
        var damping = 9 - 4.5 * Tension;
        Tension += (goal - Tension) * (1 - Math.Exp(-(goal > Tension ? 12 : 3.2) * elapsed));
        Phase = (Phase + elapsed * Math.Tau * (5.5 + 8.5 * Tension)) % (20 * Math.PI);
        Energy = Math.Max(Energy, 0.85 * Tension) * Math.Exp(-3.6 * elapsed);
        var chargeDecay = (float)Math.Exp(-2.4 * elapsed);
        foreach (var hub in MusicCloudProjection.Hubs) _charge[hub] *= chargeDecay;
        for (var i = _impacts.Count - 1; i >= 0; i--)
            if (time - _impacts[i].Birth >= 0.7) _impacts.RemoveAt(i);

        if (!_moving && _impacts.Count == 0 && Grabbed < 0 && Tension <= 0.6) return false;
        var steps = (int)Math.Ceiling(elapsed / 0.008);
        var step = (float)(elapsed / steps);
        var jitter = (float)(22 * Math.Pow(Math.Max(0, (Tension - 0.6) / 0.4), 2) * elapsed);
        var pinned = Vector3.Zero;
        var pullOffset = Vector3.Zero;
        if (Grabbed >= 0)
        {
            MusicCloudProjection.RestPositions(rests, time, OrbitWarp);
            var heldRest = rests[Grabbed];
            _grabScale = (float)(MusicCloudProjection.ProjectionRadius(time, Energy)
                / Math.Max(0.35, 1 - 0.25 * (heldRest.Z + _offsets[Grabbed].Z)));
            pullOffset = new Vector3(drag.X, -drag.Y, 0) / _grabScale + _offsets[Grabbed];
            pinned = new(_anchor.X / _grabScale - heldRest.X, -_anchor.Y / _grabScale - heldRest.Y, 0);
        }

        // The wavefront and decay are common to all 90 nodes. The live impact
        // list is bounded to 64 and can be empty for the entire idle phase.
        Span<Wave> waves = stackalloc Wave[_impacts.Count];
        var active = 0;
        foreach (ref readonly var impact in Impacts)
        {
            var age = time - impact.Birth;
            if (age >= 0)
                waves[active++] = new(MusicCloudProjection.Home(impact.Node), 2.4 * age, 1 - age / 0.7, 30 * impact.Strength);
        }
        waves = waves[..active];
        _moving = false;
        for (var i = 0; i < _offsets.Length; i++)
        {
            var held = i == Grabbed;
            var destination = held ? pinned : Grabbed >= 0
                ? pullOffset * (float)(0.6 * Math.Exp(-Vector3.DistanceSquared(rests[i], rests[Grabbed]) / 0.3))
                : Vector3.Zero;
            var position = _offsets[i];
            var velocity = _velocities[i];
            var stiffness = held ? 280f : 90f;
            var dragCoefficient = held ? 15f : (float)damping;
            for (var substep = 0; substep < steps; substep++)
            {
                velocity += ((destination - position) * stiffness - velocity * dragCoefficient) * step;
                position += velocity * step;
            }

            if (jitter > 0 && !held) velocity += new Vector3(RandomSigned(), RandomSigned(), RandomSigned()) * jitter;
            foreach (ref readonly var wave in waves)
            {
                var direction = MusicCloudProjection.Home(i) - wave.Origin;
                var distance = direction.Length();
                if (distance <= 0.001f) continue;
                var front = (distance - wave.Front) / 0.16;
                if (Math.Abs(front) >= 2.5) continue;
                var acceleration = wave.Strength * Math.Exp(-front * front) * wave.Remaining * wave.Remaining;
                velocity += direction * (float)(acceleration * elapsed / distance);
            }

            if (velocity.LengthSquared() + position.LengthSquared() < 1e-10)
                position = velocity = Vector3.Zero;
            else
                _moving = true;
            _offsets[i] = position;
            _velocities[i] = velocity;
        }
        return Grabbed >= 0;
    }

    private float RandomSigned()
    {
        unchecked
        {
            _randomState += 0x9e37_79b9_7f4a_7c15;
            var bits = _randomState;
            bits = (bits ^ (bits >> 30)) * 0xbf58_476d_1ce4_e5b9;
            bits = (bits ^ (bits >> 27)) * 0x94d0_49bb_1331_11eb;
            return (float)(((bits ^ (bits >> 31)) >> 40) / 8_388_608d - 1);
        }
    }
}

/// <summary>Align the original 60 Hz simulation budget to presentation opportunities.</summary>
internal struct MusicCloudFrameCadence
{
    private const double Interval = 1d / 60;
    private double _next;

    internal bool TrySchedule(double now)
    {
        // Keep the phase across tiny dispatch variations. After a stall take
        // one live sample, never a burst of catch-up updates.
        if (now + 0.002 < _next)
        {
            if (_next - now <= Interval + 0.002) return false;
            // A new compositor can restart its presentation clock.
            _next = 0;
        }
        _next = now + 0.002 >= _next + Interval ? now + Interval : _next + Interval;
        return true;
    }
}

/// <summary>Confirms a pull only when a display frame observes a held crossing.</summary>
internal struct MusicCloudTearGate
{
    private double _lastPointerTime;
    private double _lastSampleTime;
    private double _crossedAt;
    internal bool IsTracking { get; private set; }

    internal void Begin(double time)
    {
        IsTracking = true;
        _lastPointerTime = time;
        _lastSampleTime = _crossedAt = double.NegativeInfinity;
    }

    internal void Update(double strength, double time)
    {
        if (!IsTracking || time < _lastPointerTime) return;
        _lastPointerTime = time;
        if (strength < 1) _crossedAt = double.NegativeInfinity;
        else if (double.IsNegativeInfinity(_crossedAt)) _crossedAt = time;
    }

    internal bool TrySample(double time)
    {
        if (!IsTracking || !double.IsFinite(time) || time <= _lastSampleTime) return false;
        _lastSampleTime = time;
        if (double.IsNegativeInfinity(_crossedAt) || time < _crossedAt) return false;
        End();
        return true;
    }

    internal void End() => IsTracking = false;
}
