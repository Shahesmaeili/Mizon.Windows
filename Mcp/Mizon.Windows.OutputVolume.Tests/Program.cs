using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Integrations.Audio.Xbox;
using System.Diagnostics;
using System.Buffers.Binary;
using Windows.Media.Devices;
using Windows.System;

[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<string>))]

AudioOutputPopupLayoutTests.Run();
if (args.Contains("--popup-layout")) return;

SamsungCasePowerTests.Run();
if (args.Contains("--case-power")) return;

if (args.Contains("--accessory-lifetime"))
{
    await CheckPersistentWatchAsync();
    return;
}

await CheckCaseChargeShortcutAsync();
if (args.Contains("--case-charge")) return;

await CheckVolumeRacesAsync();
CheckEarbudBatteryFreshness();
CheckAirPodsBatteryFreshness();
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

            await CheckAccessoryCommandLifecycleAsync(page, selected);

            page.SetAudioOutputMenuOpen(false);
            Check(!BluetoothBatteryReader.Cancelled.Task.IsCompleted, "closing keeps the bounded battery read in flight");
            Check(page.SelectedAudioDevice == selected && selected.OutputVolume.HasValue, "closing picker preserves selected volume");
            page.SetAudioOutputMenuOpen(true);
            Check(BluetoothBatteryReader.Calls == 1, "rapid reopen shares the existing read");
            page.SetAudioOutputMenuOpen(false);
            BluetoothBatteryReader.FinishFirst.SetResult();
            var retry = Stopwatch.StartNew();
            while (selected.Telemetry.LeftBatteryPercent is null && retry.Elapsed < TimeSpan.FromSeconds(1))
                await Task.Delay(5);
            Check(selected.Telemetry.LeftBatteryPercent == 43 && selected.Telemetry.RightBatteryPercent == 74,
                "in-flight readings are accepted while the picker is closed");
            page.SetAudioOutputMenuOpen(true);
            Check(BluetoothBatteryReader.Calls == 1 && selected.Telemetry.LeftBatteryPercent == 43,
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
            var spatialDevice = new AudioDeviceItemViewModel
            {
                Id = "synthetic-buds3",
                Title = "Synthetic Buds3",
                DeviceInformation = selected.DeviceInformation,
                Endpoint = AudioRenderEndpoint.FromParent(Guid.NewGuid(), @"BTHENUM\test_VID&00010075_PID&A013")
            };
            page.AudioDevices.Add(spatialDevice);
            Check(await page.SelectAudioDeviceAsync(spatialDevice), "select synthetic output before navigating away");
            page.SetAudioOutputMenuOpen(true);
            Check(await page.SetEarbudSpatialAudioAsync(true, CancellationToken.None), "enable the player's spatial session");
            page.StopAudioRenderWatching();
            Check(page.SelectedAudioDevice is null && page.PlayerSpatialAudioIsEnabled,
                "unloading the track details watcher leaves the selected output's player session enabled");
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

static async Task CheckPersistentWatchAsync()
{
    var dispatcher = DispatcherQueueController.CreateOnDedicatedThread();
    var queue = dispatcher.DispatcherQueue;
    var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    try
    {
        if (!queue.TryEnqueue(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(new QueueContext(queue));
            var page = new MusicPageViewModel(queue);
            try
            {
                var buds = new AudioDeviceItemViewModel
                {
                    Id = "synthetic-buds3", Title = "Buds3", DeviceInformation = null!,
                    Endpoint = AudioRenderEndpoint.FromParent(Guid.NewGuid(), @"BTHENUM\fixture_VID&00010075_PID&A013")
                };
                var xbox = new AudioDeviceItemViewModel
                {
                    Id = "synthetic-xbox", Title = "Xbox", DeviceInformation = null!,
                    Endpoint = AudioRenderEndpoint.FromParent(Guid.NewGuid(), @"BTHENUM\fixture_VID&0001045E_PID&0B16")
                };
                page.StartSyntheticOutputLifetime();
                page.AudioDevices.Add(buds);
                page.AudioDevices.Add(xbox);
                Check(await page.SelectAudioDeviceAsync(buds), "select synthetic Buds while the menu is closed");
                await Until(() => buds.AccessoryDetails?.Left.Placement == EarbudPlacement.Wearing);
                page.RefreshSyntheticOutputs();
                Check(SamsungBudsReader.WatchStarts == 1 && BluetoothBatteryReader.Calls == 0,
                    "the selected Samsung watch runs without a general Bluetooth scan");
                page.SetAudioOutputMenuOpen(true);
                await Until(() => BluetoothBatteryReader.Calls == 1);
                page.SetAudioOutputMenuOpen(false);
                Check(!page.CanSetSelectedEarbudNoiseCancellation(false) && !await page.SetEarbudSpatialAudioAsync(true, default),
                    "hidden controls remain unavailable for both entry points");
                SamsungBudsReader.Diagnostics.SetResult();
                SamsungBudsReader.LiveUpdate.SetResult();
                await Until(() => buds.AccessoryDetails?.Left.Placement == EarbudPlacement.Idle);
                Check(buds.DisplayCaseCharge == (60, true), "missing case while closed is retained as last known");
                var status = buds.AccessoryDetails!.Value;
                var confirmedAt = buds.AccessoryUpdatedAt;
                for (int i = 0; i < 5; i++)
                {
                    page.SetAudioOutputMenuOpen(true);
                    Check(buds.AccessoryDetails == status && buds.AccessoryUpdatedAt == confirmedAt,
                        "opening preserves the actual observation and timestamp");
                    page.SetAudioOutputMenuOpen(false);
                }
                Check(SamsungBudsReader.WatchStarts == 1 && SamsungBudsReader.WatchStops == 0 &&
                      !BluetoothBatteryReader.Cancelled.Task.IsCompleted, "five reopens keep both reads and wear state intact");
                BluetoothBatteryReader.FinishFirst.SetResult();
                await Until(() => buds.Telemetry.LeftBatteryPercent == 43);
                page.SetAudioOutputMenuOpen(true);
                Check(await page.SetEarbudSpatialAudioAsync(true, default), "the sensor takes ownership on enable");
                await Until(() => SamsungBudsReader.WatchStops == 1);
                page.SetAudioOutputMenuOpen(false);
                await Task.Delay(20);
                page.SetSpatialSample(status with { Right = new(55, EarbudPlacement.Wearing) });
                page.RefreshSyntheticOutputs();
                Check(buds.AccessoryDetails?.Right.Charge == 55 && page.IsEarbudSpatialAudioEnabled,
                    "the closed panel consumes the playback owner's status");
                page.SetAudioOutputMenuOpen(true);
                Check(SamsungBudsReader.WatchStarts == 1 && buds.AccessoryDetails?.Right.Charge == 55,
                    "reopening never races the running motion connection");
                Check(await page.SetEarbudSpatialAudioAsync(false, default), "turning off tracking returns ownership");
                await Until(() => SamsungBudsReader.WatchStarts == 2);
                page.SetAudioOutputMenuOpen(false);
                Check(await page.SelectAudioDeviceAsync(xbox), "switch output while closed");
                page.RefreshSyntheticOutputs();
                await Until(() => SamsungBudsReader.WatchStops == 2 && BluetoothBatteryReader.Calls == 2);
                Check(!BluetoothBatteryReader.LastIncludeSignal && BluetoothBatteryReader.LastEndpointIds.SequenceEqual([xbox.Id]),
                    "hidden standard telemetry targets only the selected Bluetooth endpoint and requests no signal scan");
                Check(buds.AccessoryDetails is { Left.Placement: null, Right.Placement: null },
                    "switching drops previous wear state and late notifications");
                Check(await page.SelectAudioDeviceAsync(buds), "reselect Samsung before navigating away");
                await Until(() => SamsungBudsReader.WatchStarts == 3);
                page.StopAudioRenderWatching();
                await Until(() => SamsungBudsReader.WatchStops == 3);
                page.RefreshSyntheticOutputs();
                Check(page.SelectedAudioDevice is null && page.AudioDevices.Count == 0, "page teardown releases its selection");
                Check(SamsungBudsReader.WatchStarts == 3 && BluetoothBatteryReader.Calls == 2,
                    "the stopped page cannot reopen the watch or start another standard read");
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
            finally { page.StopAudioRenderWatching(); }
        })) throw new InvalidOperationException("Failed to start the synthetic output watcher.");
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    finally { await dispatcher.ShutdownQueueAsync(); }
    Console.WriteLine("Selected accessory, spatial ownership, hidden updates, reopen, device switch and teardown passed.");

    static async Task Until(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready() && elapsed.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(5);
        Check(ready(), "expected synthetic device observation within two seconds");
    }
}

static async Task CheckCaseChargeShortcutAsync()
{
    var dispatcher = DispatcherQueueController.CreateOnDedicatedThread();
    var queue = dispatcher.DispatcherQueue;
    var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    try
    {
        if (!queue.TryEnqueue(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(new QueueContext(queue));
            var page = new MusicPageViewModel(queue);
            var first = Guid.NewGuid();
            var other = Guid.NewGuid();
            try
            {
                AudioDeviceItemViewModel Endpoint(Guid id) => new()
                {
                    Id = Guid.NewGuid().ToString(), Title = "Identical Buds3",
                    DeviceInformation = null!, Endpoint = AudioRenderEndpoint.FromParent(id, @"BTHENUM\fixture_VID&00010075_PID&A013")
                };
                var selected = Endpoint(first);
                page.AudioDevices.Add(selected);
                await page.SelectAudioDeviceAsync(selected);
                page.SetAudioOutputMenuOpen(true);
                Check(selected.DisplayCaseCharge.Percent is null, "an unreported case starts unknown");

                void Report(Guid id, byte wireCharge)
                {
                    // Both buds report idle outside the case. Charge comes from
                    // the valid basic packet, independently of diagnostics/wear.
                    var basic = SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus,
                        [0, 80, 90, 1, 0, 0x22, wireCharge, 0], null, GalaxyBudsModel.Buds3, false)!.Value;
                    SamsungCaseChargeCache.RecordStatus(id, basic, Environment.TickCount64);
                }

                var displayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                selected.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(selected.DisplayCaseCharge) && selected.DisplayCaseCharge == (63, false))
                        displayed.TrySetResult();
                };
                await Task.Run(() => Report(first, 63));
                // No physical connection, dispatcher timer or diagnostic response.
                await displayed.Task.WaitAsync(TimeSpan.FromSeconds(1));
                Check(selected.AccessoryDetails is null, "the case arrives before a full accessory snapshot");
                Report(first, 101);
                selected.RefreshCaseCharge(Environment.TickCount64, 30_000);
                Check(selected.DisplayCaseCharge == (63, true), "a missing reading immediately marks the measured percentage last known");
                page.SetAudioOutputMenuOpen(false);
                var replacement = Endpoint(first);
                var unrelated = Endpoint(other);
                page.AudioDevices.Add(replacement);
                page.AudioDevices.Add(unrelated);
                await page.SelectAudioDeviceAsync(replacement);
                page.SetAudioOutputMenuOpen(true);
                Check(replacement.DisplayCaseCharge == (63, true), "a recreated endpoint shows its last measured case immediately on open");
                await page.SelectAudioDeviceAsync(unrelated);
                Check(unrelated.DisplayCaseCharge.Percent is null, "the same model and title on a second physical device cannot reuse the first charge");
                Report(other, 28);
                Report(first, 57);
                unrelated.RefreshCaseCharge(Environment.TickCount64, 30_000);
                Check(unrelated.DisplayCaseCharge == (28, false), "only the selected physical case changes the active reading");
                await page.SelectAudioDeviceAsync(replacement);
                Check(replacement.DisplayCaseCharge == (57, true), "a later measurement from the original case replaced its saved value");
                var end = Environment.TickCount64 + SamsungCaseChargeCache.RetentionMilliseconds + 1;
                SamsungCaseChargeCache.RecordStatus(first, new(default, default, 57, null, CaseChargeIsLastKnown: true), end - 20);
                replacement.RefreshCaseCharge(end, 30_000);
                Check(replacement.DisplayCaseCharge.Percent is null, "stale or absent packets never extend the original measurement lifetime");
                finished.TrySetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
            finally { page.StopAudioRenderWatching(); }
        })) throw new InvalidOperationException("Failed to start the synthetic picker.");
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
    finally { await dispatcher.ShutdownQueueAsync(); }
    Console.WriteLine("Case charge: first live packet, missing/recovered case, early picker reopen, physical-device boundary and expired observations passed.");
}

