using Microsoft.UI.Dispatching;
using Mizon.Windows.Integrations.Audio.AirPods;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Integrations.Audio.Xbox;
using Microsoft.UI.Dispatching;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Mizon.Windows.Features.Music.Details;

internal enum EarbudNoiseWearRequirement { None, WaitingForStatus, WearOne, WearBoth }

public partial class MusicPageViewModel
{
    private const long BluetoothFreshnessMilliseconds = 30_000;
    private const long BluetoothReadIntervalMilliseconds = 15_000;
    private readonly DispatcherQueueTimer _audioDeviceDetailsTimer;
    private readonly Dictionary<string, AudioDeviceItemViewModel> _renderEndpoints = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _audioRenderDeviceWatcher;
    private CancellationTokenSource? _audioRenderLifetime;
    private CancellationTokenSource? _bluetoothRead;
    private CancellationTokenSource? _accessoryRead;
    private bool _audioOutputMenuOpen;
    private int _caseUpdateQueued;
    internal bool IsAudioDeviceListReady { get => field; private set => SetField(ref field, value); }
    private long _nextBluetoothRead;
    private long _nextSelectedBluetoothRead;
    private long _nextAccessoryRead;
    private CancellationTokenSource? _earbudCommand;
    private string? _preferredAudioDeviceId;
    private Guid? _preferredBluetoothContainer;
    private (AudioDeviceItemViewModel Device, int Percentage)? _pendingEndpointVolume;
    private (AudioDeviceItemViewModel Device, int Percentage)? _writingEndpointVolume;

    public ObservableCollection<AudioDeviceItemViewModel> AudioDevices { get; } = [];

    public AudioDeviceItemViewModel? SelectedAudioDevice
    {
        get => field;
        private set
        {
            if (field == value) return;
            if (field is { } previous)
            {
                SamsungCaseChargeCache.Changed -= OnCaseChargeChanged;
                previous.SetCaseWatch(false, Environment.TickCount64, BluetoothFreshnessMilliseconds);
                previous.ClearAccessoryPlacement();
            }
            _earbudCommand?.Cancel();
            if (value is { Endpoint.AccessoryDriver.UsesSamsungCaseCache: true })
            {
                SamsungCaseChargeCache.Changed += OnCaseChargeChanged;
                value.SetCaseWatch(true, Environment.TickCount64, BluetoothFreshnessMilliseconds);
            }
            _nextSelectedBluetoothRead = 0;
            SetField(ref field, value);
            CancelAccessoryWatch();
            RefreshHeadTrackingState();
            RefreshAccessoryIfDue();
        }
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
            AirPodsPlaybackRoute.SessionChanged += OnAirPodsSessionChanged;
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
        AirPodsPlaybackRoute.SessionChanged -= OnAirPodsSessionChanged;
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
        _nextSelectedBluetoothRead = 0;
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
            .Select(group => group.FirstOrDefault(device => AirPodsPlaybackRoute.SupportsOutput(device.Endpoint))
                ?? group.FirstOrDefault(device => !device.Endpoint.IsHandsFree) ?? group.First())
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
        if (_audioOutputMenuOpen == open) return;
        _audioOutputMenuOpen = open;
        if (open)
            RefreshVisibleAudioOutputs();
    }

