using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// usbip-win2 v0.9.8.1 vhci.h. Only one-shot imports from this process's
// loopback server and explicit, positive ports are used for audio.
internal sealed unsafe partial class AirPodsUsbIpController : IDisposable
{
    private static readonly Guid Interface = new("b4030c06-dc5f-4fcc-87eb-e5515a0935c0");
    private const uint ImportOnce = 0x22e018;
    private const uint ReleasePort = 0x22e004;
    private const uint ReadImports = 0x22e008;
    private const uint ReadPersistentImports = 0x22e010;
    private readonly SafeFileHandle _handle;
    private int _ownedPort;

    private AirPodsUsbIpController(SafeFileHandle handle) => _handle = handle;

    internal static bool HasExistingController()
    {
        var result = GetInterfaceSize(out var length, in Interface, 0, 0);
        if (result != 0) throw new IOException("Windows could not enumerate the USB/IP controller.");
        return length > 1;
    }

    internal static AirPodsUsbIpController Open()
    {
        if (GetInterfaceSize(out var length, in Interface, 0, 0) != 0 || length is < 3 or > 16384)
            throw new IOException("The USB/IP driver is unavailable.");
        var paths = new char[length];
        fixed (char* buffer = paths)
            if (GetInterfaces(in Interface, 0, buffer, length, 0) != 0)
                throw new IOException("The USB/IP controller could not be enumerated.");
        var end = Array.IndexOf(paths, '\0');
        if (end < 1 || end + 2 != length)
            throw new IOException("A single USB/IP controller is required.");
        var handle = OpenDevice(new string(paths, 0, end), 0xc0000000, 3, 0, 3, 0, 0);
        if (!handle.IsInvalid) return new(handle);
        var code = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(code, "The USB/IP controller could not be opened.");
    }

    internal void EnsureIdle()
    {
        // vhci.h: DWORD header followed by imported_device[1] on win-x64.
        const int requestSize = 1136;
        uint input = requestSize;
        byte* response = stackalloc byte[requestSize];
        if (!Control(_handle, ReadImports, &input, sizeof(uint), response, requestSize, out var read, 0) || read != sizeof(uint))
            throw new IOException("The USB/IP controller has active imports or could not be verified.");

        Span<byte> persistent = new byte[4096];
        fixed (byte* data = persistent)
        {
            if (!Control(_handle, ReadPersistentImports, null, 0, data, (uint)persistent.Length, out read, 0))
            {
                if (Marshal.GetLastPInvokeError() is 2 or 3) return; // No persistent value or key.
                throw new IOException("The persistent USB/IP imports could not be verified.");
            }
        }
        if (read > persistent.Length || persistent[..(int)read].ContainsAnyExcept((byte)0))
            throw new IOException("The USB/IP controller has persistent imports.");
    }

    internal static byte[] CreateAttachRequest(int port, string busId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, ushort.MaxValue);
        if (string.IsNullOrEmpty(busId) || busId.Length >= 32 ||
            busId.AsSpan().ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-"))
            throw new ArgumentException("Invalid USB bus ID.", nameof(busId));

        var request = new byte[1124];
        BinaryPrimitives.WriteInt32LittleEndian(request, request.Length);
        Encoding.ASCII.GetBytes(busId, request.AsSpan(12, 32));
        Encoding.ASCII.GetBytes(port.ToString(CultureInfo.InvariantCulture), request.AsSpan(44, 32));
        "127.0.0.1"u8.CopyTo(request.AsSpan(76, 1025));
        request[1120] = 1; // WSK receive events, scoped to this import.
        return request;
    }

    internal int Attach(int listenerPort, string busId)
    {
        if (_ownedPort != 0) throw new InvalidOperationException("The selected radio is already attached.");
        var request = CreateAttachRequest(listenerPort, busId);
        Span<byte> reply = stackalloc byte[8];
        fixed (byte* input = request, output = reply)
        {
            if (!Control(_handle, ImportOnce, input, (uint)request.Length, output, (uint)reply.Length, out var received, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "USB/IP attach failed.");
            if (received != reply.Length) throw new IOException("The USB/IP driver returned an invalid port response.");
        }
        var port = BinaryPrimitives.ReadInt32LittleEndian(reply[4..]);
        if (port <= 0) throw new IOException("The USB/IP driver did not allocate a port.");
        _ownedPort = port;
        return port;
    }

    internal void Detach(int port)
    {
        if (port <= 0 || port != _ownedPort) throw new ArgumentException("This USB/IP port is not owned by Mizon.");
        int* request = stackalloc int[2] { 8, port };
        if (!Control(_handle, ReleasePort, request, 8, null, 0, out _, 0))
        {
            // usbip-win2 returns STATUS_DEVICE_NOT_CONNECTED for an already released port.
            var error = Marshal.GetLastPInvokeError();
            if (error != 1167) throw new Win32Exception(error, "USB/IP detach failed.");
        }
        _ownedPort = 0;
    }

    public void Dispose()
    {
        if (_handle.IsClosed) return;
        try { if (_ownedPort > 0) Detach(_ownedPort); }
        finally { _handle.Dispose(); }
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static partial uint GetInterfaceSize(out uint length, in Guid interfaceClass, nint instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static partial uint GetInterfaces(in Guid interfaceClass, nint instance, char* paths, uint length, uint flags);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle OpenDevice(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [LibraryImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Control(SafeFileHandle handle, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint received, nint overlapped);
}
