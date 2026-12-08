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
            apple.AccessoryDriver is { HasSeparateEarbudBatteries: true } identified && identified.GetListeningModes(id).Count == 0,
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
        CheckAap();
        Console.WriteLine("AirPods model, BLE identity, exact AAP readings, case age, mode reports and unavailable controls passed.");
    }

    private static void CheckAap()
    {
        var protocol = new AirPodsAapProtocol();
        PlaybackAccessorySnapshot state = default;
        ReadOnlySpan<byte> battery = [4, 0, 4, 0, 4, 0, 3, 2, 1, 84, 2, 1, 4, 1, 97, 0, 1, 8, 1, 43, 1, 1];
        Require(protocol.TryReadStatus(battery, ref state, 123) &&
            state is { Left.Charge: 97, Right.Charge: 84, CaseCharge: 43, CaseIsCharging: true, CaseObservedAt: 123 },
            "AAP decodes exact and independently sourced left, right and charging case values");
        var previous = state;
        Require(!protocol.TryReadStatus(battery[..^2], ref state, 321) && state == previous,
            "a truncated packet cannot change the confirmed headset state");
        Require(protocol.TryReadStatus([4, 0, 4, 0, 4, 0, 1, 8, 1, 0, 4, 1], ref state, 321) &&
            state is { CaseCharge: 43, CaseChargeIsLastKnown: true, CaseIsCharging: null, CaseObservedAt: 123 },
            "an absent case cannot replace the saved percentage or its observation time");
        var enabled = AirPodsAapProtocol.SetMode(HeadsetListeningMode.NoiseCancellation);
        Require(enabled.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[4, 0, 4, 0, 9, 0, 13, 2, 0, 0, 0]) &&
            protocol.TryReadStatus(enabled, ref state, 456) &&
            state is { ListeningMode: HeadsetListeningMode.NoiseCancellation, NoiseCancellation: true },
            "ANC capability is confirmed by the matching AAP state shape");
        Require(!protocol.TryReadStatus([4, 0, 4, 0, 9, 0, 13, 0xff], ref state, 456) &&
            state.ListeningMode == HeadsetListeningMode.NoiseCancellation,
            "an unknown mode cannot overwrite the last confirmed mode");

        var wear = new AirPodsAapProtocol();
        state = default;
        Require(!wear.TryReadStatus([4, 0, 4, 0, 6, 0, 0, 2], ref state, 10) && state == default,
            "wear packets wait for the headset to identify the physical side");
        Require(wear.TryReadStatus(battery, ref state, 11) &&
            state is { Left.Placement: EarbudPlacement.InCase, Right.Placement: EarbudPlacement.Wearing,
                Left.IsCharging: null, Right.IsCharging: false },
            "first battery component maps primary and keeps charging independent of location");
        Require(wear.TryReadStatus([4, 0, 4, 0, 8, 0, 1], ref state, 12) &&
            state is { Left.Placement: EarbudPlacement.Wearing, Right.Placement: EarbudPlacement.InCase },
            "the explicit hardware role corrects the fallback mapping");
        Require(wear.TryReadStatus([4, 0, 4, 0, 6, 0, 1, 4], ref state, 13) &&
            state is { Left.Placement: EarbudPlacement.Idle, Right.Placement: EarbudPlacement.InCase },
            "unknown transitional movement retains the last confirmed position");
        Require(wear.TryReadStatus([4, 0, 4, 0, 4, 0, 2, 2, 1, 78, 5, 1, 4, 1, 0, 4, 1], ref state, 14) &&
            state is { Left.Charge: null, Left.Placement: EarbudPlacement.Disconnected,
                Right.Charge: 78, Right.IsCharging: true, Right.Placement: EarbudPlacement.InCase },
            "reordered battery records keep the authoritative sides, power and wear independent");
        Require(wear.TryReadStatus([4, 0, 4, 0, 8, 0, 2], ref state, 15) &&
            wear.TryReadStatus([4, 0, 4, 0, 6, 0, 0, 3], ref state, 16) &&
            state is { Left.Placement: EarbudPlacement.Disconnected, Right.Placement: EarbudPlacement.Wearing },
            "the same session follows a new physical primary");
        var before = state;
        Require(!wear.TryReadStatus([4, 0, 4, 0, 6, 0, 2], ref state, 17) &&
            !wear.TryReadStatus([4, 0, 4, 0, 6, 0, 2, 255], ref state, 17) && state == before,
            "reject incomplete and unknown wear reports");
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
