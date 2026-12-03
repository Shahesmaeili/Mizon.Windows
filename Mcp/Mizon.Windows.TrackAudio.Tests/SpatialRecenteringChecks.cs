using System.Numerics;
using Mizon.Windows.Services;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class SpatialRecenteringChecks
{
    internal static async Task Run(AudioPlayerService player, string track)
    {
        var id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
        await player.ChangeOutputDeviceAsync(await DeviceInformation.CreateFromIdAsync(id));
        player.Volume = 0;
        await player.PlayAsync(track);
        var pose = new HeadTrackingPose(calibrateHeadingBias: true);
        var playback = (IAudioPlayerService)player;
        // Start at an arbitrary physical heading, then turn right relative to it.
        pose.Update(SensorAt(35));
        if (!playback.SetHeadTracking(id, pose))
            throw new InvalidOperationException("The selected output could not start head-tracked playback.");

        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = FixtureEarCapture.Start(ready, stop.Token);
        double started, turned, returned, ended;
        List<EarPower> packets;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            player.Volume = .06;
            started = await Hold(pose, 35, 1000);
            turned = await Hold(pose, 95, 9250);
            returned = await Hold(pose, 35, 800);
            ended = FixtureEarCapture.ClockMs;
            await Task.Delay(150);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await capture; }
            finally { playback.SetHeadTracking(id, null); }
        }

        var baseline = Balance(packets, started + 450, turned - 50);
        var right = Balance(packets, turned + 450, turned + 950);
        var before = Balance(packets, turned + 6600, turned + 6980);
        var center = Balance(packets, turned + 8750, returned - 40);
        var left = Balance(packets, returned + 350, ended - 40);
        Console.WriteLine($"L/R at startup {baseline:F2}, right turn {right:F2}, before 7 s {before:F2}, " +
            $"after recenter {center:F2}, left of new center {left:F2} dB.");
        if (right < baseline + 1 || Math.Abs(before - right) > .5 || Math.Abs(center - baseline) > .5 || left > center - 1)
            throw new InvalidDataException("The rendered stereo did not retain the turn for seven seconds or follow the new center.");

        // Separate the 1.5 s glide from the ordinary renderer ramp on a single abrupt turn.
        var startOfGlide = turned + 7000;
        var span = before - center;
        var progress = Enumerable.Range(0, 17)
            .Select(i => (before - Balance(packets, startOfGlide + 100 * i, startOfGlide + 100 * (i + 1))) / span)
            .ToArray();
        var early = Array.FindIndex(progress, value => value >= .2);
        var late = Array.FindIndex(progress, value => value >= .8);
        var maxBinStep = progress.Zip(progress.Skip(1), (a, b) => Math.Abs(b - a)).Max();
        Console.WriteLine($"Recenter 20–80% in {(late - early) * 100} ms; largest 100 ms change {maxBinStep:P0} of the turn.");
        if (early < 0 || late - early < 3 || maxBinStep > .35)
            throw new InvalidDataException("The audible center changed abruptly.");

        var signal = packets.Where(p => p.StartMs >= started + 450 && p.StartMs < ended - 30).ToArray();
        double normalPower = signal.Select(p => p.Left + p.Right).Order().ElementAt(signal.Length / 2);
        if (normalPower < 9) throw new InvalidDataException("Missing process-loopback signal.");
        double previous = started + 450, quiet = 0, longest = 0;
        foreach (var packet in signal)
        {
            quiet += Math.Max(0, packet.StartMs - previous);
            longest = Math.Max(longest, quiet);
            quiet = packet.Left + packet.Right < normalPower * .001 ? quiet + packet.DurationMs : 0;
            longest = Math.Max(longest, quiet);
            previous = packet.StartMs + packet.DurationMs;
        }
        longest = Math.Max(longest, quiet + Math.Max(0, ended - 30 - previous));
        Console.WriteLine($"Longest quiet or missing stereo output during recenter test: {longest:F1} ms.");
        if (longest >= 35) throw new InvalidDataException("Audio dropped out during the recenter test.");
    }

    private static double Balance(List<EarPower> packets, double start, double end)
    {
        var window = packets.Where(p => p.StartMs >= start && p.StartMs + p.DurationMs <= end).ToArray();
        if (window.Sum(p => p.DurationMs) < (end - start) * .65)
            throw new InvalidDataException("Too few captured stereo frames within the scheduled orientation window.");
        var left = window.Sum(p => p.Left * p.DurationMs);
        var right = window.Sum(p => p.Right * p.DurationMs);
        if (left <= 0 || right <= 0) throw new InvalidDataException("One or both rendered ears were silent.");
        return 10 * Math.Log10(left / right);
    }

    private static async Task<double> Hold(HeadTrackingPose pose, float degrees, int durationMs)
    {
        var sensor = SensorAt(degrees);
        var start = FixtureEarCapture.ClockMs;
        do
        {
            pose.Update(sensor);
            await Task.Delay(10);
        } while (FixtureEarCapture.ClockMs - start < durationMs);
        return start;
    }

    private static Quaternion SensorAt(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -degrees * MathF.PI / 180);
}
