#if MIZON_PRIVATE_AIRPODS_RADIO
using System;
using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using WPods.Service;

namespace Mizon.Windows.Services.AirPods;

// Private hardware build. Windows owns pairing, encryption, and the A2DP endpoint.
// One lease exposes only AAP on the selected paired address to the in-process player.
internal sealed class AirPodsRadioPackets : IAirPodsAapPackets
{
    private readonly AirPodsUsbIpController _controller;
    private readonly WinUsbDevice _device;
    private readonly HciProxy _host;
    private readonly RadioLink _radio;
    private readonly int _port;
    private readonly Task _forward;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<byte[]> _received = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32)
    {
        SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
    });
    private AapChannel? _accessory;
    private Task? _receive;
    private int _disposed;

    private AirPodsRadioPackets(AirPodsUsbIpController controller, int port, WinUsbDevice device,
        TcpClient client, ulong address)
    {
        _controller = controller;
        _port = port;
        _device = device;
        _host = new HciProxy(address);
        _radio = new RadioLink(client, device, _host);
        _forward = Task.Factory.StartNew(_radio.Run, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal static async Task<IAirPodsAapPackets> ConnectAsync(string instance, ulong address,
        AirPodsUsbIpController controller, Func<CancellationToken, Task> prepareStereo, CancellationToken token)
    {
        WinUsbDevice? device = await OpenDeviceAsync(instance, token).ConfigureAwait(false);
        AirPodsRadioPackets? result = null;
        TcpClient? client = null;
        int port = 0;
        try
        {
            string bus = "1-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            byte[] descriptors = UsbIp.DeviceInfo(bus, device.DeviceDescriptor, device.ConfigDescriptor, device.Speed);
            (client, port) = await AirPodsKernelImport.AttachAsync(controller, bus, descriptors, token).ConfigureAwait(false);
            result = new(controller, port, device, client, address);
            device = null;
            client = null;
            port = 0;
            await result.OpenAccessoryAsync(address, prepareStereo, token).ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (result is not null) await result.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            client?.Dispose();
            try { if (port > 0) controller.Detach(port); }
            finally { device?.Dispose(); }
        }
    }

    private static async Task<WinUsbDevice> OpenDeviceAsync(string instance, CancellationToken token)
    {
        string path = @"\\?\" + instance.Replace('\\', '#') + "#{a5dcbf10-6530-11d2-901f-00c04fb951ed}";
        string serial = "MIZON" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance)).AsSpan(0, 5));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            limit.Token.ThrowIfCancellationRequested();
            try { return WinUsbDevice.Open(path, function: false, serial); }
            catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3 or 433 or 1167)
            {
                await Task.Delay(200, limit.Token).ConfigureAwait(false);
            }
        }
    }

    private async Task OpenAccessoryAsync(ulong address, Func<CancellationToken, Task> prepareStereo, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(100));
        Task setup = PrepareAsync();
        if (await Task.WhenAny(setup, _forward).ConfigureAwait(false) == _forward)
        {
            await limit.CancelAsync().ConfigureAwait(false);
            try { await setup.ConfigureAwait(false); }
            catch (OperationCanceledException) when (limit.IsCancellationRequested) { }
            await _forward.ConfigureAwait(false);
            throw new IOException("The virtual Bluetooth radio disconnected during setup.");
        }
        await setup.ConfigureAwait(false);
        _receive = Task.Factory.StartNew(ReadHeadset, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _ = FinishWhenRadioStopsAsync();

        async Task PrepareAsync()
        {
            await prepareStereo(limit.Token).ConfigureAwait(false);
            while (!_host.AclUp(address)) await Task.Delay(200, limit.Token).ConfigureAwait(false);
            var (_, channel) = await _host.OpenAsync(address, limit.Token).ConfigureAwait(false);
            limit.Token.ThrowIfCancellationRequested();
            if (channel is null || !_host.IsEncryptedHeadset(channel))
                throw new IOException("The selected headset has no encrypted accessory channel.");
            _accessory = channel;
        }
    }

    private async Task FinishWhenRadioStopsAsync()
    {
        try { await _forward.ConfigureAwait(false); }
        catch (Exception error) { _received.Writer.TryComplete(error); }
        finally
        {
            _received.Writer.TryComplete();
            try { await _stop.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
        }
    }

    private void ReadHeadset()
    {
        try
        {
            var channel = _accessory!;
            bool waitingForHandshake = true;
            foreach (var message in channel.Messages.GetConsumingEnumerable(_stop.Token))
            {
                channel.Sent(message);
                if (message.Length == 0) continue;
                if (message[0] == Protocol.AapEnded) break;
                if (message[0] != Protocol.AapData) continue;
                if (!_host.IsEncryptedHeadset(channel)) break;
                var payload = message.AsSpan(1);
                if (payload.Length is < 4 or > 1024 || payload[0] != 4 || payload[1] != 0) continue;
                bool isMotion = payload is [4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, ..];
                bool isStatus = payload is [4, 0, 4, 0, 4, 0, ..] or [4, 0, 4, 0, 9, 0, 0x0d, ..];
                if (!waitingForHandshake && !isStatus && !isMotion) continue;
                waitingForHandshake = false;
                // A delayed UI may miss an orientation update. Preserve battery and command confirmations.
                if (!_received.Writer.TryWrite(message) && !isMotion)
                    _received.Writer.WriteAsync(message, _stop.Token).AsTask().GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { _received.Writer.TryComplete(error); }
        finally { _received.Writer.TryComplete(); }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token)
    {
        if (!await _received.Reader.WaitToReadAsync(token).ConfigureAwait(false)) return 0;
        var message = await _received.Reader.ReadAsync(token).ConfigureAwait(false);
        if (packet.Length < message.Length - 1) throw new InvalidDataException("The accessory packet exceeded the read buffer.");
        message.AsMemory(1).CopyTo(packet);
        return message.Length - 1;
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_accessory is null || packet.Length is < 1 or > 1024 || !_host.TrySendHeadset(_accessory, packet.Span))
            throw new IOException("The accessory channel is closed.");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            try { if (_accessory is not null) _host.Close(_accessory); }
            finally
            {
                try { _controller.Detach(_port); }
                finally { _radio.Dispose(); }
            }
        }
        finally
        {
            try { if (_receive is not null) await _receive.ConfigureAwait(false); }
            finally
            {
                try { await _forward.ConfigureAwait(false); }
                finally { _device.Dispose(); _stop.Dispose(); }
            }
        }
    }
}
#endif
