using Mizon.Windows.Services;
using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;

namespace Mizon.Windows.ViewModels.Items;

public sealed class AudioDeviceItemViewModel : ViewModelBase
{
    private bool _readingVolume;
    private long _leftBatteryReadAt;
    private long _rightBatteryReadAt;
    private int _failedVolumeReads;

    public required string Id { get; init; }
    public required string Title { get => field; set => SetField(ref field, value); }
    public required DeviceInformation DeviceInformation { get; init; }
    internal AudioRenderEndpoint Endpoint { get; init; }
    internal PlaybackAccessorySnapshot? AccessoryDetails { get => field; set => SetField(ref field, value); }
    internal GalaxyBudsFinish? ReportedEarbudFinish { get; set; }
    internal long AccessoryUpdatedAt { get; set; }
    internal BluetoothAudioTelemetry DisplayTelemetry
    {
        get
        {
            var sample = Telemetry;
            if (AccessoryDetails is not { } details) return sample;
            return sample with
            {
                LeftBatteryPercent = details.Left.Charge ?? sample.LeftBatteryPercent,
                RightBatteryPercent = details.Right.Charge ?? sample.RightBatteryPercent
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
        var previous = Telemetry;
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
