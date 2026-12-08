using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Features.Music.Playback;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace Mizon.Windows.Integrations.Audio.GalaxyBuds;

internal static class SamsungBudsReader
{
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private const int AddressInUse = unchecked((int)0x80072740);
    private static readonly List<string> Properties = [ContainerProperty];
    private static readonly RfcommServiceId ModernService = RfcommServiceId.FromUuid(new Guid("2E73A4AD-332D-41FC-90E2-16BEF06523F2"));
    private static readonly RfcommServiceId StandardBudsService = RfcommServiceId.FromUuid(new Guid("00001101-0000-1000-8000-00805F9B34FB"));
    private static readonly RfcommServiceId LegacyService = RfcommServiceId.FromUuid(new Guid("00001102-0000-1000-8000-00805F9B34FD"));
    private static readonly RfcommServiceId[] ConfigurationServices = [ModernService, StandardBudsService, LegacyService, RfcommServiceId.SerialPort];
    private static readonly SemaphoreSlim Channel = new(1, 1);

    internal static Task<PlaybackAccessorySnapshot?> ReadAsync(Guid container, bool? setNoiseCancellation, CancellationToken token,
        IProgress<PlaybackAccessorySnapshot>? progress = null) =>
        RunAsync(container, setNoiseCancellation, watch: false, token, progress);

