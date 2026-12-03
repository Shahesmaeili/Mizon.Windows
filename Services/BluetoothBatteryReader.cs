using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using Windows.Storage.Streams;

namespace Mizon.Windows.Services;

internal static class BluetoothBatteryReader
{
    private const string Container = "System.Devices.ContainerId";
    private const string Battery = "System.Devices.BatteryLife";
    private const string AepContainer = "System.Devices.Aep.ContainerId";
    private const string AepConnected = "System.Devices.Aep.IsConnected";
    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string AepAddressType = "System.Devices.Aep.Bluetooth.Le.AddressType";
    private const string HfpBattery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    // The app registers List<string> as an AOT-safe WinRT IIterable<string>.
    private static readonly List<string> RenderProperties = [Container, Battery];
    private static readonly List<string> ClassicProperties = [AepContainer];
    private static readonly List<string> LowEnergyProperties = [AepContainer, AepConnected, AepAddress, AepAddressType];
    private static readonly List<string> ServiceProperties = [Container];
    private static readonly List<string> HandsFreeProperties = [HfpBattery];
    // Internal render devices often share the whole computer's container.
    private static readonly Guid ComputerContainer = new("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly ConcurrentDictionary<string, byte> ActiveBatteryReads = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IReadOnlyDictionary<string, BluetoothAudioTelemetry>> ReadAsync(
        IReadOnlyList<string> endpointIds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var output = new Dictionary<string, BluetoothAudioTelemetry>(StringComparer.OrdinalIgnoreCase);
        if (endpointIds.Count == 0)
            return output;

        var renders = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), RenderProperties)
            .AsTask(token).ConfigureAwait(false);
        var requested = new HashSet<string>(endpointIds, StringComparer.OrdinalIgnoreCase);
        var groups = renders.Where(d => requested.Contains(d.Id) && ContainerId(d, Container).HasValue)
            .ToLookup(d => ContainerId(d, Container)!.Value);
        if (groups.Count == 0)
            return output;

        var classicTask = EnumerateAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            ClassicProperties, DeviceInformationKind.AssociationEndpoint, token);
        var leTask = EnumerateAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            LowEnergyProperties, DeviceInformationKind.AssociationEndpoint, token);
        var servicesTask = EnumerateAsync(GattDeviceService.GetDeviceSelectorFromUuid(GattServiceUuids.Battery),
            ServiceProperties, DeviceInformationKind.DeviceInterface, token);
        await Task.WhenAll(classicTask, leTask, servicesTask).ConfigureAwait(false);

        var connected = classicTask.Result.Select(d => ContainerId(d, AepContainer)).ToHashSet();
        var pairedLowEnergy = leTask.Result.Select(d => ContainerId(d, AepContainer)).ToHashSet();
        foreach (var device in leTask.Result.Where(d => d.Properties.TryGetValue(AepConnected, out var value) && value is true))
            connected.Add(ContainerId(device, AepContainer));
        var leAddresses = new Dictionary<BluetoothRadioAddress, Guid>();
        foreach (var device in leTask.Result)
        {
            if (ContainerId(device, AepContainer) is { } id && groups.Contains(id) && connected.Contains(id)
                && device.Properties.TryGetValue(AepAddress, out var address)
                && device.Properties.TryGetValue(AepAddressType, out var type)
                && BluetoothRadioAddress.TryCreate(address, type, out var key))
            {
                if (!leAddresses.TryAdd(key, id) && leAddresses[key] != id)
                    leAddresses[key] = Guid.Empty; // Ambiguous OS identity cannot identify a headset.
            }
        }

        var signalTask = BluetoothAudioSignalReader.SampleAsync(leAddresses, token);
        var batteriesTask = Task.WhenAll(groups.Select(async group =>
        {
            var id = group.Key;
            var direct = UniquePercentage(group.Select(d => d.Properties.TryGetValue(Battery, out var value) ? Percent(value) : null));
            var services = servicesTask.Result.Where(d => ContainerId(d, Container) == id).ToArray();
            // A2DP can be temporarily inactive between output switches even with paired BAS interfaces.
            if (!connected.Contains(id) && !(pairedLowEnergy.Contains(id) && services.Length > 0))
                return (id, value: new BluetoothAudioTelemetry(direct, null, null, null));

            var readings = await Task.WhenAll(services.Select(d => ReadBatteryAsync(d.Id, token))).ConfigureAwait(false);
            var telemetry = Combine(readings, direct);
            if (telemetry == default)
            {
                // Windows HFP exposes a single device reading on the Hands-Free devnode.
                var filter = $"System.Devices.ContainerId:=\"{id:B}\" AND System.Devices.Present:=System.StructuredQueryType.Boolean#True";
                var nodes = await EnumerateAsync(filter, HandsFreeProperties, DeviceInformationKind.Device, token).ConfigureAwait(false);
                var hfp = UniquePercentage(nodes.Where(d => d.Id.StartsWith(@"BTHENUM\{0000111e-", StringComparison.OrdinalIgnoreCase))
                    .Select(d => d.Properties.TryGetValue(HfpBattery, out var value) ? Percent(value) : null));
                telemetry = telemetry with { BatteryPercent = hfp };
            }
            return (id, value: telemetry);
        }));
        await Task.WhenAll(batteriesTask, signalTask).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        foreach (var (id, battery) in batteriesTask.Result)
        {
            var value = signalTask.Result.TryGetValue(id, out var strength) ? battery with { SignalDbm = strength } : battery;
            if (value != default)
                foreach (var device in groups[id])
                    output[device.Id] = value;
        }
        return output;
    }

    private static async Task<IReadOnlyList<DeviceInformation>> EnumerateAsync(
        string selector, List<string> properties, DeviceInformationKind kind, CancellationToken token)
    {
        try
        {
            return await DeviceInformation.FindAllAsync(selector, properties, kind).AsTask(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            token.ThrowIfCancellationRequested();
            return [];
        }
    }

    private static async Task<BatteryReading> ReadBatteryAsync(string serviceId, CancellationToken token)
    {
        // WinRT may only acknowledge cancellation after the driver's own timeout.
        // Return within the menu budget without reopening a still-pending service.
        if (!ActiveBatteryReads.TryAdd(serviceId, 0))
            return default;
        var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        var probe = new BatteryProbe();
        var deadline = budget.Token;
        budget.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            return await ReadBatteryCoreAsync(serviceId, budget, probe).WaitAsync(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(probe.Role, null);
        }
    }

    private static async Task<BatteryReading> ReadBatteryCoreAsync(
        string serviceId, CancellationTokenSource timeout, BatteryProbe probe)
    {
        try
        {
            using var service = await GattDeviceService.FromIdAsync(serviceId).AsTask(timeout.Token).ConfigureAwait(false);
            if (service is null)
                return default;
            var result = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel)
                .AsTask(timeout.Token).ConfigureAwait(false);
            if (result.Status != GattCommunicationStatus.Success || result.Characteristics.Count != 1)
                return default;
            var characteristic = result.Characteristics[0];
            var formats = characteristic.PresentationFormats;
            var role = formats.Count switch
            {
                0 => BatteryRole.Unlabeled,
                1 => GetRole(formats[0].Namespace, formats[0].Description),
                _ => BatteryRole.Other
            };
            if (role == BatteryRole.Other)
                return default;
            probe.Role = role;
            var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token).ConfigureAwait(false);
            if (read.Status != GattCommunicationStatus.Success || read.Value.Length != 1)
                return new(role, null);
            using var reader = DataReader.FromBuffer(read.Value);
            return new(role, Percent(reader.ReadByte()));
        }
        catch (Exception ex) when (IsDeviceError(ex) || ex is OperationCanceledException)
        {
            return new(probe.Role, null);
        }
        finally
        {
            timeout.Dispose();
            ActiveBatteryReads.TryRemove(serviceId, out _);
        }
    }

    internal static BluetoothAudioTelemetry Combine(IReadOnlyList<BatteryReading> readings, byte? endpoint)
    {
        var left = UniquePercentage(readings.Where(r => r.Role == BatteryRole.Left).Select(r => r.Percent));
        var right = UniquePercentage(readings.Where(r => r.Role == BatteryRole.Right).Select(r => r.Percent));
        if (readings.Any(reading => reading.Role is BatteryRole.Left or BatteryRole.Right))
            return new(null, left, right, null, HasSeparateEarbudBatteries: true);

        var main = UniquePercentage(readings.Where(r => r.Role == BatteryRole.Main).Select(r => r.Percent));
        if (!main.HasValue && readings.Count == 1 && readings[0].Role == BatteryRole.Unlabeled)
            main = readings[0].Percent;
        return new(main ?? endpoint, null, null, null);
    }

    private static byte? UniquePercentage(IEnumerable<byte?> readings)
    {
        byte? result = null;
        foreach (var reading in readings)
        {
            if (!reading.HasValue)
                continue;
            if (result.HasValue && result != reading)
                return null;
            result = reading;
        }
        return result;
    }

    // Bluetooth SIG GATT Namespace Descriptors (BAS 1.1 §3.1.2.1 / CAP §7.5.1).
    internal static BatteryRole GetRole(byte formatNamespace, ushort description) => (formatNamespace, description) switch
    {
        (1, 0x0106) => BatteryRole.Main,
        (1, 0x010D) => BatteryRole.Left,
        (1, 0x010E) => BatteryRole.Right,
        _ => BatteryRole.Other
    };

    internal static byte? Percent(object? value) => value switch
    {
        byte b when b <= 100 => b,
        ushort n when n <= 100 => (byte)n,
        uint n when n <= 100 => (byte)n,
        int n when n is >= 0 and <= 100 => (byte)n,
        _ => null
    };

    private static Guid? ContainerId(DeviceInformation device, string key) =>
        device.Properties.TryGetValue(key, out var value) && value is Guid id && id != Guid.Empty && id != ComputerContainer ? id : null;

    internal static bool IsDeviceError(Exception ex) =>
        ex is UnauthorizedAccessException or COMException or InvalidOperationException or ArgumentException or IOException;

    internal readonly record struct BatteryReading(BatteryRole Role, byte? Percent);
    internal enum BatteryRole { Other, Unlabeled, Main, Left, Right }

    private sealed class BatteryProbe
    {
        internal volatile BatteryRole Role;
    }
}
