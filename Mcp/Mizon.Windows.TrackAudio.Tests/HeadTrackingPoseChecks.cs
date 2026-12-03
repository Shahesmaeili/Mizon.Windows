using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using Mizon.Windows.Services;

internal static class HeadTrackingPoseChecks
{
    internal static void Run()
    {
        // Independently specified GRV packets for identity and a right 90°
        // turn (W,Z = +7071,-7071). The old scalar-last decoder mixes axes.
        ReadOnlySpan<byte> straight = [32, 0x10, 0x27, 0, 0, 0, 0, 0, 0, 0];
        ReadOnlySpan<byte> right = [32, 0x9f, 0x1b, 0, 0, 0, 0, 0x61, 0xe4, 0];
        Check(SamsungBudsProtocol.TryReadHeadRotation(straight, out var neutral) && neutral == Quaternion.Identity,
            "GRV identity must put the scalar in the first wire field");
        Check(SamsungBudsProtocol.TryReadHeadRotation(right, out var ninety) && ninety.Z < -.70f && ninety.W > .70f,
            "a right turn must decode as negative earth Z");
        VerifyStationaryCalibration();
        var pose = new HeadTrackingPose();
        var changes = 0;
        pose.SampleChanged += () => changes++;
        // A bud is angled in the ear before the listener faces the screen.
        // The known world rotation is applied outside that arbitrary mount.
        var mount = Quaternion.CreateFromYawPitchRoll(.57f, -.72f, 1.21f);
        Feed(0, mount);
        AssertYaw(0, 0);
        foreach (var (time, degrees) in new[] { (12, 15), (24, 45), (36, 90), (48, 0), (60, -45), (72, -90) })
        {
            Feed(time, Turn(degrees));
            AssertYaw(time, degrees);
        }

        // Reads bunched in a single Bluetooth dispatch retain the most recent
        // angle even when elapsed wall time between packets is effectively zero.
        Feed(90, Turn(5));
        Feed(90, Turn(20));
        Feed(90, Turn(40));
        var changesBeforeOldPacket = changes;
        Feed(89, Turn(80));
        Check(changes == changesBeforeOldPacket, "out-of-order arrivals must not wake the renderer");
        AssertYaw(90, 40);
        Feed(100, Quaternion.Negate(Turn(40)));
        AssertYaw(100, 40, predict: true);

        // At 100 degrees/s continuous turns are advanced toward presentation.
        for (var t = 110; t <= 160; t += 10) Feed(t, Turn(40 + (t - 100) / 10f));
        var predicted = AzimuthAt(160, true);
        Check(predicted is > 46.5f and < 52.1f, "prediction must follow sustained motion and stay bounded");
        AssertYaw(206, 46, predict: true);
        Feed(216, Turn(46));
        AssertYaw(216, 46, predict: true);
        Feed(226, Turn(45));
        AssertYaw(226, 45, predict: true);
        Check(!pose.TryGetOrientation(At(1800), out _, .03), "an expired sample cannot drive the spatial route");
        pose.Pause();
        Check(!pose.TryGetOrientation(At(228), out _, .03), "a paused sensor must not report a live pose");
        var changesAfterPause = changes;
        pose.Pause();
        Check(changesAfterPause == changes, "an already paused pose must not wake the output again");
        Feed(1900, Turn(-27));
        AssertYaw(1900, -27, predict: true);
        Console.WriteLine("Pose: measured yaw matched on first packet at 0, ±45 and ±90 degrees; burst, reversal and stale prediction checks passed.");

        Quaternion Turn(float degrees) =>
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -degrees * MathF.PI / 180) * mount;

        void Feed(int time, Quaternion sensor)
        {
            Span<byte> frame = stackalloc byte[10];
            frame[0] = 32;
            BinaryPrimitives.WriteInt16LittleEndian(frame[1..], Fixed(sensor.W));
            BinaryPrimitives.WriteInt16LittleEndian(frame[3..], Fixed(sensor.X));
            BinaryPrimitives.WriteInt16LittleEndian(frame[5..], Fixed(sensor.Y));
            BinaryPrimitives.WriteInt16LittleEndian(frame[7..], Fixed(sensor.Z));
            Check(SamsungBudsProtocol.TryReadHeadRotation(frame, out var decoded), "valid GRV frame must decode");
            pose.Update(decoded, At(time));
        }

