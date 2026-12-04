using System.Buffers.Binary;
using System.IO.Pipes;
using System.Numerics;
using Mizon.Windows.Services;
using Mizon.Windows.Services.AirPods;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

internal static class AirPodsPlaybackChecks
{
    internal static async Task VerifyNativeStereoAsync(AudioPlayerService player, string track)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var selected = await FindOutputAsync(limit.Token);
        await player.ChangeOutputDeviceAsync(selected, isBluetooth: true);
        await player.PlayAsync(track);
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = FixtureEarCapture.Start(ready, stop.Token);
        double start, end;
        try
        {
            await ready.Task.WaitAsync(limit.Token);
            start = FixtureEarCapture.ClockMs;
            player.Volume = .055;
            await Task.Delay(TimeSpan.FromSeconds(2), limit.Token);
            end = FixtureEarCapture.ClockMs;
        }
        finally
        {
            player.Volume = 0;
            stop.Cancel();
        }

        SpatialEarChecks.CheckContinuity(await capture, start + 450, end - 45);
        Console.WriteLine("The Mizon player rendered stereo to AirPods on the original Windows Bluetooth driver.");
    }

    internal static async Task Run(AudioPlayerService player, string track, string pipeName)
    {
        if (!Guid.TryParseExact(pipeName, "N", out _)) throw new ArgumentException("Expected a test-specific pipe name.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        using var pipe = new NamedPipeServerStream($"Mizon.AirPods.Fixture.{pipeName}", PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(limit.Token);
        DeviceInformation? selected = null;

        var pose = new HeadTrackingPose();
        var report = ReadMotionAsync(pipe, pose, limit.Token);
        var playback = (IAudioPlayerService)player;
        Task<List<EarPower>>? recording = null;
        try
        {
            await pose.FirstSample.Task.WaitAsync(limit.Token);
            // The virtual Bluetooth radio can publish the stereo endpoint before
            // A2DP finishes opening it. Inspect the profile after real motion starts.
            await Task.Delay(TimeSpan.FromSeconds(2), limit.Token);
            selected = await FindOutputAsync(limit.Token);
            try
            {
                await player.ChangeOutputDeviceAsync(selected, isBluetooth: true);
                await player.PlayAsync(track);
            }
            catch (Exception error) when (error.HResult is unchecked((int)0x88890004) or unchecked((int)0x88890026))
            {
                await Task.Delay(TimeSpan.FromSeconds(3), limit.Token);
                var preferred = (await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector()).AsTask(limit.Token))
                    .First(device => device.IsEnabled && device.Id != selected.Id && !device.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase));
                await player.ChangeOutputDeviceAsync(preferred);
                selected = await FindOutputAsync(limit.Token);
                await player.ChangeOutputDeviceAsync(selected, isBluetooth: true);
                await player.PlayAsync(track);
            }
            if (!playback.SetHeadTracking(selected.Id, pose))
                throw new InvalidOperationException("The selected AirPods stereo endpoint refused spatial rendering.");
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var capture = new CancellationTokenSource();
            recording = FixtureEarCapture.Start(ready, capture.Token);
            var fresh = 0;
            var maxPan = 0f;
            double start, end;
            try
            {
                await ready.Task.WaitAsync(limit.Token);
                player.Volume = .055;
                start = FixtureEarCapture.ClockMs;
                Console.WriteLine("AirPods stereo is playing through the Mizon spatial renderer.");
                for (int i = 0; i < 80; i++)
                {
                    limit.Token.ThrowIfCancellationRequested();
                    if (report.IsCompleted) throw new IOException("AirPods motion stream stopped.");
                    if (pose.TryGetOrientation(out _)) fresh++;
                    if (TestCapture.SpatialRenderer(player) is { } renderer)
                        maxPan = Math.Max(maxPan, Math.Abs(TestCapture.RenderedPan(renderer)));
                    await Task.Delay(150, limit.Token);
                }
                end = FixtureEarCapture.ClockMs;
            }
            finally
            {
                player.Volume = 0;
                capture.Cancel();
            }
            var frames = await recording;
            SpatialEarChecks.CheckContinuity(frames, start + 450, end - 45);
            Console.WriteLine($"Mizon renderer: active AirPods pose {fresh}/80 polls, max channel cue {maxPan:F3}.");
            if (fresh < 78 || maxPan < .05f)
                throw new InvalidOperationException("The renderer did not follow enough physical head movement.");
        }
        finally
        {
            if (selected is not null) playback.SetHeadTracking(selected.Id, null);
            limit.Cancel();
            try { await report; }
            catch (OperationCanceledException) when (limit.IsCancellationRequested) { }
            catch (EndOfStreamException) when (limit.IsCancellationRequested) { }
            if (recording is not null) await recording;
        }
    }

    private static async Task<DeviceInformation> FindOutputAsync(CancellationToken token)
    {
        List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
        for (;;)
        {
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties).AsTask(token);
            var selected = outputs.Where(static device => device.IsEnabled)
                .Select(static device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
                .Where(static output => !output.Endpoint.IsHandsFree && output.Endpoint.AccessoryDriver is AirPodsDriver)
                .Select(static output => output.Device).ToArray();
            if (selected is [var airPods]) return airPods;
            if (selected.Length > 1) throw new InvalidOperationException("The test requires exactly one enabled AirPods stereo endpoint.");
            await Task.Delay(350, token);
        }
    }

    private static async Task ReadMotionAsync(Stream input, HeadTrackingPose pose, CancellationToken token)
    {
        var decoder = new AirPodsHeadMotion();
        var length = new byte[2];
        var packet = new byte[1024];
        while (true)
        {
            await input.ReadExactlyAsync(length, token);
            int bytes = BinaryPrimitives.ReadUInt16LittleEndian(length);
            if (bytes is 0 or > 1024) throw new InvalidDataException("Invalid fixture frame size.");
            await input.ReadExactlyAsync(packet.AsMemory(0, bytes), token);
            if (decoder.TryRead(packet.AsSpan(0, bytes), out Quaternion orientation))
                pose.Update(orientation);
        }
    }
}