    internal static Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
        HeadTrackingPose? pose = null) =>
        RunAsync(container, null, watch: true, token, progress, pose);

    private static async Task<PlaybackAccessorySnapshot?> RunAsync(Guid container, bool? setNoiseCancellation, bool watch,
        CancellationToken token, IProgress<PlaybackAccessorySnapshot>? progress, HeadTrackingPose? pose = null)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(4));
        var deadline = budget.Token;
        var acquired = false;
        PlaybackAccessorySnapshot? snapshot = null;
        try
        {
            await Channel.WaitAsync(deadline).ConfigureAwait(false);
            acquired = true;
            var paired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                Properties, DeviceInformationKind.AssociationEndpoint).AsTask(deadline).ConfigureAwait(false);
            var match = paired.FirstOrDefault(device =>
                device.Properties.TryGetValue(ContainerProperty, out var value) && value is Guid id && id == container);
            if (match is null) return null;
            using var headset = await BluetoothDevice.FromIdAsync(match.Id).AsTask(deadline).ConfigureAwait(false);
            if (headset is null) return null;
            var hint = GalaxyBudsModels.FromDeviceName(match.Name);
            var (candidate, legacy) = await FindServiceAsync(headset, deadline).ConfigureAwait(false);
            if (candidate is null) return null;
            using var service = candidate;
            using var socket = await OpenSocketAsync(service, deadline).ConfigureAwait(false);
            using var input = socket.InputStream.AsStreamForRead();
            using var output = new DataWriter(socket.OutputStream);
            var header = new byte[3];
            var body = new byte[1024];
            Task? diagnosticsRefresh = null;
            byte? originalSpatialMode = null;
            var noiseSent = false;
            try
            {
                while (true)
                {
                    await input.ReadExactlyAsync(header.AsMemory(0, 1), deadline).ConfigureAwait(false);
                    if (header[0] != (legacy ? SamsungBudsProtocol.LegacyStart : SamsungBudsProtocol.Start)) continue;
                    await input.ReadExactlyAsync(header.AsMemory(1, 2), deadline).ConfigureAwait(false);
                    var framing = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                    var size = (legacy ? header[2] : framing & 0x3FF) + 1;
                    await input.ReadExactlyAsync(body.AsMemory(0, size), deadline).ConfigureAwait(false);
                    if ((!legacy && (framing & 0x2000) != 0) || !SamsungBudsProtocol.IsValidBody(body.AsSpan(0, size), legacy)) continue;
                    var command = body[0];
                    var payload = body.AsSpan(1, size - 4);

                    if (SamsungBudsProtocol.ApplyStatus(command, payload, snapshot, hint, legacy) is { } current)
                    {
                        SamsungCaseChargeCache.RecordStatus(container, current, Environment.TickCount64);
                        var initialize = snapshot is null;
                        snapshot = current;
                        if (setNoiseCancellation is bool wanted)
                        {
                            // Wait for this connection's full status before a write.
                            // A later placement notification can invalidate the pending
                            // request even when firmware keeps the configured mode on.
                            if ((noiseSent || command == SamsungBudsProtocol.Status) &&
                                !SamsungBudsProtocol.AllowsNoiseCommand(current, wanted)) return current;
                            if (command != SamsungBudsProtocol.Status) continue;
                            if (current.NoiseCancellation == wanted) return current;
                            if (current.NoiseCancellation is null) return null;
                            if (noiseSent) continue;
                            await SendAsync(output, current.Model == GalaxyBudsModel.BudsLive
                                ? SamsungBudsProtocol.LiveNoiseReduction : SamsungBudsProtocol.NoiseMode,
                                wanted ? (byte)1 : (byte)0, legacy, deadline).ConfigureAwait(false);
                            noiseSent = true;
                        }
                        else
                        {
                            progress?.Report(current);
                            if (watch && diagnosticsRefresh is not null || !watch && !initialize) continue;
                            if (pose is not null)
                            {
                                if (command != SamsungBudsProtocol.Status) continue;
                                if (!SamsungBudsProtocol.SupportsHeadTracking(current.Model) || payload.Length < 36 || payload[35] > 1)
                                    return snapshot;
                                originalSpatialMode = payload[35];
                                await SendAsync(output, SamsungBudsProtocol.SpatialMode, 1, legacy, deadline).ConfigureAwait(false);
                                await SendAsync(output, SamsungBudsProtocol.SpatialControl, SamsungBudsProtocol.SpatialAttach, legacy, deadline).ConfigureAwait(false);
                            }
                            await SendAsync(output, SamsungBudsProtocol.Diagnostics, null, legacy, deadline).ConfigureAwait(false);
                            if (!watch) continue;
                            budget.CancelAfter(Timeout.InfiniteTimeSpan);
                            diagnosticsRefresh = RefreshDiagnosticsAsync(output, legacy, budget, pose is not null);
                        }
                        continue;
                    }

                    if (pose is not null && command == SamsungBudsProtocol.SpatialData)
                    {
                        if (SamsungBudsProtocol.TryReadHeadRotation(payload, out var orientation)) pose.Update(orientation);
                        else if (!payload.IsEmpty && payload[0] is 34 or 36) pose.Pause();
                        continue;
                    }
                    if (snapshot is not { } status) continue;
                    if (setNoiseCancellation is null && command == SamsungBudsProtocol.Diagnostics)
                    {
                        snapshot = SamsungBudsProtocol.WithDiagnostics(status, payload);
                        if (!watch) return snapshot;
                        progress?.Report(snapshot.Value);
                    }
                    else if (SamsungBudsProtocol.ApplyNoiseConfirmation(command, payload, status) is { } confirmed)
                    {
                        snapshot = confirmed;
                        if (setNoiseCancellation is bool wanted)
                        {
                            if (noiseSent && (confirmed.NoiseCancellation == wanted ||
                                !SamsungBudsProtocol.AllowsNoiseCommand(confirmed, wanted))) return confirmed;
                        }
                        else progress?.Report(confirmed);
                    }
                }
            }
            finally
            {
                if (diagnosticsRefresh is not null)
                {
                    budget.Cancel();
                    await diagnosticsRefresh.ConfigureAwait(false);
                }
                if (originalSpatialMode is byte restore)
                {
                    pose!.Pause();
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
                    try
                    {
                        await SendAsync(output, SamsungBudsProtocol.SpatialControl, SamsungBudsProtocol.SpatialDetach, legacy, cleanup.Token).ConfigureAwait(false);
                        await SendAsync(output, SamsungBudsProtocol.SpatialMode, restore, legacy, cleanup.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error)) { }
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error))
        {
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            if (acquired)
            {
                try { SamsungCaseChargeCache.EndReporting(container); }
                finally { Channel.Release(); }
            }
        }
        return setNoiseCancellation is null ? snapshot : null;
    }

    private static async Task RefreshDiagnosticsAsync(DataWriter output, bool legacy, CancellationTokenSource session, bool spatial)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(spatial ? 2 : 12));
        var ticks = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(session.Token).ConfigureAwait(false))
            {
                using var writeDeadline = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
                writeDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                if (spatial)
                    await SendAsync(output, SamsungBudsProtocol.SpatialControl, SamsungBudsProtocol.SpatialKeepAlive, legacy, writeDeadline.Token).ConfigureAwait(false);
                if (!spatial || ++ticks % 6 == 0)
                    await SendAsync(output, SamsungBudsProtocol.Diagnostics, null, legacy, writeDeadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { session.Cancel(); }
        catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error)) { session.Cancel(); }
    }

    private static async Task<(RfcommDeviceService? Service, bool Legacy)> FindServiceAsync(BluetoothDevice headset, CancellationToken token)
    {
        foreach (var id in ConfigurationServices)
        {
            var result = await headset.GetRfcommServicesForIdAsync(id, BluetoothCacheMode.Cached).AsTask(token).ConfigureAwait(false);
            if (result.Error == BluetoothError.Success && result.Services.Count == 1)
                return (result.Services[0], id == LegacyService);
            foreach (var unused in result.Services) unused.Dispose();
        }
        return (null, false);
    }

    private static async Task<StreamSocket> OpenSocketAsync(RfcommDeviceService service, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            var socket = new StreamSocket();
            try
            {
                await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(token).ConfigureAwait(false);
                return socket;
            }
            catch (COMException error) when (error.HResult == AddressInUse && attempt == 0)
            {
                socket.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(250), token).ConfigureAwait(false);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    private static async Task SendAsync(DataWriter output, byte command, byte? value, bool legacy, CancellationToken token)
    {
        output.WriteBytes(SamsungBudsProtocol.Request(command, value, legacy));
        await output.StoreAsync().AsTask(token).ConfigureAwait(false);
        await output.FlushAsync().AsTask(token).ConfigureAwait(false);
    }
}
