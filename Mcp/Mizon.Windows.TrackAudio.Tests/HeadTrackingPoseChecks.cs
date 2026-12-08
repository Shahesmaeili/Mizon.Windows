using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;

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
        VerifyAutomaticCenter();
        VerifyHeldDirectionInterruptions();
        VerifyRecenterBetweenRadioReports();
        VerifyGyroDrift();
        VerifyInterruptedBiasWindow();
        VerifyNaturalHold();
        VerifySparseDeadline();
        VerifySettlingHold();
        VerifyCorroboratedRadioGap();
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

    private static void VerifyAutomaticCenter()
    {
        var pose = new HeadTrackingPose(calibrateHeadingBias: true);
        var mount = Quaternion.CreateFromYawPitchRoll(.72f, .34f, -.61f);
        // The wearer is already looking sideways and starts turning immediately.
        pose.Update(Yaw(55) * mount, At(0));
        Check(pose.FirstSample.Task.IsCompletedSuccessfully && Math.Abs(ReadYaw(pose, 0)) < .01f,
            "the first valid report must be usable as forward at any starting angle");
        for (var t = 10; t <= 300; t += 10)
        {
            pose.Update(Yaw(55 + .2f * t) * mount, At(t));
            Check(Math.Abs(ReadYaw(pose, t) - .2f * t) < .02, "turns must track from the very next report");
        }
        float previous = 60;
        for (var t = 310; t <= 9000; t += 10)
        {
            var raw = Yaw(115) * mount;
            pose.Update(t % 20 == 0 ? Quaternion.Negate(raw) : raw, At(t));
            var yaw = ReadYaw(pose, t);
            if (t <= 7290) Check(Math.Abs(yaw - 60) < .02, "short holds must keep the original center");
            if (t == 8050) Check(yaw is > 28 and < 32, "the seven-second hold should smoothly reach halfway");
            Check(yaw <= previous + .02 && yaw >= -.02 && previous - yaw < .8, "recentering must follow a bounded monotone arc");
            previous = yaw;
        }
        Check(Math.Abs(previous) < .02, "the held direction must become the new center");
        pose.Update(Yaw(55) * mount, At(9010));
        Check(Math.Abs(ReadYaw(pose, 9010) + 60) < .02, "returning to the original direction must be a relative left turn");

        // An arbitrary new center also rotates the coordinate basis. A local
        // pitch after turning right must remain pitch rather than becoming roll.
        var pitch = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .3f);
        pose.Update(Yaw(60) * pitch * Yaw(55) * mount, At(9020));
        Check(pose.TryGetOrientation(At(9020), out var result) && Math.Abs(result.X) > .12 &&
            Math.Abs(result.Z) < .01, "rotation around the newly centered local axes must remain correct");

        static Quaternion Yaw(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -degrees * MathF.PI / 180);
    }

    private static void VerifyHeldDirectionInterruptions()
    {
        var pose = new HeadTrackingPose();
        void Send(int time, float angle) => pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -angle * MathF.PI / 180), At(time));
        void Hold(int start, int end, float angle)
        {
            for (var t = start; t <= end; t += 10) Send(t, angle);
        }
        Send(0, 0);
        Hold(10, 6010, 40);
        Hold(6020, 12020, 70);
        Hold(13700, 19700, 70);
        Check(Math.Abs(ReadYaw(pose, 19700) - 70) < .05, "movement and an actually stale sensor must each restart the full hold");
        pose.Pause();
        Hold(22000, 28000, 70);
        Check(Math.Abs(ReadYaw(pose, 28000) - 70) < .05, "paused time must not count towards recentering");
        Hold(28010, 29750, 70);
        var halfway = ReadYaw(pose, 29750);
        Check(halfway is > 34 and < 36, "a resumed hold must be eligible after seven continuous seconds");
        Send(29760, 90);
        var interrupted = ReadYaw(pose, 29760);
        Hold(29770, 32500, 90);
        Check(Math.Abs(interrupted - halfway - 20) < .1 && Math.Abs(interrupted - ReadYaw(pose, 32500)) < .05,
            "movement during the transition must cancel the old target at the current center");

        var wrapped = new HeadTrackingPose(calibrateHeadingBias: true);
        wrapped.Update(Quaternion.Identity, At(0));
        for (var t = 10; t <= 8600; t += 10)
            wrapped.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (t % 20 == 0 ? 179.7f : -179.7f) * MathF.PI / 180), At(t));
        Check(Math.Abs(ReadYaw(wrapped, 8600)) < .5f, "a stable heading across the ±180° seam must recenter");
    }

    private static void VerifyRecenterBetweenRadioReports()
    {
        var pose = new HeadTrackingPose();
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 3);
        pose.Update(Quaternion.Identity, At(0));
        for (var t = 10; t <= 7700; t += 10) pose.Update(turned, At(t));

        // The reference is already moving. Bluetooth can batch packets even
        // when the audio device keeps rendering every ten milliseconds.
        var last = ReadYaw(pose, 7700);
        for (var t = 7710; t <= 7900; t += 10)
        {
            var current = ReadYaw(pose, t);
            Check(last - current is > .3f and < .75f,
                "the audible reference must keep gliding between fresh radio reports");
            last = current;
        }
        pose.Update(turned, At(7900));
        Check(Math.Abs(last - ReadYaw(pose, 7900)) < .01, "a batched report must not advance the center twice");

        var frozen = ReadYaw(pose, 8170);
        Check(Math.Abs(frozen - ReadYaw(pose, 8700)) < .01,
            "a long gap must stop the reference once its measured pose is too old");
        pose.Update(turned, At(8700));
        Check(Math.Abs(frozen - ReadYaw(pose, 8700)) < .01,
            "the first packet after silence must preserve the last audible center");
    }

    private static void VerifyGyroDrift()
    {
        var pose = new HeadTrackingPose(calibrateHeadingBias: true);
        var mount = Quaternion.CreateFromYawPitchRoll(.72f, .34f, -.61f);
        // Start in motion. After the first stable window, hold long enough
        // to acquire the bias and establish the new center. Slow real motion
        // must subsequently remain physical motion for the entire minute.
        for (var t = 0; t <= 6000; t += 20) Send(t, .02f * t);
        float heldAngle = 0, atSevenSeconds = 0, atHalfTransition = 0, atEnd = 0;
        int firstChange = 0;
        for (var t = 6020; t <= 60000; t += 20)
        {
            Send(t, 120);
            var yaw = ReadYaw(pose, t);
            if (t == 12000) heldAngle = yaw;
            if (t == 13000) atSevenSeconds = yaw;
            if (t == 13760) atHalfTransition = yaw;
            if (t == 14560) atEnd = yaw;
            if (t > 12000 && firstChange == 0 && Math.Abs(yaw - heldAngle) > .1) firstChange = t - 6000;
        }
        Console.WriteLine($"First turn with 1.8°/s drift: first change >0.1° at {firstChange} ms of hold, 7.76s={atHalfTransition:F2}°, 8.56s={atEnd:F2}° from {heldAngle:F2}°.");
        Check(Math.Abs(atSevenSeconds - heldAngle) < .1 && Math.Abs(atHalfTransition / heldAngle - .5) < .07 && Math.Abs(atEnd) < .3,
            "learning the gyro drift must not postpone or advance the seven-second hold");
        Expect(60000, 0);
        for (var t = 60020; t <= 120000; t += 20) Send(t, 120 - (t - 60000) * .00035f);
        Expect(120000, -21);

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
            var yaw = ReadYaw(pose, time);
            Check(Math.Abs(yaw - expected) < .3, $"expected {expected:F2}° after drift compensation, got {yaw:F2}°");
        }
    }

    private static float ReadYaw(HeadTrackingPose pose, int time)
    {
        Check(pose.TryGetOrientation(At(time), out var head), "expected a live orientation");
        var forward = Vector3.Transform(Vector3.UnitZ, head);
        return MathF.Atan2(forward.X, forward.Z) * 180 / MathF.PI;
    }

    private static void VerifyNaturalHold()
    {
        foreach (var intervals in new[] { new[] { 17, 26, 13, 19, 42, 18 }, new[] { 81, 19, 337, 76, 35, 155, 44 } })
        {
            var pose = new HeadTrackingPose(calibrateHeadingBias: true);
            long firstBlend = -1;
            float previousReference = 0, largestStep = 0, finalYaw = 0;
            // Same physical yaw, with breathing, tilt, roll and occasional radio batching.
            // The first active pose establishes the origin; standing still to calibrate is optional.
            pose.Update(Quaternion.Identity, At(0));
            const int turnEnd = 300;
            for (int time = 15; time <= turnEnd; time += 15)
                pose.Update(Sensor(60f * time / turnEnd, 0, 0), At(time));
            int packet = 0, next = turnEnd, lastPacket = turnEnd;
            float lastMeasured = 60;
            for (int t = turnEnd; t <= turnEnd + 10_000; t += 10)
            {
                if (t >= next)
                {
                    var seconds = (t - turnEnd) * .001f;
                    var yaw = 60f + 1.65f * MathF.Sin(3.9f * seconds) + .55f * MathF.Sin(11.5f * seconds);
                    var raw = Sensor(yaw, 2.7f * MathF.Sin(4.2f * seconds), 5f * MathF.Sin(1.05f * seconds));
                    pose.Update(raw, At(t));
                    lastPacket = t;
                    lastMeasured = yaw;
                    next += intervals[packet++ % intervals.Length];
                }
                var audible = ReadYaw(pose, t);
                var reference = lastMeasured - audible;
                if (reference > 1 && firstBlend < 0) firstBlend = t - turnEnd;
                largestStep = Math.Max(largestStep, Math.Abs(reference - previousReference));
                previousReference = reference;
                finalYaw = audible;
            }
            Console.WriteLine($"Natural hold, max packet spacing {intervals.Max()}ms: first center change >1° at {firstBlend}ms, audible yaw at 10s {finalYaw:F2}°, maximum 10ms reference step {largestStep:F2}°.");
            Check(firstBlend is >= 6950 and < 7440 && Math.Abs(finalYaw) < 3.2 && largestStep < 1.35,
                "Natural tilt and brief radio batches must permit a smooth seven-second recenter");
            pose.Update(Sensor(-22, 0, 0), At(lastPacket + 505));
            Check(Math.Abs(ReadYaw(pose, lastPacket + 505) + 82) < 2,
                "A new opposite turn immediately uses the held side as the center");
        }

        // A slow deliberate turn can contain the same breathing and radio jitter.
        // Once the earbuds have measured the stationary gyro bias it must stay audible.
        var turning = new HeadTrackingPose(calibrateHeadingBias: true);
        for (int t = 0; t <= 3000; t += 20) turning.Update(Quaternion.Identity, At(t));
        float maxReference = 0;
        var random = new Random(530);
        for (int t = 3020; t <= 32700; t += random.Next(17, 74))
        {
            var elapsed = (t - 3000) * .001f;
            var actual = 35 + .35f * elapsed + .45f * MathF.Sin(3.9f * elapsed);
            turning.Update(Sensor(actual, 1.5f * MathF.Sin(4.2f * elapsed), 3.3f * MathF.Sin(1.09f * elapsed)), At(t));
            maxReference = Math.Max(maxReference, Math.Abs(ReadYaw(turning, t) - actual));
        }
        Console.WriteLine($"Held-direction gate during .35°/s intentional turn: maximum recenter error {maxReference:F2}°.");
        Check(maxReference < .15f, "a sustained slow turn with natural tilt and radio jitter must not become a new center");

        static Quaternion Sensor(float yaw, float pitch, float roll)
        {
            const float radians = MathF.PI / 180;
            var listener = Quaternion.CreateFromYawPitchRoll(yaw * radians, pitch * radians, roll * radians);
            return new(listener.Z, -listener.X, -listener.Y, listener.W);
        }
    }

    private static void VerifySparseDeadline()
    {
        var pose = new HeadTrackingPose();
        var heldSide = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 3);
        pose.Update(Quaternion.Identity, At(0));
        pose.Update(heldSide, At(300));
        for (var t = 620; t < 7000; t += 320) pose.Update(heldSide, At(t));
        pose.Update(heldSide, At(7020));
        Check(Math.Abs(ReadYaw(pose, 7299) - 60) < .001 && Math.Abs(ReadYaw(pose, 7300) - 60) < .001,
            "a known sparse stream must preserve the direction through seven seconds exactly");
        var gliding = ReadYaw(pose, 7330);
        Check(gliding is > 59.90f and < 59.96f,
            "the center must start gliding at seven seconds even between measured sparse packets");
        pose.Update(heldSide, At(7340));
        pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4), At(7350));
        var reversed = ReadYaw(pose, 7350);
        for (var t = 7370; t <= 14320; t += 20)
            pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4), At(t));
        Check(Math.Abs(ReadYaw(pose, 14320) - reversed) < .001,
            "a genuinely new direction always needs its own full hold before shifting the reference again");
        for (var t = 14330; t <= 16010; t += 20)
            pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4), At(t));
        var smallTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 41 * MathF.PI / 180);
        for (var t = 16020; t <= 25000; t += 20) pose.Update(smallTurn, At(t));
        Check(Math.Abs(ReadYaw(pose, 25000)) < .05,
            "a new smaller held turn must also become the center after a completed large turn");
    }

    private static void VerifySettlingHold()
    {
        // A listener can relax several degrees toward their resting pose after the fast turn.
        // Change both the direction and the sign of the settling so handedness or "inward"
        // motion cannot substitute for recognizing a slowing trajectory.
        foreach (var direction in new[] { -1f, 1f })
        foreach (var settling in new[] { -1f, 1f })
        {
            var pose = new HeadTrackingPose(calibrateHeadingBias: true);
            for (int t = 0; t <= 9000; t += 20) Send(t, 0);
            for (int t = 9020; t <= 9400; t += 20)
                Send(t, direction * 55 * (t - 9000) / 400);
            float centerAtSeven = 0, afterTen = 0;
            int firstChange = -1;
            for (int t = 9420; t <= 19400; t += 20)
            {
                var elapsed = (t - 9400) * .001f;
                var physical = direction * (55 + settling * 4 * (1 - MathF.Exp(-elapsed / 3.2f))
                    + .15f * MathF.Sin(3.9f * elapsed));
                Send(t, physical);
                var audible = ReadYaw(pose, t);
                float moved = Math.Abs(physical - audible);
                if (moved > 1 && firstChange < 0) firstChange = t - 9400;
                if (t == 16400) centerAtSeven = moved;
                if (t == 19400) afterTen = audible;
            }
            Console.WriteLine($"Settling toward {direction * (55 + settling * 4)}°, first reference change >1° at {firstChange}ms, residual at 10s {afterTen:F2}°.");
            Check(centerAtSeven < .20 && firstChange is >= 6970 and < 7300 && Math.Abs(afterTen) < 1.3,
                "relaxing into a held direction must acquire center on the original seven-second deadline");
            void Send(int time, float angle) => pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -angle * MathF.PI / 180), At(time));
        }
    }

    private static void VerifyCorroboratedRadioGap()
    {
        foreach (bool changedWhileUnobserved in new[] { false, true })
        {
            var pose = new HeadTrackingPose();
            pose.Update(Quaternion.Identity, At(0));
            for (var t = 20; t <= 9000; t += 20)
            {
                if (t is > 4200 and < 5220) continue;
                var heading = changedWhileUnobserved && t >= 5220 ? 46 : 57;
                pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -heading * MathF.PI / 180), At(t));
            }
            Check(Math.Abs(ReadYaw(pose, 9000) - (changedWhileUnobserved ? 46 : 0)) < .05,
                "matching reports around a one-second radio batch preserve a hold while different directions start a new one");
        }
    }

    private static void VerifyInterruptedBiasWindow()
    {
        foreach (bool gap in new[] { false, true })
        {
            var pose = new HeadTrackingPose(calibrateHeadingBias: true);
            int resumed = gap ? 1800 : 1515;
            float before = 0;
            for (var t = 0; t <= resumed + 8550; t += 5)
            {
                if (gap && t is >= 1500 and < 1800) continue;
                // Fit samples are spaced by at least 35ms. The excursion can
                // arrive and return between them without entering the regression.
                var heading = t == 1510 && !gap ? 75 : Math.Min(t * .2, 60);
                var sensor = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)((1.8 * t / 1000 - heading) * Math.PI / 180));
                pose.Update(sensor, At(t));
                if (t == resumed + 6400) before = ReadYaw(pose, t);
                if (t == resumed + 6970)
                    Check(Math.Abs(before - ReadYaw(pose, t)) < .1, "bias learning must not restore hold time across a gap or brief turn");
            }
            Check(Math.Abs(ReadYaw(pose, resumed + 8550)) < .3, "the uninterrupted part of a first hold must still count after resuming");
        }
    }

    private static long At(int milliseconds) => Stopwatch.Frequency + milliseconds * Stopwatch.Frequency / 1000;
    private static short Fixed(float component) => (short)MathF.Round(component * 10_000);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