        float AzimuthAt(int time, bool predict)
        {
            Check(pose.TryGetOrientation(At(time), out var head, predict ? .03 : 0), "expected a live orientation");
            // A stationary source directly in front must shift LEFT in the ear
            // frame during a physical right turn, and RIGHT during a left turn.
            var sourceInHead = Vector3.Transform(Vector3.UnitZ, Quaternion.Conjugate(head));
            return -MathF.Atan2(sourceInHead.X, sourceInHead.Z) * 180 / MathF.PI;
        }

        void AssertYaw(int time, float expected, bool predict = false)
        {
            var yaw = AzimuthAt(time, predict);
            Check(MathF.Abs(yaw - expected) < .1f, $"expected {expected:F2}°, got {yaw:F2}° at {time} ms");
        }
    }

    private static void VerifyStationaryCalibration()
    {
        var pose = new HeadTrackingPose(calibrateHeadingBias: true);
        var mount = Quaternion.CreateFromYawPitchRoll(.72f, .34f, -.61f);
        for (var t = 0; t <= 2400; t += 20) Send(t, 0);
        Check(pose.FirstSample.Task.IsCompletedSuccessfully, "stationary calibration must have a bounded completion time");
        for (var t = 2420; t <= 70000; t += 20)
            Send(t, Math.Min((t - 2400) * .060f, 60)); // turn right, then hold
        Expect(70000, 60);
        for (var t = 70020; t <= 120000; t += 20)
            Send(t, 60 - (t - 70000) * .00035f); // deliberate slow 0.35°/s left
        Expect(120000, 42.5f);

        var moving = new HeadTrackingPose(calibrateHeadingBias: true);
        moving.Update(Quaternion.Identity, At(0));
        Check(!moving.FirstSample.Task.IsCompleted && !moving.TryGetOrientation(At(0), out _),
            "a new stationary calibration must remain pending at its initial report");
        moving.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f), At(120));
        Check(!moving.FirstSample.Task.IsCompleted, "initial motion must leave time for the wearer to settle");
        for (var t = 140; t <= 3200; t += 20) moving.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f), At(t));
        Check(moving.FirstSample.Task.IsCompletedSuccessfully && moving.TryGetOrientation(At(3200), out var settled) &&
            Math.Abs(settled.Z) < .001, "a stable pose after the initial movement must become the new center");
        var unstable = new HeadTrackingPose(calibrateHeadingBias: true);
        for (var t = 0; t <= 4500; t += 20)
            unstable.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, t * .0004f), At(t));
        Check(unstable.FirstSample.Task.IsCompletedSuccessfully && unstable.TryGetOrientation(At(4500), out var fallback) &&
            Math.Abs(fallback.Y) > .7f, "a moving user must get a bounded uncalibrated fallback without losing relative yaw");
        var sparse = new HeadTrackingPose(calibrateHeadingBias: true);
        for (var t = 0; t <= 3250; t += 20)
            if (t % 1000 <= 250) sparse.Update(Quaternion.Identity, At(t));
        Check(!sparse.FirstSample.Task.IsCompleted, "three short report clusters must not establish a stationary fit across gaps");

        void Send(int time, float physicalYaw)
        {
            // Stationary gyro bias about earth Z of 1.8°/s; deliberate right is negative Z.
            var yaw = (1.8f * time / 1000 - physicalYaw) * MathF.PI / 180;
            var raw = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw) * mount;
            var wirePrecision = new Quaternion(Fixed(raw.X), Fixed(raw.Y), Fixed(raw.Z), Fixed(raw.W));
            pose.Update(Quaternion.Normalize(wirePrecision), At(time));
        }

        void Expect(int time, float expected)
        {
            Check(pose.TryGetOrientation(At(time), out var head), "a calibrated pose must remain available");
            var forward = Vector3.Transform(Vector3.UnitZ, head);
            var yaw = MathF.Atan2(forward.X, forward.Z) * 180 / MathF.PI;
            Check(Math.Abs(yaw - expected) < .3, $"expected {expected:F2}° after drift compensation, got {yaw:F2}°");
        }
    }

    private static long At(int milliseconds) => Stopwatch.Frequency + milliseconds * Stopwatch.Frequency / 1000;
    private static short Fixed(float component) => (short)MathF.Round(component * 10_000);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
