#if MIZON_PRIVATE_AIRPODS_RADIO
using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// One USB/IP import connection, accepted exclusively from the Windows kernel
// for the single random bus sent to the already-open controller via its IOCTL.
internal static partial class AirPodsKernelImport
{
    internal static async Task<(TcpClient Client, int Port)> AttachAsync(AirPodsUsbIpController controller,
        string bus, byte[] descriptors, CancellationToken token)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.ExclusiveAddressUse = true;
        listener.Start(2);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        Task<TcpClient> accept = AcceptControllerAsync(listener, bus, descriptors, limit.Token);
        Task<int> attach = Task.Run(() => controller.Attach(port, bus));
        TcpClient? client = null;
        int attachedPort = 0;
        try
        {
            await await Task.WhenAny((Task)accept, attach).ConfigureAwait(false);
            client = await accept.ConfigureAwait(false);
            attachedPort = await attach.WaitAsync(limit.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return (client, attachedPort);
        }
        catch
        {
            await limit.CancelAsync().ConfigureAwait(false);
            listener.Stop();
            if (client is null)
            {
                try { client = await accept.ConfigureAwait(false); }
                catch { /* The unaccepted socket is owned by AcceptControllerAsync. */ }
            }
            client?.Dispose();
            try { attachedPort = await attach.ConfigureAwait(false); }
            finally { if (attachedPort > 0) controller.Detach(attachedPort); }
            throw;
        }
    }

    private static async Task<TcpClient> AcceptControllerAsync(TcpListener listener, string bus,
        byte[] descriptors, CancellationToken token)
    {
        var expectedBus = new byte[32];
        Encoding.ASCII.GetBytes(bus, expectedBus);
        var request = new byte[40];
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            try
            {
                if (client.Client.LocalEndPoint is IPEndPoint local && client.Client.RemoteEndPoint is IPEndPoint remote &&
                    IPAddress.Loopback.Equals(local.Address) && IPAddress.Loopback.Equals(remote.Address) &&
                    IsKernelConnection(remote.Port, local.Port))
                {
                    var stream = client.GetStream();
                    await stream.ReadExactlyAsync(request, token).ConfigureAwait(false);
                    if (BinaryPrimitives.ReadUInt64BigEndian(request) == 0x0111800300000000UL &&
                        CryptographicOperations.FixedTimeEquals(request.AsSpan(8, 32), expectedBus))
                    {
                        client.NoDelay = true;
                        var reply = new byte[8 + descriptors.Length];
                        BinaryPrimitives.WriteUInt64BigEndian(reply, 0x0111000300000000UL);
                        descriptors.CopyTo(reply, 8);
                        await stream.WriteAsync(reply, token).ConfigureAwait(false);
                        return client;
                    }
                }
            }
            catch { client.Dispose(); throw; }
            client.Dispose();
        }
    }

    private static unsafe bool IsKernelConnection(int sourcePort, int destPort)
    {
        const uint MoreSpace = 122;
        const uint Loopback = 0x0100007f;
        const int HeaderSize = 4;
        const int RowSize = 24;
        uint size = 0;
        if (GetExtendedTcpTable(null, ref size, false, 2, 4, 0) != MoreSpace) return false;
        for (int attempt = 0; attempt < 3 && size is >= HeaderSize and <= 16_777_216; attempt++)
        {
            byte[] data = new byte[size];
            uint result;
            fixed (byte* pointer = data) result = GetExtendedTcpTable(pointer, ref size, false, 2, 4, 0);
            if (result == MoreSpace) continue;
            if (result != 0 || size < HeaderSize) return false;
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
            if (count > (size - HeaderSize) / RowSize) return false;
            for (int index = 0; index < count; index++)
            {
                var row = data.AsSpan(HeaderSize + index * RowSize, RowSize);
                if (BinaryPrimitives.ReadUInt32LittleEndian(row) == 5 &&
                    BinaryPrimitives.ReadUInt32LittleEndian(row[4..]) == Loopback &&
                    BinaryPrimitives.ReadUInt16BigEndian(row[8..]) == sourcePort &&
                    BinaryPrimitives.ReadUInt32LittleEndian(row[12..]) == Loopback &&
                    BinaryPrimitives.ReadUInt16BigEndian(row[16..]) == destPort &&
                    BinaryPrimitives.ReadUInt32LittleEndian(row[20..]) == 4) return true;
            }
            return false;
        }
        return false;
    }

    [LibraryImport("iphlpapi.dll")]
    private static unsafe partial uint GetExtendedTcpTable(byte* table, ref uint size,
        [MarshalAs(UnmanagedType.Bool)] bool sorted, uint family, uint tableClass, uint reserved);
}
#endif
