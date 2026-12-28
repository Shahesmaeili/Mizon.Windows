using System.Buffers.Binary;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal static partial class AirPodsServiceEndpoint
{
    internal static async Task ListenAsync(SecurityIdentifier owner, ulong address,
        Func<CancellationToken, Task<IAirPodsAapPackets>> openHeadset, CancellationToken token)
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        using var pipe = CreatePipe(AirPodsServiceWire.Pipe, system, owner);
        while (!token.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(token);
                await ServeAsync(pipe, address, openHeadset, token);
            }
            catch (Exception error) when (!token.IsCancellationRequested &&
                error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                // Missing or disconnected headset. The next client can reconnect to the same radio.
            }
            finally { if (pipe.IsConnected) pipe.Disconnect(); }
        }
    }

    internal static async Task ServeAsync(Stream client, ulong address,
        Func<CancellationToken, Task<IAirPodsAapPackets>> openHeadset, CancellationToken token)
    {
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
        handshake.CancelAfter(TimeSpan.FromSeconds(15));
        if (!await AirPodsServiceWire.IsSelectedAsync(client, address, handshake.Token)) return;
        await using var headset = await openHeadset(handshake.Token);
        await client.WriteAsync(new byte[] { 1 }, handshake.Token);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
        bool tracking = false;
        var commands = ReceiveCommandsAsync(session.Token);
        var readings = SendReadingsAsync(session.Token);
        try { await await Task.WhenAny(commands, readings); }
        finally
        {
            await session.CancelAsync();
            try { await Task.WhenAll(commands, readings); }
            catch (OperationCanceledException) when (session.IsCancellationRequested) { }
            finally
            {
                if (tracking)
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    try { await headset.SendAsync(AirPodsAapCommands.StopTracking, stop.Token); }
                    catch (Exception error) when (error is IOException or OperationCanceledException) { }
                }
            }
        }

        async Task ReceiveCommandsAsync(CancellationToken cancellation)
        {
            byte[] command = new byte[1];
            bool wearReportsRequested = false;
            while (await client.ReadAsync(command, cancellation) != 0)
            {
                var payload = AirPodsAapCommands.Decode(command[0]);
                if (payload.IsEmpty) throw new InvalidDataException("Unsupported AirPods service command.");
                // Firmware can ignore Off while the corresponding mode is disabled.
                // Enable it only when the user explicitly selects Off.
                if (payload.Equals((ReadOnlyMemory<byte>)AirPodsAapCommands.OffMode))
                {
                    await headset.SendAsync(AirPodsAapCommands.AllowOffMode, cancellation);
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancellation);
                }
                else if (payload.Equals((ReadOnlyMemory<byte>)AirPodsAapCommands.Capabilities))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancellation);
                }
                await headset.SendAsync(payload, cancellation);

                if (!wearReportsRequested && payload.Equals((ReadOnlyMemory<byte>)AirPodsAapCommands.Notifications))
                {
                    // AirPods finish their initial settings report after subscribing.
                    // Apply wear detection after that startup exchange.
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellation);
                    await headset.SendAsync(AirPodsAapCommands.EnableEarDetection, cancellation);
                    wearReportsRequested = true;
                }

                if (payload.Equals((ReadOnlyMemory<byte>)AirPodsAapCommands.StartTracking)) tracking = true;
                else if (payload.Equals((ReadOnlyMemory<byte>)AirPodsAapCommands.StopTracking)) tracking = false;
            }
        }

        async Task SendReadingsAsync(CancellationToken cancellation)
        {
            byte[] frame = new byte[AirPodsServiceWire.MaximumReadingSize + sizeof(ushort)];
            while (true)
            {
                int count = await headset.ReceiveAsync(frame.AsMemory(sizeof(ushort)), cancellation);
                if (count == 0) return;
                if (count < 0 || count > AirPodsServiceWire.MaximumReadingSize)
                    throw new InvalidDataException("Invalid AirPods reading size.");
                BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)count);
                await client.WriteAsync(frame.AsMemory(0, count + sizeof(ushort)), cancellation);
            }
        }
    }

    internal static unsafe NamedPipeServerStream CreatePipe(string name, SecurityIdentifier server, SecurityIdentifier owner)
    {
        var security = new PipeSecurity();
        security.SetOwner(server);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new(server, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new(owner, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        byte[] descriptor = security.GetSecurityDescriptorBinaryForm();
        fixed (byte* bytes = descriptor)
        {
            SecurityAttributes attributes = new() { Size = (uint)sizeof(SecurityAttributes), Descriptor = bytes };
            const uint asynchronousDuplexFirstInstance = 0x40080003;
            const uint rejectRemoteClients = 8;
            var handle = CreateNamedPipe($@"\\.\pipe\{name}", asynchronousDuplexFirstInstance,
                rejectRemoteClients, 1, 4096, 4096, 0, &attributes);
            try
            {
                if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
                return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
            }
            catch { handle.Dispose(); throw; }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SecurityAttributes { internal uint Size; internal byte* Descriptor; internal int Inherit; }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial SafePipeHandle CreateNamedPipe(string path, uint flags, uint mode, uint maxInstances,
        uint outputBuffer, uint inputBuffer, uint timeout, SecurityAttributes* attributes);
}
