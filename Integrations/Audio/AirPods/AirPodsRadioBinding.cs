using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// Scope the initial rollout to the physical adapter on which the switch has
// been exercised. The exact device instance, INF and service must agree.
internal sealed unsafe partial class AirPodsRadioBinding
{
    private const string SupportedPrefix = @"USB\VID_8087&PID_0026\";
    private const string NativeService = "BTHUSB";
    private static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");
    private static readonly Guid UsbDeviceClass = new("88bae032-5a81-49f0-bc3d-a4ff138216d6");
    private static readonly DevicePropertyKey DriverInf = new(new("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 5);
    private static readonly DevicePropertyKey DeviceService = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 6);
    private static readonly DevicePropertyKey DeviceClass = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 10);
    private static readonly Guid UsbHubInterface = new("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    private static readonly DevicePropertyKey UsbPort = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 30);
    private const uint DriverListClass = 1;
    private const uint DriverListCompatible = 2;
    private const uint EnumerateSingleInf = 0x0001_0000;
    private const uint AllowExcludedDrivers = 0x0000_0800;
    private const uint Started = 0x0000_0008;
    private const uint NeedsRestart = 0x0000_0100;

    private readonly string _instance;
    private readonly string _originalInf;
    internal string OriginalInf => _originalInf;

    private AirPodsRadioBinding(string instance, string originalInf)
    {
        _instance = instance;
        _originalInf = originalInf;
    }

    internal static bool IsSupportedInstance(string instance)
    {
        if (!instance.StartsWith(SupportedPrefix, StringComparison.OrdinalIgnoreCase) ||
            instance.Length is <= 22 or > 200) return false;

        foreach (var character in instance.AsSpan(SupportedPrefix.Length))
            if (!char.IsAsciiLetterOrDigit(character) && character != '&') return false;
        return instance.Length > SupportedPrefix.Length;
    }

    internal static string? FindPhysicalRadio(string endpointInstance)
    {
        if (LocateNode(out var node, endpointInstance, 0) != 0) return null;
        Span<char> buffer = stackalloc char[200]; // MAX_DEVICE_ID_LEN
        for (int depth = 0; depth < 12 && GetParent(out node, node, 0) == 0; depth++)
        {
            fixed (char* id = buffer)
                if (GetDeviceId(node, id, (uint)buffer.Length, 0) != 0) return null;
            int end = buffer.IndexOf('\0');
            if (end < 0) return null;
            if (!buffer[..end].StartsWith(SupportedPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            var instance = new string(buffer[..end]);
            // Virtual Bluetooth adapters with the same VID/PID have a different
            // parent. Capture also verifies the native driver and healthy state.
            _ = Capture(instance);
            return instance;
        }
        return null;
    }

    internal static AirPodsRadioBinding Capture(string instance)
    {
        if (!IsSupportedInstance(instance)) throw new ArgumentException("Unsupported Bluetooth adapter.");
        var node = Locate(instance);
        if (!IsRunning(node) || GetClass(node) != BluetoothClass ||
            !string.Equals(GetString(node, DeviceService), NativeService, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The adapter is not running on its Windows Bluetooth driver.");

        if (GetParent(out var parent, node, 0) != 0 ||
            !string.Equals(GetString(parent, DeviceService), "USBHUB3", StringComparison.OrdinalIgnoreCase))
            throw new IOException("A physical USB Bluetooth adapter is required.");

        var inf = GetString(node, DriverInf);
        if (inf is null || !IsDriverFileName(inf) || !File.Exists(InfPath(inf)))
            throw new IOException("The original Bluetooth driver could not be located.");
        return new(instance, inf);
    }

    internal void UseWinUsb()
    {
        if (!IsOriginal()) throw new IOException("The adapter changed before WinUSB takeover.");
        if (ApplyDriver(_instance, "winusb.inf", UsbDeviceClass, DriverListClass) || NeedsActivation())
            RestartPhysicalPort();

        var node = Locate(_instance);
        if (!IsRunning(node) || GetClass(node) != UsbDeviceClass ||
            !string.Equals(GetString(node, DeviceService), "WinUSB", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Windows has not started the WinUSB driver.");
    }

    internal void Restore()
    {
        if (IsOriginal()) return;

        var node = Locate(_instance);
        var current = GetString(node, DeviceService);
        if (!string.Equals(current, "WinUSB", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(current, NativeService, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The adapter is using an unexpected driver.");

        if (ApplyDriver(_instance, _originalInf, BluetoothClass, DriverListCompatible) || NeedsActivation())
            RestartPhysicalPort();
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (IsOriginal()) return;
            Thread.Sleep(150);
        }
        throw new IOException("Windows has not started the original Bluetooth driver.");
    }

    internal static void RestoreRecordedBinding(string instance, string originalInf)
    {
        if (!IsSupportedInstance(instance) || !IsDriverFileName(originalInf) || !File.Exists(InfPath(originalInf)))
            throw new IOException("The recorded Bluetooth driver is invalid or missing.");
        var node = Locate(instance);
        if (GetParent(out var parent, node, 0) != 0 ||
            !string.Equals(GetString(parent, DeviceService), "USBHUB3", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The recorded physical Bluetooth adapter is unavailable.");
        new AirPodsRadioBinding(instance, originalInf).Restore();
    }

    internal bool IsRestored() => IsOriginal();

    private bool IsOriginal()
    {
        if (LocateNode(out var node, _instance, 0) != 0) return false;
        return IsRunning(node) && GetClass(node) == BluetoothClass &&
            string.Equals(GetString(node, DeviceService), NativeService, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(GetString(node, DriverInf), _originalInf, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ApplyDriver(string instance, string inf, Guid setupClass, uint listType)
    {
        using var devices = CreateDeviceInfoList(0, 0);
        Ensure(!devices.IsInvalid);
        var device = new DeviceInfo { Size = (uint)sizeof(DeviceInfo) };
        Ensure(OpenDeviceInfo(devices, instance, 0, 0, ref device));
        var settings = new DeviceInstallParams { Size = (uint)sizeof(DeviceInstallParams) };
        Ensure(GetInstallParams(devices, ref device, ref settings));
        settings.Flags |= EnumerateSingleInf;
        settings.FlagsEx |= AllowExcludedDrivers;
        Span<ushort> path = settings.Inf;
        path.Clear();
        var fullInfPath = InfPath(inf);
        if (fullInfPath.Length >= path.Length) throw new IOException("The driver path is too long.");
        MemoryMarshal.Cast<char, ushort>(fullInfPath.AsSpan()).CopyTo(path);
        Ensure(SetInstallParams(devices, ref device, ref settings));

        if (device.Class != setupClass)
        {
            var className = setupClass.ToString("B") + "\0";
            fixed (char* name = className)
                Ensure(SetRegistryProperty(devices, ref device, 8, name, (uint)className.Length * sizeof(char)));
            device.Class = setupClass;
        }

        Ensure(BuildDriverList(devices, ref device, listType));
        try
        {
            var driver = new DriverInfo { Size = (uint)sizeof(DriverInfo) };
            Ensure(EnumDriverInfo(devices, ref device, listType, 0, ref driver));
            // An INF can contain multiple matches. Let SetupAPI rank entries from
            // this INF for the original hardware, rather than picking by text.
            if (listType == DriverListCompatible)
            {
                Ensure(CallClassInstaller(0x17, devices, ref device)); // DIF_SELECTBESTCOMPATDRV
                Ensure(GetSelectedDriver(devices, ref device, ref driver));
            }
            Ensure(InstallDevice(0, devices, ref device, ref driver, 0, out var reboot));
            return reboot != 0;
        }
        finally { _ = DestroyDriverList(devices, ref device, listType); }
    }

    private bool NeedsActivation() =>
        GetStatus(out var state, out var problem, Locate(_instance), 0) == 0 &&
        ((state & NeedsRestart) != 0 || problem == 14);

    private void RestartPhysicalPort()
    {
        var node = Locate(_instance);
        if (GetParent(out var hub, node, 0) != 0 ||
            !string.Equals(GetString(hub, DeviceService), "USBHUB3", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The original USB hub could not be verified.");

        Span<char> hubId = stackalloc char[256];
        fixed (char* id = hubId)
        {
            if (GetDeviceId(hub, id, (uint)hubId.Length, 0) != 0 ||
                GetInterfaceListSize(out var length, in UsbHubInterface, id, 0) != 0 || length is < 3 or > 2048)
                throw new IOException("The hub interface could not be located.");
            Span<char> interfaces = stackalloc char[(int)length];
            fixed (char* entries = interfaces)
                if (GetInterfaceList(in UsbHubInterface, id, entries, length, 0) != 0)
                    throw new IOException("The hub interface could not be read.");
            int end = interfaces.IndexOf('\0');
            if (end <= 0 || end != interfaces.Length - 2)
                throw new IOException("Exactly one physical hub interface is required.");

            var key = UsbPort;
            uint size = sizeof(uint);
            uint port = 0;
            if (GetNodeProperty(node, in key, out var type, &port, ref size, 0) != 0 || type != 7 || port == 0)
                throw new IOException("The Bluetooth USB port could not be identified.");
            using var handle = OpenFile(new string(interfaces[..end]), 0x40000000, 3, 0, 3, 0, 0);
            Ensure(!handle.IsInvalid);
            uint* request = stackalloc uint[2] { port, 0 };
            Ensure(Control(handle, 0x00220444, request, 8, request, 8, out _, 0)); // IOCTL_USB_HUB_CYCLE_PORT
        }
        for (int attempt = 0; attempt < 30; attempt++)
        {
            if (LocateNode(out node, _instance, 0) == 0 && IsRunning(node)) return;
            Thread.Sleep(150);
        }
        throw new IOException("The Bluetooth USB port did not return after its restart.");
    }

    private static bool IsDriverFileName(string file)
    {
        if (file.Equals("bth.inf", StringComparison.OrdinalIgnoreCase)) return true;
        if (!file.StartsWith("oem", StringComparison.OrdinalIgnoreCase) || !file.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ||
            file.Length is < 8 or > 13) return false;
        foreach (var digit in file.AsSpan(3, file.Length - 7))
            if (!char.IsAsciiDigit(digit)) return false;
        return true;
    }

    private static string InfPath(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", name);

    private static uint Locate(string instance) => LocateNode(out var node, instance, 0) == 0
        ? node : throw new IOException("The physical Bluetooth adapter is missing.");

    private static bool IsRunning(uint node) =>
        GetStatus(out var state, out var problem, node, 0) == 0 && (state & (Started | NeedsRestart)) == Started && problem == 0;

    private static Guid GetClass(uint node)
    {
        var key = DeviceClass;
        Guid value = default;
        uint length = (uint)sizeof(Guid);
        return GetNodeProperty(node, in key, out var type, &value, ref length, 0) == 0 && type == 13 ? value : default;
    }

    private static string? GetString(uint node, DevicePropertyKey key)
    {
        Span<char> text = stackalloc char[260];
        uint length = (uint)text.Length * sizeof(char);
        fixed (char* output = text)
        {
            if (GetNodeProperty(node, in key, out var type, output, ref length, 0) != 0 || type != 18 ||
                length < sizeof(char) || length % sizeof(char) != 0) return null;
            return new string(text[..(int)(length / sizeof(char) - 1)]);
        }
    }

    private static void Ensure(bool succeeded)
    {
        if (!succeeded) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct DevicePropertyKey(Guid Category, uint Id);

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        internal uint Size;
        internal Guid Class;
        internal uint Node;
        internal nint Reserved;
    }

    [InlineArray(260)]
    private struct PathBuffer { private ushort _first; }

    [InlineArray(256)]
    private struct DriverText { private ushort _first; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceInstallParams
    {
        internal uint Size;
        internal uint Flags;
        internal uint FlagsEx;
        internal nint Parent, Handler, Context, Queue, ClassReserved;
        internal uint Reserved;
        internal PathBuffer Inf;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DriverInfo
    {
        internal uint Size;
        internal uint Type;
        internal nint Reserved;
        internal DriverText Description, Manufacturer, Provider;
        internal uint DateLow, DateHigh;
        internal ulong Version;
    }

    private sealed class DeviceInfoSet : SafeHandleMinusOneIsInvalid
    {
        public DeviceInfoSet() : base(true) { }
        protected override bool ReleaseHandle() => DestroyDeviceInfoList(handle);
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint LocateNode(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint GetParent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Status")]
    private static partial uint GetStatus(out uint status, out uint problem, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial uint GetNodeProperty(uint node, in DevicePropertyKey key, out uint type, void* buffer, ref uint length, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static partial uint GetDeviceId(uint node, char* id, uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static partial uint GetInterfaceListSize(out uint length, in Guid interfaceClass, char* instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static partial uint GetInterfaceList(in Guid interfaceClass, char* instance, char* result, uint length, uint flags);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle OpenFile(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [LibraryImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Control(SafeFileHandle file, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint size, nint overlapped);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoList", SetLastError = true)]
    private static partial DeviceInfoSet CreateDeviceInfoList(nint classes, nint parent);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyDeviceInfoList(nint handle);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiOpenDeviceInfoW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenDeviceInfo(DeviceInfoSet devices, string instance, nint parent, uint flags, ref DeviceInfo info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstallParamsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetInstallParams(DeviceInfoSet devices, ref DeviceInfo info, ref DeviceInstallParams settings);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiSetDeviceInstallParamsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInstallParams(DeviceInfoSet devices, ref DeviceInfo info, ref DeviceInstallParams settings);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiSetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetRegistryProperty(DeviceInfoSet devices, ref DeviceInfo info, uint key, void* buffer, uint size);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiBuildDriverInfoList", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BuildDriverList(DeviceInfoSet devices, ref DeviceInfo info, uint listType);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiDestroyDriverInfoList")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyDriverList(DeviceInfoSet devices, ref DeviceInfo info, uint listType);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDriverInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDriverInfo(DeviceInfoSet devices, ref DeviceInfo info, uint listType, uint index, ref DriverInfo driver);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiCallClassInstaller", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CallClassInstaller(uint function, DeviceInfoSet devices, ref DeviceInfo info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetSelectedDriverW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSelectedDriver(DeviceInfoSet devices, ref DeviceInfo info, ref DriverInfo driver);
    [LibraryImport("newdev.dll", EntryPoint = "DiInstallDevice", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InstallDevice(nint parent, DeviceInfoSet devices, ref DeviceInfo info, ref DriverInfo driver, uint flags, out int reboot);
}
