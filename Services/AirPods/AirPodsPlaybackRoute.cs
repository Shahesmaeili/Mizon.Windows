using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Mizon.Windows.Services.AirPods;

// Lifetime belongs to playback. A page may start the route only from its
// confirmation button; observing device metadata cannot request a driver change.
internal sealed class AirPodsPlaybackRoute
{
    private static readonly Lock Gate = new();
    private static AirPodsPlaybackRoute? _active;
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Instance = "System.Devices.DeviceInstanceId";
    private static readonly List<string> PairProperties = [Container, Address];
    private static readonly List<string> OutputProperties = ["System.Devices.ContainerId", Instance, "System.Devices.ModelNumber"];

    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<bool> _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<DeviceInformation> _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _virtualOutput;
    private bool _restoring;

    internal static bool Available => AirPodsUsbIpTransport.IsAvailable || AirPodsServiceWire.IsRunning();
    internal static bool SupportsOutput(AudioRenderEndpoint endpoint) =>
        endpoint is { AirPods: AirPodsModel.AirPodsPro2UsbC, IsHandsFree: false } &&
        (endpoint.UsesUsbIpRadio ? AirPodsServiceWire.IsRunning() : AirPodsUsbIpTransport.IsAvailable);
    internal static bool IsActive { get { lock (Gate) return _active is not null; } }

    internal static bool IsConnectedOutput(string? id)
    {
        lock (Gate) return id is not null && _active?._virtualOutput is { } output &&
            string.Equals(output, id, StringComparison.OrdinalIgnoreCase);
    }

    internal static Task<DeviceInformation> StartAsync(DeviceInformation selected, Func<DeviceInformation, CancellationToken, Task> selectOutput, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (Gate)
        {
            if (!Available || _active is not null) throw new InvalidOperationException("AirPods radio access is unavailable.");
            var route = new AirPodsPlaybackRoute();
            _active = route;
            _ = Task.Run(() => route.RunAsync(selected, selectOutput, token));
            return route._connected.Task;
        }
    }

    internal static Task<bool> StopAsync()
    {
        lock (Gate)
        {
            if (_active is not { } route) return Task.FromResult(true);
            if (!route._restoring) route._stop.Cancel();
            return route._finished.Task;
        }
    }

