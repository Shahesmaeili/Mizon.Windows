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
    internal const byte LiveNoiseReduction = 152;
    internal const byte LiveNoiseReductionUpdate = 155;
    internal const byte Acknowledgment = 66;
    internal const byte Start = 0xFD;
    internal const byte End = 0xDD;
    internal const byte LegacyStart = 0xFE;
    internal const byte LegacyEnd = 0xEE;

    internal static byte[] Request(byte command, byte? value = null, bool legacy = false)
    {
        var bodyLength = value.HasValue ? 4 : 3;
        var frame = new byte[bodyLength + 4];
        frame[0] = legacy ? LegacyStart : Start;
        frame[legacy ? 2 : 1] = (byte)bodyLength;
        frame[3] = command;
        if (value is byte parameter) frame[4] = parameter;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1 + bodyLength), Crc(frame.AsSpan(3, bodyLength - 2)));
        frame[^1] = legacy ? LegacyEnd : End;
        return frame;
    }

    internal static bool IsValidBody(ReadOnlySpan<byte> body, bool legacy = false) =>
        body.Length >= 4 && body[^1] == (legacy ? LegacyEnd : End) &&
        Crc(body[..^3]) == BinaryPrimitives.ReadUInt16LittleEndian(body[^3..]);

    internal static PlaybackAccessorySnapshot? ReadStatus(ReadOnlySpan<byte> payload, GalaxyBudsModel? hint = null, bool legacy = false)
    {
        if (legacy)
        {
            if (payload.Length < 7) return null;
            var legacyLeft = new EarbudStatus(Percent(payload[2]), (payload[6] & 16) != 0 ? EarbudPlacement.Wearing : EarbudPlacement.Idle);
            var legacyRight = new EarbudStatus(Percent(payload[3]), (payload[6] & 1) != 0 ? EarbudPlacement.Wearing : EarbudPlacement.Idle);
            return new(legacyLeft, legacyRight, null, null, Model: GalaxyBudsModel.Buds, Finish: GalaxyBudsModels.FindFinish(257));
        }

        if (payload.Length < 13) return null;
        var left = new EarbudStatus(Percent(payload[2]), Placement(payload[6] >> 4));
        var right = new EarbudStatus(Percent(payload[3]), Placement(payload[6] & 15));
        var finish = ReadFinish(payload, 14, budsPlus: false) ?? ReadFinish(payload, 15, budsPlus: true);
        var model = finish?.Model ?? hint;
        bool? noise = model switch
        {
            null or GalaxyBudsModel.Buds or GalaxyBudsModel.BudsPlus => null,
            GalaxyBudsModel.BudsLive when payload[12] <= 1 => payload[12] == 1,
            GalaxyBudsModel.BudsLive => null,
            _ => ReadNoiseMode(payload[12])
        };
        // A zero case value is also used when the case is not reporting.
        return new(left, right, payload[7] is > 0 and <= 100 ? payload[7] : null, noise, Model: model, Finish: finish);
    }

    private static GalaxyBudsFinish? ReadFinish(ReadOnlySpan<byte> payload, int offset, bool budsPlus)
    {
        if (payload.Length < offset + 4) return null;
        var left = ReadSide(payload[offset..], budsPlus);
        var right = ReadSide(payload[(offset + 2)..], budsPlus);
        if (payload[4] != 0) return right ?? left;
        return payload[5] switch { 0 => right, 1 => left, _ => null };

        static GalaxyBudsFinish? ReadSide(ReadOnlySpan<byte> field, bool budsPlus)
        {
            var finish = GalaxyBudsModels.FindFinish(BinaryPrimitives.ReadUInt16LittleEndian(field));
            return finish is { Model: not GalaxyBudsModel.Buds } value && (value.Model == GalaxyBudsModel.BudsPlus) == budsPlus
                ? value : null;
        }
    }

    internal static PlaybackAccessorySnapshot WithDiagnostics(PlaybackAccessorySnapshot snapshot, ReadOnlySpan<byte> payload)
    {
        if (snapshot.Model is not { } model) return snapshot;
        if (model == GalaxyBudsModel.Buds)
        {
            if (payload.Length < 89) return snapshot;
            return snapshot with
            {
                Left = snapshot.Left with { Temperature = LegacyValue(payload[33..], -30, 100), Voltage = LegacyValue(payload[57..], 2, 5) },
                Right = snapshot.Right with { Temperature = LegacyValue(payload[41..], -30, 100), Voltage = LegacyValue(payload[81..], 2, 5) }
            };
        }

        var versionBytes = model >= GalaxyBudsModel.Buds3 ? 20 : 3;
        if (payload.Length < versionBytes + 49) return snapshot;
        return snapshot with
        {
            Left = snapshot.Left with { Temperature = Temperature(payload[(versionBytes + 35)..]), Voltage = Voltage(payload[(versionBytes + 41)..]) },
            Right = snapshot.Right with { Temperature = Temperature(payload[(versionBytes + 37)..]), Voltage = Voltage(payload[(versionBytes + 47)..]) }
        };
    }

    private static double? LegacyValue(ReadOnlySpan<byte> data, double min, double max)
    {
        var value = BinaryPrimitives.ReadDoubleLittleEndian(data);
        return value != 0 && value >= min && value <= max ? value : null;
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
