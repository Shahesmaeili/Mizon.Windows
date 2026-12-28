using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Shared.Mvvm;
using Windows.Devices.Enumeration;

namespace Mizon.Windows.Features.Music.Playback;

public sealed class AudioDeviceItemViewModel : ViewModelBase
{
    private bool _readingVolume;
    private long _leftBatteryReadAt;
    private long _rightBatteryReadAt;
    private long? _bluetoothReadAt;
    private long? _caseWatchRevision;
    private (byte Percent, long At)? _lastCaseReading;
    private int _failedVolumeReads;

    public required string Id { get; init; }
    public required string Title { get => field; set => SetField(ref field, value); }
    public required DeviceInformation DeviceInformation { get; init; }
    internal AudioRenderEndpoint Endpoint { get; init; }
    internal IReadOnlyList<HeadsetListeningMode> ListeningModes =>
        Endpoint is { BluetoothContainer: Guid container, AccessoryDriver: { } driver }
            ? driver.GetListeningModes(container) : Array.Empty<HeadsetListeningMode>();
    internal PlaybackAccessorySnapshot? AccessoryDetails { get => field; set => SetField(ref field, value); }
    internal GalaxyBudsFinish? ReportedEarbudFinish { get; set; }
    internal long AccessoryUpdatedAt { get; set; }

    internal void AcceptAccessorySnapshot(PlaybackAccessorySnapshot snapshot, long now, long freshnessMilliseconds)
    {
        if (AccessoryDetails is { } previous && now - AccessoryUpdatedAt < freshnessMilliseconds)
        {
            snapshot = snapshot with
            {
                Left = snapshot.Left with { Temperature = snapshot.Left.Temperature ?? previous.Left.Temperature,
                    Voltage = snapshot.Left.Voltage ?? previous.Left.Voltage },
                Right = snapshot.Right with { Temperature = snapshot.Right.Temperature ?? previous.Right.Temperature,
                    Voltage = snapshot.Right.Voltage ?? previous.Right.Voltage },
                NoiseCancellation = snapshot.NoiseCancellation ?? previous.NoiseCancellation
            };
        }
        AccessoryUpdatedAt = now;
        if (snapshot.Finish is { } finish) ReportedEarbudFinish = finish;
        if (snapshot is { CaseCharge: byte percent, CaseObservedAt: long observed })
            _lastCaseReading = (percent, observed);
        AccessoryDetails = snapshot;
        RefreshCaseCharge(now, freshnessMilliseconds);
    }
    internal (byte? Percent, bool LastKnown) DisplayCaseCharge { get => field; private set => SetField(ref field, value); }

    internal bool? DisplayCaseIsCharging { get => field; private set => SetField(ref field, value); }

    internal void SetCaseWatch(bool active, long now, long freshness)
    {
        _caseWatchRevision = active ? SamsungCaseChargeCache.Revision : null;
        RefreshCaseCharge(now, freshness);
    }

    internal void RefreshCaseCharge(long now, long freshness)
    {
        if (Endpoint.AccessoryDriver is { UsesSamsungCaseCache: false, HasSeparateEarbudBatteries: true })
        {
            var observed = AccessoryDetails is { CaseChargeIsLastKnown: false, CaseObservedAt: long time } && now - time < freshness;
            DisplayCaseIsCharging = observed ? AccessoryDetails?.CaseIsCharging : null;
            DisplayCaseCharge = observed && AccessoryDetails?.CaseCharge is byte percent ? (percent, false)
                : _lastCaseReading is { } stored && now - stored.At < 30 * 60 * 1000 ? (stored.Percent, true) : (null, false);
            return;
        }
        var reading = Endpoint is { AccessoryDriver.UsesSamsungCaseCache: true, BluetoothContainer: Guid container }
            ? SamsungCaseChargeCache.Read(container, _caseWatchRevision, now, freshness) : default;
        DisplayCaseCharge = (reading.Percent, reading.LastKnown);
        DisplayCaseIsCharging = reading.IsCharging;
    }

