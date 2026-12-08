using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using Windows.Storage.Streams;

namespace Mizon.Windows.Integrations.Audio;

internal static class BluetoothBatteryReader
{
    private const string Container = "System.Devices.ContainerId";
    private const string Battery = "System.Devices.BatteryLife";
    private const string ChargingState = "System.Devices.ChargingState";
    private const string Connected = "System.Devices.Connected";
    private static readonly Guid BatteryLevelStatus = new("00002bed-0000-1000-8000-00805f9b34fb");
    private static readonly List<string> ChargingProperties = [ChargingState, Connected];
    private const string AepContainer = "System.Devices.Aep.ContainerId";
    private const string AepConnected = "System.Devices.Aep.IsConnected";
    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string AepAddressType = "System.Devices.Aep.Bluetooth.Le.AddressType";
    private const string HfpBattery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    // The app registers List<string> as an AOT-safe WinRT IIterable<string>.
    private static readonly List<string> RenderProperties = [Container, Battery, ChargingState];
    private static readonly List<string> ClassicProperties = [AepContainer];
    private static readonly List<string> LowEnergyProperties = [AepContainer, AepConnected, AepAddress, AepAddressType];
    private static readonly List<string> ServiceProperties = [Container];
    private static readonly List<string> HandsFreeProperties = [HfpBattery, ChargingState];
    // Internal render devices often share the whole computer's container.
    private static readonly Guid ComputerContainer = new("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly ConcurrentDictionary<string, byte> ActiveBatteryReads = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IReadOnlyDictionary<string, BluetoothAudioTelemetry>> ReadAsync(
        IReadOnlyList<string> endpointIds, CancellationToken token, IReadOnlySet<string>? chargingEndpoints = null,
        bool includeSignal = true)
    {
        token.ThrowIfCancellationRequested();
        var output = new Dictionary<string, BluetoothAudioTelemetry>(StringComparer.OrdinalIgnoreCase);
        if (endpointIds.Count == 0)
            return output;

        IReadOnlyList<DeviceInformation> renders;
        if (!includeSignal && endpointIds.Count == 1)
        {
            var selected = await DeviceInformation.CreateFromIdAsync(endpointIds[0], RenderProperties, DeviceInformationKind.DeviceInterface)
                .AsTask(token).ConfigureAwait(false);
            if (selected is null) return output;
            renders = new[] { selected };
        }
        else
            renders = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), RenderProperties)
                .AsTask(token).ConfigureAwait(false);
        var requested = new HashSet<string>(endpointIds, StringComparer.OrdinalIgnoreCase);
        var groups = renders.Where(d => requested.Contains(d.Id) && ContainerId(d, Container).HasValue)
            .ToLookup(d => ContainerId(d, Container)!.Value);
        if (groups.Count == 0)
            return output;

        Guid? singleContainer = !includeSignal && groups.Count == 1 ? groups.First().Key : null;
        string WithinSelection(string selector, string property) => singleContainer is Guid id
            ? $"({selector}) AND {property}:=\"{id:B}\"" : selector;
        var classicTask = EnumerateAsync(WithinSelection(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), AepContainer),
            ClassicProperties, DeviceInformationKind.AssociationEndpoint, token);
        var leTask = EnumerateAsync(WithinSelection(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), AepContainer),
            LowEnergyProperties, DeviceInformationKind.AssociationEndpoint, token);
        var servicesTask = EnumerateAsync(WithinSelection(GattDeviceService.GetDeviceSelectorFromUuid(GattServiceUuids.Battery), Container),
            ServiceProperties, DeviceInformationKind.DeviceInterface, token);
        await Task.WhenAll(classicTask, leTask, servicesTask).ConfigureAwait(false);

        var connected = classicTask.Result.Select(d => ContainerId(d, AepContainer)).ToHashSet();
        var pairedLowEnergy = leTask.Result.Select(d => ContainerId(d, AepContainer)).ToHashSet();
        foreach (var device in leTask.Result.Where(d => d.Properties.TryGetValue(AepConnected, out var value) && value is true))
            connected.Add(ContainerId(device, AepContainer));
        var leAddresses = new Dictionary<BluetoothRadioAddress, Guid>();
        foreach (var device in leTask.Result)
        {
            if (includeSignal && ContainerId(device, AepContainer) is { } id && groups.Contains(id) && connected.Contains(id)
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
            var direct = UniqueReading(group.Select(d => d.Properties.TryGetValue(Battery, out var value) ? Percent(value) : null));
            bool includeCharging = chargingEndpoints is not null && group.Any(d => chargingEndpoints.Contains(d.Id));
            var windowsCharging = includeCharging
                ? ReadWindowsChargingAsync(id, group, connected.Contains(id), token) : Task.FromResult<bool?>(null);
            var services = servicesTask.Result.Where(d => ContainerId(d, Container) == id).ToArray();
            // A2DP can be temporarily inactive between output switches even with paired BAS interfaces.
            if (!connected.Contains(id) && !(pairedLowEnergy.Contains(id) && services.Length > 0))
                return (id, value: new BluetoothAudioTelemetry(direct, null, null, null, DeviceIsCharging: await windowsCharging.ConfigureAwait(false)));

            var readings = Task.WhenAll(services.Select(d => ReadBatteryAsync(d.Id, includeCharging, token)));
            await Task.WhenAll(windowsCharging, readings).ConfigureAwait(false);
            var telemetry = Combine(readings.Result, direct, windowsCharging.Result);
            var needHandsFreeCharging = includeCharging && connected.Contains(id) && windowsCharging.Result is null &&
                !readings.Result.Any(r => r.IsCharging.HasValue);
            if (!telemetry.HasSeparateEarbudBatteries && (telemetry.BatteryPercent is null || needHandsFreeCharging))
            {
                // Windows HFP exposes a single device reading on the Hands-Free devnode.
                var filter = $"System.Devices.ContainerId:=\"{id:B}\" AND System.Devices.Present:=System.StructuredQueryType.Boolean#True";
                var nodes = await EnumerateAsync(filter, HandsFreeProperties, DeviceInformationKind.Device, token).ConfigureAwait(false);
                var handsFree = nodes.Where(d => d.Id.StartsWith(@"BTHENUM\{0000111e-", StringComparison.OrdinalIgnoreCase));
                var hfp = UniqueReading(handsFree.Select(d => d.Properties.TryGetValue(HfpBattery, out var value) ? Percent(value) : null));
                var charging = needHandsFreeCharging
                    ? UniqueReading(handsFree.Select(d => d.Properties.TryGetValue(ChargingState, out var value)
                        ? DecodeWindowsCharging(value) : null)) : null;
                telemetry = telemetry with
                {
                    BatteryPercent = telemetry.BatteryPercent ?? hfp,
                    DeviceIsCharging = telemetry.DeviceIsCharging ?? charging
                };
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

    private static async Task<bool?> ReadWindowsChargingAsync(Guid id, IEnumerable<DeviceInformation> endpoints,
        bool bluetoothConnected, CancellationToken token)
    {
        bool? charging = null;
        var connected = bluetoothConnected;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(850));
        try
        {
            var device = await DeviceInformation.CreateFromIdAsync(id.ToString("B"), ChargingProperties, DeviceInformationKind.DeviceContainer)
                .AsTask(budget.Token).WaitAsync(budget.Token).ConfigureAwait(false);
            if (device is not null)
            {
                connected |= device.Properties.TryGetValue(Connected, out var present) && present is true;
                device.Properties.TryGetValue(ChargingState, out var value);
                charging = DecodeWindowsCharging(value);
            }
        }
        catch (Exception ex) when (IsDeviceError(ex) || ex is OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
        }
        if (!connected) return null;
        return UniqueReading(endpoints.Select(d => d.Properties.TryGetValue(ChargingState, out var value)
            ? DecodeWindowsCharging(value) : null).Append(charging));
    }

    internal static bool? DecodeWindowsCharging(object? value) => value switch
    {
        (byte)0 => false,
        (byte)1 => true,
        _ => null
    };

    private static async Task<BatteryReading> ReadBatteryAsync(string serviceId, bool includeCharging, CancellationToken token)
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
            return await ReadBatteryCoreAsync(serviceId, includeCharging, budget, probe).WaitAsync(deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return probe.Reading;
        }
    }

    private static async Task<BatteryReading> ReadBatteryCoreAsync(
        string serviceId, bool includeCharging, CancellationTokenSource timeout, BatteryProbe probe)
    {
        try
        {
            using var service = await GattDeviceService.FromIdAsync(serviceId).AsTask(timeout.Token).ConfigureAwait(false);
            if (service is null)
                return default;
            var result = includeCharging
                ? await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached).AsTask(timeout.Token).ConfigureAwait(false)
                : await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel).AsTask(timeout.Token).ConfigureAwait(false);
            if (result.Status != GattCommunicationStatus.Success) return default;
            var levels = result.Characteristics.Where(c => c.Uuid == GattCharacteristicUuids.BatteryLevel).ToArray();
            if (levels.Length != 1) return default;
            var characteristic = levels[0];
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
            if (read.Status == GattCommunicationStatus.Success && read.Value.Length == 1)
            {
                using var reader = DataReader.FromBuffer(read.Value);
                probe.Percentage = reader.ReadByte();
            }
            if (!includeCharging || role is not (BatteryRole.Main or BatteryRole.Unlabeled))
                return probe.Reading;
            var statuses = result.Characteristics.Where(c => c.Uuid == BatteryLevelStatus).ToArray();
            if (statuses.Length != 1 || !statuses[0].CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
                return probe.Reading;
            var status = await statuses[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token).ConfigureAwait(false);
            if (status.Status != GattCommunicationStatus.Success || status.Value.Length is < 3 or > 7)
                return probe.Reading;
            using var statusReader = DataReader.FromBuffer(status.Value);
            var fields = new byte[status.Value.Length];
            statusReader.ReadBytes(fields);
            return probe.Reading with { IsCharging = DecodeBatteryLevelStatus(fields) };
        }
        catch (Exception ex) when (IsDeviceError(ex) || ex is OperationCanceledException)
        {
            return probe.Reading;
        }
        finally
        {
            timeout.Dispose();
            ActiveBatteryReads.TryRemove(serviceId, out _);
        }
    }

    // Bluetooth GATT Specification Supplement 3.31. Optional fields follow the mandatory power state.
    internal static bool? DecodeBatteryLevelStatus(ReadOnlySpan<byte> fields)
    {
        if (fields.Length < 3) return null;
        var flags = fields[0];
        var hasIdentifier = (flags & 1) != 0;
        var size = 3 + (hasIdentifier ? 2 : 0) + ((flags >> 1) & 1) + ((flags >> 2) & 1);
        if ((flags & 0xF8) != 0 || fields.Length != size || (fields[1] & 1) == 0) return null;
        if (hasIdentifier && GetRole(1, BinaryPrimitives.ReadUInt16LittleEndian(fields[3..])) != BatteryRole.Main)
            return null;
        return ((fields[1] >> 5) & 3) switch { 1 => true, 2 or 3 => false, _ => null };
    }

    internal static BluetoothAudioTelemetry Combine(IReadOnlyList<BatteryReading> readings, byte? endpoint, bool? windowsCharging = null)
    {
        var left = UniqueReading(readings.Where(r => r.Role == BatteryRole.Left).Select(r => r.Percent));
        var right = UniqueReading(readings.Where(r => r.Role == BatteryRole.Right).Select(r => r.Percent));
        if (readings.Any(reading => reading.Role is BatteryRole.Left or BatteryRole.Right))
            return new(null, left, right, null, HasSeparateEarbudBatteries: true);

        var main = UniqueReading(readings.Where(r => r.Role == BatteryRole.Main).Select(r => r.Percent));
        if (!main.HasValue && readings.Count == 1 && readings[0].Role == BatteryRole.Unlabeled)
            main = readings[0].Percent;
        var deviceCells = readings.Count == 1 && readings[0].Role == BatteryRole.Unlabeled
            ? readings : readings.Where(r => r.Role == BatteryRole.Main);
        var charging = UniqueReading(deviceCells.Select(r => r.IsCharging).Append(windowsCharging));
        return new(main ?? endpoint, null, null, null, DeviceIsCharging: charging);
    }

    private static T? UniqueReading<T>(IEnumerable<T?> readings) where T : struct, IEquatable<T>
    {
        T? result = null;
        foreach (var reading in readings)
        {
            if (!reading.HasValue)
                continue;
            if (result.HasValue && !result.Value.Equals(reading.Value))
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

    internal readonly record struct BatteryReading(BatteryRole Role, byte? Percent, bool? IsCharging = null);
    internal enum BatteryRole { Other, Unlabeled, Main, Left, Right }

    private sealed class BatteryProbe
    {
        internal volatile BatteryRole Role;
        internal volatile int Percentage = -1;
        internal BatteryReading Reading => new(Role, Percent(Percentage));
    }
}
