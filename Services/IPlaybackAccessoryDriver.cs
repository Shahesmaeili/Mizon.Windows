using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Services;

internal enum EarbudPlacement { Disconnected, Wearing, Idle, InCase, ClosedCase }

internal readonly record struct EarbudStatus(byte? Charge, EarbudPlacement? Placement,
    double? Voltage = null, double? Temperature = null);

internal readonly record struct PlaybackAccessorySnapshot(
    EarbudStatus Left, EarbudStatus Right, byte? CaseCharge, bool? NoiseCancellation, byte? DeviceCharge = null);

internal interface IPlaybackAccessoryDriver
{
    bool Matches(string? productHardwareId);
    bool HasSeparateEarbudBatteries { get; }
    ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token);
    ValueTask<PlaybackAccessorySnapshot?> SetNoiseCancellationAsync(Guid container, bool enabled, CancellationToken token) =>
        ValueTask.FromResult<PlaybackAccessorySnapshot?>(null);
}

internal static class PlaybackAccessoryDrivers
{
    private static readonly IPlaybackAccessoryDriver[] Drivers = [new SamsungBuds3Driver(), new XboxHeadsetDriver()];

    internal static IPlaybackAccessoryDriver? Find(string? productHardwareId)
    {
        if (productHardwareId is null) return null;
        foreach (var driver in Drivers)
        {
            if (driver.Matches(productHardwareId)) return driver;
        }
        return null;
    }

    private sealed class SamsungBuds3Driver : IPlaybackAccessoryDriver
    {
        public bool Matches(string? productHardwareId) => string.Equals(productHardwareId, "00010075:A013", StringComparison.OrdinalIgnoreCase);
        public bool HasSeparateEarbudBatteries => true;
        public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token) =>
            new(SamsungBudsReader.ReadAsync(container, null, token));
        public ValueTask<PlaybackAccessorySnapshot?> SetNoiseCancellationAsync(Guid container, bool enabled, CancellationToken token) =>
            new(SamsungBudsReader.ReadAsync(container, enabled, token));
    }

    private sealed class XboxHeadsetDriver : IPlaybackAccessoryDriver
    {
        public bool Matches(string? productHardwareId) => string.Equals(productHardwareId, "0001045E:0B16", StringComparison.OrdinalIgnoreCase);
        public bool HasSeparateEarbudBatteries => false;
        public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult<PlaybackAccessorySnapshot?>(new(default, default, null, null, standard.BatteryPercent));
        }
    }
}
