using System;
using System.Collections.Generic;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.AirPods;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Integrations.Audio.Xbox;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Mizon.Windows.Features.Music.Playback;

internal readonly partial record struct AudioRenderEndpoint(
    Guid? BluetoothContainer, bool IsHandsFree, string? ProductHardwareId = null, XboxHeadsetModel? XboxModel = null,
    GalaxyBudsModel? GalaxyBudsName = null, AirPodsModel? AirPods = null, bool UsesUsbIpRadio = false)
{
    private const string ContainerProperty = "System.Devices.ContainerId";
    private const string InstanceProperty = "System.Devices.DeviceInstanceId";
    private const string ModelProperty = "System.Devices.ModelNumber";
    private static readonly List<string> EndpointProperties = [ContainerProperty, InstanceProperty, ModelProperty];
    internal IPlaybackAccessoryDriver? AccessoryDriver => PlaybackAccessoryDrivers.Find(ProductHardwareId, GalaxyBudsName.HasValue, AirPods);
    internal bool HasSeparateEarbudBatteries => AccessoryDriver?.HasSeparateEarbudBatteries == true;

    internal static DeviceWatcher CreateWatcher() =>
        DeviceInformation.CreateWatcher(MediaDevice.GetAudioRenderSelector(), EndpointProperties, DeviceInformationKind.DeviceInterface);

    internal static unsafe AudioRenderEndpoint Read(DeviceInformation endpoint)
    {
        endpoint.Properties.TryGetValue(ModelProperty, out var modelProperty);
        var model = modelProperty as string;
        var identified = new AudioRenderEndpoint(null, false, XboxModel: XboxHeadsetModels.Identify(null, endpoint.Name, model));
        if (!endpoint.Properties.TryGetValue(ContainerProperty, out var value) || value is not Guid container ||
            container == Guid.Empty || !endpoint.Properties.TryGetValue(InstanceProperty, out var id) || id is not string instance ||
            CM_Locate_DevNode(out var node, instance, 0) != 0)
            return identified;

        // The parent of an MMDevice software endpoint exposes its transport and profile.
        // Looking at the immediate parent avoids grouping distinct outputs by a shared radio.
        Span<char> parentId = stackalloc char[200]; // MAX_DEVICE_ID_LEN
        if (CM_Get_Parent(out var parent, node, 0) != 0)
            return identified;
        fixed (char* buffer = parentId)
            if (CM_Get_Device_ID(parent, buffer, (uint)parentId.Length, 0) != 0)
                return identified;

        var terminator = parentId.IndexOf('\0');
        if (terminator <= 0) return identified;
        var transport = FromParent(container, parentId[..terminator], endpoint.Name, model);
        return transport.AirPods.HasValue && !transport.IsHandsFree && IsUsbIpRadio(parent)
            ? transport with { UsesUsbIpRadio = true }
            : transport;
    }

    internal static AudioRenderEndpoint FromParent(Guid container, ReadOnlySpan<char> deviceId, string? name = null, string? modelNumber = null)
    {
        var hardwareId = ReadProductHardwareId(deviceId);
        var xbox = XboxHeadsetModels.Identify(hardwareId, name, modelNumber);
        var galaxy = name is null ? null : GalaxyBudsModels.FromDeviceName(name);
        var airPods = AirPodsModels.Identify(hardwareId, modelNumber);
        if (deviceId.StartsWith(@"BTHHF", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHENUM\{0000111E-", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHENUM\{00001108-", StringComparison.OrdinalIgnoreCase))
            return new(container, true, hardwareId, xbox, galaxy, airPods);

        if (deviceId.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase) ||
            deviceId.StartsWith(@"BTHLEAUDIO\", StringComparison.OrdinalIgnoreCase))
            return new(container, false, hardwareId, xbox, galaxy, airPods);

        return new(null, false, XboxModel: xbox);
    }

    // usbip-win2 can expose the normal Windows A2DP profile while the
    // default effects pipeline still opens an unusable stream. The inbox
    // raw path keeps those virtual AirPods endpoints on working stereo PCM.
    internal static bool RequiresRawAudioGraph(DeviceInformation endpoint) =>
        Read(endpoint) is { UsesUsbIpRadio: true, IsHandsFree: false, AirPods: not null };

    internal static async Task<DeviceInformation?> GetDefaultUsbIpOutputAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            if (string.IsNullOrEmpty(id)) return null;
            var endpoint = await DeviceInformation.CreateFromIdAsync(id, EndpointProperties).AsTask(token);
            return endpoint is not null && RequiresRawAudioGraph(endpoint) ? endpoint : null;
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or ArgumentException or
                                      InvalidOperationException or System.IO.IOException)
        {
            // Metadata can disappear or be inaccessible while the default is
            // changing. The native graph can still resolve the current default.
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static unsafe bool IsUsbIpRadio(uint node)
    {
        const uint serviceProperty = 5; // CM_DRP_SERVICE
        Span<char> service = stackalloc char[64];
        for (int depth = 0; depth < 8 && CM_Get_Parent(out node, node, 0) == 0; depth++)
        {
            uint length = (uint)(service.Length * sizeof(char));
            fixed (char* buffer = service)
            {
                if (GetDevNodeProperty(node, serviceProperty, out var type, buffer, ref length, 0) != 0 ||
                    type != 1 || length != ("usbip2_ude".Length + 1) * sizeof(char))
                    continue;
            }
            if (service[.."usbip2_ude".Length].Equals("usbip2_ude", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string? ReadProductHardwareId(ReadOnlySpan<char> deviceId)
    {
        var vendor = deviceId.IndexOf("_VID&", StringComparison.OrdinalIgnoreCase);
        if (vendor < 0) return null;
        var id = deviceId[(vendor + 5)..];
        if (id.Length < 17 || !id.Slice(8, 5).Equals("_PID&", StringComparison.OrdinalIgnoreCase) ||
            (id.Length > 17 && id[17] is not ('\\' or '_')))
            return null;
        return $"{id[..8]}:{id.Slice(13, 4)}";
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Locate_DevNode(out uint node, string instanceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Parent(out uint parent, uint node, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Registry_PropertyW")]
    private static unsafe partial uint GetDevNodeProperty(uint node, uint property, out uint type, char* buffer, ref uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static unsafe partial uint CM_Get_Device_ID(uint node, char* buffer, uint size, uint flags);
}
