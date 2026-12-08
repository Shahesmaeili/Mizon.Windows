#if MIZON_PRIVATE_AIRPODS_RADIO
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal sealed unsafe partial class AirPodsRadioBinding
{
    private static readonly Guid UsbControllerClass = new("36fc9e60-c465-11cf-8056-444553540000");
    private const string ControllerInstance = @"ROOT\MIZONAIRPODSVHCI\0000";
    private const string ControllerHardware = "ROOT\\USBIP_WIN2\\UDE\0\0";

    internal static IDisposable CreateTemporaryController(string controllerInf)
    {
        var devices = CreateDeviceInfoList(0, 0);
        var device = new DeviceInfo { Size = (uint)sizeof(DeviceInfo) };
        bool registered = false;
        try
        {
            Ensure(!devices.IsInvalid);
            // A pre-existing instance belongs to another installation. Let
            // creation fail rather than adopting it and later removing it.
            Ensure(CreateDevice(devices, ControllerInstance, in UsbControllerClass, "Mizon AirPods USB/IP", 0, 0, ref device));
            fixed (char* hardware = ControllerHardware)
                Ensure(SetRegistryProperty(devices, ref device, 1, hardware, (uint)ControllerHardware.Length * sizeof(char)));
            Ensure(CallClassInstaller(0x19, devices, ref device)); // DIF_REGISTERDEVICE
            registered = true;
            if (ApplyDriver(ControllerInstance, controllerInf, UsbControllerClass, DriverListCompatible))
                throw new IOException("The virtual controller requires a Windows restart.");
            for (int i = 0; i < 40; i++)
            {
                if (LocateNode(out var node, ControllerInstance, 0) == 0 && IsRunning(node) &&
                    string.Equals(GetString(node, DeviceService), "usbip2_ude", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetString(node, DriverInf), controllerInf, StringComparison.OrdinalIgnoreCase))
                    return new ControllerLease(devices, device);
                Thread.Sleep(125);
            }
            throw new IOException("The signed virtual controller did not start.");
        }
        catch
        {
            try { if (registered) RemoveController(devices, ref device); }
            finally { devices.Dispose(); }
            throw;
        }
    }

    private sealed class ControllerLease(DeviceInfoSet devices, DeviceInfo device) : IDisposable
    {
        private int _closed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            try { RemoveController(devices, ref device); }
            finally { devices.Dispose(); }
        }
    }

    private static void RemoveController(DeviceInfoSet devices, ref DeviceInfo device)
    {
        if (!CallClassInstaller(5, devices, ref device)) // DIF_REMOVE, selected devnode only
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "The owned USB/IP controller could not be removed.");
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDevice(DeviceInfoSet devices, string instance, in Guid setupClass,
        string description, nint parent, uint flags, ref DeviceInfo device);
}
#endif
