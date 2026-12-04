using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Services;

// Client for the local AAP message endpoint of an independently installed WPods service.
internal static partial class WPodsAapConnection
{
    internal static bool IsAvailable => ServiceProcessId() != 0;

    internal static async Task<NamedPipeClientStream?> ConnectAsync(ulong address, CancellationToken token)
    {
        var service = ServiceProcessId();
        if (service == 0) return null;
        // Request data access without the right to create another server instance.
        // Identify the client to the service without granting impersonation.
        var handle = CreateFile(@"\\.\pipe\WPods.Aap", 0x00100183, 0, 0, 3, 0x40110000, 0);
        if (handle.IsInvalid || !GetNamedPipeServerProcessId(handle, out var server) || server != service)
        {
            handle.Dispose();
            return null;
        }

        var pipe = new NamedPipeClientStream(PipeDirection.InOut, isAsync: true, handle);
        var connected = false;
        try
        {
            pipe.ReadMode = PipeTransmissionMode.Message;
            byte[] request = [(byte)'A', (byte)'P', 0, 0, 0, 0, 0, 0, 0, 0];
            BinaryPrimitives.WriteUInt64LittleEndian(request.AsSpan(2), address);
            await pipe.WriteAsync(request, token).ConfigureAwait(false);
            var reply = new byte[5];
            connected = await ReadMessageAsync(pipe, reply, token).ConfigureAwait(false) == reply.Length &&
                reply[0] == 2 && BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(1)) == 0;
            return connected ? pipe : null;
        }
        finally { if (!connected) await pipe.DisposeAsync().ConfigureAwait(false); }
    }

    internal static async ValueTask<int> ReadMessageAsync(NamedPipeClientStream pipe, Memory<byte> buffer, CancellationToken token)
    {
        var used = 0;
        while (used < buffer.Length)
        {
            var received = await pipe.ReadAsync(buffer[used..], token).ConfigureAwait(false);
            if (received == 0) return 0;
            used += received;
            if (pipe.IsMessageComplete) return used;
        }
        throw new InvalidDataException("WPods sent an oversized message.");
    }

    private static uint ServiceProcessId()
    {
        var manager = OpenSCManager(null, null, 1);
        if (manager == 0) return 0;
        try
        {
            var service = OpenService(manager, "WPodsService", 4);
            if (service == 0) return 0;
            try
            {
                return QueryServiceStatusEx(service, 0, out var status, 36, out _) != 0 && status.State == 4 ? status.ProcessId : 0;
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        internal uint Type, State, AcceptedControls, Win32ExitCode, ServiceExitCode, Checkpoint, WaitHint, ProcessId, Flags;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafePipeHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManager(string? machine, string? database, uint access);
    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenService(nint manager, string name, uint access);
    [LibraryImport("advapi32.dll")]
    private static partial int QueryServiceStatusEx(nint service, int level, out ServiceStatus status, uint bytes, out uint requiredBytes);
    [LibraryImport("advapi32.dll")]
    private static partial int CloseServiceHandle(nint handle);
}