    internal static Task<bool> StopForUserSelectionAsync(string outputId)
    {
        lock (Gate)
        {
            if (_active is not { } route || string.Equals(route._virtualOutput, outputId, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(true);
            return StopAsync();
        }
    }

    private async Task RunAsync(DeviceInformation selected, Func<DeviceInformation, CancellationToken, Task> selectOutput, CancellationToken setupToken)
    {
        Exception? failure = null;
        string stage = "validating the selected stereo endpoint";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, setupToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var token = timeout.Token;
            var endpoint = AudioRenderEndpoint.Read(selected);
            if (!SupportsOutput(endpoint) || endpoint.BluetoothContainer is not Guid before || !selected.IsEnabled)
                throw new IOException("The selected output is not a supported AirPods stereo endpoint.");

            var address = await FindAddressAsync(before, token).ConfigureAwait(false);
            if (endpoint.UsesUsbIpRadio)
            {
                stage = "connecting to the installed AirPods service";
                var service = await AirPodsServicePackets.ConnectAsync(address, token).ConfigureAwait(false);
                await BindAndWaitAsync(service, selected, before).ConfigureAwait(false);
                return;
            }

            if (selected.Properties.GetValueOrDefault(Instance) is not string instance)
                throw new IOException("The physical Bluetooth adapter could not be located.");
            var physical = AirPodsRadioBinding.FindPhysicalRadio(instance)
                ?? throw new IOException("The selected headset is not on the supported physical Bluetooth adapter.");
            stage = "preparing USB/IP and the recovery lease";
            await using var recovery = await AirPodsRadioLease.TakeAsync(physical, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // The packet transport owns the loopback attachment. Its disposal
            // precedes recovery, on every failure, close and cancellation.
            DeviceInformation? device = null;
            Guid container = default;
            async Task PrepareStereoAsync(CancellationToken setup)
            {
                stage = "waiting for the paired AirPods to reconnect";
                AppLog.Information("AirPods virtual radio is ready for the selected headset to reconnect.");
                (device, container) = await FindVirtualOutputAsync(address, setup).ConfigureAwait(false);
                stage = "selecting the virtual stereo endpoint";
                await selectOutput(device, setup).ConfigureAwait(false);
                stage = "opening the accessory channel";
            }

            stage = "starting the local radio transport";
            var packets = await AirPodsUsbIpTransport.ConnectAsync(physical, address, recovery.Controller, PrepareStereoAsync, token).ConfigureAwait(false);
            if (device is null || container == Guid.Empty)
            {
                await packets.DisposeAsync().ConfigureAwait(false);
                throw new IOException("Stereo preparation did not complete.");
            }
            await BindAndWaitAsync(packets, device, container).ConfigureAwait(false);

            async Task BindAndWaitAsync(IAirPodsAapPackets transport, DeviceInformation output, Guid group)
            {
                stage = "confirming the headset session";
                await using var session = await AirPodsAapSession.ConnectAsync(transport, token).ConfigureAwait(false);
                using var binding = AirPodsDriver.Bind(group, AirPodsModel.AirPodsPro2UsbC, session);
                lock (Gate) _virtualOutput = output.Id;
                token.ThrowIfCancellationRequested();
                stage = "maintaining the selected AirPods session";
                AppLog.Information("AirPods accessory controls connected to the selected player output.");
                _connected.TrySetResult(output);
                try { await session.Completion.WaitAsync(_stop.Token).ConfigureAwait(false); }
                finally
                {
                    lock (Gate) { _virtualOutput = null; _restoring = true; }
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
            if (error is not OperationCanceledException)
                AppLog.Information($"AirPods playback connection ended while {stage} ({error.GetType().Name}, 0x{error.HResult:X8}).");
        }
        finally
        {
            lock (Gate)
            {
                _restoring = true;
                if (ReferenceEquals(_active, this)) _active = null;
            }
            if (failure is OperationCanceledException canceled) _connected.TrySetCanceled(canceled.CancellationToken);
            else if (failure is not null) _connected.TrySetException(failure);
            _stop.Dispose();
            _finished.TrySetResult(failure is not AirPodsRestoreException);
        }
    }

    private static async Task<ulong> FindAddressAsync(Guid container, CancellationToken token)
    {
        var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), PairProperties,
            DeviceInformationKind.AssociationEndpoint).AsTask(token).ConfigureAwait(false);
        ulong result = 0;
        foreach (var paired in devices)
        {
            if (!Equals(paired.Properties.GetValueOrDefault(Container), container) ||
                !BluetoothRadioAddress.TryCreate(paired.Properties.GetValueOrDefault(Address), 0, out var identity))
                continue;
            if (result != 0 && result != identity.Value) throw new IOException("The selected AirPods identity is ambiguous.");
            result = identity.Value;
        }
        return result != 0 ? result : throw new IOException("The selected AirPods pairing is unavailable.");
    }

    private static async Task<(DeviceInformation Device, Guid Container)> FindVirtualOutputAsync(ulong address, CancellationToken token)
    {
        while (true)
        {
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), OutputProperties)
                .AsTask(token).ConfigureAwait(false);
            foreach (var output in outputs)
            {
                if (!output.IsEnabled || AudioRenderEndpoint.Read(output) is not { UsesUsbIpRadio: true, IsHandsFree: false,
                        AirPods: AirPodsModel.AirPodsPro2UsbC, BluetoothContainer: Guid container }) continue;
                try
                {
                    if (await FindAddressAsync(container, token).ConfigureAwait(false) == address) return (output, container);
                }
                catch (IOException) { /* Windows is still enumerating the paired endpoint. */ }
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
        }
    }
}
