using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace Mizon.Windows.Services;

internal static class SamsungBudsReader
{
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private const int AddressInUse = unchecked((int)0x80072740);
    private static readonly List<string> Properties = [ContainerProperty];
    private static readonly RfcommServiceId ModernService = RfcommServiceId.FromUuid(new Guid("2E73A4AD-332D-41FC-90E2-16BEF06523F2"));
    private static readonly RfcommServiceId LegacyService = RfcommServiceId.FromUuid(new Guid("00001102-0000-1000-8000-00805F9B34FD"));
    private static readonly RfcommServiceId[] ConfigurationServices = [ModernService, RfcommServiceId.SerialPort, LegacyService];
    private static readonly SemaphoreSlim Channel = new(1, 1);

    internal static async Task<PlaybackAccessorySnapshot?> ReadAsync(Guid container, bool? setNoiseCancellation, CancellationToken token,
        IProgress<PlaybackAccessorySnapshot>? progress = null)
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
            for (var packet = 0; packet < 48; packet++)
            {
                await input.ReadExactlyAsync(header.AsMemory(0, 1), deadline).ConfigureAwait(false);
                if (header[0] != (legacy ? SamsungBudsProtocol.LegacyStart : SamsungBudsProtocol.Start)) continue;
                await input.ReadExactlyAsync(header.AsMemory(1, 2), deadline).ConfigureAwait(false);
                var framing = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                var size = (legacy ? header[2] : framing & 0x3FF) + 1;
                await input.ReadExactlyAsync(body.AsMemory(0, size), deadline).ConfigureAwait(false);
                if ((!legacy && (framing & 0x2000) != 0) || !SamsungBudsProtocol.IsValidBody(body.AsSpan(0, size), legacy)) continue;
                var payload = body.AsSpan(1, size - 4);

                if (snapshot is null && body[0] == SamsungBudsProtocol.Status)
                {
                    snapshot = SamsungBudsProtocol.ReadStatus(payload, hint, legacy);
                    if (snapshot is not { } current) continue;
                    if (setNoiseCancellation is bool wanted)
                    {
                        if (current.NoiseCancellation == wanted) return current;
                        if (current.NoiseCancellation is null) return null;
                        var command = current.Model == GalaxyBudsModel.BudsLive
                            ? SamsungBudsProtocol.LiveNoiseReduction : SamsungBudsProtocol.NoiseMode;
                        await SendAsync(output, command, wanted ? (byte)1 : (byte)0, legacy, deadline).ConfigureAwait(false);
                    }
                    else
                    {
                        progress?.Report(current);
                        await SendAsync(output, SamsungBudsProtocol.Diagnostics, null, legacy, deadline).ConfigureAwait(false);
                    }
                }
                else if (snapshot is { } status)
                {
                    if (setNoiseCancellation is null && body[0] == SamsungBudsProtocol.Diagnostics)
                        return SamsungBudsProtocol.WithDiagnostics(status, payload);
                    if (setNoiseCancellation is bool wanted && NoiseConfirmation(body[0], payload, status.Model) == wanted)
                        return status with { NoiseCancellation = wanted };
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
            if (acquired) Channel.Release();
        }
        return setNoiseCancellation is null ? snapshot : null;
    }

    private static bool? NoiseConfirmation(byte command, ReadOnlySpan<byte> payload, GalaxyBudsModel? model)
    {
        var live = model == GalaxyBudsModel.BudsLive;
        var request = live ? SamsungBudsProtocol.LiveNoiseReduction : SamsungBudsProtocol.NoiseMode;
        var update = live ? SamsungBudsProtocol.LiveNoiseReductionUpdate : SamsungBudsProtocol.NoiseModeUpdate;
        byte? mode = command == update && !payload.IsEmpty ? payload[0] :
            command == SamsungBudsProtocol.Acknowledgment && payload.Length >= 2 && payload[0] == request ? payload[1] : null;
        if (mode is not byte value || (live && value > 1)) return null;
        return SamsungBudsProtocol.ReadNoiseMode(value);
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