    private void OnCaseChargeChanged()
    {
        // The player's motion session can own the Bluetooth connection even
        // while the picker is open. Receive its case reports without a second
        // connection or waiting for the one-second device refresh.
        if (Interlocked.Exchange(ref _caseUpdateQueued, 1) != 0) return;
        if (!_dispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _caseUpdateQueued, 0);
            SelectedAudioDevice?.RefreshCaseCharge(Environment.TickCount64, BluetoothFreshnessMilliseconds);
        }))
            Volatile.Write(ref _caseUpdateQueued, 0);
    }

    private void OnAirPodsSessionChanged(Guid container) =>
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_audioRenderDeviceWatcher is null || SelectedAudioDevice is not { } selected ||
                selected.Endpoint is not { AirPods: not null, BluetoothContainer: { } active } || active != container)
                return;
            if (!AirPodsDriver.HasLiveSession(container)) selected.AccessoryDetails = null;
            CancelAccessoryWatch();
            RefreshAccessoryIfDue();
        });

    private void CancelAccessoryWatch()
    {
        _nextAccessoryRead = 0;
        _accessoryRead?.Cancel();
    }

    private void AudioDeviceDetailsTimer_Tick(DispatcherQueueTimer sender, object args) =>
        RefreshVisibleAudioOutputs();

    private void RefreshVisibleAudioOutputs()
    {
        RefreshHeadTrackingState();
        RefreshAccessoryIfDue();
        var now = Environment.TickCount64;
        SelectedAudioDevice?.RefreshCaseCharge(now, BluetoothFreshnessMilliseconds);
        foreach (var device in AudioDevices)
        {
            device.ExpireBluetoothTelemetry(now, BluetoothFreshnessMilliseconds);
            if (device.AccessoryDetails.HasValue && device != PendingHeadsetDevice &&
                now - device.AccessoryUpdatedAt >= BluetoothFreshnessMilliseconds &&
                !(device == SelectedAudioDevice && device.Endpoint is { AirPods: not null, BluetoothContainer: Guid container } &&
                  AirPodsDriver.HasLiveSession(container)))
                device.AccessoryDetails = null;
        }
        if (_audioOutputMenuOpen)
        {
            foreach (var device in AudioDevices) RefreshOutputVolume(device);
        }
        else if (SelectedAudioDevice is { } selected)
        {
            // The mute/zero warning remains visible even when the picker is closed.
            RefreshOutputVolume(selected);
        }
        RefreshBluetoothIfDue();
    }

    private void RefreshOutputVolume(AudioDeviceItemViewModel device)
    {
        if (_audioRenderLifetime is { } lifetime && device != _writingEndpointVolume?.Device &&
            device != _pendingEndpointVolume?.Device)
            _ = device.RefreshVolumeAsync(lifetime.Token, AudioEndpointVolumeReader.TryGetState);
    }

    private void RefreshBluetoothIfDue()
    {
        if (!IsAudioDeviceListReady || _bluetoothRead is not null || _audioRenderLifetime is not { IsCancellationRequested: false } lifetime ||
            AudioDevices.Count == 0)
            return;
        var now = Environment.TickCount64;
        var allVisible = _audioOutputMenuOpen;
        if (now < (allVisible ? _nextBluetoothRead : _nextSelectedBluetoothRead)) return;
        AudioDeviceItemViewModel[] devices;
        if (allVisible)
        {
            devices = AudioDevices.ToArray();
            _nextBluetoothRead = now + BluetoothReadIntervalMilliseconds;
        }
        else if (SelectedAudioDevice is { Endpoint.BluetoothContainer: not null } wireless &&
            (!wireless.Endpoint.HasSeparateEarbudBatteries || wireless.Endpoint.AirPods.HasValue))
            devices = [wireless];
        else return;

        _nextSelectedBluetoothRead = now + BluetoothReadIntervalMilliseconds;
        _bluetoothRead = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _bluetoothRead.CancelAfter(TimeSpan.FromSeconds(8));
        _ = RefreshBluetoothAsync(_bluetoothRead, devices, allVisible);
    }

    private async Task RefreshBluetoothAsync(CancellationTokenSource request, AudioDeviceItemViewModel[] devices, bool includeSignal)
    {
        var watcher = _audioRenderDeviceWatcher;
        try
        {
            var ids = Array.ConvertAll(devices, device => device.Id);
            var wirelessHeadsets = devices.Where(d => d.Endpoint.XboxModel is XboxHeadsetModel.Wireless1944 or XboxHeadsetModel.Wireless2065)
                .Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var telemetry = await Task.Run(() => BluetoothBatteryReader.ReadAsync(ids, request.Token, wirelessHeadsets, includeSignal), request.Token);
            if (!request.IsCancellationRequested && watcher == _audioRenderDeviceWatcher)
            {
                var now = Environment.TickCount64;
                foreach (var device in devices)
                {
                    telemetry.TryGetValue(device.Id, out var reading);
                    if (!AudioDevices.Contains(device)) continue;
                    device.UpdateBluetoothTelemetry(reading, now, BluetoothFreshnessMilliseconds);
                    if (device == SelectedAudioDevice) _nextSelectedBluetoothRead = now + BluetoothReadIntervalMilliseconds;
                }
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
            RefreshBluetoothIfDue();
        }
    }

    private void RefreshAccessoryIfDue()
    {
        if (IsAudioDeviceSwitchPending || IsEarbudSpatialAudioPending || _accessoryRead is not null || _earbudCommand is not null ||
            Environment.TickCount64 < _nextAccessoryRead || _audioRenderLifetime is not { IsCancellationRequested: false } lifetime ||
            SelectedAudioDevice is not { Endpoint: { AccessoryDriver: { UsesLiveAccessoryStatus: true } driver,
                BluetoothContainer: Guid container } } selected || _audioPlayerService.OwnsHeadTrackingTransport(selected.Id))
            return;

        _accessoryRead = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _ = WatchAccessoryAsync(selected, driver, container, _accessoryRead);
    }

    private async Task WatchAccessoryAsync(AudioDeviceItemViewModel device, IPlaybackAccessoryDriver driver, Guid container,
        CancellationTokenSource request)
    {
        var token = request.Token;
        var progress = new Progress<PlaybackAccessorySnapshot>(snapshot =>
        {
            if (_accessoryRead != request || token.IsCancellationRequested || SelectedAudioDevice != device)
                return;
            device.AcceptAccessorySnapshot(snapshot, Environment.TickCount64, BluetoothFreshnessMilliseconds);
        });
        try { await Task.Run(() => driver.WatchAsync(container, progress, token), token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to read Bluetooth accessory details.", error); }
        finally
        {
            _accessoryRead = null;
            request.Dispose();
            if (token.IsCancellationRequested) RefreshAccessoryIfDue();
            else
            {
                if (SelectedAudioDevice == device)
                {
                    if (device.Endpoint.AirPods.HasValue) device.AccessoryDetails = null;
                    else device.ClearAccessoryPlacement();
                }
                _nextAccessoryRead = Environment.TickCount64 + (device.Endpoint.AirPods.HasValue ? 15_000 : 2_000);
            }
        }
    }

    internal EarbudNoiseWearRequirement SelectedEarbudNoiseWearRequirement
    {
        get
        {
            if (SelectedAudioDevice is not { AccessoryDetails: { NoiseCancellation: not null } status } device)
                return EarbudNoiseWearRequirement.None;
            if (device.ListeningModes.Count > 0) return EarbudNoiseWearRequirement.None;
            if (Environment.TickCount64 - device.AccessoryUpdatedAt >= BluetoothFreshnessMilliseconds)
                return EarbudNoiseWearRequirement.WaitingForStatus;
            return GetEarbudNoiseWearRequirement(device, status);
        }
    }

    private static EarbudNoiseWearRequirement GetEarbudNoiseWearRequirement(AudioDeviceItemViewModel device, PlaybackAccessorySnapshot status)
    {
        var model = status.Model ?? device.ReportedEarbudFinish?.Model ?? GalaxyBudsModels.FromDeviceName(device.Title);
        if (SamsungBudsProtocol.CanEnableNoiseCancellation(model, status.Left.Placement, status.Right.Placement, status.NoiseControlsWithOneEarbud))
            return EarbudNoiseWearRequirement.None;
        if (status.Left.Placement is null || status.Right.Placement is null)
            return EarbudNoiseWearRequirement.WaitingForStatus;
        return status.NoiseControlsWithOneEarbud == false ? EarbudNoiseWearRequirement.WearBoth : EarbudNoiseWearRequirement.WearOne;
    }

    internal bool CanEnableSelectedEarbudNoiseCancellation => CanSetSelectedEarbudNoiseCancellation(true);

    internal bool CanSetSelectedEarbudNoiseCancellation(bool enabled) =>
        _audioOutputMenuOpen && !IsAudioDeviceSwitchPending && !IsEarbudSpatialAudioPending && _earbudCommand is null &&
        _audioRenderLifetime is not null &&
        SelectedAudioDevice is { AccessoryDetails.NoiseCancellation: not null,
            Endpoint: { AccessoryDriver: not null, BluetoothContainer: not null } } &&
        (!enabled || SelectedEarbudNoiseWearRequirement == EarbudNoiseWearRequirement.None);

    internal async Task<bool> SetSelectedEarbudNoiseCancellationAsync(bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (SelectedAudioDevice?.ListeningModes.Count > 0)
            return await SetSelectedListeningModeAsync(enabled ? HeadsetListeningMode.NoiseCancellation : HeadsetListeningMode.Off, token);
        if (!CanSetSelectedEarbudNoiseCancellation(enabled) || _audioRenderLifetime is not { } lifetime ||
            SelectedAudioDevice is not { Endpoint: { AccessoryDriver: { } driver, BluetoothContainer: Guid container } } selected)
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        _earbudCommand = request;
        PendingHeadsetDevice = selected;
        try
        {
            CancelAccessoryWatch();
            using var pausedTransport = _audioPlayerService.PauseHeadTrackingTransport(selected.Id);
            var applied = await Task.Run(async () => await driver.SetNoiseCancellationAsync(container, enabled, request.Token), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (SelectedAudioDevice != selected || applied is not { } result)
                return false;

            // The command connection obtains its own wear status. The user can remove a bud
            // while the watch is handing over the transport, even after the initial UI check.
            selected.AcceptAccessorySnapshot(result, Environment.TickCount64, BluetoothFreshnessMilliseconds);
            return result.NoiseCancellation == enabled &&
                (!enabled || GetEarbudNoiseWearRequirement(selected, result) == EarbudNoiseWearRequirement.None);
        }
        finally
        {
            _earbudCommand = null;
            PendingHeadsetDevice = null;
            _nextAccessoryRead = 0;
            RefreshAccessoryIfDue();
        }
    }

    internal async Task<bool> SetSelectedListeningModeAsync(HeadsetListeningMode mode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_audioOutputMenuOpen || IsAudioDeviceSwitchPending || IsEarbudSpatialAudioPending ||
            _earbudCommand is not null || _audioRenderLifetime is not { } lifetime ||
            SelectedAudioDevice is not { AccessoryDetails.ListeningMode: not null,
                Endpoint: { BluetoothContainer: Guid container, AccessoryDriver: { } driver } } selected ||
            !selected.ListeningModes.Contains(mode))
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        _earbudCommand = request;
        PendingHeadsetDevice = selected;
        try
        {
            if (!await driver.SetListeningModeAsync(container, mode, request.Token) ||
                request.IsCancellationRequested || !ReferenceEquals(selected, SelectedAudioDevice))
                return false;
            var confirmed = await driver.ReadAsync(container, default, request.Token);
            if (confirmed is not { ListeningMode: not null } snapshot ||
                request.IsCancellationRequested || !ReferenceEquals(selected, SelectedAudioDevice))
                return false;
            selected.AcceptAccessorySnapshot(snapshot, Environment.TickCount64, BluetoothFreshnessMilliseconds);
            return snapshot.ListeningMode == mode;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error))
        {
            AppLog.Error("Unable to apply the selected headset listening mode.", error);
            return false;
        }
        finally
        {
            _earbudCommand = null;
            PendingHeadsetDevice = null;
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
            RefreshAccessoryIfDue();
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
