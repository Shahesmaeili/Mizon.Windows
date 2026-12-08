using Mizon.Windows.Integrations.Audio;
using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using static Mizon.Windows.Integrations.Audio.BluetoothBatteryReader;

[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<string>))]

Check(GetRole(1, 0x010D) == BatteryRole.Left && GetRole(1, 0x010E) == BatteryRole.Right, "SIG left/right roles");
Check(GetRole(2, 0x010D) == BatteryRole.Other && GetRole(1, 0x0110) == BatteryRole.Other, "vendor/external roles");
Check(Percent((byte)255) == null && Percent(-1) == null && Percent((ushort)101) == null, "unknown percentages");
Check(Percent((byte)0) == 0 && Percent(100u) == 100, "range endpoints");
Check(Combine([new(BatteryRole.Left, 93), new(BatteryRole.Right, 96), new(BatteryRole.Other, 40)], 40)
      == new BluetoothAudioTelemetry(null, 93, 96, null, true), "case cannot mask earbud levels");
Check(Combine([new(BatteryRole.Left, 0)], 50) == new BluetoothAudioTelemetry(null, 0, null, null, true), "one empty bud");
Check(Combine([new(BatteryRole.Left, 40), new(BatteryRole.Left, 90)], null)
      == new BluetoothAudioTelemetry(null, null, null, null, true), "conflicting readings retain the battery layout");
Check(Combine([new(BatteryRole.Left, null), new(BatteryRole.Right, null)], 50)
      == new BluetoothAudioTelemetry(null, null, null, null, true), "unreadable buds never masquerade as one battery");
Check(new BluetoothAudioTelemetry(50, null, null, -53)
      .WithKnownBatteryLayout(new BluetoothAudioTelemetry(null, 80, 90, null, true))
      == new BluetoothAudioTelemetry(null, null, null, -53, true), "a transient fallback preserves the two slots");
Check(Combine([new(BatteryRole.Unlabeled, 40), new(BatteryRole.Unlabeled, 90)], null) == default, "multiple unlabeled cells");
Check(Combine([new(BatteryRole.Unlabeled, 40), default], null) == default, "unknown sibling");
Check(Combine([new(BatteryRole.Unlabeled, 78)], null).BatteryPercent == 78, "single unlabeled BAS");
Check(Combine([new(BatteryRole.Other, 44)], 55).BatteryPercent == 55, "exact fallback");
Check(BluetoothRadioAddress.TryCreate("01:02:03:04:05:06", (byte)0, out var address)
      && address == new BluetoothRadioAddress(0x010203040506, BluetoothAddressType.Public), "full LE address");
Check(BluetoothRadioAddress.TryCreate("01:02:03:04:05:06", 1u, out var random)
      && address != random, "public and random namespaces");
Check(!BluetoothRadioAddress.TryCreate("01:02:03:04:ZZ:06", 0, out _)
      && !BluetoothRadioAddress.TryCreate("01:02:03:04:05:06", null, out _), "ambiguous and malformed addresses");
var now = DateTimeOffset.UtcNow;
Check(BluetoothAudioSignalReader.IsFreshSample(-70, now, now)
      && !BluetoothAudioSignalReader.IsFreshSample(-127, now, now)
      && !BluetoothAudioSignalReader.IsFreshSample(-70, now.AddMinutes(-1), now), "fresh real RSSI only");
Check(DecodeWindowsCharging((byte)1) == true && DecodeWindowsCharging((byte)0) == false &&
      DecodeWindowsCharging((byte)2) is null && DecodeWindowsCharging(null) is null &&
      DecodeWindowsCharging(1) is null, "Windows device charging enumerations and typed unknown");
Check(DecodeBatteryLevelStatus([0, 0x21, 0]) == true && DecodeBatteryLevelStatus([0, 0x41, 0]) == false &&
      DecodeBatteryLevelStatus([0, 0x61, 0]) == false, "explicit Bluetooth charge and discharge states");
Check(DecodeBatteryLevelStatus([0, 0x03, 0]) is null && DecodeBatteryLevelStatus([0, 0x20, 0]) is null &&
      DecodeBatteryLevelStatus([1, 0x21, 0]) is null && DecodeBatteryLevelStatus([8, 0x21, 0]) is null,
      "external power alone, missing battery and malformed status do not imply charging");