static async Task CheckAccessoryCommandLifecycleAsync(MusicPageViewModel page, AudioDeviceItemViewModel selected)
{
    var device = new AudioDeviceItemViewModel
    {
        Id = "synthetic-buds3",
        Title = "Synthetic Buds3",
        DeviceInformation = selected.DeviceInformation,
        Endpoint = AudioRenderEndpoint.FromParent(Guid.NewGuid(), @"BTHENUM\test_VID&00010075_PID&A013")
    };
    page.AudioDevices.Add(device);
    page.SetAudioOutputMenuOpen(true);

    var completeSwitch = page.DelayNextDeviceSwitch();
    var switching = page.SelectAudioDeviceAsync(device);
    Check(page.PendingAudioDevice == device && page.SelectedAudioDevice == selected &&
          !await page.SelectAudioDeviceAsync(device), "only the requested row is pending and repeated selection is blocked");
    completeSwitch.SetResult();
    Check(await switching && page.PendingAudioDevice is null && page.SelectedAudioDevice == device,
        "the selected row updates after the switch");

    await WaitForAsync(() => device.AccessoryDetails?.Left.Charge == 81);
    Check(!BluetoothBatteryReader.Cancelled.Task.IsCompleted && device.AccessoryDetails?.Left.Temperature is null,
        "headphone basic status arrives while the general scan and temperatures are still pending");
    SamsungBudsReader.Diagnostics.SetResult();
    await WaitForAsync(() => device.AccessoryDetails?.Left.Temperature == 35);
    SamsungBudsReader.LiveUpdate.SetResult();
    await WaitForAsync(() => device.AccessoryDetails?.Left.Placement == EarbudPlacement.Idle);
    Check(device.AccessoryDetails is { Left.Temperature: 35 } && device.DisplayCaseCharge == (60, true),
        "live wear notifications retain valid temperature and the last known case charge");

    var confirmed = new AudioEndpointVolumeState(58, false);
    device.AcceptVolume(confirmed);
    var volumeFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    void OnFailed(object? sender, EventArgs args) => volumeFailed.TrySetResult();
    page.OutputVolumeChangeFailed += OnFailed;
    try
    {
        page.QueueSelectedOutputVolume(60);
        page.QueueSelectedOutputVolume(61);
        Check(page.PendingAudioOutputVolume == 61, "the slider remains responsive to the latest held input during a write");
        await volumeFailed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Check(page.PendingAudioOutputVolume is null && device.OutputVolume == confirmed,
            "a rejected write to a synthetic endpoint restores the confirmed slider value and stops pending state");
    }
    finally { page.OutputVolumeChangeFailed -= OnFailed; }

    var basis = device.AccessoryDetails!.Value;
    void SetWear(EarbudPlacement? left, EarbudPlacement? right, bool? allowSingle = null) =>
        device.AcceptAccessorySnapshot(basis with
        {
            Left = basis.Left with { Placement = left }, Right = basis.Right with { Placement = right },
            NoiseControlsWithOneEarbud = allowSingle
        }, Environment.TickCount64, 30_000);

    var callsBefore = SamsungBudsReader.CommandCalls;
    Check(page.SelectedEarbudNoiseWearRequirement == EarbudNoiseWearRequirement.WearOne &&
          !page.CanEnableSelectedEarbudNoiseCancellation && !await page.SetSelectedEarbudNoiseCancellationAsync(true, default) &&
          page.PendingHeadsetDevice is null && SamsungBudsReader.CommandCalls == callsBefore,
        "enabling with neither Buds3 worn never opens the command transport");
    SetWear(null, EarbudPlacement.Idle);
    Check(page.SelectedEarbudNoiseWearRequirement == EarbudNoiseWearRequirement.WaitingForStatus &&
          !page.CanEnableSelectedEarbudNoiseCancellation, "missing wear confirmation waits for a new status");
    SetWear(EarbudPlacement.Wearing, EarbudPlacement.InCase, false);
    Check(page.SelectedEarbudNoiseWearRequirement == EarbudNoiseWearRequirement.WearBoth &&
          !page.CanEnableSelectedEarbudNoiseCancellation, "the device's two-ear setting is honored");
    SetWear(EarbudPlacement.Wearing, EarbudPlacement.Wearing, false);
    Check(page.CanEnableSelectedEarbudNoiseCancellation, "both worn satisfy the two-ear setting");
    SetWear(EarbudPlacement.InCase, EarbudPlacement.Wearing, true);
    Check(page.CanEnableSelectedEarbudNoiseCancellation, "one worn satisfies the single-ear setting on either side");
    SetWear(EarbudPlacement.Wearing, EarbudPlacement.InCase);
    device.AccessoryUpdatedAt = Environment.TickCount64 - 30_000;
    Check(page.SelectedEarbudNoiseWearRequirement == EarbudNoiseWearRequirement.WaitingForStatus &&
          !await page.SetSelectedEarbudNoiseCancellationAsync(true, default) && SamsungBudsReader.CommandCalls == callsBefore,
        "stale wear cannot enable ANC");
    SetWear(EarbudPlacement.Wearing, EarbudPlacement.InCase);
    Check(page.CanEnableSelectedEarbudNoiseCancellation, "one worn with an unreported setting defers to the headset");

    SamsungBudsReader.CommandPlacement = EarbudPlacement.Idle;
    SamsungBudsReader.Confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var removedDuringCommand = page.SetSelectedEarbudNoiseCancellationAsync(true, default);
    SamsungBudsReader.Confirmation.SetResult(true);
    Check(!await removedDuringCommand && page.PendingHeadsetDevice is null,
        "a positive mode response after the only worn bud is removed cannot confirm an effective enable");
    SamsungBudsReader.CommandPlacement = EarbudPlacement.Wearing;
    SetWear(EarbudPlacement.Wearing, EarbudPlacement.InCase);

    SamsungBudsReader.Confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var enabling = page.SetSelectedEarbudNoiseCancellationAsync(true, CancellationToken.None);
    Check(page.PendingHeadsetDevice == device && device.AccessoryDetails?.NoiseCancellation == false &&
          !await page.SetSelectedEarbudNoiseCancellationAsync(true, CancellationToken.None),
        "headset command retains the confirmed state and rejects a duplicate");
    page.SetAudioOutputMenuOpen(false);
    Check(page.PendingHeadsetDevice == device && !await page.SetSelectedEarbudNoiseCancellationAsync(false, default),
        "closing preserves the submitted command while preventing new hidden actions");
    SamsungBudsReader.Confirmation.SetResult(true);
    Check(await enabling && page.PendingHeadsetDevice is null && device.AccessoryDetails?.NoiseCancellation == true,
        "confirmation clears pending state and updates the actual value");
    page.SetAudioOutputMenuOpen(true);

    SamsungBudsReader.Confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    device.AcceptAccessorySnapshot(device.AccessoryDetails!.Value with
    {
        Left = new(81, EarbudPlacement.InCase), Right = new(80, EarbudPlacement.InCase)
    }, Environment.TickCount64, 30_000);
    Check(page.CanSetSelectedEarbudNoiseCancellation(false) && !page.CanEnableSelectedEarbudNoiseCancellation,
        "the wearer can still turn confirmed ANC off with both buds in the case");
    var rejected = page.SetSelectedEarbudNoiseCancellationAsync(false, CancellationToken.None);
    SamsungBudsReader.Confirmation.SetResult(false);
    Check(!await rejected && page.PendingHeadsetDevice is null && device.AccessoryDetails?.NoiseCancellation == true,
        "a rejected command clears the ring and keeps the last confirmed state");

    SamsungBudsReader.Confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    using var cancellation = new CancellationTokenSource();
    var cancelled = page.SetSelectedEarbudNoiseCancellationAsync(false, cancellation.Token);
    cancellation.Cancel();
    try { await cancelled; throw new InvalidOperationException("The accessory command ignored cancellation."); }
    catch (OperationCanceledException) { }
    Check(page.PendingHeadsetDevice is null && device.AccessoryDetails?.NoiseCancellation == true,
        "cancellation releases the command and cannot change the confirmed value");
    Check(page.IsEarbudSpatialAudioAvailable && await page.SetEarbudSpatialAudioAsync(true, CancellationToken.None),
        "the shared action waits for a valid sensor sample and enables playback processing");
    page.SetAudioOutputMenuOpen(false);
    Check(page.IsEarbudSpatialAudioEnabled && !page.IsEarbudSpatialAudioPending,
        "closing the picker keeps the selected output spatialized");
    page.SetAudioOutputMenuOpen(true);
    Check(await page.SetEarbudSpatialAudioAsync(false, CancellationToken.None) && !page.IsEarbudSpatialAudioEnabled,
        "the same control disables spatial rendering");
    Check(await page.SetEarbudSpatialAudioAsync(true, CancellationToken.None), "head tracking can be re-enabled after cleanup");
    Check(await page.SelectAudioDeviceAsync(selected), "the starting endpoint can be reselected");
    Check(!page.IsEarbudSpatialAudioEnabled && !page.IsEarbudSpatialAudioPending,
        "switching output stops the spatial session");
    await SamsungBudsReader.WatchClosed.Task.WaitAsync(TimeSpan.FromSeconds(1));
    Check(device.AccessoryDetails?.Left.Charge != 17, "a notification queued during watch cancellation is ignored");
    Check(device.AccessoryDetails is { Left.Placement: null, Right.Placement: null } && device.DisplayCaseCharge is { Percent: not null, LastKnown: true },
        "leaving an output drops its old wear reports and retains the case reading");
    page.AudioDevices.Remove(device);
    Console.WriteLine("Basic status is independent of diagnostics and the standard scan. Device selection and ANC pending lifecycles passed.");

    static async Task WaitForAsync(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready() && elapsed.Elapsed < TimeSpan.FromSeconds(2))
            await Task.Delay(5);
        Check(ready(), "timely accessory update");
    }
}

