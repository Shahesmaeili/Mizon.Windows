using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Mizon.Windows.Services;

internal readonly partial record struct AudioRenderEndpoint(
    Guid? BluetoothContainer, bool IsHandsFree, bool HasSeparateEarbudBatteries = false)
{
    private const string ContainerProperty = "System.Devices.ContainerId";
    private const string InstanceProperty = "System.Devices.DeviceInstanceId";
    private static readonly List<string> EndpointProperties = [ContainerProperty, InstanceProperty];

    internal static DeviceWatcher CreateWatcher() =>
        DeviceInformation.CreateWatcher(MediaDevice.GetAudioRenderSelector(), EndpointProperties, DeviceInformationKind.DeviceInterface);

    internal static unsafe AudioRenderEndpoint Read(DeviceInformation endpoint)
    {
        if (!endpoint.Properties.TryGetValue(ContainerProperty, out var value) || value is not Guid container ||
            container == Guid.Empty || !endpoint.Properties.TryGetValue(InstanceProperty, out var id) || id is not string instance ||
            CM_Locate_DevNode(out var node, instance, 0) != 0)
            return default;

        // The parent of an MMDevice software endpoint exposes its transport and profile.
        // Looking at the immediate parent avoids grouping distinct outputs by a shared radio.
        Span<char> parentId = stackalloc char[200]; // MAX_DEVICE_ID_LEN
        if (CM_Get_Parent(out var parent, node, 0) != 0)
            return default;
        fixed (char* buffer = parentId)
            if (CM_Get_Device_ID(parent, buffer, (uint)parentId.Length, 0) != 0)
                return default;

        var terminator = parentId.IndexOf('\0');
        return terminator > 0 ? FromParent(container, parentId[..terminator]) : default;
    }

    internal static AudioRenderEndpoint FromParent(Guid container, ReadOnlySpan<char> deviceId)
    {
        // Bluetooth PnP identifies the Galaxy Buds3 even before its Battery Services answer.
        const string buds3 = "_VID&00010075_PID&A013";
        var product = deviceId.IndexOf(buds3, StringComparison.OrdinalIgnoreCase);
        var end = product + buds3.Length;
        var isBuds3 = product >= 0 && (end == deviceId.Length || deviceId[end] is '\\' or '_');

        if (deviceId.StartsWith(@"BTHHF", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHENUM\{0000111E-", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHENUM\{00001108-", StringComparison.OrdinalIgnoreCase))
            return new(container, true, isBuds3);

        if (deviceId.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHLEAUDIO\", StringComparison.OrdinalIgnoreCase))
            return new(container, false, isBuds3);

        return default;
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Locate_DevNode(out uint node, string instanceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Parent(out uint parent, uint node, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static unsafe partial uint CM_Get_Device_ID(uint node, char* buffer, uint size, uint flags);
}