    internal void ClearAccessoryPlacement()
    {
        if (AccessoryDetails is { } status)
            AccessoryDetails = status with
            {
                Left = status.Left with { Placement = null },
                Right = status.Right with { Placement = null }
            };
    }

    internal BluetoothAudioTelemetry DisplayTelemetry
    {
        get
        {
            var sample = Telemetry;
            if (AccessoryDetails is not { } details) return sample;
            return sample with
            {
                LeftBatteryPercent = details.Left.Charge ?? sample.LeftBatteryPercent,
                RightBatteryPercent = details.Right.Charge ?? sample.RightBatteryPercent,
                BatteryPercent = details.DeviceCharge ?? sample.BatteryPercent,
                DeviceIsCharging = details.DeviceIsCharging ?? sample.DeviceIsCharging
            };
        }
    }

    internal BluetoothAudioTelemetry Telemetry
    {
        get => Endpoint.HasSeparateEarbudBatteries && !field.HasSeparateEarbudBatteries
            ? new(null, null, null, field.SignalDbm, HasSeparateEarbudBatteries: true)
            : field;
        set => SetField(ref field, value.WithKnownBatteryLayout(field));
    }

    internal void UpdateBluetoothTelemetry(BluetoothAudioTelemetry sample, long now, long freshnessMilliseconds)
    {
        _bluetoothReadAt = now;
        var previous = Telemetry;
        if (Endpoint.AirPods.HasValue && Endpoint.HasSeparateEarbudBatteries)
            sample = sample with { HasSeparateEarbudBatteries = true };
        sample = sample.WithKnownBatteryLayout(previous);
        if (sample.HasSeparateEarbudBatteries)
        {
            sample = sample with
            {
                LeftBatteryPercent = KeepRecent(sample.LeftBatteryPercent, previous.LeftBatteryPercent, ref _leftBatteryReadAt),
                RightBatteryPercent = KeepRecent(sample.RightBatteryPercent, previous.RightBatteryPercent, ref _rightBatteryReadAt)
            };
        }
        Telemetry = sample;

        byte? KeepRecent(byte? value, byte? previousValue, ref long lastReadAt)
        {
            if (value.HasValue)
            {
                lastReadAt = now;
                return value;
            }
            return now - lastReadAt < freshnessMilliseconds ? previousValue : null;
        }
    }

    internal void ExpireBluetoothTelemetry(long now, long freshnessMilliseconds)
    {
        if (_bluetoothReadAt is not long observed || now - observed < freshnessMilliseconds) return;
        _bluetoothReadAt = null;
        Telemetry = default;
    }

    internal AudioEndpointVolumeState? OutputVolume { get => field; set => SetField(ref field, value); }

    internal bool IsVolumeUnavailable { get => field; private set => SetField(ref field, value); }
    internal long VolumeRevision { get; set; }

    internal async Task RefreshVolumeAsync(CancellationToken token, Func<string, AudioEndpointVolumeState?> read)
    {
        if (_readingVolume || token.IsCancellationRequested)
            return;

        _readingVolume = true;
        var revision = VolumeRevision;
        try
        {
            var volume = await Task.Run(() => read(Id), token);
            if (token.IsCancellationRequested || VolumeRevision != revision)
                return;
            if (volume is { } result)
            {
                AcceptVolume(result);
            }
            else if (++_failedVolumeReads >= 2)
            {
                // A just-added Bluetooth endpoint can be enumerated before Core Audio activates it.
                OutputVolume = null;
                IsVolumeUnavailable = true;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { _readingVolume = false; }
    }

    internal void AcceptVolume(AudioEndpointVolumeState volume)
    {
        _failedVolumeReads = 0;
        IsVolumeUnavailable = false;
        OutputVolume = volume;
    }
}
