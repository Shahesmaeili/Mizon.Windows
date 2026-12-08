using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.AirPods;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class AirPodsChecks
{
    internal static async Task RunAsync()
    {
        var id = Guid.NewGuid();
        var apple = AudioRenderEndpoint.FromParent(id, @"BTHENUM\device_VID&0001004C_PID&2024\example");
        Require(apple.AirPods == AirPodsModel.AirPodsPro2UsbC &&
            apple.AccessoryDriver is { HasSeparateEarbudBatteries: true, ListeningModes.Count: 0 },
            "USB-C Pro 2 identification without unavailable mode controls");
        var driver = apple.AccessoryDriver!;
        Require(!driver.CanTrackHeadMotion(default, null, "AirPods") &&
            !await driver.SetListeningModeAsync(id, HeadsetListeningMode.NoiseCancellation, CancellationToken.None),
            "no fake confirmation for ANC or motion");
        Require(AirPodsModels.Identify("0001045E:2024", null) is null &&
            AirPodsModels.Identify(null, "A3056") == AirPodsModel.AirPods4Anc, "vendor and model number");
        Require(driver.GetProductImages(null) is { Left: not null, Right: not null, Pair: null } &&
            AirPodsModels.KnownFinish(AirPodsModel.AirPodsPro2UsbC) == "white" &&
            AirPodsModels.KnownFinish(AirPodsModel.AirPodsMax1) is null, "separate transparent earbuds and known finish");
        Require(await driver.ReadAsync(id, new(75, null, null, null), CancellationToken.None) is
            { DeviceCharge: null, Left.Charge: null, Right.Charge: null }, "do not infer side charge from aggregate");
        Require(await AirPodsDriver.ForModel(AirPodsModel.AirPodsMax1).ReadAsync(id, new(75, null, null, null), CancellationToken.None) is
            { DeviceCharge: 75 }, "preserve aggregate OS charge for AirPods Max");

        const AirPodsModel model = AirPodsModel.AirPodsPro2UsbC;
        var packet = new byte[27];
        new byte[] { 7, 0x19, 1, 0x24, 0x20, 0x28, 0x80, 0x65 }.CopyTo(packet, 0);
        Require(AirPodsDriver.TryReadProximityPacket(packet, model, out var report) && report is
            { Left: { Charge: 0, Placement: EarbudPlacement.Wearing }, Right: { Charge: 80, Placement: EarbudPlacement.Charging },
                CaseCharge: 50, CaseIsCharging: true, NoiseCancellation: null }, "public charge and placement, including zero");
        packet[5] = 0x42;
        packet[6] = 0xfa;
        packet[7] = 0x1f;
        Require(AirPodsDriver.TryReadProximityPacket(packet, model, out report) && report is
            { Left.Charge: null, Right.Charge: 100, CaseCharge: null, CaseIsCharging: null },
            "reversed sides, unknown bud and case, and full charge");
        Require(!AirPodsDriver.TryReadProximityPacket(packet.AsSpan(0, 15), model, out _) &&
            !AirPodsDriver.TryReadProximityPacket(packet, AirPodsModel.AirPodsPro1, out _), "truncated and different-model reports are ignored");
        packet[2] = 0;
        Require(!AirPodsDriver.TryReadProximityPacket(packet, model, out _), "pairing advertisements are ignored");

        var addresses = new Dictionary<BluetoothRadioAddress, Guid>();
        var known = new BluetoothRadioAddress(0x0123456789ab, BluetoothAddressType.Public);
        AirPodsDriver.AddIdentity(addresses, known, id);
        Require(AirPodsDriver.IsSelected(addresses, known, id) &&
            !AirPodsDriver.IsSelected(addresses, known with { Type = BluetoothAddressType.Random }, id) &&
            !AirPodsDriver.IsSelected(addresses, known, Guid.NewGuid()), "exact address, type and selected container are required");
        AirPodsDriver.AddIdentity(addresses, known, Guid.NewGuid());
        AirPodsDriver.AddIdentity(addresses, known, id);
        Require(!AirPodsDriver.IsSelected(addresses, known, id) &&
            !AirPodsDriver.IsSelected(addresses, known, Guid.Empty), "conflicting endpoint identity fails closed");
        Console.WriteLine("AirPods model and art, BLE readings, absent data, exact paired identity and unavailable controls passed.");
    }

    internal static async Task ReadLiveAsync()
    {
        var endpoints = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(),
            new List<string> { "System.Devices.ContainerId", "System.Devices.DeviceInstanceId", "System.Devices.ModelNumber" });
        var selected = endpoints.Select(device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
            .FirstOrDefault(candidate => candidate.Device.IsEnabled && candidate.Endpoint is { IsHandsFree: false, AirPods: not null });
        Require(selected.Endpoint.AirPods.HasValue, "Windows reports an identified Apple stereo endpoint");
        if (selected.Endpoint is not { AccessoryDriver: { } driver, BluetoothContainer: Guid container }) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var readings = await BluetoothBatteryReader.ReadAsync([selected.Device.Id], limit.Token, includeSignal: false);
        var charge = readings.GetValueOrDefault(selected.Device.Id);
        Console.WriteLine($"Model: {selected.Endpoint.AirPods}; Windows charge: {charge.BatteryPercent?.ToString() ?? "unavailable"}.");
        var progress = new DeviceProgress();
        using var stopWatch = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var watching = driver.WatchAsync(container, progress, stopWatch.Token);
        try
        {
            var finished = await Task.WhenAny(watching, progress.First.Task).WaitAsync(limit.Token);
            if (finished == watching) await watching;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested) { }
        finally
        {
            stopWatch.Cancel();
            try { await watching; }
            catch (OperationCanceledException) when (stopWatch.IsCancellationRequested) { }
        }
        Console.WriteLine(progress.First.Task.IsCompletedSuccessfully
            ? "A matched Apple BLE report was received."
            : "No Apple BLE report could be attributed to the selected device during this scan.");
    }

    private sealed class DeviceProgress : IProgress<PlaybackAccessorySnapshot>
    {
        internal TaskCompletionSource<PlaybackAccessorySnapshot> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Report(PlaybackAccessorySnapshot snapshot) => First.TrySetResult(snapshot);
    }

    private static void Require(bool condition, string behavior)
    {
        if (!condition) throw new InvalidDataException(behavior);
    }
}
