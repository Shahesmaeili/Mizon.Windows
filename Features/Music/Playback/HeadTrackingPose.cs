using System;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Playback;

public sealed class HeadTrackingPose
{
    private const double MaxHoldGapSeconds = .25;
    private const double LivePacketHorizon = 1.5;
    internal HeadTrackingPose(bool calibrateHeadingBias = false) =>
        _calibration = calibrateHeadingBias ? new() : null;

    private readonly Lock _gate = new();
    private StationaryHeadingCalibration? _calibration;
    private double _biasRadiansPerSecond;
    private double _accumulatedBias;
    private readonly HeldDirectionCenter _center = new();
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
        bool first;
        lock (_gate)
        {
            if (_tracking && timestamp < _sampleAt) return;
            first = !_hasReference;
            if (!_hasReference)
            {
                _inverseReference = Quaternion.Inverse(sensor);
                _hasReference = true;
            }

            // Samsung's fused game rotation vector is in earth axes (Z up).
            // A physical right turn is negative Z, hence positive listener Y
            // in the +Z-forward, +X-right playback coordinate system.
            var relative = Quaternion.Normalize(sensor * _inverseReference);
            var sampleInterval = _tracking ? Stopwatch.GetElapsedTime(_sampleAt, timestamp).TotalSeconds : 0;
            if (_biasRadiansPerSecond != 0)
                _accumulatedBias = Math.IEEERemainder(_accumulatedBias + sampleInterval * _biasRadiansPerSecond, Math.Tau);
            // A stable window can arrive after playback has already started.
            // Apply the observed drift rate prospectively, without jumping to
            // the calibration pose or reinterpreting a completed turn.
            long? stableSince = null;
            if (_calibration is { } calibration && calibration.Observe(sensor, timestamp, out _biasRadiansPerSecond, out stableSince))
                _calibration = null;
            if (_accumulatedBias != 0)
                relative = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -(float)_accumulatedBias) * relative;
            var listener = new Quaternion(-relative.Y, -relative.Z, relative.X, relative.W);
            _center.Update(listener, timestamp, sampleInterval, stableSince);
            if (!_tracking || sampleInterval > .1)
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
        }
        if (first) FirstSample.TrySetResult();
        SampleChanged?.Invoke();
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
            _center.ResetHold();
            if (_calibration is not null) _calibration = new();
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
            if (!_tracking) return false;
            var age = Math.Max(0, Stopwatch.GetElapsedTime(_sampleAt, timestamp).TotalSeconds);
            if (age > LivePacketHorizon) return false;
            var speed = _predictionVelocity.Length();
            if (age < .045 && predictionSeconds > 0 && speed > 0)
            {
                // Taper extrapolation as reports grow old. A stationary or
                // delayed headset stays at its last measured angle.
                var confidence = (float)Math.Min(1, (.045 - age) / .025);
                var horizon = (float)Math.Min(predictionSeconds + age, .045);
                var angle = Math.Min(speed * horizon, MathF.PI / 30) * confidence;
                orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(_predictionVelocity / speed, angle) * orientation);
            }
            orientation = _center.ReadInverse(timestamp, _sampleAt) * orientation;
            return true;
        }
    }

    // Radio reports establish the hold. Once verified, the playback clock
    // can interpolate its reference between those reports.
    private sealed class HeldDirectionCenter
    {
        private const double HoldSeconds = 7;
        private const double TransitionSeconds = 1.5;
        private const double MaximumInterpolationSeconds = .55;
        // A person holding a direction still breathes, nods and shifts their head.
        // Use the uncompromised raw pose for sound; only the hold detector averages it.
        private static readonly float MaxPostureOffset = MathF.Pow(MathF.Sin(7 * MathF.PI / 360), 2);
        private static readonly float MaxSettledOffset = MathF.Pow(MathF.Sin(1.65f * MathF.PI / 360), 2);
        private static readonly float MaxStepOffset = MathF.Pow(MathF.Sin(3.5f * MathF.PI / 360), 2);
        private static readonly float TurnDisplacement = MathF.Pow(MathF.Sin(30 * MathF.PI / 360), 2);
        private static readonly float TurnSettlingCone = MathF.Pow(MathF.Sin(18 * MathF.PI / 360), 2);
        private Quaternion _anchor, _average, _recent, _previousPose, _from, _target;
        private MotionTrend _earlyMotion, _lateMotion;
        private bool _bigTurn;
        private double _trustedGap = MaxHoldGapSeconds;
        private long? _heldSince;
        private bool _shifting;
        private long _glideStartedAt;
        private long _advancedAt;
        private Quaternion _inverse = Quaternion.Identity;

        internal void ResetHold()
        {
            _heldSince = null;
            _shifting = false;
            _trustedGap = MaxHoldGapSeconds;
        }

        internal Quaternion ReadInverse(long presentationTime, long lastSample)
        {
            var trustedUntil = lastSample + (long)(_trustedGap * Stopwatch.Frequency);
            var renderTime = Math.Min(presentationTime, trustedUntil);
            if (!_shifting && _heldSince is long since && renderTime - since >= HoldSeconds * Stopwatch.Frequency &&
                HasSettled())
                StartGlide(since);
            if (_shifting)
                Advance(renderTime);
            return _inverse;
        }

        internal void Update(Quaternion pose, long timestamp, double interval, long? stableSince)
        {
            // The first bias estimate can explain motion which reset the
            // anchor during this very hold. Credit only the continuous samples
            // that actually match that rate, without moving the audible center.
            if (stableSince is long verified && !_shifting)
            {
                _heldSince = verified;
                _anchor = _average = _recent = pose;
                _earlyMotion = _lateMotion = default;
            }
            // A Bluetooth batch can conceal a second of motion. A similar
            // fresh endpoint corroborates a hold; a stale or changed pose cannot.
            var since = _heldSince.GetValueOrDefault(timestamp);
            var held = Stopwatch.GetElapsedTime(since, timestamp).TotalSeconds;
            // A distinct, fast step starts its own countdown even if the old
            // direction was just about to qualify. A latched center can also
            // reacquire a smaller new direction after its glide is complete.
            var step = ForwardOffsetSquared(_previousPose, pose);
            var settlingIntoTurn = _bigTurn && held >= .45;
            var changed = interval <= .1 && step > MaxStepOffset && (!settlingIntoTurn || held >= HoldSeconds / 2);
            var gap = interval > LivePacketHorizon || (interval > MaximumInterpolationSeconds && step > MaxStepOffset);
            _previousPose = pose;
            var leftCenter = _shifting && _inverse == _target && ForwardOffsetSquared(Quaternion.Conjugate(_target), pose) > MaxSettledOffset;
            if (_heldSince is null || gap || changed || leftCenter ||
                ForwardOffsetSquared(_anchor, pose) > (settlingIntoTurn ? TurnSettlingCone : MaxPostureOffset))
            {
                BeginHold(timestamp, pose);
                _trustedGap = MaxHoldGapSeconds;
                return;
            }

            // Only already corroborated spacing extends how far the presentation
            // clock can advance unaided. A sudden outage still freezes the reference.
            var unobservedTicks = (long)(Math.Max(0, interval - _trustedGap) * Stopwatch.Frequency);
            _trustedGap = Math.Clamp(Math.Max(_trustedGap - .03 * interval, interval + .025),
                MaxHoldGapSeconds, MaximumInterpolationSeconds);
            if (!_shifting)
            {
                if (interval > 0)
                {
                    var direction = Vector3.Transform(Vector3.UnitZ, pose);
                    var observed = Math.Min(interval, MaxHoldGapSeconds);
                    if (held <= 2.8) _earlyMotion.Observe(held, direction, observed);
                    if (held >= 4) _lateMotion.Observe(held, direction, observed);
                    if (held <= 1.4)
                        _anchor = Quaternion.Lerp(_anchor, pose, (float)Math.Min(1, interval / held));
                    _recent = Quaternion.Lerp(_recent, pose, (float)(interval / (.9 + interval)));
                    _average = held <= .5 ? pose : Quaternion.Lerp(_average, pose, (float)Math.Min(1, interval / (held - .5)));
                }
                if (held < HoldSeconds) return;
                // Compare early and late posture averages so a deliberate slow
                // turn doesn't appear stationary merely because each step is small.
                if (!HasSettled())
                {
                    BeginHold(timestamp, pose);
                    return;
                }
                StartGlide(since);
            }
            if (unobservedTicks > 0)
            {
                // Presentation only interpolated through the trusted part of a gap.
                // Continue from there on the first new packet without catching up in one frame.
                _glideStartedAt += Math.Min(unobservedTicks, Math.Max(0, timestamp - _glideStartedAt));
            }
            Advance(timestamp);
        }

        private void BeginHold(long timestamp, Quaternion pose)
        {
            _heldSince = timestamp;
            _anchor = _average = _recent = pose;
            _bigTurn = ForwardOffsetSquared(Quaternion.Conjugate(_inverse), pose) > TurnDisplacement;
            _earlyMotion = _lateMotion = default;
            _shifting = false;
        }

        private bool HasSettled()
        {
            if (ForwardOffsetSquared(_anchor, _recent) <= MaxSettledOffset) return true;
            if (_earlyMotion.Weight < 1.5 || _lateMotion.Weight < 1.5) return false;
            var direction = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, _recent) - Vector3.Transform(Vector3.UnitZ, _anchor));
            const float degrees = 180 / MathF.PI;
            var early = Vector3.Dot(_earlyMotion.Slope, direction) * degrees;
            var late = Vector3.Dot(_lateMotion.Slope, direction) * degrees;
            // After a large turn the neck can gently relax for several seconds.
            // Distinguish settling from a sustained pan by estimating its two
            // velocities independently, weighted by time rather than packet count.
            return early > .58f && Math.Abs(late) < .9f && early - late > .22f && late < .8f * early;
        }

        private struct MotionTrend
        {
            internal double Weight;
            private double _time, _variance;
            private Vector3 _mean, _covariance;
            internal readonly Vector3 Slope => _variance > 0 ? _covariance / (float)_variance : Vector3.Zero;

            internal void Observe(double time, Vector3 direction, double weight)
            {
                var elapsed = time - _time;
                Weight += weight;
                var fraction = weight / Weight;
                _time += fraction * elapsed;
                _mean += (float)fraction * (direction - _mean);
                _covariance += (float)(weight * elapsed) * (direction - _mean);
                _variance += weight * elapsed * (time - _time);
            }
        }

        private static float ForwardOffsetSquared(Quaternion from, Quaternion to)
        {
            // For a relative unit quaternion this is sin²(θ/2) between its two
            // forward vectors. Roll about the direction of gaze leaves it unchanged.
            var delta = Quaternion.Conjugate(from) * to;
            return delta.X * delta.X + delta.Y * delta.Y;
        }

        private void StartGlide(long since)
        {
            _from = _inverse;
            _target = Quaternion.Conjugate(ForwardOffsetSquared(_anchor, _recent) <= MaxSettledOffset ? _average : _recent);
            _glideStartedAt = since + (long)(HoldSeconds * Stopwatch.Frequency);
            _advancedAt = _glideStartedAt;
            _shifting = true;
        }

        private void Advance(long timestamp)
        {
            if (timestamp <= _advancedAt || _inverse == _target) return;
            _advancedAt = timestamp;
            var elapsed = Stopwatch.GetElapsedTime(_glideStartedAt, timestamp).TotalSeconds;
            if (elapsed >= TransitionSeconds)
            {
                _inverse = _target;
                return;
            }
            var t = (float)(elapsed / TransitionSeconds);
            _inverse = Quaternion.Slerp(_from, _target, t * t * (3 - 2 * t));
        }
    }

    // Estimate a single bias from consistent low-motion measurements without
    // blocking the listener. Continually adapting would erase slow head turns.
    private sealed class StationaryHeadingCalibration
    {
        private const double RadiansPerDegree = Math.PI / 180;
        private readonly (double Time, Quaternion Sensor)[] _observations = new (double, Quaternion)[80];
        private static readonly float MinStableDot = MathF.Cos(.35f * MathF.PI / 360);
        private long? _start;
        private double _lastExcursion;
        private double _lastObservation = -1;
        private double _lastFit = -1;
        private int _count;
        private int _next;
        private double? _previousFit;

        internal bool Observe(Quaternion sensor, long timestamp, out double rate, out long? stableSince)
        {
            rate = 0;
            stableSince = null;
            _start ??= timestamp;
            var time = Stopwatch.GetElapsedTime(_start.Value, timestamp).TotalSeconds;
            // The regression samples at a lower rate than the radio. An
            // excursion and return between two fit samples still breaks a hold.
            if (_count > 0)
            {
                var previous = _observations[(_next + _observations.Length - 1) % _observations.Length].Sensor;
                if (MathF.Abs(Quaternion.Dot(sensor, previous)) < MinStableDot) _lastExcursion = time;
            }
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
                    if (rate != 0)
                    {
                        var start = FindContinuousHoldStart(time, sensor, rate);
                        stableSince = timestamp - (long)((time - start) * Stopwatch.Frequency);
                    }
                    return true;
                }
                _previousFit = fit;
            }
            return false;
        }

        private double FindContinuousHoldStart(double time, Quaternion sensor, double rate)
        {
            var start = time;
            for (var i = 1; i <= _count; i++)
            {
                var (arrival, observed) = _observations[(_next + _observations.Length - i) % _observations.Length];
                // Reuse only the short interval needed to establish the fit.
                // Even a long history at a low report rate cannot jump a blend.
                if (time - arrival > 3 || arrival < _lastExcursion || start - arrival > MaxHoldGapSeconds) break;
                var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)((arrival - time) * rate)) * sensor;
                if (MathF.Abs(Quaternion.Dot(expected, observed)) < MinStableDot) break;
                start = arrival;
            }
            return start;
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
