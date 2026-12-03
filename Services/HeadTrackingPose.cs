using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Services;

public sealed class HeadTrackingPose
{
    internal HeadTrackingPose(bool calibrateHeadingBias = false) =>
        _calibration = calibrateHeadingBias ? new() : null;

    private readonly Lock _gate = new();
    private StationaryHeadingCalibration? _calibration;
    private double _biasRadiansPerSecond;
    private double _accumulatedBias;
    private Quaternion _inverseReference;
    private Quaternion _orientation;
    private Quaternion _velocityOrigin;
    private Vector3 _lastVelocity;
    private Vector3 _predictionVelocity;
    private long _velocityOriginAt;
    private long _sampleAt;
    private bool _hasReference;
    private bool _tracking;

    internal TaskCompletionSource FirstSample { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal event Action? SampleChanged;

    internal void Update(Quaternion sensor) => Update(sensor, Stopwatch.GetTimestamp());

    internal void Update(Quaternion sensor, long timestamp)
    {
        bool ready;
        lock (_gate)
        {
            if (_tracking && timestamp < _sampleAt) return;
            if (!_hasReference)
            {
                _inverseReference = Quaternion.Inverse(sensor);
                _hasReference = true;
            }

            // Samsung's fused game rotation vector is in earth axes (Z up).
            // A physical right turn is negative Z, hence positive listener Y
            // in the +Z-forward, +X-right playback coordinate system.
            var relative = Quaternion.Normalize(sensor * _inverseReference);
            var calibrationFinished = false;
            if (_calibration is { } calibration)
            {
                if (calibration.Observe(sensor, timestamp, out _biasRadiansPerSecond, out var settled))
                {
                    if (settled)
                    {
                        // The wearer may have moved into position after clicking.
                        // Use the end of the stable hold as the forward heading.
                        _inverseReference = Quaternion.Inverse(sensor);
                        relative = Quaternion.Identity;
                    }
                    _calibration = null;
                    calibrationFinished = true;
                }
            }
            else if (_tracking && _biasRadiansPerSecond != 0)
            {
                var elapsed = Stopwatch.GetElapsedTime(_sampleAt, timestamp).TotalSeconds;
                _accumulatedBias = Math.IEEERemainder(_accumulatedBias + elapsed * _biasRadiansPerSecond, Math.Tau);
            }
            if (_accumulatedBias != 0)
                relative = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -(float)_accumulatedBias) * relative;
            var listener = new Quaternion(-relative.Y, -relative.Z, relative.X, relative.W);
            if (!_tracking || calibrationFinished || Stopwatch.GetElapsedTime(_sampleAt, timestamp).TotalSeconds > .1)
            {
                _velocityOrigin = listener;
                _velocityOriginAt = timestamp;
                _lastVelocity = _predictionVelocity = Vector3.Zero;
            }
            else
            {
                // RFCOMM can deliver several orientations in one read. Wait for
                // a measurable interval before estimating motion from arrivals.
                var elapsed = Stopwatch.GetElapsedTime(_velocityOriginAt, timestamp).TotalSeconds;
                if (elapsed >= .008)
                {
                    var velocity = ReadAngularVelocity(_velocityOrigin, listener, (float)elapsed);
                    // A reversal, stop, or first isolated jump must not coast
                    // along the old heading. Only confirmed motion is predicted.
                    _predictionVelocity = Vector3.Dot(_lastVelocity, velocity) > 0 ? velocity : Vector3.Zero;
                    _lastVelocity = velocity;
                    _velocityOrigin = listener;
                    _velocityOriginAt = timestamp;
                }
                else if (_predictionVelocity != Vector3.Zero)
                {
                    var step = listener * Quaternion.Conjugate(_orientation);
                    var axis = new Vector3(step.X, step.Y, step.Z);
                    if (Vector3.Dot(_predictionVelocity, step.W < 0 ? -axis : axis) <= 0)
                        _predictionVelocity = Vector3.Zero;
                }
            }

            // The Buds already fuse gyro and gravity. Filtering this orientation
            // again used to delay even a fully measured head turn.
            _orientation = listener;
            _sampleAt = timestamp;
            _tracking = true;
            ready = _calibration is null;
        }
        if (ready)
        {
            FirstSample.TrySetResult();
            SampleChanged?.Invoke();
        }
    }

    private static Vector3 ReadAngularVelocity(Quaternion from, Quaternion to, float elapsed)
    {
        var delta = Quaternion.Normalize(to * Quaternion.Conjugate(from));
        if (delta.W < 0) delta = Quaternion.Negate(delta);
        var axis = new Vector3(delta.X, delta.Y, delta.Z);
        var length = axis.Length();
        if (length < .0001f) return Vector3.Zero;
        var speed = 2 * MathF.Atan2(length, delta.W) / elapsed;
        // Timestamp-less bursts and discontinuities still update the measured
        // pose. Neither is evidence for extrapolating extreme angular speed.
        return speed is > .12f and < 12f ? axis * (speed / length) : Vector3.Zero;
    }

    internal void Pause()
    {
        lock (_gate)
        {
            if (!_tracking) return;
            _tracking = false;
            if (_calibration is not null)
            {
                _calibration = new();
                _hasReference = false;
            }
        }
        SampleChanged?.Invoke();
    }

