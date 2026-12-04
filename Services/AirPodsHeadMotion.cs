using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Mizon.Windows.Services;

internal sealed class AirPodsHeadMotion
{
    // Measured DEVMOTION6 sensor frame of the AirPods Pro 2 A2698.
    private static readonly Quaternion Frame = Quaternion.Normalize(new(-.556423f, .723507f, -.322324f, -.251074f));
    private Quaternion? _neutral;

    internal static ReadOnlyMemory<byte> Start { get; } = new byte[]
        { 4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, 0x10, 0, 8, 0x93, 1, 0x42, 0x0b, 8, 0x10, 0x10, 2, 0x1a, 5, 1, 0x20, 0x4e, 0, 0 };
    internal static ReadOnlyMemory<byte> Stop { get; } = new byte[]
        { 4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, 0x10, 0, 8, 0x95, 1, 0x42, 0x0b, 8, 0x10, 0x10, 2, 0x1a, 5, 1, 0, 0, 0, 0 };

    internal bool TryRead(ReadOnlySpan<byte> packet, out Quaternion orientation)
    {
        orientation = default;
        if (packet.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(packet) != 0x00040004 ||
            BinaryPrimitives.ReadUInt16LittleEndian(packet[4..]) != 0x17 ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet[6..]) != 0x00100000)
            return false;
        var length = BinaryPrimitives.ReadUInt16LittleEndian(packet[10..]);
        if (length > packet.Length - 12) return false;
        var body = packet.Slice(12, length);
        var offset = 0;
        while (ReadField(body, ref offset, out var field, out _, out var entryRange))
        {
            if (field is not (3 or 7)) continue;
            var entry = body[entryRange];
            ulong service = 0;
            Range sampleRange = default;
            var inner = 0;
            while (ReadField(entry, ref inner, out var number, out var value, out var dataRange))
            {
                if (number == 1) service = value;
                if (number == 3) sampleRange = dataRange;
            }
            var sample = entry[sampleRange];
            if (field == 7 && service != 16 || sample.Length < 58 || sample[0] != 1 || sample[9] != 3) continue;

            var x = BinaryPrimitives.ReadInt16LittleEndian(sample[20..]) / 32768f;
            var y = BinaryPrimitives.ReadInt16LittleEndian(sample[22..]) / 32768f;
            var z = BinaryPrimitives.ReadInt16LittleEndian(sample[24..]) / 32768f;
            var square = x * x + y * y + z * z;
            if (square is < .01f or > 1.01f) continue;
            var sensor = Quaternion.Normalize(new(x, y, z, MathF.Sqrt(Math.Max(0, 1 - square))));
            var corrected = Quaternion.Conjugate(Frame) * sensor * Frame;
            _neutral ??= Quaternion.Conjugate(corrected);
            var q = _neutral.Value * corrected;
            var yaw = -MathF.Atan2(2 * (q.X * q.Z + q.Y * q.W), 1 - 2 * (q.X * q.X + q.Y * q.Y));
            var pitchUp = MathF.Asin(Math.Clamp(2 * (q.X * q.W - q.Y * q.Z), -1, 1));
            var roll = -MathF.Atan2(2 * (q.X * q.Y + q.Z * q.W), 1 - 2 * (q.X * q.X + q.Z * q.Z));
            var listener = Quaternion.CreateFromYawPitchRoll(yaw, -pitchUp, roll);
            orientation = new(listener.Z, -listener.X, -listener.Y, listener.W);
            return true;
        }
        return false;
    }

    private static bool ReadField(ReadOnlySpan<byte> packet, ref int offset, out ulong field, out ulong number, out Range data)
    {
        field = number = 0;
        data = default;
        if (!ReadNumber(packet, ref offset, out var tag) || tag < 8) return false;
        field = tag >> 3;
        var kind = tag & 7;
        if (kind == 0) return ReadNumber(packet, ref offset, out number);
        var width = kind switch { 1 => 8UL, 5 => 4UL, _ => 0UL };
        if ((kind == 2 && !ReadNumber(packet, ref offset, out width)) ||
            kind is not (1 or 2 or 5) || width > (ulong)(packet.Length - offset))
            return false;
        data = offset..(offset + (int)width);
        offset += (int)width;
        return true;
    }

    private static bool ReadNumber(ReadOnlySpan<byte> packet, ref int offset, out ulong value)
    {
        value = 0;
        for (var shift = 0; shift < 64 && offset < packet.Length; shift += 7)
        {
            var item = packet[offset++];
            if (shift == 63 && item > 1) return false;
            value |= (ulong)(item & 127) << shift;
            if (item < 128) return true;
        }
        return false;
    }
}
