using System;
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
    private long _sampleAt;
    private bool _hasReference;

    internal TaskCompletionSource FirstSample { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Update(Quaternion sensor)
    {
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
            _orientation = Quaternion.Normalize(Quaternion.Slerp(_orientation, listener, 0.32f));
            _sampleAt = Environment.TickCount64;
        }
        FirstSample.TrySetResult();
    }

    internal void Pause()
    {
        lock (_gate) _sampleAt = 0;
    }

    internal bool TryGetOrientation(out Quaternion orientation)
    {
        lock (_gate)
        {
            orientation = _orientation;
            return _sampleAt != 0 && Environment.TickCount64 - _sampleAt <= 1_500;
        }
    }
}
