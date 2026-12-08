using System;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Playback;

// All positions count stereo sample pairs. The graph's synchronous callback
// is both the sole producer and the sole consumer.
internal sealed class SpatialStereoBuffer(int capacity, uint sampleRate = 48_000)
{
    private readonly float[] _samples = new float[2 * capacity];
    private int _readAt;
    // A mirrored pair of 64-frame histories holds the 0.6 ms maximum
    // interaural delay plus the symmetric interpolation kernel at 48 kHz.
    private const int HistoryLength = 64;
    private const int Taps = 32;
    private const int Center = Taps / 2 - 1;
    private const int Phases = 512;
    private const float EarAttenuation = .68f;
    // 1.3 dB per 10 ms at 48 kHz, expressed as a relative change in amplitude
    // per output sample. Only a large unrendered pose change reaches this limit.
    private readonly float _maxRelativeGainStep = .000312f * 48_000 / sampleRate;
    private readonly float _maximumDelayFrames = .0006f * sampleRate;
    private readonly int _highReflection = (int)MathF.Round(3f * sampleRate / 48_000) * 2;
    private readonly int _lowReflection = (int)MathF.Round(8f * sampleRate / 48_000) * 2;
    private readonly int _rearReflection = (int)MathF.Round(11f * sampleRate / 48_000) * 2;
    private static readonly float[] DelayKernel;
    private readonly float[] _leftHistory = new float[HistoryLength * 2];
    private readonly float[] _rightHistory = new float[HistoryLength * 2];
    private readonly float[] _pinnaHistory = new float[16 * 2];
    private int _write;
    private Vector4 _cues;

    static SpatialStereoBuffer()
    {
        // Prepare the band-limited delay on the creating thread, before the
        // first quantum. Linear interpolation audibly rolls off high frequencies
        // as a head turn traverses fractional sample positions.
        DelayKernel = new float[Phases * Taps];
        for (var phase = 1; phase < Phases; phase++)
        {
            var sum = 0d;
            var kernel = DelayKernel.AsSpan(phase * Taps, Taps);
            for (var tap = 0; tap < Taps; tap++)
            {
                var x = tap - Center - (double)phase / Phases;
                var angle = 2 * Math.PI * tap / (Taps - 1);
                var window = .42 - .5 * Math.Cos(angle) + .08 * Math.Cos(2 * angle);
                var value = window * Math.Sin(Math.PI * x) / (Math.PI * x);
                kernel[tap] = (float)value;
                sum += value;
            }
            for (var tap = 0; tap < Taps; tap++) kernel[tap] /= (float)sum;
        }
    }

    internal int Count { get; private set; }

    internal int Append(ReadOnlySpan<float> samples)
    {
        var frames = samples.Length / 2;
        var drop = Math.Max(0, Count + frames - capacity);
        if (drop != 0)
        {
            var discardQueued = Math.Min(Count, drop);
            Advance(discardQueued);
            var discardInput = drop - discardQueued;
            samples = samples[(discardInput * 2)..];
            frames -= discardInput;
        }

        var writeAt = (_readAt + Count) % capacity;
        var firstPart = 2 * Math.Min(frames, capacity - writeAt);
        samples[..firstPart].CopyTo(_samples.AsSpan(2 * writeAt));
        samples[firstPart..(2 * frames)].CopyTo(_samples);
        Count += frames;
        return drop;
    }

    internal void CopyTo(Span<float> program)
    {
        var firstPart = Math.Min(program.Length, 2 * (capacity - _readAt));
        _samples.AsSpan(2 * _readAt, firstPart).CopyTo(program);
        _samples.AsSpan(0, program.Length - firstPart).CopyTo(program[firstPart..]);
    }

    internal void Advance(int count)
    {
        _readAt = (_readAt + count) % capacity;
        Count -= count;
    }

