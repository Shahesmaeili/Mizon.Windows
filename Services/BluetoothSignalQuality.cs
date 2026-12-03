using System;

namespace Mizon.Windows.Services;

internal static class BluetoothSignalQuality
{
    // Display scale only. RSSI is measured in dBm, and cannot determine distance.
    internal static int EstimatePercentage(int signalDbm) =>
        ((Math.Clamp(signalDbm, -90, -50) + 90) * 100 + 20) / 40;
}
