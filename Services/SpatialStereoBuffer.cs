using System;

namespace Mizon.Windows.Services;

// All positions count stereo sample pairs. The graph's synchronous callback
// is both the sole producer and the sole consumer.
internal sealed class SpatialStereoBuffer(int capacity)
{
    private readonly float[] _left = new float[capacity];
    private readonly float[] _right = new float[capacity];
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
        for (var index = 0; index < frames; index++)
        {
            _left[writeAt] = samples[index * 2];
            _right[writeAt] = samples[index * 2 + 1];
            if (++writeAt == capacity) writeAt = 0;
        }
        Count += frames;
        return drop;
    }

    internal void CopyTo(Span<float> left, Span<float> right)
    {
        var firstPart = Math.Min(left.Length, capacity - _readAt);
        _left.AsSpan(_readAt, firstPart).CopyTo(left);
        _right.AsSpan(_readAt, firstPart).CopyTo(right);
        _left.AsSpan(0, left.Length - firstPart).CopyTo(left[firstPart..]);
        _right.AsSpan(0, right.Length - firstPart).CopyTo(right[firstPart..]);
    }

    internal void Advance(int count)
    {
        _readAt = (_readAt + count) % capacity;
        Count -= count;
    }

    internal void Clear() => _readAt = Count = 0;
}