static void CheckAirPodsBatteryFreshness()
{
    var endpoint = AudioRenderEndpoint.FromParent(Guid.NewGuid(), @"BTHENUM\device_VID&0001004C_PID&2024\example");
    var device = new AudioDeviceItemViewModel { Id = "airpods", Title = "AirPods Pro", DeviceInformation = null!, Endpoint = endpoint };
    var sample = new PlaybackAccessorySnapshot(new(40, EarbudPlacement.Wearing), new(70, EarbudPlacement.Charging),
        60, null, CaseIsCharging: true) { CaseObservedAt = 1_000 };
    device.AcceptAccessorySnapshot(sample, 1_000, 30_000);
    Check(device.DisplayTelemetry is { LeftBatteryPercent: 40, RightBatteryPercent: 70, BatteryPercent: null } &&
          device.DisplayCaseCharge == (60, false) && device.DisplayCaseIsCharging == true,
        "AirPods detail and its case use the matching BLE observation");
    device.AcceptAccessorySnapshot(sample with { CaseCharge = null, CaseObservedAt = null, CaseIsCharging = null }, 1_500, 30_000);
    Check(device.DisplayCaseCharge == (60, true) && device.DisplayCaseIsCharging is null,
        "a missing AirPods case reading only preserves the last-known percentage");
    device.AcceptAccessorySnapshot(sample with { CaseChargeIsLastKnown = true, CaseIsCharging = null }, 1_600, 30_000);
    Check(device.DisplayCaseCharge == (60, true) && device.DisplayCaseIsCharging is null,
        "an explicit disconnected case is last known immediately, even before its battery reading ages out");
    device.RefreshCaseCharge(1_802_000, 30_000);
    Check(device.DisplayCaseCharge == default && device.DisplayCaseIsCharging is null, "the historical case reading expires");
}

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
    CheckNoiseControlWear();
    var status = new byte[13];
    status[2] = 93;
    status[3] = 83;
    status[6] = 0x31;
    status[7] = 98;
    status[12] = 1;
    var snapshot = SamsungBudsProtocol.ReadStatus(status, GalaxyBudsModel.Buds3) ?? throw new Exception("Missing state.");
    Check(snapshot is { Left: { Charge: 93, Placement: EarbudPlacement.InCase }, Right: { Charge: 83, Placement: EarbudPlacement.Wearing },
            CaseCharge: 98, NoiseCancellation: true }, "Bluetooth status separates batteries, position, case and ANC");
    var changed = SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus, [0, 94, 83, 1, 0, 0x31, 39, 0x10],
        snapshot, GalaxyBudsModel.Buds3, legacy: false);
    Check(changed is { Left: { Charge: 94, Placement: EarbudPlacement.Charging }, Right.Placement: EarbudPlacement.Wearing,
        CaseCharge: 39, CaseChargeIsLastKnown: false, NoiseCancellation: true },
        "the live event uses its own case and placement offsets without overwriting ANC");
    var noCaseFrame = SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus, [0, 94, 83, 1, 0, 0x21, 101, 0],
        changed, GalaxyBudsModel.Buds3, legacy: false);
    Check(noCaseFrame is { Left.Placement: EarbudPlacement.Idle, CaseCharge: 39, CaseChargeIsLastKnown: true },
        "in-ear status changes when the case is unavailable and the last genuine charge is retained");
    Check(SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus, [0, 94], changed, GalaxyBudsModel.Buds3, legacy: false) is null,
        "a truncated notification cannot replace the last valid frame");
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

    Check(SamsungBudsProtocol.Request(38, legacy: true) is [0xFE, 0, 3, 38, _, _, 0xEE],
        "first generation Buds use their own frame markers and header");
    Check(SamsungBudsProtocol.ReadStatus([0, 0, 85, 82, 1, 0, 16], legacy: true) is
        { Model: GalaxyBudsModel.Buds, Left.Placement: EarbudPlacement.Wearing, Right.Placement: EarbudPlacement.Idle,
          CaseCharge: null, NoiseCancellation: null }, "original Buds report basic status without ANC or case charge");

    (ushort Color, GalaxyBudsModel Model, string Asset)[] variants =
    [
        (261, GalaxyBudsModel.BudsPlus, "BudsPlusWhite"), (280, GalaxyBudsModel.BudsLive, "BudsLiveBronze"),
        (300, GalaxyBudsModel.BudsPro, "BudsProViolet"), (316, GalaxyBudsModel.Buds2, "Buds2Green"),
        (326, GalaxyBudsModel.Buds2Pro, "Buds2ProGrey"), (331, GalaxyBudsModel.BudsFe, "BudsFeWhite"),
        (322, GalaxyBudsModel.BudsCore, "BudsCoreOnyx"), (333, GalaxyBudsModel.Buds3, "Buds3Silver"),
        (334, GalaxyBudsModel.Buds3, "Buds3White"), (341, GalaxyBudsModel.Buds3Pro, "Buds3ProWhite"),
        (347, GalaxyBudsModel.Buds3Fe, "Buds3FeSilver"), (355, GalaxyBudsModel.Buds4, "Buds4Black"),
        (361, GalaxyBudsModel.Buds4Pro, "Buds4ProApricot")
    ];
    foreach (var (color, model, asset) in variants)
    {
        var packet = new byte[20];
        packet[4] = 1;
        packet[12] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(model == GalaxyBudsModel.BudsPlus ? 17 : 16), color);
        var decoded = SamsungBudsProtocol.ReadStatus(packet);
        Check(decoded?.Model == model &&
              GalaxyBudsModels.GetImages(decoded?.Finish) is { } photos &&
              photos.Left?.EndsWith(asset + "-0.png", StringComparison.Ordinal) == true &&
              photos.Right?.EndsWith(asset + "-1.png", StringComparison.Ordinal) == true,
            $"reported finish selects the {model} asset pair");
        Check(decoded?.NoiseCancellation == (model == GalaxyBudsModel.BudsPlus ? (bool?)null : true),
            "ANC is reported only by models that support it");
    }

    Check(XboxHeadsetModels.Identify("0001045E:0B16", null, null) == XboxHeadsetModel.Wireless1944 &&
          XboxHeadsetModels.Identify("0001045E:0B16", "Xbox Wireless Headset", "2065") == XboxHeadsetModel.Wireless2065 &&
          XboxHeadsetModels.Identify(null, "Headset (Xbox Stereo Headset)", null) == XboxHeadsetModel.Stereo1984 &&
          XboxHeadsetModels.Identify(null, "Headset Earphone (Xbox Controller)", null) is null,
        "Xbox photos use the identified hardware model, never a generic controller jack");
}

