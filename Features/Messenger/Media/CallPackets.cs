using System.Buffers.Binary;

namespace Mizon.Windows.Features.Messenger.Media;

/// <summary>
/// Version 1. Every SignalR invocation carries one packet. The hub supplies
/// the authenticated call and peer IDs. Sequence numbers are per media stream.
/// </summary>
internal static class CallPackets
{
    internal const int Header = 8;
    internal const int Payload = 18_000 - Header;
    internal const int MaxFragments = 32;
    internal const int MaxVideo = MaxFragments * Payload;
    internal const int Samples = 480; // 20 ms at 24 kHz, mono
    internal const int StereoSamples = Samples * 4; // 48 kHz, float stereo
    internal const byte Audio = 1;
    internal const byte Video = 2;

    private static byte[] Packet(byte kind, uint sequence, int index, int count, int size)
    {
        var packet = new byte[Header + size];
        packet[0] = kind;
        packet[1] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(2), sequence);
        packet[6] = (byte)index;
        packet[7] = (byte)count;
        return packet;
    }

    internal static byte[] EncodeAudio(uint sequence, ReadOnlySpan<float> stereo)
    {
        var packet = Packet(Audio, sequence, 0, 1, Samples);
        for (int i = 0, j = Header; i < StereoSamples; i += 4, j++)
        {
            float sum = stereo[i] + stereo[i + 1] + stereo[i + 2] + stereo[i + 3];
            int sample = float.IsFinite(sum) ? (int)Math.Clamp(sum * 8192, -32768, 32767) : 0;
            packet[j] = MuLaw(sample);
        }
        return packet;
    }

    // NVC 2's G.711 companding, with wider-band sampling for the relay.
    internal static byte MuLaw(int sample)
    {
        int magnitude = Math.Min(32635, Math.Abs(sample)) + 132;
        int exponent = int.Log2(magnitude) - 7;
        return (byte)~((sample < 0 ? 128 : 0) | (exponent << 4) | ((magnitude >> (exponent + 3)) & 15));
    }

    internal static float Pcm(byte code)
    {
        int bits = ~code;
        int value = (((bits & 15) << 3) + 132) << ((bits >> 4) & 7);
        return ((bits & 128) != 0 ? 132 - value : value - 132) / 32768f;
    }

    internal static byte[] VideoFragment(uint sequence, ReadOnlySpan<byte> frame, int index)
    {
        int count = (frame.Length + Payload - 1) / Payload;
        int start = index * Payload;
        var slice = frame.Slice(start, Math.Min(Payload, frame.Length - start));
        var packet = Packet(Video, sequence, index, count, slice.Length);
        slice.CopyTo(packet.AsSpan(Header));
        return packet;
    }

    internal static bool IsKeyFrame(ReadOnlySpan<byte> frame)
    {
        for (int i = 2; i + 1 < frame.Length; i++)
        {
            if (frame[i] == 1 && frame[i - 1] == 0 && frame[i - 2] == 0 &&
                (frame[i + 1] & 31) == 5) return true;
        }
        return false;
    }
}

internal readonly record struct VideoFrame(uint Sequence, byte[] Data);

/// <summary>
/// The relay preserves order. Keep one in-progress frame and a short jitter
/// buffer. The receiver and WASAPI thread can enter concurrently.
/// </summary>
internal sealed class CallReceiver(bool video)
{
    private readonly Lock _gate = new();
    private readonly Queue<byte[]> _audio = new(5);
    private bool _playing;
    private float _previous;
    private uint _voiceSequence;
    private uint _pictureSequence;
    private byte[][]? _fragments;
    private int _received;

    internal VideoFrame? Accept(byte[] packet)
    {
        if (packet.Length is <= CallPackets.Header or > 18_000 || packet[1] != 1) return null;
        uint sequence = BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(2));
        int index = packet[6], count = packet[7];
        if (sequence == 0 || index >= count || count > CallPackets.MaxFragments) return null;

        lock (_gate)
        {
            if (packet[0] == CallPackets.Audio)
            {
                if (count != 1 || packet.Length != CallPackets.Header + CallPackets.Samples ||
                    sequence <= _voiceSequence) return null;
                _voiceSequence = sequence;
                if (_audio.Count == 5) _audio.Dequeue();
                _audio.Enqueue(packet);
                return null;
            }
            if (!video || packet[0] != CallPackets.Video || sequence < _pictureSequence ||
                (index + 1 != count && packet.Length != 18_000)) return null;

            if (sequence > _pictureSequence)
            {
                _pictureSequence = sequence;
                _fragments = new byte[count][];
                _received = 0;
            }
            if (_fragments is null || count != _fragments.Length || _fragments[index] is not null)
                return null;
            _fragments[index] = packet;
            if (++_received != count) return null;

            int length = (count - 1) * CallPackets.Payload + _fragments[^1].Length - CallPackets.Header;
            var frame = new byte[length];
            for (int i = 0; i < count; i++)
                _fragments[i].AsSpan(CallPackets.Header).CopyTo(frame.AsSpan(i * CallPackets.Payload));
            _fragments = null;
            return new VideoFrame(sequence, frame);
        }
    }

    internal void Play(Span<float> output)
    {
        byte[]? packet = null;
        lock (_gate)
        {
            _playing = _audio.Count >= (_playing ? 1 : 2);
            if (_playing) packet = _audio.Dequeue();
        }
        if (packet is null)
        {
            _previous = 0;
            output.Clear();
            return;
        }

        for (int i = CallPackets.Header, j = 0; i < packet.Length; i++, j += 4)
        {
            float sample = CallPackets.Pcm(packet[i]);
            output[j] = output[j + 1] = (_previous + sample) * .5f;
            output[j + 2] = output[j + 3] = _previous = sample;
        }
    }
}
