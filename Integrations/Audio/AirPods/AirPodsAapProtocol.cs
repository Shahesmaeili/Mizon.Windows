using System;
using System.Buffers.Binary;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// One decoder per accessory session. AAP reports physical sides in battery
// packets and primary/secondary roles in wear packets.
internal sealed class AirPodsAapProtocol
{
    private bool? _primaryIsLeft;
    private bool _hasRoleNotification;
    private EarbudPlacement? _primaryPlacement;
    private EarbudPlacement? _secondaryPlacement;

    internal static byte[] SetMode(HeadsetListeningMode mode) =>
        mode is >= HeadsetListeningMode.Off and <= HeadsetListeningMode.Adaptive
            ? [4, 0, 4, 0, 9, 0, 0x0d, (byte)mode, 0, 0, 0]
            : throw new ArgumentOutOfRangeException(nameof(mode));

    internal bool TryReadStatus(ReadOnlySpan<byte> packet, ref PlaybackAccessorySnapshot state, long now)
    {
        if (packet.Length < 7 || BinaryPrimitives.ReadUInt32LittleEndian(packet) != 0x00040004 || packet[5] != 0)
            return false;

        switch (packet[4])
        {
            case 4 when packet[6] is >= 1 and <= 3 && packet.Length >= 7 + 5 * packet[6]:
                return ReadBattery(packet, ref state, now);
            case 6 when packet.Length >= 8 && packet[6] <= 4 && packet[7] <= 4:
                _primaryPlacement = ReadPlacement(packet[6], _primaryPlacement);
                _secondaryPlacement = ReadPlacement(packet[7], _secondaryPlacement);
                return ApplyPlacement(ref state);
            case 8 when packet[6] is 1 or 2:
                _hasRoleNotification = true;
                return UpdateRole(packet[6] == 1, ref state);
            case 9 when packet.Length >= 8 && packet[6] == 0x0d && packet[7] is >= 1 and <= 4:
                var mode = (HeadsetListeningMode)packet[7];
                state = state with { ListeningMode = mode, NoiseCancellation = mode == HeadsetListeningMode.NoiseCancellation };
                return true;
            default:
                return false;
        }
    }

    private bool ReadBattery(ReadOnlySpan<byte> packet, ref PlaybackAccessorySnapshot state, long now)
    {
        var recognized = false;
        bool? primaryIsLeft = null;
        int reportedSides = 0;
        for (int index = 0; index < packet[6]; index++)
        {
            var component = packet.Slice(7 + index * 5, 5);
            byte percent = component[2], power = component[3];
            if (component[1] != 1 || component[4] != 1 || power > 5 || power == 3 ||
                (percent > 100 && percent != byte.MaxValue && power != 4))
                continue;

            switch (component[0])
            {
                case 2:
                    reportedSides |= 1;
                    if (power != 4 && percent <= 100) primaryIsLeft ??= false;
                    state = state with { Right = WithBattery(state.Right, percent, power) };
                    recognized = true;
                    break;
                case 4:
                    reportedSides |= 2;
                    if (power != 4 && percent <= 100) primaryIsLeft ??= true;
                    state = state with { Left = WithBattery(state.Left, percent, power) };
                    recognized = true;
                    break;
                case 8:
                    state = power == 4 || percent == byte.MaxValue
                        ? state with { CaseChargeIsLastKnown = state.CaseCharge.HasValue, CaseIsCharging = null }
                        : state with { CaseCharge = percent, CaseIsCharging = IsCharging(power),
                            CaseObservedAt = now, CaseChargeIsLastKnown = false };
                    recognized = true;
                    break;
            }
        }
        // The first connected bud in a battery packet is only a fallback until
        // the headset sends its explicit 0x08 role, which can change mid-session.
        if (!_hasRoleNotification && (_primaryIsLeft is null || reportedSides == 3) && primaryIsLeft is bool primary)
            recognized |= UpdateRole(primary, ref state);
        return recognized;
    }

    private bool UpdateRole(bool left, ref PlaybackAccessorySnapshot state)
    {
        if (_primaryIsLeft == left) return false;
        _primaryIsLeft = left;
        return ApplyPlacement(ref state);
    }

    private bool ApplyPlacement(ref PlaybackAccessorySnapshot state)
    {
        if (_primaryIsLeft is not bool left || (_primaryPlacement is null && _secondaryPlacement is null))
            return false;
        var leftPlacement = left ? _primaryPlacement : _secondaryPlacement;
        var rightPlacement = left ? _secondaryPlacement : _primaryPlacement;
        state = state with
        {
            Left = state.Left with { Placement = leftPlacement ?? state.Left.Placement },
            Right = state.Right with { Placement = rightPlacement ?? state.Right.Placement }
        };
        return true;
    }

    private static EarbudPlacement? ReadPlacement(byte value, EarbudPlacement? previous) => value switch
    {
        0 => EarbudPlacement.Wearing,
        1 => EarbudPlacement.Idle,
        2 => EarbudPlacement.InCase,
        3 => EarbudPlacement.Disconnected,
        _ => previous // Transitional motion between the stable states.
    };

    private static EarbudStatus WithBattery(EarbudStatus previous, byte percent, byte power) => previous with
    {
        Charge = power == 4 || percent == byte.MaxValue ? null : percent,
        IsCharging = IsCharging(power),
        Placement = power == 4 ? EarbudPlacement.Disconnected
            : previous.Placement == EarbudPlacement.Disconnected && percent <= 100 ? null : previous.Placement
    };

    private static bool? IsCharging(byte power) => power switch { 1 or 5 => true, 2 => false, _ => null };
}
