using System;

namespace Mizon.Windows.Services;

// All positions count stereo sample pairs. The graph's synchronous callback
// is both the sole producer and the sole consumer.
internal sealed class SpatialStereoBuffer(int capacity)
{
    private readonly float[] _samples = new float[2 * capacity];
    private int _readAt;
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

    internal void Clear() => _readAt = Count = 0;
}
