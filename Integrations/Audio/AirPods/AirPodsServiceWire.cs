using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal static partial class AirPodsServiceWire
{
    internal const string Name = "Mizon.AirPods";
    internal const string Pipe = "Mizon.AirPods.v1";
    internal const int MaximumReadingSize = 1024;
    internal const uint Version = 1;
    private static readonly Lock StatusLock = new();
    private static long _refreshAt;
    private static bool _running;

    internal static async Task SendIdentityAsync(Stream stream, ulong address, CancellationToken token)
    {
        var buffer = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, Version);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(4), address);
        await stream.WriteAsync(buffer, token).ConfigureAwait(false);
    }

    internal static async Task<bool> IsSelectedAsync(Stream stream, ulong address, CancellationToken token)
    {
        var buffer = new byte[12];
        await stream.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt32LittleEndian(buffer) == Version &&
               BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(4)) == address;
    }

    internal static bool IsRunning()
    {
        lock (StatusLock)
        {
            long now = Environment.TickCount64;
            if (now < _refreshAt) return _running;
            _refreshAt = now + 1500;
            try { return _running = ServerProcessId() != 0; }
            catch (Win32Exception) { return _running = false; }
        }
    }

    internal static void VerifyServer(NamedPipeClientStream pipe)
    {
        var expected = ServerProcessId();
        if (expected == 0 || !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var actual) || actual != expected)
            throw new IOException("The AirPods pipe does not belong to the registered service.");
    }

    private static uint ServerProcessId()
    {
        var manager = OpenSCManager(null, null, 1); // SC_MANAGER_CONNECT
        if (manager == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var service = OpenService(manager, Name, 4); // SERVICE_QUERY_STATUS
            if (service == 0) return 0;
            try
            {
                if (!QueryServiceStatusEx(service, 0, out var status, 36, out _))
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                return status.State == 4 ? status.Pid : 0; // SERVICE_RUNNING
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        internal uint Type, State, Commands, ExitCode, ServiceExitCode, Checkpoint, WaitHint, Pid, Flags;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint OpenSCManager(string? machine, string? database, uint access);
    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint OpenService(nint manager, string service, uint access);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatusEx(nint service, int level, out ServiceStatus status, uint length, out uint required);
    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);
}
