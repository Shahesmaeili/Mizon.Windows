using System.Buffers.Binary;
using System.Numerics;
using Mizon.Windows.Services;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class AirPodsChecks
{
    internal static void Run()
    {
        var id = Guid.NewGuid();
        var apple = AudioRenderEndpoint.FromParent(id, @"BTHENUM\device_VID&0001004C_PID&2024\example");
        Require(apple.AirPods == AirPodsModel.AirPodsPro2UsbC &&
            apple.AccessoryDriver is { HasSeparateEarbudBatteries: true, ListeningModes.Count: 4 },
            "USB-C Pro 2 identification and four listening modes");
        Require(AirPodsModels.Identify("0001045E:2024", null) is null &&
            AirPodsModels.Identify(null, "A3056") == AirPodsModel.AirPods4Anc, "vendor and model number");
        Require(apple.AccessoryDriver?.GetProductImages(null) is { Left: not null, Right: not null, Pair: null } &&
            apple.AirPods is { } appleModel && AirPodsModels.KnownFinish(appleModel) == "white" &&
            AirPodsModels.KnownFinish(AirPodsModel.AirPodsMax1) is null, "separate transparent earbuds and known finish");
        var state = new AirPodsStatus();
        Require(state.Apply([4, 0, 4, 0, 4, 0, 3, 2, 1, 82, 2, 1, 4, 1, 0, 2, 1, 8, 1, 54, 1, 1]) &&
            state.Apply([4, 0, 4, 0, 6, 0, 0, 2]) && state.Apply([4, 0, 4, 0, 9, 0, 0x0d, 4]),
            "reported battery, wearing status and adaptive audio");
        Require(state.Snapshot is
            { Left: { Charge: 0, Placement: EarbudPlacement.InCase }, Right: { Charge: 82, Placement: EarbudPlacement.Wearing },
                CaseCharge: 54, CaseIsCharging: true, NoiseCancellation: false, ListeningMode: HeadsetListeningMode.Adaptive },
            "independent left, right and case readings, including zero percent");
        Require(!state.Apply([4, 0, 4, 0, 4, 0, 3, 2, 1, 99]) &&
            !state.Apply([4, 0, 4, 0, 9, 0, 0x0d, 0xff]) && state.Snapshot.CaseCharge == 54, "invalid and truncated frames");
        Require(state.Apply([4, 0, 4, 0, 4, 0, 2, 1, 1, 72, 2, 1, 8, 1, 0xff, 4, 1]) &&
            state.Snapshot is { CaseCharge: null, CaseIsCharging: null, DeviceCharge: 72, DeviceIsCharging: false },
            "absent case and independent AirPods Max battery");

        var motion = new AirPodsHeadMotion();
        var neutral = Quaternion.CreateFromYawPitchRoll(.56f, -.3f, .4f);
        Require(motion.TryRead(MotionPacket(neutral, 0, false), out var center) && Math.Abs(center.W) > .999f,
            "sensor starts at the current orientation");
        foreach (var direction in new[] { -.65f, .65f })
        {
            Require(motion.TryRead(MotionPacket(neutral, direction, true), out var pose) &&
                Math.Abs(-2 * MathF.Asin(pose.Z) - direction) < .001, "signed left and right turns");
        }
        Require(!motion.TryRead(MotionPacket(neutral, .5f, false).AsSpan(0, 19), out _),
            "truncated sensor frames are rejected");
        Console.WriteLine("AirPods model IDs, images, independent charge and wear, listening mode and signed motion passed.");
    }

    internal static async Task ReadLiveAsync()
    {
        var endpoints = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(),
            new List<string> { "System.Devices.ContainerId", "System.Devices.DeviceInstanceId", "System.Devices.ModelNumber" });
        var selected = endpoints.Select(device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
            .FirstOrDefault(candidate => candidate.Device.IsEnabled && candidate.Endpoint is { IsHandsFree: false, AirPods: not null });
        Require(selected.Endpoint.AirPods.HasValue, "Windows reports an identified Apple stereo endpoint");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var readings = await BluetoothBatteryReader.ReadAsync([selected.Device.Id], limit.Token, includeSignal: false);
        var charge = readings.GetValueOrDefault(selected.Device.Id);
        Console.WriteLine($"Model: {selected.Endpoint.AirPods}; WPods service: {WPodsAapConnection.IsAvailable}; Windows charge: {charge.BatteryPercent?.ToString() ?? "unavailable"}.");
    }

    private static byte[] MotionPacket(Quaternion neutral, float yaw, bool command)
    {
        var frame = Quaternion.Normalize(new(-.556423f, .723507f, -.322324f, -.251074f));
        var sensor = frame * neutral * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw) * Quaternion.Conjugate(frame);
        if (sensor.W < 0) sensor = Quaternion.Negate(sensor);
        byte[] packet = new byte[command ? 76 : 74];
        packet[0] = packet[2] = 4;
        packet[4] = 0x17;
        packet[8] = 0x10;
        packet[10] = (byte)(packet.Length - 12);
        packet[12] = command ? (byte)0x3a : (byte)0x1a;
        packet[13] = (byte)(packet.Length - 14);
        if (command) { packet[14] = 8; packet[15] = 16; }
        var offset = command ? 16 : 14;
        packet[offset] = 0x1a;
        packet[offset + 1] = 58;
        var data = packet.AsSpan(offset + 2);
        data[0] = 1;
        data[9] = 3;
        BinaryPrimitives.WriteInt16LittleEndian(data[20..], (short)MathF.Round(sensor.X * 32768));
        BinaryPrimitives.WriteInt16LittleEndian(data[22..], (short)MathF.Round(sensor.Y * 32768));
        BinaryPrimitives.WriteInt16LittleEndian(data[24..], (short)MathF.Round(sensor.Z * 32768));
        return packet;
    }

    private static void Require(bool condition, string behavior)
    {
        if (!condition) throw new InvalidDataException(behavior);
    }
}
