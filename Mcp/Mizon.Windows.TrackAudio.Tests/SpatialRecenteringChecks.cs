using Mizon.Windows.Features.Music.Playback;
using System.Numerics;

internal static class SpatialRecenteringChecks
{
    internal static async Task Run(AudioPlayerService player, string track, bool useBuds, bool unevenHold)
    {
        var device = await SpatialEarChecks.SelectOutput(useBuds);
        await player.ChangeOutputDeviceAsync(device, useBuds);
        player.Volume = 0;
        await player.PlayAsync(track);
        var pose = new HeadTrackingPose(calibrateHeadingBias: true);
        var playback = (IAudioPlayerService)player;
        // Start at an arbitrary physical heading, then turn right relative to it.
        pose.Update(SensorAt(35));
        if (!playback.SetHeadTracking(device.Id, pose))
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
            turned = await Hold(pose, 95, 12500, unevenHold);
            returned = await Hold(pose, 35, 800);
            ended = FixtureEarCapture.ClockMs;
            await Task.Delay(150);
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
            try { packets = await capture; }
            finally { playback.SetHeadTracking(device.Id, null); }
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

        for (var from = turned + 8800; from + 100 < returned; from += 100)
        {
            if (Math.Abs(Balance(packets, from, from + 100) - baseline) > .5)
                throw new InvalidDataException("The stereo balance left the new center while the same pose was still held.");
        }
        SpatialEarChecks.CheckContinuity(packets, started + 450, ended - 30);
    }

    internal static double Balance(List<EarPower> packets, double start, double end)
    {
        var window = packets.Where(p => p.StartMs >= start && p.StartMs + p.DurationMs <= end).ToArray();
        if (window.Sum(p => p.DurationMs) < (end - start) * .65)
            throw new InvalidDataException("Too few captured stereo frames within the scheduled orientation window.");
        var left = window.Sum(p => p.Left * p.DurationMs);
        var right = window.Sum(p => p.Right * p.DurationMs);
        if (left <= 0 || right <= 0) throw new InvalidDataException("One or both rendered ears were silent.");
        return 10 * Math.Log10(left / right);
    }

    private static async Task<double> Hold(HeadTrackingPose pose, float degrees, int durationMs, bool uneven = false)
    {
        var sensor = SensorAt(degrees);
        var start = FixtureEarCapture.ClockMs;
        var nextBurst = 1600d;
        do
        {
            var elapsed = FixtureEarCapture.ClockMs - start;
            if (uneven)
            {
                // Keep facing right while breathing and shifting the earbud
                // orientation. All three axes carry motion throughout the hold.
                const float rad = MathF.PI / 180;
                var heading = degrees + .55f * (float)Math.Sin(elapsed * .006);
                var tilt = Quaternion.CreateFromYawPitchRoll(
                    3.2f * rad * (float)Math.Sin(elapsed * .0033),
                    2.8f * rad * (float)Math.Sin(elapsed * .0045), 0);
                sensor = SensorAt(heading) * tilt;
            }
            pose.Update(sensor);
            if (uneven && elapsed >= nextBurst)
            {
                nextBurst += 1600;
                await Task.Delay(320);
            }
            else await Task.Delay(10);
        } while (FixtureEarCapture.ClockMs - start < durationMs);
        return start;
    }

    private static Quaternion SensorAt(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -degrees * MathF.PI / 180);
}
