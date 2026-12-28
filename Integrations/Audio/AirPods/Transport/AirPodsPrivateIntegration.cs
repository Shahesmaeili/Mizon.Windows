#if MIZON_PRIVATE_AIRPODS_RADIO
using System;
using System.Diagnostics;

namespace WPods.Service;

internal sealed partial class HciProxy
{
    private readonly ulong _selectedAddress;
    internal HciProxy(ulong selectedAddress) => _selectedAddress = selectedAddress;

    internal bool IsEncryptedHeadset(AapChannel channel)
    {
        lock (_gate)
            return channel.IsOpen && channel.Link.Encrypted && channel.Link.Address == _selectedAddress &&
                _links.TryGetValue(channel.Link.Handle, out var current) && ReferenceEquals(current, channel.Link);
    }

    internal bool TrySendHeadset(AapChannel channel, ReadOnlySpan<byte> payload)
    {
        lock (_gate)
            return IsEncryptedHeadset(channel) && Send(channel, payload);
    }
}

// Mizon does not inspect installed device profiles or take ownership of calls.
internal static class BluetoothRegistry
{
    internal static (bool Aap, byte HandsFreeChannel) ReadServices(ulong device) => (false, 0);
    internal static bool? HandsFreeEnabled(ulong radio, ulong device) => true;
}

// Conditional calls disappear at build time, including their payload arguments.
internal static class Log
{
    [Conditional("MIZON_NO_RADIO_TRACE")] internal static void Info(string area, string value) { }
    [Conditional("MIZON_NO_RADIO_TRACE")] internal static void Warn(string area, string value) { }
    [Conditional("MIZON_NO_RADIO_TRACE")] internal static void Error(string area, string value, Exception error) { }
}
#endif
