using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// Assigned to one authenticated Classic L2CAP session. Each receive returns
// exactly one AAP message. The transport owns its framing and device identity.
internal interface IAirPodsAapPackets : IAsyncDisposable
{
    ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token);
    ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token);
}

internal static class AirPodsAapCommands
{
    internal static readonly byte[][] Handshake =
    [
        [0, 0, 0, 0, 1, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        [4, 0, 0, 0, 1, 0, 0],
        [0, 0, 4, 0, 1, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        [4, 0, 4, 0, 1, 0, 0],
        [0, 0, 4, 0, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0]
    ];
    internal static readonly byte[] Capabilities = [4, 0, 4, 0, 0x4d, 0, 0xff, 0, 0, 0, 0, 0, 0, 0];
    internal static readonly byte[] Notifications = [4, 0, 4, 0, 0x0f, 0, 0xff, 0xff, 0xff, 0xff];
    internal static readonly byte[] EnableEarDetection = [4, 0, 4, 0, 9, 0, 0x0a, 1, 0, 0, 0];
    internal static readonly byte[] AllowOffMode = [4, 0, 4, 0, 9, 0, 0x34, 1, 0, 0, 0];
    internal static readonly byte[] OffMode = [4, 0, 4, 0, 9, 0, 0x0d, 1, 0, 0, 0];
    internal static readonly byte[] StartTracking =
        [4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, 0x0f, 0, 8, 0x73, 0x42, 0x0b, 8, 0x10, 0x10, 2, 0x1a, 5, 1, 0x40, 0x9c, 0, 0];
    internal static readonly byte[] StopTracking =
        [4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, 0x0f, 0, 8, 0x75, 0x42, 0x0b, 8, 0x10, 0x10, 2, 0x1a, 5, 1, 0, 0, 0, 0];

    private static readonly byte[][] ServiceCommands =
    [.. Handshake, Capabilities, Notifications, StartTracking, StopTracking,
        OffMode, [4, 0, 4, 0, 9, 0, 0x0d, 2, 0, 0, 0],
        [4, 0, 4, 0, 9, 0, 0x0d, 3, 0, 0, 0], [4, 0, 4, 0, 9, 0, 0x0d, 4, 0, 0, 0]];

    internal static ReadOnlyMemory<byte> Decode(byte command) => command < ServiceCommands.Length
        ? ServiceCommands[command] : ReadOnlyMemory<byte>.Empty;

    internal static bool TryEncode(ReadOnlySpan<byte> payload, out byte command)
    {
        for (command = 0; command < ServiceCommands.Length; command++)
            if (payload.SequenceEqual(ServiceCommands[command])) return true;
        return false;
    }
}