    // X is the lateral displacement of the stage, Y/Z are the elevations of
    // its original +/-30 degree speakers, W is the rear hemisphere weight.
    internal static Vector4 GetEarCues(Quaternion listener)
    {
        var worldToHead = Quaternion.Conjugate(listener);
        var forward = Vector3.Transform(Vector3.UnitZ, worldToHead);
        var side = Vector3.Transform(Vector3.UnitX, worldToHead);
        return new(Math.Clamp(-forward.X, -1, 1),
            .8660254f * forward.Y - .5f * side.Y, .8660254f * forward.Y + .5f * side.Y,
            Math.Max(0, -forward.Z));
    }

    internal void ApplyEarCues(Span<float> program, Vector4 target)
    {
        if (program.IsEmpty) return;
        var frames = program.Length / 2;
        var step = (target - _cues) / frames;
        var pan = _cues.X;
        for (var frame = 0; frame < frames; frame++)
        {
            var cues = _cues + step * (frame + 1);
            // Write backwards so each delayed read is a contiguous dot product.
            _write = (_write - 1) & (HistoryLength - 1);
            var position = _write + HistoryLength;
            _leftHistory[position] = _leftHistory[_write] = program[2 * frame];
            _rightHistory[position] = _rightHistory[_write] = program[2 * frame + 1];
            var left = _leftHistory[_write + Center];
            var right = _rightHistory[_write + Center];
            // The control thread can publish several turns between two audio
            // callbacks. Bound what each ear actually hears in sample time;
            // both arrival-time and level cues use the same audible position.
            var maxPanStep = (1 - EarAttenuation * MathF.Abs(pan)) * (_maxRelativeGainStep / EarAttenuation);
            pan += Math.Clamp(cues.X - pan, -maxPanStep, maxPanStep);
            var lateral = MathF.Abs(pan);
            var gain = 1 - EarAttenuation * lateral;
            if (pan > 0) right = ReadDelayed(_rightHistory, lateral) * gain;
            else if (pan < 0) left = ReadDelayed(_leftHistory, lateral) * gain;

            var at = (_write & 15) * 2;
            _pinnaHistory[at] = left;
            _pinnaHistory[at + 1] = right;
            program[2 * frame] = ApplyPinna(left, at, cues.Y, cues.W);
            program[2 * frame + 1] = ApplyPinna(right, at + 1, cues.Z, cues.W);
        }
        _cues = target;
        _cues.X = pan;
    }

    private float ReadDelayed(float[] history, float lateral)
    {
        var delay = (int)MathF.Round(_maximumDelayFrames * Phases * lateral);
        var whole = delay / Phases;
        var phase = delay % Phases;
        if (phase == 0) return history[_write + whole + Center];
        var first = _write + whole;
        var kernel = phase * Taps;
        if (Vector.IsHardwareAccelerated && Taps % Vector<float>.Count == 0)
        {
            var products = Vector<float>.Zero;
            for (var tap = 0; tap < Taps; tap += Vector<float>.Count)
                products += new Vector<float>(history, first + tap) * new Vector<float>(DelayKernel, kernel + tap);
            return Vector.Sum(products);
        }
        var sum = 0f;
        for (var tap = 0; tap < Taps; tap++)
            sum += history[first + tap] * DelayKernel[kernel + tap];
        return sum;
    }

    // Subtle, short outer-ear reflection cues distinguish elevation, roll and
    // front/back even with the same lateral position. Never mix the music's
    // two channels together. These weights are zero at the reference pose.
    private float ApplyPinna(float value, int at, float elevation, float rear)
    {
        var heightReflection = _pinnaHistory[(at + (elevation >= 0 ? _highReflection : _lowReflection)) & 31];
        var rearReflection = _pinnaHistory[(at + _rearReflection) & 31];
        return value + .08f * MathF.Abs(elevation) * (heightReflection - value)
                     + .05f * rear * (rearReflection - value);
    }

    internal void Clear()
    {
        _readAt = Count = _write = 0;
        _cues = default;
        Array.Clear(_leftHistory);
        Array.Clear(_rightHistory);
        Array.Clear(_pinnaHistory);
    }
}
