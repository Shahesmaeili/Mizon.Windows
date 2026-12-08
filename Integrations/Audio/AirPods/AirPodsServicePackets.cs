using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal sealed class AirPodsServicePackets(NamedPipeClientStream pipe) : IAirPodsAapPackets
{
    private readonly byte[] _command = new byte[1];
    private readonly byte[] _length = new byte[sizeof(ushort)];

    internal static async Task<IAirPodsAapPackets> ConnectAsync(ulong address, CancellationToken token)
    {
        var stream = new NamedPipeClientStream(".", AirPodsServiceWire.Pipe, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        try
        {
            await stream.ConnectAsync(3000, token).ConfigureAwait(false);
            AirPodsServiceWire.VerifyServer(stream);
            await AirPodsServiceWire.SendIdentityAsync(stream, address, token).ConfigureAwait(false);
            var accepted = new byte[1];
            await stream.ReadExactlyAsync(accepted, token).ConfigureAwait(false);
            if (accepted[0] != 1) throw new IOException("The service could not open the selected AirPods.");
            return new AirPodsServicePackets(stream);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token)
    {
        int first = await pipe.ReadAsync(_length.AsMemory(0, 1), token).ConfigureAwait(false);
        if (first == 0) return 0;
        await pipe.ReadExactlyAsync(_length.AsMemory(1), token).ConfigureAwait(false);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(_length);
        if (count < 1 || count > packet.Length || count > AirPodsServiceWire.MaximumReadingSize)
            throw new InvalidDataException("Invalid AirPods reading size.");
        await pipe.ReadExactlyAsync(packet[..count], token).ConfigureAwait(false);
        return count;
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
    {
        if (!AirPodsAapCommands.TryEncode(packet.Span, out _command[0]))
            throw new InvalidDataException("Unsupported AirPods service command.");
        return pipe.WriteAsync(_command, token);
    }

    public ValueTask DisposeAsync() => pipe.DisposeAsync();
}
