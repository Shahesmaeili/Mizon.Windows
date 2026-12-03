using System.Diagnostics;
using System.Buffers.Binary;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using Windows.Media.Devices;
using Windows.System;

[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<string>))]

await CheckVolumeRacesAsync();
CheckEarbudBatteryFreshness();
CheckAccessoryPackets();

var controller = DispatcherQueueController.CreateOnDedicatedThread();
var queue = controller.DispatcherQueue;
var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
try
{
    if (!queue.TryEnqueue(async () =>
    {
        SynchronizationContext.SetSynchronizationContext(new QueueContext(queue));
        var page = new MusicPageViewModel(queue);
        try
        {
            var elapsed = Stopwatch.StartNew();
            page.StartAudioRenderWatching();
            Check(!page.IsAudioDeviceListReady, "initial discovery is pending");
            page.SetAudioOutputMenuOpen(true);
            await BluetoothBatteryReader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            while (page.SelectedAudioDevice?.OutputVolume is null && elapsed.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(10);
            Check(page.SelectedAudioDevice?.OutputVolume is { Percentage: >= 0 and <= 100 }, "real volume available while Bluetooth is pending");
            Check(page.IsAudioDeviceListReady, "device list ready when the watcher completed");
            Check(!BluetoothBatteryReader.Cancelled.Task.IsCompleted, "Bluetooth was still pending");
            var selected = page.SelectedAudioDevice!;
            var rawOutputs = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
            Check(page.AudioDevices.Where(device => device.Endpoint.BluetoothContainer.HasValue)
                .GroupBy(device => device.Endpoint.BluetoothContainer).All(group => group.Count() == 1),
                "one row per identified Bluetooth headset");
            Console.WriteLine($"Windows exposed {rawOutputs.Count} endpoints, picker exposed {page.AudioDevices.Count}.");
            foreach (var bud in page.AudioDevices.Where(device => device.Title.Contains("Buds3", StringComparison.OrdinalIgnoreCase)))
                Check(bud.Endpoint.HasSeparateEarbudBatteries && bud.Telemetry.HasSeparateEarbudBatteries,
                    "the connected Buds3 is identified before battery I/O completes");
            Console.WriteLine($"Real render endpoint was selected and read in {elapsed.ElapsedMilliseconds} ms; volume={selected.OutputVolume!.Value.Percentage}%.");

            page.SetAudioOutputMenuOpen(false);
            await BluetoothBatteryReader.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(1));
            Check(page.SelectedAudioDevice == selected && selected.OutputVolume.HasValue, "closing picker preserves selected volume");
            page.SetAudioOutputMenuOpen(true);
            Check(BluetoothBatteryReader.Calls == 1, "rapid reopen coalesces old and new work");
            BluetoothBatteryReader.FinishFirst.SetResult();
            var retry = Stopwatch.StartNew();
            while (selected.Telemetry.LeftBatteryPercent is null && retry.Elapsed < TimeSpan.FromSeconds(1))
                await Task.Delay(5);
            Check(selected.Telemetry.LeftBatteryPercent == 43 && selected.Telemetry.RightBatteryPercent == 74,
                "reopen refreshes immediately after previous read unwinds");
            page.SetAudioOutputMenuOpen(false);
            page.SetAudioOutputMenuOpen(true);
            Check(BluetoothBatteryReader.Calls == 2 && selected.Telemetry.LeftBatteryPercent == 43,
                "quick reopen reuses fresh sample");
            page.SetAudioOutputMenuOpen(false);
            page.ExpireBluetoothSample();
            page.SetAudioOutputMenuOpen(true);
            Check(selected.Telemetry is { HasSeparateEarbudBatteries: true, LeftBatteryPercent: null, RightBatteryPercent: null, SignalDbm: null }
                && selected.OutputVolume.HasValue, "expired samples clear values and preserve known earbud slots");
            page.StopAudioRenderWatching();
            Check(!page.IsAudioDeviceListReady && page.SelectedAudioDevice is null && page.AudioDevices.Count == 0, "inactive page cleared");
            page.StartAudioRenderWatching();
            var deadline = Stopwatch.StartNew();
            while (page.SelectedAudioDevice?.OutputVolume is null && deadline.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(10);
            Check(page.SelectedAudioDevice?.Id == selected.Id && page.SelectedAudioDevice != selected &&
                page.SelectedAudioDevice.OutputVolume.HasValue, "fresh volume and restored selection on page re-entry");
            page.StopAudioRenderWatching();
            completed.TrySetResult();
        }
        catch (Exception error)
        {
            page.StopAudioRenderWatching();
            completed.TrySetException(error);
        }
    })) throw new Exception("Could not start dispatcher test.");
    await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
}
finally { await controller.ShutdownQueueAsync(); }
Console.WriteLine("Output volume, lifecycle, stale reads and Bluetooth isolation passed.");

static void CheckEarbudBatteryFreshness()
{
    var container = Guid.NewGuid();
    var pair = AudioRenderEndpoint.FromParent(container, @"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&00010075_PID&A013\example");
    Check(pair.HasSeparateEarbudBatteries, "known Buds3 PnP product exposes two slots");
    Check(!AudioRenderEndpoint.FromParent(container, @"BTHENUM\example_VID&0001045E_PID&0B16").HasSeparateEarbudBatteries,
        "Xbox hardware continues to expose a single battery");
    var device = new AudioDeviceItemViewModel { Id = "buds", Title = "Buds", DeviceInformation = null!, Endpoint = pair };
    Check(device.Telemetry.HasSeparateEarbudBatteries, "both slots exist before polling");
    device.UpdateBluetoothTelemetry(new(null, 90, 91, null, true), 1_000, 30_000);
    device.UpdateBluetoothTelemetry(new(50, null, null, null), 5_000, 30_000);
    Check(device.Telemetry is { BatteryPercent: null, LeftBatteryPercent: 90, RightBatteryPercent: 91 },
        "a brief aggregate sample cannot replace either recent side");
    device.UpdateBluetoothTelemetry(new(null, 89, null, -54, true), 31_000, 30_000);
    Check(device.Telemetry is { HasSeparateEarbudBatteries: true, LeftBatteryPercent: 89, RightBatteryPercent: null },
        "a newer left sample cannot extend the lifetime of the old right sample");
    device.AccessoryDetails = new(new(92, null), new(87, null), null, null);
    Check(device.DisplayTelemetry is { LeftBatteryPercent: 92, RightBatteryPercent: 87, SignalDbm: -54 },
        "device-specific percentages update the same icons as standard telemetry");
    device.AccessoryDetails = null;
    Check(device.DisplayTelemetry is { LeftBatteryPercent: 89, RightBatteryPercent: null },
        "an expired device-specific sample restores independently fresh standard telemetry");
}

static void CheckAccessoryPackets()
{
    var status = new byte[13];
    status[2] = 93;
    status[3] = 83;
    status[6] = 0x31;
    status[7] = 98;
    status[12] = 1;
    var snapshot = SamsungBudsProtocol.ReadStatus(status) ?? throw new Exception("Missing state.");
    Check(snapshot is { Left: { Charge: 93, Placement: EarbudPlacement.InCase }, Right: { Charge: 83, Placement: EarbudPlacement.Wearing },
            CaseCharge: 98, NoiseCancellation: true }, "Bluetooth status separates batteries, position, case and ANC");
    var data = new byte[69];
    Check(SamsungBudsProtocol.WithDiagnostics(snapshot, data).Left.Voltage is null &&
        SamsungBudsProtocol.WithDiagnostics(snapshot, data).Right.Temperature is null, "unavailable sensor data never becomes a zero measurement");
    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(55), 359);
    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(57), 341);
    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(61), 430);
    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(67), 401);
    Check(SamsungBudsProtocol.WithDiagnostics(snapshot, data) is { Left: { Voltage: 4.3, Temperature: 35.9 },
        Right: { Voltage: 4.01, Temperature: 34.1 } }, "voltages and temperatures preserve device units and precision");
    var command = SamsungBudsProtocol.Request(SamsungBudsProtocol.NoiseMode, 1);
    Check(SamsungBudsProtocol.IsValidBody(command.AsSpan(3)), "command framing writes the expected checksum");
    command[4] ^= 1;
    Check(!SamsungBudsProtocol.IsValidBody(command.AsSpan(3)), "a corrupted frame cannot change accessory state");
}

