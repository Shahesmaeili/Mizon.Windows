using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Mizon.Windows.Integrations.Audio.GalaxyBuds;

// Buds3 serial protocol field layout corroborated by GalaxyBudsClient.
internal static class SamsungBudsProtocol
{
    internal const byte LiveStatus = 96;
    internal const byte Status = 97;
    internal const byte Diagnostics = 38;
    internal const byte NoiseMode = 120;
    internal const byte NoiseModeUpdate = 119;
    internal const byte LiveNoiseReduction = 152;
    internal const byte LiveNoiseReductionUpdate = 155;
    internal const byte Acknowledgment = 66;
    internal const byte SpatialMode = 124;
    internal const byte SpatialData = 194;
    internal const byte SpatialControl = 195;
    internal const byte SpatialAttach = 0;
    internal const byte SpatialDetach = 1;
    internal const byte SpatialKeepAlive = 4;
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

    internal static bool SupportsHeadTracking(GalaxyBudsModel? model) =>
        model is GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro;

    internal static bool TryReadHeadRotation(ReadOnlySpan<byte> payload, out Quaternion orientation)
    {
        orientation = Quaternion.Identity;
        if (payload.Length < 10 || payload[0] != 32) return false;
        const float scale = 1 / 10_000f;
        // The Buds3 GRV frame is scalar-first (W, X, Y, Z). System.Numerics
        // expects scalar-last. Either ordering has the same norm, so a unit-
        // length check alone would silently accept the wrong rotation.
        var sample = new Quaternion(BinaryPrimitives.ReadInt16LittleEndian(payload[3..]) * scale,
            BinaryPrimitives.ReadInt16LittleEndian(payload[5..]) * scale,
            BinaryPrimitives.ReadInt16LittleEndian(payload[7..]) * scale,
            BinaryPrimitives.ReadInt16LittleEndian(payload[1..]) * scale);
        if (sample.LengthSquared() is < 0.75f or > 1.25f) return false;
        orientation = Quaternion.Normalize(sample);
        return true;
    }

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
        byte? caseCharge = payload[7] is > 0 and <= 100 ? payload[7] : null;
        var flagsOffset = model switch
        {
            GalaxyBudsModel.Buds2 when payload[0] >= 10 => 36,
            GalaxyBudsModel.Buds2Pro when payload[0] >= 11 => 43,
            GalaxyBudsModel.BudsFe or GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro => 43,
            GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro => 42,
            // Buds Core/3 FE extended-tail layouts are unverified upstream.
            // Their basic status still carries the model-supported charging field.
            _ => -1
        };
        return new(left, right, caseCharge, noise, Model: model, Finish: finish,
            NoiseControlsWithOneEarbud: ReadSingleEarNoisePreference(model, payload),
            CaseIsCharging: ReadCasePower(payload, flagsOffset, caseCharge))
        { ExtendedStatusRevision = payload[0] };
    }

    private static bool? ReadSingleEarNoisePreference(GalaxyBudsModel? model, ReadOnlySpan<byte> payload)
    {
        int offset = model switch
        {
            GalaxyBudsModel.BudsPro when payload[0] >= 8 => 32,
            GalaxyBudsModel.Buds2 when payload[0] >= 3 => 28,
            GalaxyBudsModel.Buds2Pro or GalaxyBudsModel.BudsFe or GalaxyBudsModel.BudsCore or
                GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro or GalaxyBudsModel.Buds3Fe or
                GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro => 28,
            _ => -1
        };
        if (offset < 0 || offset >= payload.Length) return null;
        return payload[offset] switch { 0 => false, 1 => true, _ => null };
    }

    internal static bool CanEnableNoiseCancellation(GalaxyBudsModel? model, EarbudPlacement? left,
        EarbudPlacement? right, bool? noiseControlsWithOneEarbud)
    {
        if (model is null) return true;
        bool leftWorn = left == EarbudPlacement.Wearing, rightWorn = right == EarbudPlacement.Wearing;
        if (leftWorn && rightWorn) return true;
        // These models report bilateral wear. Wait for a positive sensor
        // reading before claiming activation, including after reconnect.
        if (model is GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro)
            return (leftWorn || rightWorn) && noiseControlsWithOneEarbud != false;

        // Older firmware can omit placement or the accessibility preference.
        // Reject a known unmet requirement and defer ambiguous cases to the device.
        if (noiseControlsWithOneEarbud == false)
            return (leftWorn || left is null) && (rightWorn || right is null);
        return leftWorn || rightWorn || left is null || right is null;
    }

    internal static bool AllowsNoiseCommand(PlaybackAccessorySnapshot status, bool enabled) =>
        !enabled || CanEnableNoiseCancellation(status.Model, status.Left.Placement, status.Right.Placement,
            status.NoiseControlsWithOneEarbud);

    internal static PlaybackAccessorySnapshot? ApplyStatus(byte command, ReadOnlySpan<byte> payload,
        PlaybackAccessorySnapshot? previous, GalaxyBudsModel? hint, bool legacy)
    {
        var update = command switch
        {
            Status => ReadStatus(payload, previous?.Model ?? hint, legacy),
            LiveStatus => ReadLiveStatus(payload, previous?.Model ?? hint, legacy, previous?.ExtendedStatusRevision),
            _ => null
        };
        if (previous is not { } last || update is not { } current) return update;

        return current with
        {
            Left = current.Left with { Temperature = last.Left.Temperature, Voltage = last.Left.Voltage },
            Right = current.Right with { Temperature = last.Right.Temperature, Voltage = last.Right.Voltage },
            CaseCharge = current.CaseCharge ?? last.CaseCharge,
            CaseChargeIsLastKnown = current.CaseCharge is null && last.CaseCharge.HasValue,
            NoiseCancellation = current.NoiseCancellation ?? last.NoiseCancellation,
            // Only a full status includes the setting. Do not retain an old
            // value across an unrecognized or truncated full status packet.
            NoiseControlsWithOneEarbud = command == LiveStatus ? last.NoiseControlsWithOneEarbud : current.NoiseControlsWithOneEarbud,
            Model = current.Model ?? last.Model,
            Finish = current.Finish ?? last.Finish
        };
    }

    private static PlaybackAccessorySnapshot? ReadLiveStatus(ReadOnlySpan<byte> payload, GalaxyBudsModel? model, bool legacy,
        byte? extendedRevision)
    {
        if (payload.Length < (legacy ? 6 : 7)) return null;
        var placement = payload[5];
        var left = legacy ? ((placement & 16) != 0 ? EarbudPlacement.Wearing : EarbudPlacement.Idle) : Placement(placement >> 4);
        var right = legacy ? ((placement & 1) != 0 ? EarbudPlacement.Wearing : EarbudPlacement.Idle) : Placement(placement & 15);
        if (payload.Length >= 8 && model is GalaxyBudsModel.Buds2 or GalaxyBudsModel.Buds2Pro or
            GalaxyBudsModel.BudsFe or GalaxyBudsModel.BudsCore or GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro or
            GalaxyBudsModel.Buds3Fe or GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro)
        {
            if ((payload[7] & 16) != 0) left = EarbudPlacement.Charging;
            if ((payload[7] & 4) != 0) right = EarbudPlacement.Charging;
        }
        byte? caseCharge = !legacy && payload[6] is > 0 and <= 100 ? payload[6] : null;
        var supportsCharging = model switch
        {
            GalaxyBudsModel.Buds2 => extendedRevision >= 10,
            GalaxyBudsModel.Buds2Pro => payload[0] >= 1 && (extendedRevision is null or >= 11),
            GalaxyBudsModel.BudsFe or GalaxyBudsModel.BudsCore or GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro or
                GalaxyBudsModel.Buds3Fe or GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro => true,
            _ => false
        };
        return new(new(Percent(payload[1]), left), new(Percent(payload[2]), right),
            caseCharge, null, Model: model, CaseIsCharging: ReadCasePower(payload, supportsCharging && !legacy ? 7 : -1, caseCharge))
        { ExtendedStatusRevision = extendedRevision };
    }

    private static bool? ReadCasePower(ReadOnlySpan<byte> payload, int offset, byte? caseCharge)
    {
        // Missing case telemetry cannot establish that the case stopped charging.
        // On a reporting case, bit 0 represents the case itself. Bits 4 and 2
        // refer to the earbuds and are independent of case power.
        if (caseCharge is null || offset < 0 || offset >= payload.Length) return null;
        var flags = payload[offset];
        return (flags & ~0x15) == 0 ? (flags & 1) != 0 : null;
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
        // Diagnostics contain no case power measurement. Only basic/extended
        // status packets can renew the display cache.
        snapshot = snapshot with { CaseIsCharging = null };
        if (snapshot.Model is not { } model) return snapshot;
        if (model == GalaxyBudsModel.Buds)
        {
            if (payload.Length < 89) return snapshot;
            return snapshot with
            {
                Left = snapshot.Left with { Temperature = LegacyValue(payload[33..], -30, 100) ?? snapshot.Left.Temperature,
                    Voltage = LegacyValue(payload[57..], 2, 5) ?? snapshot.Left.Voltage },
                Right = snapshot.Right with { Temperature = LegacyValue(payload[41..], -30, 100) ?? snapshot.Right.Temperature,
                    Voltage = LegacyValue(payload[81..], 2, 5) ?? snapshot.Right.Voltage }
            };
        }

        var versionBytes = model >= GalaxyBudsModel.Buds3 ? 20 : 3;
        if (payload.Length < versionBytes + 49) return snapshot;
        return snapshot with
        {
            Left = snapshot.Left with { Temperature = Temperature(payload[(versionBytes + 35)..]) ?? snapshot.Left.Temperature,
                Voltage = Voltage(payload[(versionBytes + 41)..]) ?? snapshot.Left.Voltage },
            Right = snapshot.Right with { Temperature = Temperature(payload[(versionBytes + 37)..]) ?? snapshot.Right.Temperature,
                Voltage = Voltage(payload[(versionBytes + 47)..]) ?? snapshot.Right.Voltage }
        };
    }

    private static double? LegacyValue(ReadOnlySpan<byte> data, double min, double max)
    {
        var value = BinaryPrimitives.ReadDoubleLittleEndian(data);
        return value != 0 && value >= min && value <= max ? value : null;
    }

    internal static bool? ReadNoiseMode(byte mode) => mode <= 3 ? mode == 1 : null;

    internal static PlaybackAccessorySnapshot? ApplyNoiseConfirmation(byte command, ReadOnlySpan<byte> payload,
        PlaybackAccessorySnapshot status)
    {
        bool live = status.Model == GalaxyBudsModel.BudsLive;
        var request = live ? LiveNoiseReduction : NoiseMode;
        var update = live ? LiveNoiseReductionUpdate : NoiseModeUpdate;
        byte? mode = command == update && !payload.IsEmpty ? payload[0] :
            command == Acknowledgment && payload.Length >= 2 && payload[0] == request ? payload[1] : null;
        if (mode is not byte value || (live && value > 1) || ReadNoiseMode(value) is not bool active) return null;
        status = status with { NoiseCancellation = active, CaseIsCharging = null };
        // NOISE_CONTROLS_UPDATE can carry a newer wear bitmask alongside the
        // mode. An ACK contains only the setting and cannot supersede placement.
        if (command != NoiseModeUpdate || payload.Length < 2 || (payload[1] & ~0x11) != 0) return status;
        return status with
        {
            Left = UpdateWear(status.Left, (payload[1] & 0x10) != 0),
            Right = UpdateWear(status.Right, (payload[1] & 1) != 0)
        };

        static EarbudStatus UpdateWear(EarbudStatus bud, bool worn) => worn
            ? bud with { Placement = EarbudPlacement.Wearing }
            : bud.Placement is null or EarbudPlacement.Wearing ? bud with { Placement = EarbudPlacement.Idle } : bud;
    }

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
