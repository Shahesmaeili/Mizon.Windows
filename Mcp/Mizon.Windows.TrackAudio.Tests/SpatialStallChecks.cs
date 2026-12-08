using Mizon.Windows.Features.Music.Playback;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class SpatialStallChecks
{
    // Both gates are managed. AudioGraph's decoder, device and capture clocks
    // keep running while the test delays the producer and player independently.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_callbackGate")]
    private static extern ref Lock ProducerGate(HeadTrackedAudioRenderer renderer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_graphLock")]
    private static extern ref Lock PlayerGate(AudioPlayerService player);

    internal static async Task Run(AudioPlayerService player, string track, bool useBuds)
    {
        WriteClockSignal(track);
        DeviceInformation selected;
        if (useBuds)
        {
            List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
            selected = outputs.First(device => device.IsEnabled && AudioRenderEndpoint.Read(device) is
                { IsHandsFree: false, AccessoryDriver.UsesSamsungCaseCache: true });
        }
        else selected = await DeviceInformation.CreateFromIdAsync(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
        await player.ChangeOutputDeviceAsync(selected, useBuds);
        var playback = (IAudioPlayerService)player;
        var pose = new HeadTrackingPose();
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = FixtureEarCapture.Start(ready, stop.Token);
        double start = 0, end = 0, burstStart = 0, burstEnd = 0;
        List<EarPower> packets;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            player.Volume = .04;
            await player.PlayAsync(track);
            pose.Update(Quaternion.Identity);
            if (!playback.SetHeadTracking(selected.Id, pose))
                throw new InvalidOperationException("The selected endpoint could not render spatial audio.");
            var renderer = TestCapture.SpatialRenderer(player)!;
            // Deliberately off-center. A test at neutral could accidentally verify only bypass.
            var direction = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -1.2f);
            using var refresh = new Timer(_ => pose.Update(direction), null, 0, 15);
            await Task.Delay(580);
            start = FixtureEarCapture.ClockMs;
            await Task.Delay(1050);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                // A slow player/transport operation can overlap a producer stall.
                // Keep the native decoder and its graph running throughout.
                if (attempt == 0)
                {
                    lock (ProducerGate(renderer)) Thread.Sleep(320);
                }
                else
                {
                    lock (PlayerGate(player))
                    lock (ProducerGate(renderer)) Thread.Sleep(320);
                }
                await Task.Delay(340);
            }
            // A busy system can miss groups of quanta, recover briefly and
            // miss again. Keep the listener still: routing jitter must not
            // repeatedly pull the virtual stage to the center and back.
            burstStart = FixtureEarCapture.ClockMs;
            for (var i = 0; i < 9; i++)
            {
                lock (ProducerGate(renderer)) Thread.Sleep(58);
                await Task.Delay(76);
            }
            burstEnd = FixtureEarCapture.ClockMs;
            await Task.Delay(350);
            end = FixtureEarCapture.ClockMs;
            if (!playback.IsHeadTrackingEnabled || !renderer.HasAudioFrames)
                throw new InvalidOperationException("The spatial route failed to recover after a missed callback.");
            await Task.Delay(180);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await capture; }
            finally { playback.SetHeadTracking(selected.Id, null); }
        }
        CheckClock(packets, start, end);
        CheckBurstStability(packets, start, burstStart, burstEnd);
    }

    private static void CheckBurstStability(List<EarPower> packets, double start, double burstStart, double burstEnd)
    {
        static double Separation(EarPower p) => 10 * Math.Log10((p.Left + 1) / (p.Right + 1));
        var baseline = packets.Where(p => p.StartMs >= start && p.StartMs < start + 850).Select(Separation).Order().ToArray();
        if (baseline.Length < 50 || baseline[baseline.Length / 2] < 4)
            throw new InvalidDataException("A measurable directional reference is required for the burst test.");
        var wet = true;
        int changes = 0;
        foreach (var packet in packets.Where(p => p.StartMs >= burstStart && p.StartMs < burstEnd && p.Left + p.Right > 6))
        {
            double separation = Separation(packet);
            if (wet ? separation > 1 : separation < 4) continue;
            wet = !wet;
            changes++;
        }
        Console.WriteLine($"Nine short bursts: stereo image crossed between dry and directional audio {changes} time(s).");
        if (changes > 3) throw new InvalidDataException("Repeated short producer stalls made the headphones' stereo image flutter.");
        var recovered = packets.Where(p => p.StartMs >= burstEnd + 210 && p.StartMs < burstEnd + 310)
            .Select(Separation).Order().ToArray();
        if (recovered.Length < 6 || recovered[recovered.Length / 2] < baseline[baseline.Length / 2] - 1)
            throw new InvalidDataException("The selected directional mix did not return after the producer recovered.");
    }

    // Every 100 ms has a different carrier. A replayed 300 ms chunk can sound
    // continuous and still have the wrong notes; a constant tone would pass.
    private const int Slots = 11;
    private static int Tone(int slot) => 600 + 300 * ((slot * 7) % Slots);

    private static void WriteClockSignal(string path)
    {
        const int frames = 8 * Signal.Rate;
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(36 + frames * 4); file.Write("WAVEfmt "u8);
        file.Write(16); file.Write((short)1); file.Write((short)2);
        file.Write(Signal.Rate); file.Write(Signal.Rate * 4); file.Write((short)4); file.Write((short)16);
        file.Write("data"u8); file.Write(frames * 4);
        for (var index = 0; index < frames; index++)
        {
            var sample = (short)(4000 * Math.Sin(Math.Tau * Tone(index / (Signal.Rate / 10)) * index / Signal.Rate));
            file.Write(sample);
            file.Write(sample);
        }
    }

    private static void CheckClock(List<EarPower> capture, double start, double end)
    {
        var packets = capture.Where(p => p.StartMs >= start && p.StartMs < end).ToArray();
        if (packets.Length < 100) throw new InvalidDataException("Too few packets for the continuity check.");
        var baseline = packets.TakeWhile(p => p.StartMs < start + 850).ToArray();
        if (baseline.Length < 50 || baseline.Average(p => p.Left + p.Right) < 12)
            throw new InvalidDataException("No measurable pre-stall reference.");
        // Fit the initial decoder/output latency once. Never refit after a stall,
        // which would conceal skips or a permanent shift on the source timeline.
        var origin = Enumerable.Range(0, Slots * 100).MaxBy(offset =>
            baseline.Count(p => MatchesClock(p, start - offset)));
        var anchor = start - origin;
        if (baseline.Count(p => MatchesClock(p, anchor)) < baseline.Length * .85)
            throw new InvalidDataException("Could not identify the pre-stall source clock.");
        var longestQuiet = 0d;
        var longestWrong = 0d;
        double lastAudible = start, lastOnTime = start;
        foreach (var p in packets)
        {
            longestQuiet = Math.Max(longestQuiet, p.StartMs - lastAudible);
            longestWrong = Math.Max(longestWrong, p.StartMs - lastOnTime);
            var packetEnd = p.StartMs + p.DurationMs;
            if (p.Left + p.Right > 6) lastAudible = packetEnd;
            if (MatchesClock(p, anchor)) lastOnTime = packetEnd;
        }
        longestQuiet = Math.Max(longestQuiet, end - lastAudible);
        longestWrong = Math.Max(longestWrong, end - lastOnTime);
        Console.WriteLine($"Three 320 ms producer stalls and nine short bursts: longest missing/quiet output {longestQuiet:F1} ms; longest wrong/missing source-clock tone {longestWrong:F1} ms.");
        if (longestQuiet >= 45 || longestWrong >= 80)
            throw new InvalidDataException("Spatial playback interrupted or replayed old music during a producer stall.");
    }

    private static bool MatchesClock(EarPower packet, double anchor)
    {
        var middle = packet.StartMs + packet.DurationMs * .5 - anchor;
        var slot = (int)Math.Floor(middle / 100);
        var frequency = packet.LeftRisingCrossings * 1000 / packet.DurationMs;
        return packet.Left > 3 && Math.Abs(frequency - Tone(slot)) <= 125;
    }
}