static void CheckNoiseControlWear()
{
    const EarbudPlacement worn = EarbudPlacement.Wearing;
    const EarbudPlacement inCase = EarbudPlacement.InCase;
    byte[] payload = new byte[33];
    payload[0] = 8;
    payload[6] = 0x13; // left worn, right in the open case
    payload[12] = 1;   // firmware remembers the selected ANC mode
    payload[28] = 1;
    PlaybackAccessorySnapshot Read(GalaxyBudsModel model) =>
        SamsungBudsProtocol.ReadStatus(payload, model) ?? throw new Exception("Missing extended status.");
    var bud = Read(GalaxyBudsModel.Buds3);
    Check(bud.NoiseControlsWithOneEarbud == true && SamsungBudsProtocol.AllowsNoiseCommand(bud, true),
        "one worn Buds3 can enable ANC when one-earbud controls are enabled");
    Check(Read(GalaxyBudsModel.BudsPro).NoiseControlsWithOneEarbud == false &&
          Read(GalaxyBudsModel.BudsLive).NoiseControlsWithOneEarbud is null, "older models use their own field layout");
    payload[0] = 2;
    Check(Read(GalaxyBudsModel.Buds2).NoiseControlsWithOneEarbud is null, "early Buds2 revision has no one-ear flag");
    payload[28] = 0;
    var bothRequired = Read(GalaxyBudsModel.Buds3Pro);
    Check(bothRequired.NoiseCancellation == true && !SamsungBudsProtocol.AllowsNoiseCommand(bothRequired, true) &&
          SamsungBudsProtocol.AllowsNoiseCommand(bothRequired, false), "remembered ANC cannot bypass wear checks, OFF remains available");
    payload[28] = 0xFF;
    var unknown = Read(GalaxyBudsModel.Buds3);
    Check(unknown.NoiseControlsWithOneEarbud is null && SamsungBudsProtocol.AllowsNoiseCommand(unknown, true),
        "an unrecognized setting permits device confirmation when one ear is worn");
    var live = SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus, [0, 94, 83, 1, 0, 0x31, 39], bud, bud.Model, false);
    Check(live is { NoiseControlsWithOneEarbud: true, Left.Placement: inCase, Right.Placement: worn },
        "bilateral live updates preserve the actual one-ear preference and can switch sides");
    var removed = SamsungBudsProtocol.ApplyNoiseConfirmation(SamsungBudsProtocol.NoiseModeUpdate, [1, 0], bud);
    Check(removed is { NoiseCancellation: true, Left.Placement: EarbudPlacement.Idle, Right.Placement: inCase } &&
          !SamsungBudsProtocol.AllowsNoiseCommand(removed.Value, true), "removal in the mode report prevents a false activation");
    var ack = SamsungBudsProtocol.ApplyNoiseConfirmation(SamsungBudsProtocol.Acknowledgment, [SamsungBudsProtocol.NoiseMode, 1], removed!.Value);
    Check(ack == removed && !SamsungBudsProtocol.AllowsNoiseCommand(ack.Value, true), "a mode-only ACK cannot fabricate wear");
    Check(SamsungBudsProtocol.CanEnableNoiseCancellation(bud.Model, worn, worn, false) &&
          !SamsungBudsProtocol.CanEnableNoiseCancellation(bud.Model, null, null, null) &&
          SamsungBudsProtocol.CanEnableNoiseCancellation(GalaxyBudsModel.BudsPro, null, null, null),
        "dual wear permits any preference, unknown Buds3 wear waits, and older missing placement defers to the device");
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
