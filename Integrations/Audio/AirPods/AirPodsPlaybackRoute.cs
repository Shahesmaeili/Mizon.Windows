using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// The playback graph owns the accessory pipe. The Windows service owns the radio.
internal sealed class AirPodsPlaybackRoute(string outputId, Guid container)
{
    private static readonly Lock Gate = new();
    private static AirPodsPlaybackRoute? _active;
    private static Task _worker = Task.CompletedTask;
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private static readonly List<string> PairProperties = [Container, Address];

    private readonly CancellationTokenSource _stop = new();
    private Task _cancelling = Task.CompletedTask;
    private bool _connecting = true;
    private bool _connected;

    internal static event Action<Guid>? SessionChanged;

    internal static bool SupportsOutput(AudioRenderEndpoint endpoint) =>
        endpoint is { AirPods: AirPodsModel.AirPodsPro2UsbC, UsesUsbIpRadio: true, IsHandsFree: false,
            BluetoothContainer: Guid container } && container != Guid.Empty;

    internal static string? ReadConnection(string? id)
    {
        if (id is null) return null;
        lock (Gate)
        {
            if (_active is not { } route || !route.Matches(id)) return null;
            if (route._connected && AirPodsDriver.HasLiveSession(route.ContainerId)) return "connected";
            return route._connecting ? "connecting" : "available";
        }
    }

    private Guid ContainerId { get; } = container;
    private bool Matches(string? id) => string.Equals(outputId, id, StringComparison.OrdinalIgnoreCase);

    internal static Task Follow(string? id, AudioRenderEndpoint endpoint = default)
    {
        lock (Gate)
        {
            if (id is null || !SupportsOutput(endpoint)) id = null;
            if (_active is { } current)
            {
                if (id is not null && current.Matches(id) && current.ContainerId == endpoint.BluetoothContainer)
                    return _worker;
                current._cancelling = current._stop.CancelAsync();
            }
            _active = id is not null && endpoint.BluetoothContainer is Guid group ? new(id, group) : null;
            if (_active is { } next)
            {
                Task previous = _worker;
                _worker = Task.Run(() => next.RunAsync(previous));
            }
            return _worker;
        }
    }

    private async Task RunAsync(Task previous)
    {
        var token = _stop.Token;
        try
        {
            // The service accepts one client. Wait until the old connection
            // has disposed its pipe even when several outputs change quickly.
            await previous.ConfigureAwait(false);
            int retrySeconds = 2;
            bool reportFailure = true;
            while (!token.IsCancellationRequested)
            {
                bool hadSession = false;
                try
                {
                    lock (Gate) _connecting = true;
                    if (AirPodsServiceWire.IsRunning())
                    {
                        await using var session = await ConnectAsync(token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();

                        using (AirPodsDriver.Bind(ContainerId, AirPodsModel.AirPodsPro2UsbC, session))
                        {
                            lock (Gate) _connected = true;
                            hadSession = true;
                            retrySeconds = 2;
                            reportFailure = true;
                            SessionChanged?.Invoke(ContainerId);
                            AppLog.Information("AirPods accessory controls connected to the selected player output.");
                            await session.Completion.WaitAsync(token).ConfigureAwait(false);
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    if (reportFailure)
                        AppLog.Information($"AirPods accessory connection will retry ({error.GetType().Name}, 0x{error.HResult:X8}).");
                    reportFailure = false;
                }
                finally
                {
                    lock (Gate)
                    {
                        _connecting = false;
                        _connected = false;
                    }
                    if (hadSession) SessionChanged?.Invoke(ContainerId);
                }

                await Task.Delay(TimeSpan.FromSeconds(retrySeconds), token).ConfigureAwait(false);
                retrySeconds = Math.Min(20, retrySeconds * 2);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            Task cancellation;
            lock (Gate)
            {
                if (ReferenceEquals(_active, this)) _active = null;
                cancellation = _cancelling;
            }
            await cancellation.ConfigureAwait(false);
            _stop.Dispose();
        }
    }

    private async Task<AirPodsAapSession> ConnectAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var address = await FindAddressAsync(ContainerId, timeout.Token).ConfigureAwait(false);
        var packets = await AirPodsServicePackets.ConnectAsync(address, timeout.Token).ConfigureAwait(false);
        return await AirPodsAapSession.ConnectAsync(packets, timeout.Token).ConfigureAwait(false);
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
}
