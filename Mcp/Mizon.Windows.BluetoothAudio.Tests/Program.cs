using Mizon.Windows.Services;
using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;
using static Mizon.Windows.Services.BluetoothBatteryReader;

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
Check((await ReadAsync([], default)).Count == 0, "no endpoints");
try
{
    await ReadAsync(["fake"], new CancellationToken(true));
    throw new Exception("pre-cancelled call did not cancel");
}
catch (OperationCanceledException) { }
Console.WriteLine("Passed Bluetooth battery identity, ranges, roles, signal freshness and cancellation checks.");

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
