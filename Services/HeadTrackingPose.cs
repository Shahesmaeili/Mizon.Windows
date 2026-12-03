using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Services;

public sealed class HeadTrackingPose
{
    internal HeadTrackingPose() { }
    private readonly Lock _gate = new();
    private Quaternion _reference;
    private Quaternion _orientation;
    private Quaternion _latestRaw;
    private Vector3 _angularVelocity;
    private long _sampleAt;
    private bool _hasReference;

    internal TaskCompletionSource FirstSample { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Update(Quaternion sensor)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (!_hasReference)
            {
                _reference = Quaternion.Inverse(sensor);
                _orientation = Quaternion.Identity;
                _hasReference = true;
            }
            // Samsung's earth frame is Z-up. AudioGraph has +Z forward and +Y up.
            var relative = Quaternion.Normalize(sensor * _reference);
            var listener = new Quaternion(-relative.Y, -relative.Z, relative.X, relative.W);
            var elapsed = _sampleAt == 0 ? 0 : Stopwatch.GetElapsedTime(_sampleAt, now).TotalSeconds;
            if (elapsed is <= 0 or > .2)
            {
                _orientation = listener;
                _angularVelocity = Vector3.Zero;
            }
            else
            {
                var delta = Quaternion.Normalize(listener * Quaternion.Conjugate(_latestRaw));
                if (delta.W < 0) delta = Quaternion.Negate(delta);
                var axis = new Vector3(delta.X, delta.Y, delta.Z);
                var length = axis.Length();
                var interval = Math.Max(elapsed, .001);
                var speed = length > 0.0001f ? Math.Min(2 * MathF.Atan2(length, delta.W) / (float)interval, 12) : 0;
                var instantVelocity = speed > 0 ? axis * (speed / length) : Vector3.Zero;
                _angularVelocity = Vector3.Lerp(_angularVelocity, instantVelocity, (float)(1 - Math.Exp(-interval / .028)));
                var smoothing = speed > 0.4f ? .012 : .038;
                var weight = (float)(1 - Math.Exp(-interval / smoothing));
                _orientation = Quaternion.Normalize(Quaternion.Slerp(_orientation, listener, weight));
            }
            _latestRaw = listener;
            _sampleAt = now;
        }
        FirstSample.TrySetResult();
    }

    internal void Pause()
    {
        lock (_gate) _sampleAt = 0;
    }

    internal bool TryGetOrientation(out Quaternion orientation, double predictionSeconds = 0)
    {
        lock (_gate)
        {
            orientation = _orientation;
            if (_sampleAt == 0) return false;
            var age = Stopwatch.GetElapsedTime(_sampleAt).TotalSeconds;
            if (age > .12) return age <= 1.5;
            var speed = _angularVelocity.Length();
            if (predictionSeconds > 0 && speed > .12f)
            {
                var advance = (float)Math.Min(predictionSeconds + age, .065);
                var angle = Math.Min(speed * advance, MathF.PI / 30);
                orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(_angularVelocity / speed, angle) * orientation);
            }
            return true;
        }
    }
}