Check(DecodeBatteryLevelStatus([7, 0x21, 0, 6, 1, 99, 0]) == true &&
      DecodeBatteryLevelStatus([1, 0x21, 0, 13, 1]) is null, "main vs left-cell identifier");
Check(Combine([new(BatteryRole.Main, 89, false)], null, false).DeviceIsCharging == false &&
      Combine([new(BatteryRole.Main, 89, true)], null, false).DeviceIsCharging is null &&
      Combine([new(BatteryRole.Unlabeled, 55, true)], null).DeviceIsCharging == true &&
      Combine([new(BatteryRole.Unlabeled, 55, true), default], null).DeviceIsCharging is null &&
      Combine([new(BatteryRole.Left, 93, true), new(BatteryRole.Right, 96, false)], null, true).DeviceIsCharging is null &&
      Combine([], 100).DeviceIsCharging is null, "whole-headset identity, conflicting reports and unknown charge");
Check((await ReadAsync([], default)).Count == 0, "no endpoints");
try
{
    await ReadAsync(["fake"], new CancellationToken(true));
    throw new Exception("pre-cancelled call did not cancel");
}
catch (OperationCanceledException) { }
Console.WriteLine("Passed Bluetooth battery identity, ranges, roles, signal freshness and cancellation checks.");

if (args.Contains("--live-xbox"))
{
    const string containerKey = "System.Devices.ContainerId", chargingKey = "System.Devices.ChargingState";
    List<string> properties = [containerKey, chargingKey];
    var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
    var headsets = devices.Where(d => d.Name.Contains("Xbox Wireless Headset", StringComparison.OrdinalIgnoreCase)).ToArray();
    var ids = headsets.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var bas = await DeviceInformation.FindAllAsync(
        Windows.Devices.Bluetooth.GenericAttributeProfile.GattDeviceService.GetDeviceSelectorFromUuid(
            Windows.Devices.Bluetooth.GenericAttributeProfile.GattServiceUuids.Battery), properties, DeviceInformationKind.DeviceInterface);
    foreach (var headset in headsets)
    {
        if (!headset.Properties.TryGetValue(containerKey, out var value) || value is not Guid id) continue;
        var container = await DeviceInformation.CreateFromIdAsync(id.ToString("B"), properties, DeviceInformationKind.DeviceContainer);
        var count = bas.Count(d => d.Properties.TryGetValue(containerKey, out var member) && member is Guid g && g == id);
        Console.WriteLine($"Matched BAS interfaces={count}; Windows endpoint state={Charging(headset)}, container state={Charging(container)}.");
    }
    static string Charging(DeviceInformation? info) =>
        info?.Properties.TryGetValue("System.Devices.ChargingState", out var value) == true && value is not null
            ? DecodeWindowsCharging(value)?.ToString() ?? "unknown" : "not supplied";
    using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var readings = await ReadAsync(ids.ToArray(), budget.Token, ids);
    Console.WriteLine($"Available Xbox Wireless Headset render endpoints: {ids.Count}.");
    foreach (var value in ids.Select(id => readings.GetValueOrDefault(id)).Distinct())
        Console.WriteLine($"Xbox headset battery={value.BatteryPercent?.ToString() ?? "unknown"}%, charging={value.DeviceIsCharging?.ToString() ?? "unknown"}.");
}

if (args.Contains("--live"))
{
    var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
    using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var timer = Stopwatch.StartNew();
    var values = await ReadAsync(devices.Select(d => d.Id).ToArray(), budget.Token);
    foreach (var value in values.Values)
        Console.WriteLine($"Endpoint battery={value.BatteryPercent} paired={value.HasSeparateEarbudBatteries} left={value.LeftBatteryPercent} right={value.RightBatteryPercent} signal={value.SignalDbm}");
    Console.WriteLine($"Live endpoints with telemetry {values.Count}/{devices.Count}, elapsed {timer.ElapsedMilliseconds} ms");
}

static void Check(bool enabled, string message)
{
    if (!enabled)
        throw new Exception(message);
}
