using System;
using System.Buffers.Binary;

namespace Mizon.Windows.Services;

// Buds3 serial protocol field layout corroborated by GalaxyBudsClient.
internal static class SamsungBudsProtocol
{
    internal const byte Status = 97;
    internal const byte Diagnostics = 38;
    internal const byte NoiseMode = 120;
    internal const byte NoiseModeUpdate = 119;
    internal const byte Acknowledgment = 66;
    internal const byte Start = 0xFD;
    internal const byte End = 0xDD;

    internal static byte[] Request(byte command, byte? value = null)
    {
        var bodyLength = value.HasValue ? 4 : 3;
        var frame = new byte[bodyLength + 4];
        frame[0] = Start;
        frame[1] = (byte)bodyLength;
        frame[3] = command;
        if (value is byte parameter) frame[4] = parameter;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1 + bodyLength), Crc(frame.AsSpan(3, bodyLength - 2)));
        frame[^1] = End;
        return frame;
    }

    internal static bool IsValidBody(ReadOnlySpan<byte> body) =>
        body.Length >= 4 && body[^1] == End && Crc(body[..^3]) == BinaryPrimitives.ReadUInt16LittleEndian(body[^3..]);

    internal static PlaybackAccessorySnapshot? ReadStatus(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 13) return null;
        var left = new EarbudStatus(Percent(payload[2]), Placement(payload[6] >> 4));
        var right = new EarbudStatus(Percent(payload[3]), Placement(payload[6] & 15));
        // A zero case value is also used when the case is not reporting.
        return new(left, right, payload[7] is > 0 and <= 100 ? payload[7] : null, ReadNoiseMode(payload[12]));
    }

    internal static PlaybackAccessorySnapshot WithDiagnostics(PlaybackAccessorySnapshot snapshot, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 69) return snapshot;
        return snapshot with
        {
            Left = snapshot.Left with { Temperature = Temperature(payload[55..]), Voltage = Voltage(payload[61..]) },
            Right = snapshot.Right with { Temperature = Temperature(payload[57..]), Voltage = Voltage(payload[67..]) }
        };
    }

    internal static bool? ReadNoiseMode(byte mode) => mode <= 3 ? mode == 1 : null;

    private static double? Temperature(ReadOnlySpan<byte> data)
    {
        var tenthsCelsius = BinaryPrimitives.ReadInt16LittleEndian(data);
        return tenthsCelsius is >= -300 and <= 1000 and not 0 ? tenthsCelsius / 10d : null;
    }

    private static double? Voltage(ReadOnlySpan<byte> data)
    {
        var hundredthsVolt = BinaryPrimitives.ReadInt16LittleEndian(data);
        return hundredthsVolt is >= 200 and <= 500 ? hundredthsVolt / 100d : null;
    }

    private static byte? Percent(byte value) => value <= 100 ? value : null;
    private static EarbudPlacement? Placement(int value) => value <= 4 ? (EarbudPlacement)value : null;

    private static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var value in data)
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 0x8000) == 0 ? crc << 1 : (crc << 1) ^ 0x1021);
        }
        return crc;
    }
}
