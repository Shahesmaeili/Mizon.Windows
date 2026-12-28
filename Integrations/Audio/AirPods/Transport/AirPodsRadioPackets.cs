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

namespace Mizon.Windows.Integrations.Audio.AirPods;

// Private hardware build. Windows owns pairing, encryption, and the A2DP endpoint.
// One lease exposes only AAP on the selected paired address to the in-process player.
internal sealed class AirPodsRadioPackets : IAsyncDisposable
{
    private readonly AirPodsUsbIpController _controller;
    private readonly WinUsbDevice _device;
    private readonly HciProxy _host;
    private readonly RadioLink _radio;
    private readonly int _port;
    private readonly Task _forward;
    private int _disposed;
    internal Task Completion => _forward;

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
        var radio = await StartAsync(instance, address, controller, token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(100));
            var stereo = prepareStereo(timeout.Token);
            if (await Task.WhenAny(stereo, radio.Completion).ConfigureAwait(false) == radio.Completion)
            {
                await timeout.CancelAsync().ConfigureAwait(false);
                try { await stereo.ConfigureAwait(false); }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
                throw new IOException("The virtual Bluetooth radio disconnected during setup.");
            }
            await stereo.ConfigureAwait(false);
            return await radio.OpenAccessoryAsync(address, token, ownsRadio: true).ConfigureAwait(false);
        }
        catch
        {
            await radio.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static async Task<AirPodsRadioPackets> StartAsync(string instance, ulong address,
        AirPodsUsbIpController controller, CancellationToken token)
    {
        WinUsbDevice? device = await OpenDeviceAsync(instance, token).ConfigureAwait(false);
        TcpClient? client = null;
        int port = 0;
        try
        {
            string bus = "1-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            byte[] descriptors = UsbIp.DeviceInfo(bus, device.DeviceDescriptor, device.ConfigDescriptor, device.Speed);
            (client, port) = await AirPodsKernelImport.AttachAsync(controller, bus, descriptors, token).ConfigureAwait(false);
            var result = new AirPodsRadioPackets(controller, port, device, client, address);
            device = null;
            client = null;
            port = 0;
            return result;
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

    internal async Task<IAirPodsAapPackets> OpenAccessoryAsync(ulong address, CancellationToken token, bool ownsRadio = false)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!_host.AclUp(address))
        {
            if (_forward.IsCompleted) throw new IOException("The virtual Bluetooth radio disconnected.");
            await Task.Delay(200, limit.Token).ConfigureAwait(false);
        }
        var (_, channel) = await _host.OpenAsync(address, limit.Token).ConfigureAwait(false);
        if (channel is null || !_host.IsEncryptedHeadset(channel) || limit.IsCancellationRequested)
        {
            if (channel is not null) _host.Close(channel);
            limit.Token.ThrowIfCancellationRequested();
            throw new IOException("The selected headset has no encrypted accessory channel.");
        }
        return new Accessory(this, channel, ownsRadio);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            try { _controller.Detach(_port); }
            finally { _radio.Dispose(); }
        }
        finally
        {
            try { await _forward.ConfigureAwait(false); }
            finally { _device.Dispose(); }
        }
    }

    private sealed class Accessory : IAirPodsAapPackets
    {
        private readonly AirPodsRadioPackets _owner;
        private readonly AapChannel _accessory;
        private readonly bool _ownsRadio;
        private readonly CancellationTokenSource _stop = new();
        private readonly Channel<byte[]> _received = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32)
        {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        private readonly Task _receive;
        private readonly Task _radioEnded;
        private int _disposed;

        internal Accessory(AirPodsRadioPackets owner, AapChannel accessory, bool ownsRadio)
        {
            (_owner, _accessory, _ownsRadio) = (owner, accessory, ownsRadio);
            _receive = Task.Factory.StartNew(ReadHeadset, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _radioEnded = WatchRadioAsync();
        }

        private async Task WatchRadioAsync()
        {
            try
            {
                await _owner.Completion.WaitAsync(_stop.Token).ConfigureAwait(false);
                _received.Writer.TryComplete();
                await _stop.CancelAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception error) { _received.Writer.TryComplete(error); }
        }

        private void ReadHeadset()
        {
            try
            {
                bool waitingForHandshake = true;
                foreach (var message in _accessory.Messages.GetConsumingEnumerable(_stop.Token))
                {
                    _accessory.Sent(message);
                    if (message.Length == 0) continue;
                    if (message[0] == Protocol.AapEnded) break;
                    if (message[0] != Protocol.AapData) continue;
                    if (!_owner._host.IsEncryptedHeadset(_accessory)) break;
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
            if (packet.Length is < 1 or > 1024 || !_owner._host.TrySendHeadset(_accessory, packet.Span))
                throw new IOException("The accessory channel is closed.");
            return ValueTask.CompletedTask;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            await _stop.CancelAsync().ConfigureAwait(false);
            try
            {
                _owner._host.Close(_accessory);
                await Task.WhenAll(_receive, _radioEnded).ConfigureAwait(false);
            }
            finally
            {
                _stop.Dispose();
                if (_ownsRadio) await _owner.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
#endif
