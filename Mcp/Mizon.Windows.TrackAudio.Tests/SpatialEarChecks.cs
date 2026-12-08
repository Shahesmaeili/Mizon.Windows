using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using System.Buffers.Binary;
using System.Numerics;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class SpatialEarChecks
{
    private readonly record struct FixturePose(int Yaw, int Pitch = 0, int Roll = 0);

    internal static async Task CheckTurnFidelity(AudioPlayerService player, string folder, bool useBuds)
    {
        var playback = (IAudioPlayerService)player;
        var device = await SelectOutput(useBuds);
        await player.ChangeOutputDeviceAsync(device, isBluetooth: useBuds);
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = FixtureEarCapture.Start(ready, stop.Token);
        var pose = new HeadTrackingPose();
        List<(string Source, FixturePose Pose, double From, double To)> windows = [];
        List<EarPower> packets;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            player.Volume = .03;
            foreach (var name in new[] { "impulse", "1k", "broadband" })
            {
                var testTrack = Path.Combine(folder, name + ".wav");
                WriteHeadroomSignal(testTrack, name);
                await player.PlayAsync(testTrack);
                FixturePose[] points = name == "impulse"
                    ? [new(0), new(12), new(25), new(23), new(65), new(15), new(0, 8), new(0, 0, 8), new(8, 8)]
                    : [new(0), new(12), new(25), new(65)];
                foreach (var point in points)
                {
                    if (point == default)
                    {
                        SendBudsHeading(pose, 0);
                        if (!playback.SetHeadTracking(device.Id, pose)) throw new InvalidOperationException("Spatial rendering refused the stereo output.");
                    }
                    var from = FixtureEarCapture.ClockMs;
                    var tick = 0;
                    do
                    {
                        var wobble = point.Yaw is 15 or 23 ? (++tick % 2 == 0 ? 1f : -1f) : 0f;
                        const float rad = MathF.PI / 180;
                        var listener = Quaternion.CreateFromYawPitchRoll((point.Yaw + wobble) * rad, point.Pitch * rad, point.Roll * rad);
                        SendBudsRotation(pose, new(listener.Z, -listener.X, -listener.Y, listener.W));
                        await Task.Delay(20);
                    } while (FixtureEarCapture.ClockMs - from < 850);
                    windows.Add((name, point, from + 370, FixtureEarCapture.ClockMs - 20));
                }
                playback.SetHeadTracking(device.Id, null);
            }
            await Task.Delay(150);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await recording; }
            finally { playback.SetHeadTracking(device.Id, null); }
        }
        foreach (var group in windows.GroupBy(w => w.Source))
        {
            var baseline = Read(group.First().From, group.First().To);
            if (baseline.PeakL < 20 || baseline.PeakR < 20) throw new InvalidDataException("No measurable stereo probe.");
            foreach (var window in group)
            {
                var data = Read(window.From, window.To);
                var peakDb = Math.Max(20 * Math.Log10(data.PeakL / baseline.PeakL), 20 * Math.Log10(data.PeakR / baseline.PeakR));
                var left = Level(data.PowerL) - Level(baseline.PowerL);
                var right = Level(data.PowerR) - Level(baseline.PowerR);
                var point = window.Pose;
                Console.WriteLine($"{group.Key} yaw {point.Yaw}°, pitch {point.Pitch}°, roll {point.Roll}°: peak change {peakDb:F2} dB, L/R energy {left:F2}/{right:F2} dB.");
                if (point.Yaw is 12 or 25 or 65 && (peakDb > .45 || left - right < 1))
                    throw new InvalidDataException("The selected pose exceeded the probe's headroom or lost its directional cue.");
                if (point.Yaw == 12 && (Math.Abs(left) > .15 || right < -3))
                    throw new InvalidDataException("The small-turn path colored the near ear or nulled the far ear.");
                if (group.Key == "impulse" && (point.Roll != 0 || point.Pitch != 0) &&
                    Math.Abs(data.AtL - baseline.AtL) < 3 && Math.Abs(data.AtR - baseline.AtR) < 3 &&
                    Math.Abs(left) < .03 && Math.Abs(right) < .03)
                    throw new InvalidDataException("A tilted head did not produce the elevation or roll cue.");
                if (group.Key == "impulse" && point.Yaw is 15 or 23)
                {
                    // Wobble around the former mode switches. The near-ear
                    // impulse should keep its original stereo arrival time.
                    var reference = baseline.AtL;
                    foreach (var p in packets.Where(p => p.StartMs >= window.From && p.StartMs + p.DurationMs < window.To))
                    {
                        var offset = Math.Abs(p.PeakFrameLeft - reference);
                        if (Math.Min(offset, 480 - offset) > 16)
                            throw new InvalidDataException("Jitter near the angle threshold repeatedly switched render paths.");
                    }
                }
            }
        }

        (double PowerL, double PowerR, double PeakL, double PeakR, int AtL, int AtR) Read(double from, double to)
        {
            var held = packets.Where(p => p.StartMs >= from && p.StartMs + p.DurationMs < to).ToArray();
            if (held.Length < 20) throw new InvalidDataException("Too few packets for a held turn.");
            return (held.Select(p => p.Left).Order().ElementAt(held.Length / 2), held.Select(p => p.Right).Order().ElementAt(held.Length / 2),
                held.Max(p => p.PeakLeft), held.Max(p => p.PeakRight),
                held.Select(p => p.PeakFrameLeft).Order().ElementAt(held.Length / 2), held.Select(p => p.PeakFrameRight).Order().ElementAt(held.Length / 2));
        }
    }

    private static void WriteHeadroomSignal(string path, string name)
    {
        // Every steady 10 ms block has a -0.5 dBFS peak. The physical playback
        // volume stays low; compare source-referred peaks at the captured bus.
        var period = new float[480];
        var random = new Random(7155948);
        var low = 0f;
        for (int i = 0; i < period.Length; i++)
            period[i] = name switch
            {
                "impulse" => i == 0 ? 1f : 0f,
                "1k" => MathF.Sin(2 * MathF.PI * i / 48),
                _ => low = .6f * low + .4f * (float)(random.NextDouble() * 2 - 1)
            };
        var scale = .94406f * short.MaxValue / period.Max(MathF.Abs);
        using var writer = new BinaryWriter(File.Create(path));
        var frames = Signal.Rate * 11;
        writer.Write("RIFF"u8); writer.Write(36 + 4 * frames); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)2);
        writer.Write(Signal.Rate); writer.Write(Signal.Rate * 4); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(frames * 4);
        for (int i = 0; i < frames; i++)
        {
            var sample = (short)(period[i % period.Length] * scale);
            writer.Write(sample); writer.Write(sample);
        }
    }

    internal static async Task CheckForwardFidelity(AudioPlayerService player, string folder, bool useBuds)
    {
        var playback = (IAudioPlayerService)player;
        var device = await SelectOutput(useBuds);
        await player.ChangeOutputDeviceAsync(device, isBluetooth: useBuds);
        var pose = new HeadTrackingPose();
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = FixtureEarCapture.Start(ready, stop.Token);
        List<(string Source, bool Left, bool Right, double From, double To)> windows = [];
        List<EarPower> packets;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            player.Volume = .06;
            foreach (var (name, left, right, hz) in new[] { ("left", true, false, 0), ("right", false, true, 0),
                ("center", true, true, 0), ("bass", true, true, 100), ("midrange", true, true, 1000),
                ("presence", true, true, 4000), ("treble", true, true, 12000) })
            {
                var testTrack = Path.Combine(folder, name + ".wav");
                Signal.Write(testTrack, left, right, steadyProbe: true, probeHz: hz);
                await player.PlayAsync(testTrack);
                foreach (var enabled in new[] { false, true })
                {
                    if (enabled)
                    {
                        SendBudsHeading(pose, 0);
                        if (!playback.SetHeadTracking(device.Id, pose)) throw new InvalidOperationException("Spatial rendering refused the stereo output.");
                    }
                    var from = FixtureEarCapture.ClockMs;
                    do
                    {
                        SendBudsHeading(pose, 0);
                        await Task.Delay(20);
                    } while (FixtureEarCapture.ClockMs - from < 850);
                    windows.Add((name, left, right, from + 350, FixtureEarCapture.ClockMs - 20));
                }
                playback.SetHeadTracking(device.Id, null);
            }
            await Task.Delay(150);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await recording; }
            finally { playback.SetHeadTracking(device.Id, null); }
        }

        var passed = true;
        foreach (var pair in windows.Chunk(2))
        {
            var dry = Read(pair[0].From, pair[0].To);
            var spatial = Read(pair[1].From, pair[1].To);
            if (Math.Max(dry.Left, dry.Right) < 9) throw new InvalidDataException("No measurable dry reference.");
            var level = Math.Max(dry.Left, dry.Right);
            var leftDb = Level(spatial.Left) - Level(dry.Left);
            var rightDb = Level(spatial.Right) - Level(dry.Right);
            var leakage = pair[0].Left == pair[0].Right ? 0 : (pair[0].Left ? spatial.Right : spatial.Left) / level;
            Console.WriteLine($"Forward {pair[0].Source}: changes L {leftDb:F2}, R {rightDb:F2} dB; inactive channel power {leakage:P3} of dry active channel.");
            passed &= (!pair[0].Left || Math.Abs(leftDb) < .15) && (!pair[0].Right || Math.Abs(rightDb) < .15) && leakage < .0001;
        }
        if (!passed) throw new InvalidDataException("Centered spatial audio changed program gain or stereo separation.");

        (double Left, double Right) Read(double from, double to)
        {
            var held = packets.Where(p => p.StartMs >= from && p.StartMs + p.DurationMs < to).ToArray();
            if (held.Length < 20) throw new InvalidDataException("Insufficient steady samples for spatial A/B.");
            return (held.Select(p => p.Left).Order().ElementAt(held.Length / 2), held.Select(p => p.Right).Order().ElementAt(held.Length / 2));
        }
    }

    private readonly record struct PoseInterval(float Degrees, double Start, double End);
    private static readonly Quaternion BudMount = Quaternion.CreateFromYawPitchRoll(.57f, -.72f, 1.21f);

    internal static async Task Run(AudioPlayerService player, string track, bool useBuds, bool useLiveSensor, bool soak, bool liveHold)
    {
        var selected = await SelectOutput(useBuds || useLiveSensor);

        await player.ChangeOutputDeviceAsync(selected, isBluetooth: useBuds || useLiveSensor);
        await player.PlayAsync(track);
        var pose = new HeadTrackingPose();
        var playback = (IAudioPlayerService)player;
        if (useLiveSensor)
        {
            var endpoint = AudioRenderEndpoint.Read(selected);
            if (endpoint.BluetoothContainer is not Guid container || endpoint.AccessoryDriver is not { } driver ||
                !await playback.SetHeadTrackedPlaybackAsync(selected.Id, container, driver, true, default))
                throw new InvalidOperationException("The selected earbuds did not start a live sensor session.");
        }
        else
        {
            SendBudsHeading(pose, 0);
            if (!playback.SetHeadTracking(selected.Id, pose)) throw new InvalidOperationException("The selected endpoint could not render spatial audio.");
        }

        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = FixtureEarCapture.Start(ready, stop.Token);
        List<PoseInterval> holds = [];
        List<EarPower> packets;
        double? wearerTurn = null;
        double start, end;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            // Low, fixed fixture gain; the synthetic WAV has about -20 dBFS RMS.
            player.Volume = 0.06;
            start = FixtureEarCapture.ClockMs;
            if (liveHold)
            {
                var activePose = TestCapture.ActivePose(player) ?? throw new InvalidOperationException("Missing live head pose.");
                wearerTurn = await ObserveWearerHold(activePose, start);
            }
            else if (useLiveSensor)
            {
                var activePose = TestCapture.ActivePose(player) ?? throw new InvalidOperationException("Missing live head pose.");
                int fresh = 0, polls = 0;
                do
                {
                    await Task.Delay(250);
                    if (activePose.TryGetOrientation(out _)) fresh++;
                    polls++;
                } while (FixtureEarCapture.ClockMs - start < (soak ? 65000 : 12000));
                Console.WriteLine($"Live orientation present in {fresh}/{polls} intervals.");
                if (!playback.IsHeadTrackingEnabled || fresh != polls)
                    throw new InvalidOperationException("The wearer's active sensor stream lapsed during the continuity test.");
            }
            else await ExerciseTurns(pose, holds, soak);
            end = FixtureEarCapture.ClockMs;
            // WASAPI can deliver the final packets after their digital presentation time.
            await Task.Delay(200);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await recording; }
            finally { playback.SetHeadTracking(selected.Id, null); }
        }
        CheckContinuity(packets, start + 300, end - 20);
        if (wearerTurn is double turned)
        {
            var baseline = SpatialRecenteringChecks.Balance(packets, start + 200, turned - 100);
            var turnedLevel = SpatialRecenteringChecks.Balance(packets, turned + 1500, turned + 5500);
            var centered = SpatialRecenteringChecks.Balance(packets, turned + 9500, end - 30);
            Console.WriteLine($"Wearer's L/R balance: initial {baseline:F2}, turned {turnedLevel:F2}, held {centered:F2} dB.");
            if (Math.Abs(turnedLevel - baseline) < 1.5 || Math.Abs(centered - baseline) > 1)
                throw new InvalidDataException("The wearer's output did not move to the side and return to center during the hold.");
        }
        if (!useLiveSensor) CheckDirection(packets, holds);
    }

    private static async Task<double> ObserveWearerHold(HeadTrackingPose pose, double start)
    {
        double? turn = null;
        var polls = 0;
        var fresh = 0;
        while (FixtureEarCapture.ClockMs < (turn ?? start) + (turn.HasValue ? 12000 : 17000))
        {
            await Task.Delay(100);
            polls++;
            if (!pose.TryGetOrientation(out var q)) continue;
            fresh++;
            var front = Vector3.Transform(Vector3.UnitZ, q);
            var yaw = MathF.Atan2(front.X, front.Z) * 180 / MathF.PI;
            if (Math.Abs(yaw) > 20) turn ??= FixtureEarCapture.ClockMs;
        }
        Console.WriteLine($"Live orientation present in {fresh}/{polls} intervals.");
        if (!turn.HasValue || turn.Value - start < 600 || fresh < .95 * polls)
            throw new InvalidDataException("Need a forward reference followed by a sustained turn with live sensor reports.");
        return turn.Value;
    }

    internal static async Task<DeviceInformation> SelectOutput(bool useBuds)
    {
        if (!useBuds) return await DeviceInformation.CreateFromIdAsync(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
        List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
        var endpoints = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
        return endpoints.First(device => device.IsEnabled && AudioRenderEndpoint.Read(device) is
            { IsHandsFree: false, AccessoryDriver.UsesSamsungCaseCache: true });
    }

    private static async Task ExerciseTurns(HeadTrackingPose pose, List<PoseInterval> holds, bool soak)
    {
        foreach (var degrees in new[] { 0f, 20f, 65f, 0f, -20f, -65f, 0f })
        {
            var started = FixtureEarCapture.ClockMs;
            var radians = -degrees * MathF.PI / 180;
            do
            {
                SendBudsHeading(pose, radians);
                await Task.Delay(10);
            } while (FixtureEarCapture.ClockMs - started < 650);
            holds.Add(new(degrees, started, FixtureEarCapture.ClockMs));
        }
        // A single abrupt packet followed by a stationary sensor. The rendered
        // transition must finish even when no further orientations arrive.
        foreach (var degrees in new[] { 65f, -65f, 65f, 0f })
        {
            var started = FixtureEarCapture.ClockMs;
            SendBudsHeading(pose, -degrees * MathF.PI / 180);
            await Task.Delay(650);
            holds.Add(new(degrees, started, FixtureEarCapture.ClockMs));
        }
        var sweep = FixtureEarCapture.ClockMs;
        do
        {
            var radians = MathF.Sin((float)((FixtureEarCapture.ClockMs - sweep) / 370)) * 1.1f;
            SendBudsHeading(pose, radians);
            await Task.Delay(10);
        } while (FixtureEarCapture.ClockMs - sweep < (soak ? 65000 : 7000));
    }

    private static void SendBudsHeading(HeadTrackingPose pose, float radians) =>
        SendBudsRotation(pose, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians));

    private static void SendBudsRotation(HeadTrackingPose pose, Quaternion relative)
    {
        var q = relative * BudMount;
        Span<byte> packet = stackalloc byte[10];
        packet[0] = 32;
        BinaryPrimitives.WriteInt16LittleEndian(packet[1..], (short)MathF.Round(q.W * 10_000));
        BinaryPrimitives.WriteInt16LittleEndian(packet[3..], (short)MathF.Round(q.X * 10_000));
        BinaryPrimitives.WriteInt16LittleEndian(packet[5..], (short)MathF.Round(q.Y * 10_000));
        BinaryPrimitives.WriteInt16LittleEndian(packet[7..], (short)MathF.Round(q.Z * 10_000));
        packet[9] = 0;
        if (!SamsungBudsProtocol.TryReadHeadRotation(packet, out var decoded))
            throw new InvalidDataException("A valid Buds3 sensor packet was rejected.");
        pose.Update(decoded);
    }

    internal static void CheckContinuity(List<EarPower> packets, double start, double end)
    {
        var measured = packets.Where(p => p.StartMs + p.DurationMs > start && p.StartMs < end).ToArray();
        if (measured.Length < 8) throw new InvalidDataException("Too few WASAPI packets to measure playback.");
        var baselinePower = measured.Select(p => p.Left + p.Right).Order().ElementAt(measured.Length / 2);
        if (baselinePower < 9) throw new InvalidDataException("No measurable stereo output reached process loopback.");
        var silence = 0d;
        var longest = 0d;
        var previousEnd = start;
        foreach (var packet in measured)
        {
            silence += Math.Max(0, packet.StartMs - previousEnd);
            longest = Math.Max(longest, silence);
            if (packet.Left + packet.Right < baselinePower * .001)
                silence += Math.Min(end, packet.StartMs + packet.DurationMs) - Math.Max(start, packet.StartMs);
            else silence = 0;
            longest = Math.Max(longest, silence);
            previousEnd = packet.StartMs + packet.DurationMs;
        }
        longest = Math.Max(longest, silence + Math.Max(0, end - previousEnd));
        Console.WriteLine($"Post-render capture: {end - start:F0} ms, longest silent or missing PCM interval {longest:F1} ms.");
        if (longest >= 35) throw new InvalidDataException("Captured stereo output contains at least 35 ms of silent or missing PCM.");
    }

    private static void CheckDirection(List<EarPower> packets, List<PoseInterval> holds)
    {
        var levels = holds.Select(hold =>
        {
            var tail = packets.Where(p => p.StartMs >= hold.Start + 300 && p.StartMs < hold.End - 20).ToArray();
            if (tail.Length < 8) throw new InvalidDataException("Too few timed PCM packets in a pose window.");
            var duration = tail.Sum(p => p.DurationMs);
            return (Left: Level(tail.Sum(p => p.Left * p.DurationMs) / duration),
                Right: Level(tail.Sum(p => p.Right * p.DurationMs) / duration));
        }).ToArray();
        var reference = levels[0];
        var balances = levels.Select(p => p.Left - p.Right).ToArray();
        for (int i = 0; i < holds.Count; ++i)
        {
            var level = levels[i];
            Console.WriteLine($"{holds[i].Degrees:+0;-0;0}° against forward: L {level.Left - reference.Left:+0.00;-0.00;0.00} dB, " +
                $"R {level.Right - reference.Right:+0.00;-0.00;0.00} dB; L/R {balances[i]:F2} dB.");
            if (holds[i].Degrees == 0 && (Math.Abs(balances[i]) > 1 ||
                Math.Abs(level.Left - reference.Left) > .75 || Math.Abs(level.Right - reference.Right) > .75))
                throw new InvalidDataException("Returning to forward did not restore both ears' centered levels.");
        }
        foreach (var index in new[] { 1, 2, 4, 5 })
        {
            var turn = holds[index];
            var right = turn.Degrees > 0;
            var center = right ? levels[0] : levels[3];
            var attenuation = right ? center.Right - levels[index].Right : center.Left - levels[index].Left;
            if (attenuation < .5 || (right ? 1 : -1) * (balances[index] - (center.Left - center.Right)) < 1)
                throw new InvalidDataException($"Turning {turn.Degrees}° failed to reduce the level in the ear on that side.");

            // Packet QPC timestamps and the application input clock share an origin.
            // Look for two consecutive packets above each threshold to reject a noise spike.
            var response = packets.Where(p => p.StartMs >= turn.Start && p.StartMs < turn.End).ToArray();
            var step = Math.Abs(balances[index] - balances[index - 1]);
            double Onset(double amount)
            {
                bool Crossed(EarPower p) =>
                    (right ? 1 : -1) * (Level(p.Left) - Level(p.Right) - balances[index - 1]) >= amount;
                var pair = response.Zip(response.Skip(1)).First(p => Crossed(p.First) && Crossed(p.Second));
                return pair.First.StartMs - turn.Start;
            }
            var first = Onset(Math.Max(.5, step * .15));
            var half = Onset(step * .5);
            Console.WriteLine($"Digital pose-to-stereo at {turn.Degrees:+0;-0}°: first {first:F1} ms, half-level {half:F1} ms.");
            if (half > 150) throw new InvalidDataException("Digital head turn took more than 150 ms to render.");
        }
        if (levels[2].Right >= levels[1].Right - .5 || levels[5].Left >= levels[4].Left - .5 ||
            balances[2] <= balances[1] + .5 || balances[5] >= balances[4] - .5)
            throw new InvalidDataException("A larger turn failed to further attenuate the ear on that side.");

        for (var i = 1; i < holds.Count; i++)
        {
            var turn = holds[i];
            if (Math.Abs(turn.Degrees - holds[i - 1].Degrees) != 130) continue;
            var response = packets.Where(p => p.StartMs >= turn.Start && p.StartMs + p.DurationMs <= turn.End).ToArray();
            if (response.Length < 40 || response.Any(p => Math.Abs(p.DurationMs - 10) > .5) ||
                response.Zip(response.Skip(1)).Any(pair => Math.Abs(pair.Second.StartMs - pair.First.StartMs - 10) > 1))
                throw new InvalidDataException("Expected adjacent 10 ms WASAPI power observations for a stereo transition.");

            // Compare against a separately measured hold of the same target.
            // Measuring the final level of this transition itself would allow it to stop short.
            var target = levels[holds.FindIndex(h => h.Degrees == turn.Degrees)];
            CheckEnvelope(response, true, levels[i - 1].Left, target.Left, turn);
            CheckEnvelope(response, false, levels[i - 1].Right, target.Right, turn);
        }
    }

    private static void CheckEnvelope(EarPower[] packets, bool left, double from, double to, PoseInterval turn)
    {
        var levels = packets.Select(p => Level(left ? p.Left : p.Right)).ToArray();
        var ear = left ? "left" : "right";
        var span = to - from;
        var largest = levels.Zip(levels.Skip(1), (a, b) => Math.Abs(b - a)).Max();
        var intermediate = levels.Select(db => (db - from) / span)
            .Where(progress => progress is >= .1 and <= .9).Select(progress => (int)(progress * 5)).Distinct().Count();
        var targetError = packets.Zip(levels).Where(pair => pair.First.StartMs >= turn.Start + 250)
            .Max(pair => Math.Abs(pair.Second - to));
        Console.WriteLine($"Single packet to {turn.Degrees:+0;-0}°, {ear}: largest 10 ms step {largest:F2} dB of {Math.Abs(span):F2} dB, " +
            $"{intermediate} intermediate level bands, held-target error {targetError:F2} dB.");
        if (largest > 3 || intermediate < 3 || targetError > .45)
            throw new InvalidDataException($"The {ear} channel did not transition smoothly and settle at {turn.Degrees}°.");
    }

    private static double Level(double power) => 10 * Math.Log10(power + .001);
}
