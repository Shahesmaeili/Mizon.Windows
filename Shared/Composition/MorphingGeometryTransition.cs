using System;
using System.Diagnostics;

namespace Mizon.Windows.Shared.Composition;

internal struct MorphingGeometryTransition
{
    private float _from;
    private float _target;
    private long _started;
    internal float Progress { get; private set; }

    internal void Retarget(bool secondary, long now)
    {
        _from = Progress;
        _target = secondary ? 1f : 0f;
        _started = now;
    }

    internal bool Advance(long now, TimeSpan duration)
    {
        var elapsed = Stopwatch.GetElapsedTime(_started, now);
        var t = (float)Math.Clamp(elapsed.TotalMilliseconds / Math.Max(1, duration.TotalMilliseconds), 0, 1);
        Progress = float.Lerp(_from, _target, t * t * (3f - 2f * t));
        return t >= 1;
    }

    internal void Complete() => Progress = _target;
}
