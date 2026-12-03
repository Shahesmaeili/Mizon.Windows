using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private static readonly List<string> Properties = [ContainerProperty];
    private static readonly RfcommServiceId ConfigurationService = RfcommServiceId.FromUuid(new Guid("2E73A4AD-332D-41FC-90E2-16BEF06523F2"));
    private static readonly SemaphoreSlim Channel = new(1, 1);

    internal static async Task<PlaybackAccessorySnapshot?> ReadAsync(Guid container, bool? setNoiseCancellation, CancellationToken token)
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
            var services = await headset.GetRfcommServicesForIdAsync(ConfigurationService, BluetoothCacheMode.Cached)
                .AsTask(deadline).ConfigureAwait(false);
            if (services.Error != BluetoothError.Success || services.Services.Count != 1) return null;

            using var service = services.Services[0];
            using var socket = new StreamSocket();
            await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(deadline).ConfigureAwait(false);
            using var input = socket.InputStream.AsStreamForRead();
            using var output = new DataWriter(socket.OutputStream);
            var header = new byte[3];
            var body = new byte[1024];
            for (var packet = 0; packet < 48; packet++)
            {
                await input.ReadExactlyAsync(header.AsMemory(0, 1), deadline).ConfigureAwait(false);
                if (header[0] != SamsungBudsProtocol.Start) continue;
                await input.ReadExactlyAsync(header.AsMemory(1, 2), deadline).ConfigureAwait(false);
                var framing = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                var size = (framing & 0x3FF) + 1;
                await input.ReadExactlyAsync(body.AsMemory(0, size), deadline).ConfigureAwait(false);
                if ((framing & 0x2000) != 0 || !SamsungBudsProtocol.IsValidBody(body.AsSpan(0, size))) continue;
                var payload = body.AsSpan(1, size - 4);

                if (snapshot is null && body[0] == SamsungBudsProtocol.Status)
                {
                    snapshot = SamsungBudsProtocol.ReadStatus(payload);
                    if (snapshot is not { } current) continue;
                    if (setNoiseCancellation is bool wanted)
                    {
                        if (current.NoiseCancellation == wanted) return current;
                        if (current.NoiseCancellation is null) return null;
                        await SendAsync(output, SamsungBudsProtocol.NoiseMode, wanted ? (byte)1 : (byte)0, deadline).ConfigureAwait(false);
                    }
                    else
                        await SendAsync(output, SamsungBudsProtocol.Diagnostics, null, deadline).ConfigureAwait(false);
                }
                else if (snapshot is { } status)
                {
                    if (setNoiseCancellation is null && body[0] == SamsungBudsProtocol.Diagnostics)
                        return SamsungBudsProtocol.WithDiagnostics(status, payload);
                    if (setNoiseCancellation is bool wanted && NoiseConfirmation(body[0], payload) == wanted)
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

    private static bool? NoiseConfirmation(byte command, ReadOnlySpan<byte> payload) => command switch
    {
        SamsungBudsProtocol.NoiseModeUpdate when !payload.IsEmpty => SamsungBudsProtocol.ReadNoiseMode(payload[0]),
        SamsungBudsProtocol.Acknowledgment when payload.Length >= 2 && payload[0] == SamsungBudsProtocol.NoiseMode =>
            SamsungBudsProtocol.ReadNoiseMode(payload[1]),
        _ => null
    };

    private static async Task SendAsync(DataWriter output, byte command, byte? value, CancellationToken token)
    {
        output.WriteBytes(SamsungBudsProtocol.Request(command, value));
        await output.StoreAsync().AsTask(token).ConfigureAwait(false);
        await output.FlushAsync().AsTask(token).ConfigureAwait(false);
    }
}
