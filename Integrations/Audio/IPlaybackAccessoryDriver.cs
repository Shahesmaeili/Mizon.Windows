
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio.AirPods;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
namespace Mizon.Windows.Integrations.Audio;

internal enum EarbudPlacement { Disconnected, Wearing, Idle, InCase, ClosedCase, Charging }
internal enum HeadsetListeningMode : byte { Off = 1, NoiseCancellation, Transparency, Adaptive }

internal readonly record struct EarbudStatus(byte? Charge, EarbudPlacement? Placement,
    double? Voltage = null, double? Temperature = null)
{
    internal bool? IsCharging { get; init; }
}

internal readonly record struct PlaybackAccessorySnapshot(
    EarbudStatus Left, EarbudStatus Right, byte? CaseCharge, bool? NoiseCancellation,
    byte? DeviceCharge = null, GalaxyBudsModel? Model = null, GalaxyBudsFinish? Finish = null, bool CaseChargeIsLastKnown = false,
    bool? NoiseControlsWithOneEarbud = null, bool? CaseIsCharging = null, bool? DeviceIsCharging = null)
{
    internal byte? ExtendedStatusRevision { get; init; }
    internal HeadsetListeningMode? ListeningMode { get; init; }
    internal long? CaseObservedAt { get; init; }
    internal bool AirPodsMotionAvailable { get; init; }
}

internal readonly record struct EarbudProductImages(string? Left, string? Right, string? Pair = null);

internal interface IPlaybackAccessoryDriver
{
    bool Matches(string? productHardwareId);
    bool HasSeparateEarbudBatteries { get; }
    bool UsesLiveAccessoryStatus => HasSeparateEarbudBatteries;
    bool UsesSamsungCaseCache => false;
    bool CanTrackHeadMotion(PlaybackAccessorySnapshot? status, GalaxyBudsFinish? finish, string title) => false;
    IReadOnlyList<HeadsetListeningMode> GetListeningModes(Guid container) => Array.Empty<HeadsetListeningMode>();
    EarbudProductImages? GetProductImages(GalaxyBudsFinish? finish) => null;
    ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token,
        IProgress<PlaybackAccessorySnapshot>? progress = null);
    Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
        HeadTrackingPose? pose = null) =>
        Task.CompletedTask;
    // Returns the actual device state, including fresh placement when a wear
    // requirement prevents activation. A configured mode alone cannot confirm ANC.
    ValueTask<PlaybackAccessorySnapshot?> SetNoiseCancellationAsync(Guid container, bool enabled, CancellationToken token) =>
        ValueTask.FromResult<PlaybackAccessorySnapshot?>(null);
    ValueTask<bool> SetListeningModeAsync(Guid container, HeadsetListeningMode mode, CancellationToken token) =>
        ValueTask.FromResult(false);
}

internal static class PlaybackAccessoryDrivers
{
    private static readonly SamsungBudsDriver Samsung = new();
    private static readonly IPlaybackAccessoryDriver[] Drivers = [Samsung, new XboxHeadsetDriver()];

    internal static IPlaybackAccessoryDriver? Find(string? productHardwareId, bool identifiedGalaxyBuds = false, AirPodsModel? apple = null)
    {
        if (apple is { } model) return AirPodsDriver.ForModel(model);
        if (productHardwareId is null) return null;
        if (identifiedGalaxyBuds && productHardwareId.StartsWith("00010075:", StringComparison.OrdinalIgnoreCase))
            return Samsung;
        foreach (var driver in Drivers)
        {
            if (driver.Matches(productHardwareId)) return driver;
        }
        return null;
    }

    private sealed class SamsungBudsDriver : IPlaybackAccessoryDriver
    {
        public bool Matches(string? productHardwareId) => productHardwareId is not null &&
            (productHardwareId.Equals("00010075:A011", StringComparison.OrdinalIgnoreCase) ||
             productHardwareId.Equals("00010075:A012", StringComparison.OrdinalIgnoreCase) ||
             productHardwareId.Equals("00010075:A013", StringComparison.OrdinalIgnoreCase));
        public bool HasSeparateEarbudBatteries => true;
        public bool UsesSamsungCaseCache => true;
        public bool CanTrackHeadMotion(PlaybackAccessorySnapshot? status, GalaxyBudsFinish? finish, string title) =>
            SamsungBudsProtocol.SupportsHeadTracking(status?.Model ?? finish?.Model ?? GalaxyBudsModels.FromDeviceName(title));
        public EarbudProductImages? GetProductImages(GalaxyBudsFinish? finish) => GalaxyBudsModels.GetImages(finish);
        public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token,
            IProgress<PlaybackAccessorySnapshot>? progress = null) =>
            new(SamsungBudsReader.ReadAsync(container, null, token, progress));
        public Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
            HeadTrackingPose? pose = null) =>
            SamsungBudsReader.WatchAsync(container, progress, token, pose);
        public ValueTask<PlaybackAccessorySnapshot?> SetNoiseCancellationAsync(Guid container, bool enabled, CancellationToken token) =>
            new(SamsungBudsReader.ReadAsync(container, enabled, token));
    }

    private sealed class XboxHeadsetDriver : IPlaybackAccessoryDriver
    {
        public bool Matches(string? productHardwareId) => string.Equals(productHardwareId, "0001045E:0B16", StringComparison.OrdinalIgnoreCase);
        public bool HasSeparateEarbudBatteries => false;
        public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token,
            IProgress<PlaybackAccessorySnapshot>? progress = null)
        {
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult<PlaybackAccessorySnapshot?>(new(default, default, null, null, standard.BatteryPercent,
                DeviceIsCharging: standard.DeviceIsCharging));
        }
    }
}
