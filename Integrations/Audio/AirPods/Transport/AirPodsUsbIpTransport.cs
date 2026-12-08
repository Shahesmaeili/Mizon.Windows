using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal static class AirPodsUsbIpTransport
{
    internal static bool IsAvailable
    {
        get
        {
#if MIZON_PRIVATE_AIRPODS_RADIO
            return true;
#else
            return false;
#endif
        }
    }

    internal static Task<IAirPodsAapPackets> ConnectAsync(string physicalInstance, ulong pairedAddress,
        AirPodsUsbIpController controller, Func<CancellationToken, Task> prepareStereo, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!AirPodsRadioBinding.IsSupportedInstance(physicalInstance) || pairedAddress is 0 or > 0xFFFFFFFFFFFF)
            throw new ArgumentException("A selected paired headset and its physical Bluetooth radio are required.");
#if MIZON_PRIVATE_AIRPODS_RADIO
        return AirPodsRadioPackets.ConnectAsync(physicalInstance, pairedAddress, controller, prepareStereo, token);
#else
        throw new PlatformNotSupportedException("The private USB/IP playback transport is unavailable.");
#endif
    }
}