    internal bool TryGetOrientation(out Quaternion orientation, double predictionSeconds = 0) =>
        TryGetOrientation(Stopwatch.GetTimestamp(), out orientation, predictionSeconds);

    internal bool TryGetOrientation(long timestamp, out Quaternion orientation, double predictionSeconds = 0)
    {
        lock (_gate)
        {
            orientation = _orientation;
            if (!_tracking || _calibration is not null) return false;
            var age = Math.Max(0, Stopwatch.GetElapsedTime(_sampleAt, timestamp).TotalSeconds);
            if (age >= .045 || predictionSeconds <= 0) return age <= 1.5;
            var speed = _predictionVelocity.Length();
            if (speed > 0)
            {
                // Taper extrapolation as reports grow old. A stationary or
                // delayed headset stays at its last measured angle.
                var confidence = (float)Math.Min(1, (.045 - age) / .025);
                var horizon = (float)Math.Min(predictionSeconds + age, .045);
                var angle = Math.Min(speed * horizon, MathF.PI / 30) * confidence;
                orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(_predictionVelocity / speed, angle) * orientation);
            }
            return true;
        }
    }

    // This bounded startup window is explicitly signaled as a still, forward
    // calibration. A GRV has no absolute heading: learning from yaw velocity
    // while listening would erase a slow deliberate turn. Fit once and freeze.
    private sealed class StationaryHeadingCalibration
    {
        private const double RadiansPerDegree = Math.PI / 180;
        private readonly (double Time, Quaternion Sensor)[] _observations = new (double, Quaternion)[64];
        private long? _start;
        private double _lastObservation = -1;
        private double _lastFit = -1;
        private int _count;
        private int _next;
        private double? _previousFit;

        internal bool Observe(Quaternion sensor, long timestamp, out double rate, out bool settled)
        {
            rate = 0;
            settled = false;
            _start ??= timestamp;
            var time = Stopwatch.GetElapsedTime(_start.Value, timestamp).TotalSeconds;
            if (time - _lastObservation >= .035)
            {
                _lastObservation = time;
                _observations[_next] = (time, sensor);
                _next = (_next + 1) % _observations.Length;
                _count = Math.Min(_count + 1, _observations.Length);
            }
            if (time >= 2.05 && time - _lastFit >= .16)
            {
                _lastFit = time;
                var fit = FitStableWindow(time);
                if (fit.HasValue && _previousFit.HasValue && Math.Abs(fit.Value - _previousFit.Value) < .45 * RadiansPerDegree)
                {
                    rate = (fit.Value + _previousFit.Value) / 2;
                    settled = true;
                    return true;
                }
                _previousFit = fit;
            }
            // Tracking must still start if the wearer keeps moving. In that
            // case keep the original forward and apply no unmeasured correction.
            return time >= 4.5;
        }

        private double? FitStableWindow(double time)
        {
            double meanTime = 0, meanYaw = 0, timeVariance = 0, yawVariance = 0, covariance = 0;
            double firstTime = 0, previousTime = 0, coveredTime = 0;
            int n = 0;
            Quaternion inverse = default;
            for (var i = 0; i < _count; i++)
            {
                var (arrival, sensor) = _observations[(_next + _observations.Length - _count + i) % _observations.Length];
                if (arrival < time - 2.05) continue;
                if (n == 0)
                {
                    inverse = Quaternion.Inverse(sensor);
                    firstTime = arrival;
                }
                else
                {
                    // Allow an isolated RFCOMM gap within half the fit window.
                    // Long gaps cannot count as continuously observed stillness.
                    var gap = arrival - previousTime;
                    if (gap > 1) return null;
                    coveredTime += Math.Min(gap, .12);
                }
                previousTime = arrival;
                var relative = sensor * inverse;
                if (relative.X * relative.X + relative.Y * relative.Y > .00122) return null; // sin²(4° / 2)
                var yaw = 2 * Math.Atan2(relative.W < 0 ? -relative.Z : relative.Z, Math.Abs(relative.W));
                if (Math.Abs(yaw) > 10 * RadiansPerDegree) return null;
                n++;
                var dt = arrival - meanTime;
                var dy = yaw - meanYaw;
                meanTime += dt / n;
                meanYaw += dy / n;
                timeVariance += dt * (arrival - meanTime);
                yawVariance += dy * (yaw - meanYaw);
                covariance += dt * (yaw - meanYaw);
            }
            if (n < 16 || previousTime - firstTime < 1.8 || coveredTime < 1.1 || timeVariance <= 0) return null;
            var slope = covariance / timeVariance;
            var residualVariance = Math.Max(0, yawVariance - slope * covariance) / n;
            if (Math.Abs(slope) > 4 * RadiansPerDegree || Math.Sqrt(residualVariance) > .20 * RadiansPerDegree) return null;
            var uncertainty = Math.Sqrt(residualVariance * n / ((n - 2) * timeVariance));
            return Math.Abs(slope) >= Math.Max(3 * uncertainty, .12 * RadiansPerDegree) ? slope : 0;
        }
    }
}
