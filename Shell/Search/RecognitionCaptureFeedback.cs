namespace Mizon.Windows.Shell.Search;

internal enum RecognitionCaptureMode { HandsFree, Holding, Locked, Finishing }

internal sealed class RecognitionLevelMeter
{
    private float _level;
    private int _recording;

    internal float Level => Volatile.Read(ref _level);
    internal bool IsRecording => Volatile.Read(ref _recording) != 0;

    internal void Start() => Volatile.Write(ref _recording, 1);

    internal void Stop()
    {
        Volatile.Write(ref _recording, 0);
        Volatile.Write(ref _level, 0);
    }

    internal void Observe(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
            return;
        var energy = 0f;
        foreach (var sample in samples)
        {
            if (float.IsFinite(sample))
                energy += sample * sample;
        }
        var decibels = 10 * MathF.Log10(MathF.Max(1e-8f, energy / samples.Length));
        Volatile.Write(ref _level, Math.Clamp((decibels + 51f) / 39f, 0f, 1f));
    }

    internal static float Smooth(float value, float target, float delta)
    {
        var timeConstant = target > value ? 0.055f : 0.23f;
        return value + (target - value) * (1f - MathF.Exp(-Math.Clamp(delta, 0f, 0.1f) / timeConstant));
    }
}

internal struct RecognitionPointerGesture
{
    private const float LockDistance = 60f;
    private uint? _pointer;
    private double _x;
    private double _y;

    internal bool IsLocked { get; private set; }

    internal bool TryBegin(uint pointer, double x, double y)
    {
        if (_pointer.HasValue)
            return false;
        _pointer = pointer;
        _x = x;
        _y = y;
        IsLocked = false;
        return true;
    }

    internal bool Owns(uint pointer) => _pointer == pointer;

    internal bool Move(uint pointer, double x, double y)
    {
        var down = y - _y;
        if (!Owns(pointer) || IsLocked || down < LockDistance || down < Math.Abs(x - _x))
            return false;
        IsLocked = true;
        return true;
    }

    internal bool End()
    {
        var locked = IsLocked;
        _pointer = null;
        IsLocked = false;
        return locked;
    }
}
