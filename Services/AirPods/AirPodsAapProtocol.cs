using System;
using System.Buffers.Binary;

namespace Mizon.Windows.Services.AirPods;

// Battery and listening-mode notifications follow the LibrePods AAP definitions.
internal static class AirPodsAapProtocol
{
    internal static byte[] SetMode(HeadsetListeningMode mode) =>
        mode is >= HeadsetListeningMode.Off and <= HeadsetListeningMode.Adaptive
            ? [4, 0, 4, 0, 9, 0, 0x0d, (byte)mode, 0, 0, 0]
            : throw new ArgumentOutOfRangeException(nameof(mode));

    internal static bool TryReadStatus(ReadOnlySpan<byte> packet, ref PlaybackAccessorySnapshot state, long now)
    {
        if (packet.Length < 7 || BinaryPrimitives.ReadUInt32LittleEndian(packet) != 0x00040004) return false;

        if (packet[4] == 9 && packet.Length >= 8 && packet[5] == 0 && packet[6] == 0x0d && packet[7] is >= 1 and <= 4)
        {
            var mode = (HeadsetListeningMode)packet[7];
            state = state with { ListeningMode = mode, NoiseCancellation = mode == HeadsetListeningMode.NoiseCancellation };
            return true;
        }

        if (packet[4] != 4 || packet[5] != 0 || packet[6] is < 1 or > 3 || packet.Length < 7 + 5 * packet[6])
            return false;

        var recognized = false;
        for (int index = 0; index < packet[6]; index++)
        {
            var component = packet.Slice(7 + index * 5, 5);
            byte percent = component[2], charging = component[3];
            if (component[1] != 1 || component[4] != 1) continue;
            if (charging == 4 && component[0] == 8 && state.CaseCharge.HasValue)
            {
                state = state with { CaseChargeIsLastKnown = true, CaseIsCharging = null };
                recognized = true;
                continue;
            }
            if (percent > 100 || charging > 2) continue;
            switch (component[0])
            {
                case 2:
                    state = state with { Right = WithBattery(state.Right, percent, charging) };
                    recognized = true;
                    break;
                case 4:
                    state = state with { Left = WithBattery(state.Left, percent, charging) };
                    recognized = true;
                    break;
                case 8:
                    state = state with
                    {
                        CaseCharge = percent, CaseIsCharging = charging == 1 ? true : charging == 2 ? false : null,
                        CaseObservedAt = now, CaseChargeIsLastKnown = false
                    };
                    recognized = true;
                    break;
            }
        }
        return recognized;
    }

    private static EarbudStatus WithBattery(EarbudStatus previous, byte percent, byte charging)
    {
        var placement = previous.Placement == EarbudPlacement.Charging ? null : previous.Placement;
        return new(percent, charging == 1 ? EarbudPlacement.Charging : placement);
    }
}
