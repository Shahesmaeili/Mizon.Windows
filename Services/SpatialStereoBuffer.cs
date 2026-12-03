using System;

namespace Mizon.Windows.Services;

// All positions count stereo sample pairs. The graph's synchronous callback
// is both the sole producer and the sole consumer.
internal sealed class SpatialStereoBuffer(int capacity)
{
    private readonly float[] _samples = new float[2 * capacity];
    private int _readAt;
    // At 48 kHz, the maximum contralateral delay (0.6 ms) fits 32 frames.
    private readonly float[] _earHistory = new float[32 * 2];
    private int _earWrite;
    private float _pan;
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

    internal void CopyTo(Span<float> program, Span<float> left, Span<float> right)
    {
        var firstPart = 2 * Math.Min(left.Length, capacity - _readAt);
        _samples.AsSpan(2 * _readAt, firstPart).CopyTo(program);
        _samples.AsSpan(0, program.Length - firstPart).CopyTo(program[firstPart..]);
        for (var index = 0; index < left.Length; index++)
        {
            left[index] = program[2 * index];
            right[index] = program[2 * index + 1];
        }
    }

    internal void Advance(int count)
    {
        _readAt = (_readAt + count) % capacity;
        Count -= count;
    }

    internal void ApplyEarCues(Span<float> program, float targetPan)
    {
        if (program.IsEmpty) return;
        var frames = program.Length / 2;
        var step = (targetPan - _pan) / frames;
        for (int i = 0; i < frames; i++)
        {
            _earHistory[2 * _earWrite] = program[2 * i];
            _earHistory[2 * _earWrite + 1] = program[2 * i + 1];
            var pan = _pan + step * (i + 1);
            var turn = MathF.Abs(pan);
            if (turn > 0)
            {
                var far = pan > 0 ? 1 : 0;
                var delay = 28.8f * turn;
                var whole = (int)delay;
                var at = (_earWrite - whole) & 31;
                var a = _earHistory[2 * at + far];
                var b = _earHistory[2 * ((at - 1) & 31) + far];
                // Interpolate the small arrival-time difference within the far
                // ear only; there is no duplicate signal at a different phase.
                program[2 * i + far] = (a + (delay - whole) * (b - a)) * (1 - .8f * turn);
            }
            _earWrite = (_earWrite + 1) & 31;
        }
        _pan = targetPan;
    }

    internal void Clear()
    {
        _readAt = Count = _earWrite = 0;
        _pan = 0;
        Array.Clear(_earHistory);
    }
}
