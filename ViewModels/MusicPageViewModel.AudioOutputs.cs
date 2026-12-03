using Microsoft.UI.Dispatching;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private const long BluetoothFreshnessMilliseconds = 30_000;
    private readonly DispatcherQueueTimer _audioDeviceDetailsTimer;
    private readonly Dictionary<string, AudioDeviceItemViewModel> _renderEndpoints = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _audioRenderDeviceWatcher;
    private CancellationTokenSource? _audioRenderLifetime;
    private CancellationTokenSource? _bluetoothRead;
    private bool _audioOutputMenuOpen;
    internal bool IsAudioDeviceListReady { get => field; private set => SetField(ref field, value); }
    private long _nextBluetoothRead;
    private long _bluetoothExpiresAt;
    private long _earbudCommandRevision;
    private CancellationTokenSource? _earbudCommand;
    private string? _preferredAudioDeviceId;
    private Guid? _preferredBluetoothContainer;
    private (AudioDeviceItemViewModel Device, int Percentage)? _pendingEndpointVolume;
    private AudioDeviceItemViewModel? _writingEndpointVolumeDevice;

    public ObservableCollection<AudioDeviceItemViewModel> AudioDevices { get; } = [];

    public AudioDeviceItemViewModel? SelectedAudioDevice
    {
        get => field;
        private set => SetField(ref field, value);
    }

    internal bool IsAudioDeviceSwitchPending
    {
        get => field;
        private set => SetField(ref field, value);
    }

    internal event EventHandler? OutputVolumeChangeFailed;

    internal void StartAudioRenderWatching()
    {
        if (_audioRenderDeviceWatcher is not null) return;
        IsAudioDeviceListReady = false;

        try
        {
            var watcher = AudioRenderEndpoint.CreateWatcher();
            _audioRenderLifetime = new();
            _audioRenderDeviceWatcher = watcher;
            watcher.Added += AudioRenderDeviceWatcherAdded;
            watcher.Removed += AudioRenderDeviceWatcherRemoved;
            watcher.Updated += AudioRenderDeviceWatcherUpdated;
            watcher.EnumerationCompleted += AudioRenderEnumerationCompleted;
            watcher.Start();
            _audioDeviceDetailsTimer.Start();
        }
        catch (Exception error)
        {
            StopAudioRenderWatching();
            IsAudioDeviceListReady = true;
            AppLog.Error("Unable to start the audio output watcher.", error);
        }
    }

    internal void StopAudioRenderWatching()
    {
        _audioDeviceDetailsTimer.Stop();
        SetAudioOutputMenuOpen(false);
        var watcher = _audioRenderDeviceWatcher;
        _audioRenderDeviceWatcher = null;
        if (watcher is not null)
        {
            watcher.Added -= AudioRenderDeviceWatcherAdded;
            watcher.Removed -= AudioRenderDeviceWatcherRemoved;
            watcher.Updated -= AudioRenderDeviceWatcherUpdated;
            watcher.EnumerationCompleted -= AudioRenderEnumerationCompleted;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                watcher.Stop();
        }

        _audioRenderLifetime?.Cancel();
        _audioRenderLifetime?.Dispose();
        _audioRenderLifetime = null;
        _pendingEndpointVolume = null;
        IsAudioDeviceListReady = false;
        _nextBluetoothRead = 0;
        _bluetoothExpiresAt = 0;
        SelectedAudioDevice = null;
        AudioDevices.Clear();
        _renderEndpoints.Clear();
    }

    private void AudioRenderDeviceWatcherAdded(DeviceWatcher sender, DeviceInformation args) =>
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (sender != _audioRenderDeviceWatcher || _renderEndpoints.ContainsKey(args.Id)) return;
            _renderEndpoints.Add(args.Id, new()
            {
                Id = args.Id, Title = args.Name, DeviceInformation = args, Endpoint = AudioRenderEndpoint.Read(args)
            });
            if (IsAudioDeviceListReady) ReconcileAudioDevices();
        });

    private void AudioRenderDeviceWatcherRemoved(DeviceWatcher sender, DeviceInformationUpdate args) =>
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (sender == _audioRenderDeviceWatcher && _renderEndpoints.Remove(args.Id) && IsAudioDeviceListReady)
                ReconcileAudioDevices();
        });

    private void AudioRenderDeviceWatcherUpdated(DeviceWatcher sender, DeviceInformationUpdate args) =>
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (sender != _audioRenderDeviceWatcher || !_renderEndpoints.TryGetValue(args.Id, out var item)) return;
            item.DeviceInformation.Update(args);
            item.Title = item.DeviceInformation.Name;
            if (IsAudioDeviceListReady) ReconcileAudioDevices();
        });

    private void AudioRenderEnumerationCompleted(DeviceWatcher sender, object args) =>
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (sender != _audioRenderDeviceWatcher) return;
            ReconcileAudioDevices();
            IsAudioDeviceListReady = true;
            SelectDefaultAudioDevice();
            RefreshBluetoothIfDue();
        });

    private void ReconcileAudioDevices()
    {
        var visible = _renderEndpoints.Values.Where(device => device.DeviceInformation.IsEnabled)
            .GroupBy(device => (device.Endpoint.BluetoothContainer, StandaloneId: device.Endpoint.BluetoothContainer is null ? device.Id : null))
            .Select(group => group.FirstOrDefault(device => !device.Endpoint.IsHandsFree) ?? group.First())
            .ToHashSet();
        var changed = false;
        foreach (var device in AudioDevices.ToArray())
            if (!visible.Contains(device))
            {
                AudioDevices.Remove(device);
                if (SelectedAudioDevice == device) SelectedAudioDevice = null;
                changed = true;
            }

        foreach (var device in visible)
            if (!AudioDevices.Contains(device))
            {
                AudioDevices.Add(device);
                RefreshOutputVolume(device);
                changed = true;
            }

        if (!changed) return;
        _nextBluetoothRead = 0;
        if (IsAudioDeviceListReady && SelectedAudioDevice is null) SelectDefaultAudioDevice();
    }

    private AudioDeviceItemViewModel? FindAudioDevice(string? id, Guid? container = null)
    {
        if (id is not null && _renderEndpoints.TryGetValue(id, out var endpoint))
            container ??= endpoint.Endpoint.BluetoothContainer;
        return AudioDevices.FirstOrDefault(device => string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase) ||
            (container.HasValue && device.Endpoint.BluetoothContainer == container));
    }

    internal void SetAudioOutputMenuOpen(bool open)
    {
        _audioOutputMenuOpen = open;
        if (open)
            RefreshVisibleAudioOutputs();
        else
        {
            _earbudCommand?.Cancel();
            if (_bluetoothRead is { } pending)
            {
                _nextBluetoothRead = 0;
                pending.Cancel();
            }
        }
    }

    private void AudioDeviceDetailsTimer_Tick(DispatcherQueueTimer sender, object args) =>
        RefreshVisibleAudioOutputs();

    private void RefreshVisibleAudioOutputs()
    {
        if (_bluetoothExpiresAt != 0 && Environment.TickCount64 >= _bluetoothExpiresAt)
            ClearBluetoothReadings();
        if (_audioOutputMenuOpen)
        {
            foreach (var device in AudioDevices) RefreshOutputVolume(device);
            RefreshBluetoothIfDue();
        }
        else if (SelectedAudioDevice is { } selected)
        {
            // The mute/zero warning remains visible even when the picker is closed.
            RefreshOutputVolume(selected);
        }
    }

    private void RefreshOutputVolume(AudioDeviceItemViewModel device)
    {
        if (_audioRenderLifetime is { } lifetime && device != _writingEndpointVolumeDevice &&
            device != _pendingEndpointVolume?.Device)
            _ = device.RefreshVolumeAsync(lifetime.Token, AudioEndpointVolumeReader.TryGetState);
    }

    private void RefreshBluetoothIfDue()
    {
        if (!_audioOutputMenuOpen || !IsAudioDeviceListReady || _bluetoothRead is not null ||
            AudioDevices.Count == 0 || Environment.TickCount64 < _nextBluetoothRead)
            return;

        _nextBluetoothRead = Environment.TickCount64 + 15_000;
        _bluetoothRead = new(TimeSpan.FromSeconds(8));
        _ = RefreshBluetoothAsync(_bluetoothRead);
    }

    private async Task RefreshBluetoothAsync(CancellationTokenSource request)
    {
        var devices = AudioDevices.ToArray();
        var watcher = _audioRenderDeviceWatcher;
        try
        {
            var ids = Array.ConvertAll(devices, device => device.Id);
            var telemetry = await Task.Run(() => BluetoothBatteryReader.ReadAsync(ids, request.Token), request.Token);
            if (!request.IsCancellationRequested && watcher == _audioRenderDeviceWatcher && _audioOutputMenuOpen)
            {
                var now = Environment.TickCount64;
                foreach (var device in devices)
                {
                    telemetry.TryGetValue(device.Id, out var reading);
                    if (AudioDevices.Contains(device)) device.UpdateBluetoothTelemetry(reading, now, BluetoothFreshnessMilliseconds);
                }
                _bluetoothExpiresAt = now + BluetoothFreshnessMilliseconds;
            }

            if (!request.IsCancellationRequested && watcher == _audioRenderDeviceWatcher && _audioOutputMenuOpen && _earbudCommand is null)
                await Task.WhenAll(devices.Select(device => RefreshAccessoryAsync(device, watcher, request.Token)));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            AppLog.Error("Unable to refresh Bluetooth audio output information.", error);
        }
        finally
        {
            _bluetoothRead = null;
            request.Dispose();
            // A close/reopen or a changed endpoint list can arrive during an outstanding GATT read.
            if (_nextBluetoothRead == 0) RefreshBluetoothIfDue();
        }
    }

    private async Task RefreshAccessoryAsync(AudioDeviceItemViewModel device, DeviceWatcher? watcher, CancellationToken token)
    {
        if (device.Endpoint is not { AccessoryDriver: { } driver, BluetoothContainer: Guid container }) return;
        var revision = _earbudCommandRevision;
        var standard = device.Telemetry;
        var details = await Task.Run(async () => await driver.ReadAsync(container, standard, token), token);
        if (!token.IsCancellationRequested && watcher == _audioRenderDeviceWatcher && _audioOutputMenuOpen &&
            revision == _earbudCommandRevision && AudioDevices.Contains(device))
            device.AccessoryDetails = details;
    }

    private void ClearBluetoothReadings()
    {
        if (_bluetoothExpiresAt == 0) return;
        _bluetoothExpiresAt = 0;
        foreach (var device in AudioDevices)
        {
            device.Telemetry = default;
            device.AccessoryDetails = null;
        }
    }

    internal async Task<bool> SetSelectedEarbudNoiseCancellationAsync(bool enabled, CancellationToken token)
    {
        if (!_audioOutputMenuOpen || IsAudioDeviceSwitchPending || _earbudCommand is not null ||
            _audioRenderLifetime is not { } lifetime ||
            SelectedAudioDevice is not { AccessoryDetails: { NoiseCancellation: not null },
                Endpoint: { AccessoryDriver: { } driver, BluetoothContainer: Guid container } } selected)
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        _earbudCommand = request;
        _earbudCommandRevision++;
        try
        {
            var applied = await Task.Run(async () => await driver.SetNoiseCancellationAsync(container, enabled, request.Token), request.Token);
            if (request.IsCancellationRequested || SelectedAudioDevice != selected || applied is not { } result)
                return false;

            selected.AccessoryDetails = selected.AccessoryDetails is { } known
                ? known with { NoiseCancellation = result.NoiseCancellation }
                : result;
            return result.NoiseCancellation == enabled;
        }
        finally { _earbudCommand = null; }
    }

    private void SelectDefaultAudioDevice()
    {
        if (IsAudioDeviceSwitchPending || AudioDevices.Count == 0) return;
        var device = FindAudioDevice(_preferredAudioDeviceId, _preferredBluetoothContainer);
        device ??= FindAudioDevice(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default)) ?? AudioDevices[0];
        _ = SelectAudioDeviceAsync(device);
    }

    internal async Task<bool> SelectAudioDeviceAsync(AudioDeviceItemViewModel device)
    {
        if (IsAudioDeviceSwitchPending || !AudioDevices.Contains(device)) return false;
        if (SelectedAudioDevice == device) return true;
        var watcher = _audioRenderDeviceWatcher;
        IsAudioDeviceSwitchPending = true;
        try
        {
            await _audioPlayerService.ChangeOutputDeviceAsync(device.DeviceInformation, device.Endpoint.BluetoothContainer.HasValue);
            if (watcher != _audioRenderDeviceWatcher || !AudioDevices.Contains(device)) return false;
            _preferredAudioDeviceId = device.Id;
            _preferredBluetoothContainer = device.Endpoint.BluetoothContainer;
            SelectedAudioDevice = device;
            RefreshOutputVolume(device);
            return true;
        }
        catch (Exception error)
        {
            AppLog.Error("Unable to switch audio output from the music page.", error);
            return false;
        }
        finally
        {
            IsAudioDeviceSwitchPending = false;
            if (IsAudioDeviceListReady && SelectedAudioDevice is null && !AudioDevices.Contains(device))
                SelectDefaultAudioDevice();
        }
    }

    internal void QueueSelectedOutputVolume(int percentage)
    {
        if (!IsAudioDeviceSwitchPending && SelectedAudioDevice is { OutputVolume: not null } device)
        {
            device.VolumeRevision++;
            _pendingEndpointVolume = (device, Math.Clamp(percentage, 0, 100));
            if (_writingEndpointVolumeDevice is null) _ = ApplyOutputVolumeChangesAsync();
        }
    }

    private async Task ApplyOutputVolumeChangesAsync()
    {
        while (_pendingEndpointVolume is { } request)
        {
            _pendingEndpointVolume = null;
            if (SelectedAudioDevice != request.Device || _audioRenderLifetime is not { } lifetime) continue;

            _writingEndpointVolumeDevice = request.Device;
            var token = lifetime.Token;
            try
            {
                var state = await Task.Run(() =>
                    AudioEndpointVolumeReader.TrySetVolumePercentage(request.Device.Id, request.Percentage), token);
                request.Device.VolumeRevision++;
                if (_pendingEndpointVolume is null && SelectedAudioDevice == request.Device)
                {
                    if (state is { } value) request.Device.AcceptVolume(value);
                    else OutputVolumeChangeFailed?.Invoke(this, EventArgs.Empty);
                }
                // Coalesce dragging and held controller input without losing the final value.
                await Task.Delay(35, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { _writingEndpointVolumeDevice = null; }
        }
    }
}
