using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Principal;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal static class AirPodsServiceChecks
{
    internal static async Task<int> RunAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = limit.Token;
        const ulong enrolled = 0x112233445566;
        using var identity = new MemoryStream();
        await AirPodsServiceWire.SendIdentityAsync(identity, enrolled + 1, token);
        identity.Position = 0;
        await AirPodsServiceEndpoint.ServeAsync(identity, enrolled,
            _ => throw new InvalidOperationException("A different Bluetooth identity opened the headset."), token);
        if (!AirPodsAapCommands.Decode(255).IsEmpty || AirPodsAapCommands.TryEncode([1, 2, 3], out _))
            throw new InvalidOperationException("Unregistered AAP request was accepted.");

        var name = $"Mizon.AirPods.Check.{Guid.NewGuid():N}";
        using var user = WindowsIdentity.GetCurrent();
        var owner = user.User ?? throw new InvalidOperationException("No current Windows user.");
        await using var server = AirPodsServiceEndpoint.CreatePipe(name, owner, owner);
        await using var client = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        var wait = server.WaitForConnectionAsync(token);
        await client.ConnectAsync(token);
        await wait;
        using var headset = new TestHeadset();
        var serving = AirPodsServiceEndpoint.ServeAsync(server, enrolled, _ => Task.FromResult<IAirPodsAapPackets>(headset), token);
        await AirPodsServiceWire.SendIdentityAsync(client, enrolled, token);
        var response = new byte[4];
        await client.ReadExactlyAsync(response.AsMemory(0, 1), token);
        if (response[0] != 1) throw new InvalidOperationException("Missing connection acknowledgment.");
        await client.ReadExactlyAsync(response, token);
        if (BinaryPrimitives.ReadUInt16LittleEndian(response) != 2 || response[2] != 0x12 || response[3] != 0x34)
            throw new InvalidOperationException("Reading frame changed.");
        if (!AirPodsAapCommands.TryEncode(AirPodsAapCommands.Notifications, out var subscribe) ||
            !AirPodsAapCommands.TryEncode(AirPodsAapCommands.OffMode, out var off) ||
            !AirPodsAapCommands.TryEncode(AirPodsAapCommands.StartTracking, out var start) ||
            AirPodsAapCommands.TryEncode(AirPodsAapCommands.EnableEarDetection, out _) ||
            AirPodsAapCommands.TryEncode(AirPodsAapCommands.AllowOffMode, out _))
            throw new InvalidOperationException("The selected commands must remain inside the service allowlist.");
        await client.WriteAsync(new byte[] { subscribe, subscribe, off, start }, token);
        await headset.Started.Task.WaitAsync(token);
        if (!headset.Commands.SequenceEqual(new byte[] { 0x0f, 0x0a, 0x0f, 0x34, 0x0d, 0x17 }))
            throw new InvalidOperationException("Wear enable must follow the first subscription and Off eligibility must precede Off.");
        await client.DisposeAsync();
        await serving.WaitAsync(token);
        if (!headset.Stopped) throw new InvalidOperationException("Motion remained on after the client disconnected.");
        Console.WriteLine("AirPods service checks passed: selected address, command allowlist, pipe frames and disconnect cleanup.");
        return 0;
    }

    private sealed class TestHeadset : IAirPodsAapPackets, IDisposable
    {
        private bool _readingSent;
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Stopped { get; private set; }
        internal List<byte> Commands { get; } = [];

        public async ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token)
        {
            if (_readingSent) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            _readingSent = true;
            packet.Span[0] = 0x12;
            packet.Span[1] = 0x34;
            return 2;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (packet.Span.SequenceEqual(AirPodsAapCommands.StartTracking))
            {
                Commands.Add(0x17);
                Started.TrySetResult();
            }
            else if (packet.Span.SequenceEqual(AirPodsAapCommands.StopTracking)) Stopped = true;
            else if (packet.Span.SequenceEqual(AirPodsAapCommands.Notifications)) Commands.Add(0x0f);
            else if (packet.Span.SequenceEqual(AirPodsAapCommands.EnableEarDetection)) Commands.Add(0x0a);
            else if (packet.Span.SequenceEqual(AirPodsAapCommands.AllowOffMode)) Commands.Add(0x34);
            else if (packet.Span.SequenceEqual(AirPodsAapCommands.OffMode)) Commands.Add(0x0d);
            else throw new InvalidOperationException("Unexpected control.");
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public void Dispose() { }
    }
}
