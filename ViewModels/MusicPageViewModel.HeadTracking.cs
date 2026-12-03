using Mizon.Windows.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    internal bool IsEarbudSpatialAudioAvailable => SelectedAudioDevice is { } device &&
        SamsungBudsProtocol.SupportsHeadTracking(device.AccessoryDetails?.Model ?? device.ReportedEarbudFinish?.Model ??
            GalaxyBudsModels.FromDeviceName(device.Title)) &&
        _audioPlayerService.CanRenderHeadTrackedAudio(device.Id);

    internal bool IsEarbudSpatialAudioEnabled { get => field; private set => SetField(ref field, value); }
    internal bool IsEarbudSpatialAudioPending { get => field; private set => SetField(ref field, value); }

    internal async Task<bool> SetEarbudSpatialAudioAsync(bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_audioOutputMenuOpen || IsAudioDeviceSwitchPending) return false;
        if (SelectedAudioDevice is not { Endpoint: { BluetoothContainer: Guid container, AccessoryDriver: { } driver } } device ||
            _audioRenderLifetime is not { } lifetime)
            return false;
        if (!enabled)
        {
            var stopped = await _audioPlayerService.SetHeadTrackedPlaybackAsync(device.Id, container, driver, false, token);
            RefreshHeadTrackingState();
            RefreshAccessoryIfDue();
            return stopped;
        }
        if (IsEarbudSpatialAudioEnabled) return true;
        if (IsEarbudSpatialAudioPending || _earbudCommand is not null || !IsEarbudSpatialAudioAvailable) return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        IsEarbudSpatialAudioPending = true;
        CancelAccessoryWatch();
        try
        {
            return await _audioPlayerService.SetHeadTrackedPlaybackAsync(device.Id, container, driver, true, request.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        finally
        {
            IsEarbudSpatialAudioPending = false;
            RefreshHeadTrackingState();
            RefreshAccessoryIfDue();
        }
    }

    private void RefreshHeadTrackingState()
    {
        var selected = SelectedAudioDevice;
        IsEarbudSpatialAudioEnabled = selected is not null && _audioPlayerService.OwnsHeadTrackingTransport(selected.Id) &&
            _audioPlayerService.IsHeadTrackingEnabled;
        if (_audioOutputMenuOpen && selected is not null && _earbudCommand is null &&
            _audioPlayerService.ReadHeadTrackingAccessory(selected.Id) is { } sample && sample.Timestamp > selected.AccessoryUpdatedAt)
            selected.AcceptAccessorySnapshot(sample.Snapshot, sample.Timestamp, BluetoothFreshnessMilliseconds);
    }
}
