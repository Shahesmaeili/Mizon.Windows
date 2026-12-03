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
    private CancellationTokenSource? _accessoryRead;
    private bool _audioOutputMenuOpen;
    internal bool IsAudioDeviceListReady { get => field; private set => SetField(ref field, value); }
    private long _nextBluetoothRead;
    private long _nextAccessoryRead;
    private long _bluetoothExpiresAt;
    private long _earbudCommandRevision;
    private CancellationTokenSource? _earbudCommand;
    private string? _preferredAudioDeviceId;
    private Guid? _preferredBluetoothContainer;
    private (AudioDeviceItemViewModel Device, int Percentage)? _pendingEndpointVolume;
    private (AudioDeviceItemViewModel Device, int Percentage)? _writingEndpointVolume;

    public ObservableCollection<AudioDeviceItemViewModel> AudioDevices { get; } = [];

    public AudioDeviceItemViewModel? SelectedAudioDevice
    {
        get => field;
        private set => SetField(ref field, value);
    }

    internal AudioDeviceItemViewModel? PendingAudioDevice
    {
        get => field;
        private set => SetField(ref field, value);
    }

    internal bool IsAudioDeviceSwitchPending => PendingAudioDevice is not null;
    internal AudioDeviceItemViewModel? PendingHeadsetDevice { get => field; private set => SetField(ref field, value); }
    internal int? PendingAudioOutputVolume =>
        _pendingEndpointVolume is { } queued && queued.Device == SelectedAudioDevice ? queued.Percentage :
        _writingEndpointVolume is { } writing && writing.Device == SelectedAudioDevice ? writing.Percentage : null;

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
        _nextAccessoryRead = 0;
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
        _nextAccessoryRead = 0;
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
            if (_accessoryRead is { } accessory)
            {
                _nextAccessoryRead = 0;
                accessory.Cancel();
            }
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
        var now = Environment.TickCount64;
        if (_bluetoothExpiresAt != 0 && now >= _bluetoothExpiresAt)
            ClearBluetoothReadings();
        foreach (var device in AudioDevices)
        {
            if (device.AccessoryDetails.HasValue && device != PendingHeadsetDevice &&
                now - device.AccessoryUpdatedAt >= BluetoothFreshnessMilliseconds)
                device.AccessoryDetails = null;
        }
        if (_audioOutputMenuOpen)
        {
            foreach (var device in AudioDevices) RefreshOutputVolume(device);
            RefreshAccessoryIfDue();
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
        if (_audioRenderLifetime is { } lifetime && device != _writingEndpointVolume?.Device &&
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

    private void RefreshAccessoryIfDue()
    {
        if (!_audioOutputMenuOpen || _accessoryRead is not null || _earbudCommand is not null ||
            Environment.TickCount64 < _nextAccessoryRead)
            return;

        var devices = AudioDevices.Where(device => device.Endpoint.AccessoryDriver is not null).ToArray();
        if (devices.Length == 0) return;
        _nextAccessoryRead = Environment.TickCount64 + 8_000;
        _accessoryRead = new(TimeSpan.FromSeconds(5));
        _ = RefreshAccessoriesAsync(devices, _accessoryRead);
    }

    private async Task RefreshAccessoriesAsync(AudioDeviceItemViewModel[] devices, CancellationTokenSource request)
    {
        try { await Task.WhenAll(devices.Select(device => RefreshAccessoryAsync(device, _audioRenderDeviceWatcher, request.Token))); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to read Bluetooth accessory details.", error); }
        finally
        {
            _accessoryRead = null;
            request.Dispose();
            if (_nextAccessoryRead == 0) RefreshAccessoryIfDue();
        }
    }

    private async Task RefreshAccessoryAsync(AudioDeviceItemViewModel device, DeviceWatcher? watcher, CancellationToken token)
    {
        if (device.Endpoint is not { AccessoryDriver: { } driver, BluetoothContainer: Guid container }) return;
        var revision = _earbudCommandRevision;
        var standard = device.Telemetry;
        var readFinished = false;
        var progress = new Progress<PlaybackAccessorySnapshot>(partial =>
        {
            if (readFinished) return;
            if (device.AccessoryDetails is { } previous)
            {
                partial = partial with
                {
                    Left = partial.Left with { Temperature = previous.Left.Temperature, Voltage = previous.Left.Voltage },
                    Right = partial.Right with { Temperature = previous.Right.Temperature, Voltage = previous.Right.Voltage }
                };
            }
            Publish(partial);
        });
        try
        {
            var details = await Task.Run(async () => await driver.ReadAsync(container, standard, token, progress), token);
            if (details is { } current) Publish(current);
        }
        finally { readFinished = true; }

        void Publish(PlaybackAccessorySnapshot snapshot)
        {
            if (token.IsCancellationRequested || watcher != _audioRenderDeviceWatcher || !_audioOutputMenuOpen ||
                revision != _earbudCommandRevision || !AudioDevices.Contains(device))
                return;
            device.AccessoryUpdatedAt = Environment.TickCount64;
            if (snapshot.Finish is { } finish) device.ReportedEarbudFinish = finish;
            device.AccessoryDetails = snapshot;
        }
    }

    private void ClearBluetoothReadings()
    {
        if (_bluetoothExpiresAt == 0) return;
        _bluetoothExpiresAt = 0;
        foreach (var device in AudioDevices) device.Telemetry = default;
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
        PendingHeadsetDevice = selected;
        try
        {
            _accessoryRead?.Cancel();
            var applied = await Task.Run(async () => await driver.SetNoiseCancellationAsync(container, enabled, request.Token), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (SelectedAudioDevice != selected || applied is not { } result)
                return false;

            selected.AccessoryDetails = selected.AccessoryDetails is { } known
                ? known with { NoiseCancellation = result.NoiseCancellation }
                : result;
            return result.NoiseCancellation == enabled;
        }
        finally
        {
            _earbudCommand = null;
            PendingHeadsetDevice = null;
            _nextAccessoryRead = 0;
            RefreshAccessoryIfDue();
        }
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
        PendingAudioDevice = device;
        try
        {
            _earbudCommand?.Cancel();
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
            PendingAudioDevice = null;
            if (IsAudioDeviceListReady && SelectedAudioDevice is null && !AudioDevices.Contains(device))
                SelectDefaultAudioDevice();
        }
    }

    internal void QueueSelectedOutputVolume(int percentage)
    {
        if (!IsAudioDeviceSwitchPending && SelectedAudioDevice is { OutputVolume: not null } device)
        {
            var wasPending = PendingAudioOutputVolume.HasValue;
            device.VolumeRevision++;
            _pendingEndpointVolume = (device, Math.Clamp(percentage, 0, 100));
            if (!wasPending) OnPropertyChanged(nameof(PendingAudioOutputVolume));
            if (_writingEndpointVolume is null) _ = ApplyOutputVolumeChangesAsync();
        }
    }

    private async Task ApplyOutputVolumeChangesAsync()
    {
        while (_pendingEndpointVolume is { } request)
        {
            _pendingEndpointVolume = null;
            if (SelectedAudioDevice != request.Device || _audioRenderLifetime is not { } lifetime) continue;

            _writingEndpointVolume = request;
            var token = lifetime.Token;
            var failed = false;
            try
            {
                var state = await Task.Run(() =>
                    AudioEndpointVolumeReader.TrySetVolumePercentage(request.Device.Id, request.Percentage), token);
                request.Device.VolumeRevision++;
                if (_pendingEndpointVolume is null && SelectedAudioDevice == request.Device)
                {
                    if (state is { } value) request.Device.AcceptVolume(value);
                    else failed = true;
                }
                // Coalesce dragging and held controller input without losing the final value.
                await Task.Delay(35, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                _writingEndpointVolume = null;
                if (!PendingAudioOutputVolume.HasValue)
                    OnPropertyChanged(nameof(PendingAudioOutputVolume));
            }
            if (failed && !token.IsCancellationRequested && _pendingEndpointVolume is null && SelectedAudioDevice == request.Device)
                OutputVolumeChangeFailed?.Invoke(this, EventArgs.Empty);
        }
    }
}