static async Task CheckVolumeRacesAsync()
{
    var device = new AudioDeviceItemViewModel { Id = "synthetic", Title = "synthetic", DeviceInformation = null! };
    Check(device.OutputVolume is null && !device.IsVolumeUnavailable, "initial volume is pending");
    await device.RefreshVolumeAsync(default, _ => null);
    Check(!device.IsVolumeUnavailable, "initial transient failure does not display unavailability");
    await device.RefreshVolumeAsync(default, _ => null);
    Check(device.IsVolumeUnavailable && device.OutputVolume is null, "repeated failure is unavailable");
    var known = new AudioEndpointVolumeState(42, true);
    await device.RefreshVolumeAsync(default, _ => known);
    Check(device.OutputVolume == known && known.IsSilent && !device.IsVolumeUnavailable, "read restores muted endpoint");
    await device.RefreshVolumeAsync(default, _ => null);
    Check(device.OutputVolume == known && !device.IsVolumeUnavailable, "transient failure retains last read");
    await CheckLateRead(cancel: false);
    await CheckLateRead(cancel: true);

    async Task CheckLateRead(bool cancel)
    {
        using var release = new ManualResetEventSlim();
        using var lifetime = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = device.RefreshVolumeAsync(lifetime.Token, _ =>
        {
            entered.SetResult();
            return release.Wait(TimeSpan.FromSeconds(2)) ? new(80, false) : throw new TimeoutException();
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try
        {
            await device.RefreshVolumeAsync(default, _ => throw new Exception("Overlapping read was allowed."));
            if (cancel) lifetime.Cancel();
            else device.VolumeRevision++; // A slider write supersedes this read.
        }
        finally { release.Set(); }
        await reading;
        Check(device.OutputVolume == known && !device.IsVolumeUnavailable, "superseded read was ignored");
    }
}

static void Check(bool success, string message)
{
    if (!success) throw new Exception(message);
}

file sealed class QueueContext(DispatcherQueue queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => queue.TryEnqueue(() => d(state));
}
