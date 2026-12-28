using Mizon.Windows;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Dispatching;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<string>))]

if (args.Contains("--airpods-protocol"))
{
    await AirPodsChecks.RunAsync();
    await AirPodsSessionChecks.RunAsync();
    return;
}

if (args.Contains("--render-clock"))
{
    await AirPodsPlaybackChecks.VerifyRenderClockAsync();
    return;
}

if (args.Contains("--airpods-live"))
{
    await AirPodsChecks.ReadLiveAsync();
    return;
}

if (args.Contains("--spatial-stereo-dsp"))
{
    StereoFidelityChecks.Run();
    return;
}

if (args.Contains("--transport-visuals"))
{
    await Mizon.Windows.Features.Music.Details.MusicPageViewModel.CheckTransportMotionAsync();
    return;
}

var watchAccessories = args.Contains("--watch-accessories");
if (args.Contains("--read-accessories") || watchAccessories)
{
    List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
    var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(watchAccessories ? 26 : 12));
    var started = Stopwatch.GetTimestamp();
    var standardTask = BluetoothBatteryReader.ReadAsync(devices.Select(device => device.Id).ToArray(), timeout.Token);
    var tested = 0;
    foreach (var group in devices.Select(device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
                 .Where(entry => entry.Endpoint.AccessoryDriver is not null).GroupBy(entry => entry.Endpoint.BluetoothContainer))
    {
        var (device, endpoint) = group.FirstOrDefault(entry => !entry.Endpoint.IsHandsFree);
        if (device is null || endpoint is not { AccessoryDriver: { } driver, BluetoothContainer: Guid container }) continue;
        if (watchAccessories)
        {
            if (!driver.UsesSamsungCaseCache) continue;
            tested++;
            var received = 0;
            var watchProgress = new Progress<PlaybackAccessorySnapshot>(snapshot =>
            {
                Interlocked.Increment(ref received);
                Console.WriteLine($"{Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms, " +
                    $"left={snapshot.Left.Placement}/{snapshot.Left.Charge}%/{snapshot.Left.Temperature}°C/{snapshot.Left.Voltage} V, " +
                    $"right={snapshot.Right.Placement}/{snapshot.Right.Charge}%/{snapshot.Right.Temperature}°C/{snapshot.Right.Voltage} V, " +
                    $"case={snapshot.CaseCharge}%, last-known={snapshot.CaseChargeIsLastKnown}");
            });
            try { await driver.WatchAsync(container, watchProgress, timeout.Token); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            if (Volatile.Read(ref received) == 0) throw new InvalidOperationException("The selected earbuds sent no notifications.");
            break;
        }
        tested++;
        var standard = driver.HasSeparateEarbudBatteries ? default : (await standardTask).GetValueOrDefault(device.Id);
        var partial = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new Progress<PlaybackAccessorySnapshot>(_ => partial.TrySetResult(Stopwatch.GetTimestamp()));
        var snapshot = await driver.ReadAsync(container, standard, timeout.Token, progress);
        Console.WriteLine(driver.HasSeparateEarbudBatteries
            ? $"Buds3: {snapshot}"
            : $"Xbox: device charge {snapshot?.DeviceCharge}%, ANC available {snapshot?.NoiseCancellation.HasValue == true}");
        if (snapshot is null) throw new InvalidOperationException("Identified accessory did not respond.");
        if (driver.HasSeparateEarbudBatteries)
        {
            var first = await partial.Task.WaitAsync(timeout.Token);
            Console.WriteLine($"Buds3 basic status: {Stopwatch.GetElapsedTime(started, first).TotalMilliseconds:F0} ms; " +
                $"diagnostics path: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.");
        }
    }
    await standardTask;
    if (tested == 0) throw new InvalidOperationException("No supported Bluetooth playback accessory is currently connected.");
    return;
}

var root = Directory.CreateTempSubdirectory("mizon-audio-continuity-");
try
{
    var main = Path.Combine(root.FullName, "main.wav");
    var vocal = Path.Combine(root.FullName, "vocal.wav");
    var backing = Path.Combine(root.FullName, "backing.wav");
    var spatialOutput = args.Contains("--spatial-output-pcm");
    var spatialRecenter = args.Contains("--spatial-recenter");
    var spatialSoak = spatialOutput && args.Contains("--soak");
    var liveHold = spatialOutput && args.Contains("--live-hold");
    var airPodsPlayback = Array.IndexOf(args, "--airpods-spatial-render");
    var virtualStereo = Array.IndexOf(args, "--airpods-virtual-stereo");
    SystemMediaTransportControlsInterop.UseDesktopInterop = virtualStereo >= 0 || args.Contains("--airpods-native-baseline");
    Signal.Write(main, true, true, repetitions: virtualStereo >= 0 ? 14 : spatialSoak || airPodsPlayback >= 0 ? 4 : liveHold ? 2 : 1, steadyProbe: virtualStereo >= 0 || spatialOutput || spatialRecenter || airPodsPlayback >= 0 || args.Contains("--airpods-native-baseline"), probeHz: virtualStereo >= 0 || args.Contains("--airpods-raw-graph-matrix") ? 600 : 0);
    Signal.Write(vocal, true, false);
    Signal.Write(backing, false, true);
    using var dispatcher = new DispatcherQueue();
    using var player = new AudioPlayerService(dispatcher, new Taskbar()) { Volume = 0 };
    if (args is ["--repeat-all"])
    {
        var playlistItemEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int singleTrackRestarts = 0;
        player.TrackEnded += (_, _) => playlistItemEnded.TrySetResult();
        player.TrackRestarted += (_, _) => singleTrackRestarts++;
        player.AudioPlayeRepeatMode = AudioPlayeRepeatMode.RepeatAll;
        await player.PlayAsync(main);
        player.SeekTo(player.TrackDuration - TimeSpan.FromMilliseconds(300));
        await playlistItemEnded.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(player.AudioPlayerState == AudioPlayerState.Idle && singleTrackRestarts == 0,
            "repeat all releases the finished recording to the playlist queue");
        Console.WriteLine("PASS repeat all advances through track completion");
        return;
    }

    if (args is ["--queue-media-buttons"])
    {
        var requests = new List<bool>();
        player.QueueStepRequested += (_, forward) => requests.Add(forward);
        Check(player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Previous) &&
            player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Next) &&
            requests.Count == 0, "disabled Windows media queue buttons do not move playback");

        player.SetQueueNavigation(previous: false, next: true);
        player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Previous);
        player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Next);
        Check(requests.SequenceEqual([true]), "first track enables only Windows media Next");

        player.SetQueueNavigation(previous: true, next: false);
        player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Next);
        player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Previous);
        Check(requests.SequenceEqual([true, false]), "last track enables only Windows media Previous");

        player.SetQueueNavigation(previous: false, next: false);
        player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Next);
        Check(requests.Count == 2 &&
            !player.TryHandleQueueMediaButton(Windows.Media.SystemMediaTransportControlsButton.Play),
            "clearing the queue disables stepping and leaves Play on the existing path");
        Console.WriteLine("PASS Windows media queue dispatch and directional boundaries");
        return;
    }

    if (args.Contains("--timestamp-playback"))
    {
        var start = TimeSpan.FromSeconds(5.2);
        await player.PlayAsync(main, start);
        VerifyPlayingAt(start, "Starting a stopped track at the comment time");

        var seek = TimeSpan.FromSeconds(2.45);
        player.SeekTo(seek);
        VerifyPlayingAt(seek, "Seeking the running graph to the comment time");

        await player.PauseAsync();
        Check(player.AudioPlayerState == AudioPlayerState.Paused, "Audio graph is paused");
        var resume = TimeSpan.FromSeconds(3.2);
        player.SeekTo(resume);
        await player.ResumeAsync();
        VerifyPlayingAt(resume, "Resuming a paused track from the comment time");
        await player.StopAsync();
        return;

        void VerifyPlayingAt(TimeSpan position, string label)
        {
            var difference = player.Position - position;
            Check(player.AudioPlayerState == AudioPlayerState.Playing &&
                difference.TotalMilliseconds is >= -50 and <= 400, label);
        }
    }
    if (virtualStereo >= 0)
    {
        if (virtualStereo + 1 >= args.Length) throw new ArgumentException("Missing the test pipe ID.");
        await AirPodsPlaybackChecks.VerifyVirtualStereoFirstAsync(player, main, args[virtualStereo + 1]);
        return;
    }
    if (args.Contains("--airpods-raw-graph-matrix"))
    {
        await AirPodsPlaybackChecks.RunRawMatrixAsync(main);
        return;
    }
    if (args.Contains("--airpods-native-baseline"))
    {
        await AirPodsPlaybackChecks.VerifyNativeStereoAsync(player, main);
        return;
    }
    if (airPodsPlayback >= 0)
    {
        if (airPodsPlayback + 1 >= args.Length) throw new ArgumentException("Missing the test pipe ID.");
        await AirPodsPlaybackChecks.Run(player, main, args[airPodsPlayback + 1]);
        return;
    }
    if (spatialRecenter)
    {
        await SpatialRecenteringChecks.Run(player, main, args.Contains("--buds-output"), args.Contains("--uneven-hold"));
        return;
    }
    if (args.Contains("--spatial-stall"))
    {
        await SpatialStallChecks.Run(player, main, args.Contains("--buds-output"));
        return;
    }
    if (args.Contains("--spatial-headroom"))
    {
        await SpatialEarChecks.CheckTurnFidelity(player, root.FullName, args.Contains("--buds-output"));
        return;
    }
    if (args.Contains("--spatial-fidelity"))
    {
        await SpatialEarChecks.CheckForwardFidelity(player, root.FullName, args.Contains("--buds-output"));
        return;
    }
    if (spatialOutput)
    {
        await SpatialEarChecks.Run(player, main, args.Contains("--buds-output"), args.Contains("--live-sensor") || liveHold, spatialSoak, liveHold);
        return;
    }
    if (args.Contains("--head-tracked-audio") || args.Contains("--buds-head-tracking"))
    {
        HeadTrackingPoseChecks.Run();
        VerifySpatialBuffer();
        var physical = args.Contains("--buds-head-tracking");
        Guid? container = null;
        IPlaybackAccessoryDriver? driver = null;
        if (physical)
        {
            List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
            var selected = outputs.Select(device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
                .First(item => item.Device.IsEnabled && !item.Endpoint.IsHandsFree && item.Endpoint.AccessoryDriver?.UsesSamsungCaseCache == true);
            container = selected.Endpoint.BluetoothContainer;
            driver = selected.Endpoint.AccessoryDriver;
            await player.ChangeOutputDeviceAsync(selected.Device, isBluetooth: true);
        }
        else
        {
            var defaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            await player.ChangeOutputDeviceAsync(await DeviceInformation.CreateFromIdAsync(defaultId));
        }
        await player.PlayAsync(main);
        var playback = (IAudioPlayerService)player;
        var outputId = TestCapture.Graph(player).PrimaryRenderDevice.Id;
        var pose = new HeadTrackingPose();
        try
        {
            Check(playback.CanRenderHeadTrackedAudio(outputId), "the endpoint graph supports 48 kHz head-tracked stereo");
            if (container is Guid bluetooth && driver is not null)
                Check(await playback.SetHeadTrackedPlaybackAsync(outputId, bluetooth, driver, true, default),
                    "the player owns the real Buds orientation session");
            else
            {
                pose.Update(Quaternion.Identity);
                Check(playback.SetHeadTracking(outputId, pose), "the decoded stereo program connected to the spatial output");
                await Turn(-MathF.PI / 2);
            }
            await Task.Delay(370);
            var renderer = TestCapture.SpatialRenderer(player) ?? throw new InvalidOperationException("The graph has no spatial renderer.");
            Check(playback.IsHeadTrackingEnabled && renderer.FrameCount >= 8,
                "the stereo output received and recycled spatial audio frames");
            if (!physical)
            {
                Check(TestCapture.RenderedPan(renderer) > 0.1f, "the stereo renderer received the rightward head turn");
                await Turn(MathF.PI / 2);
                await Task.Delay(80);
                Check(TestCapture.RenderedPan(renderer) < -0.3f,
                    "the stereo renderer received the change to a leftward head turn");
                pose.Pause();
                await Task.Delay(250);
                Check(Math.Abs(TestCapture.RenderedPan(renderer)) < .01f && TestCapture.StereoOutput(renderer).OutgoingGain == 1,
                    "an unavailable motion sensor glides to center without switching audio timelines");
                await Turn(-MathF.PI / 2);
                await Task.Delay(120);
                Check(TestCapture.RenderedPan(renderer) > .3f && TestCapture.StereoOutput(renderer).OutgoingGain == 1,
                    "motion resumes on the same playing stereo output");
            }
            var framesBefore = renderer.FrameCount;
            await Task.Delay(1800);
            Check(renderer.FrameCount > framesBefore + 50 && renderer.LostPairs == 0 && renderer.Starvations == 0,
                "steady playback submits paired PCM without overflowing or starving");
            Console.WriteLine($"Steady run: {renderer.FrameCount - framesBefore} PCM batches, {renderer.LostPairs} lost pairs, {renderer.Starvations} starvations.");
            await player.SwitchStemMixAsync(vocal, backing, 0, default);
            await Task.Delay(200);
            Check(ReferenceEquals(renderer, TestCapture.SpatialRenderer(player)) && renderer.HasAudioFrames && playback.IsHeadTrackingEnabled,
                "the device keeps the same renderer across a mix or track change");
            player.SeekTo(TimeSpan.FromSeconds(4));
            await Task.Delay(175);
            Check(renderer.HasAudioFrames && player.Position >= TimeSpan.FromSeconds(4),
                "spatial frames refill after seeking the normal playback transport");
            await player.StopAsync();
            await player.PlayAsync(main);
            await Task.Delay(190);
            Check(ReferenceEquals(renderer, TestCapture.SpatialRenderer(player)) && renderer.HasAudioFrames && playback.IsHeadTrackingEnabled,
                "playlist stop and next-track start keep the active output's spatial route");
            await player.ChangeOutputDeviceAsync(TestCapture.Graph(player).PrimaryRenderDevice, isBluetooth: physical);
            Check(ReferenceEquals(renderer, TestCapture.SpatialRenderer(player)) && playback.IsHeadTrackingEnabled,
                "reapplying the selected endpoint leaves spatial playback active");
            Check(playback.SetHeadTracking(outputId, null) && !playback.IsHeadTrackingEnabled &&
                TestCapture.DeviceOutput(player).Listener.Orientation == Quaternion.Identity &&
                player.AudioPlayerState == AudioPlayerState.Playing, "disabling spatial audio restores dry playback and resets the listener");
            Console.WriteLine(physical ? "Buds orientation packets and the native spatial route were verified." : "Native spatial route, head direction, stem handoff, seek and bypass passed.");
        }
        finally
        {
            playback.SetHeadTracking(outputId, null);
        }
        return;

        async Task Turn(float radians)
        {
            for (var index = 0; index < 12; index++)
            {
                await Task.Delay(8);
                pose.Update(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians));
            }
        }

        static void VerifySpatialBuffer()
        {
            var buffer = new SpatialStereoBuffer(4);
            Check(buffer.Append([1, -1, 2, -2]) == 0, "PCM burst starts with two pairs");
            buffer.Advance(1);
            Check(buffer.Append([3, -3, 4, -4, 5, -5]) == 0, "a partial read leaves chronological PCM across a wrapped burst");
            Span<float> stereo = stackalloc float[8];
            buffer.CopyTo(stereo);
            Check(stereo.SequenceEqual([2, -2, 3, -3, 4, -4, 5, -5]), "stereo pairs retain their source positions across the wrap");
            Check(buffer.Append([6, -6, 7, -7, 8, -8, 9, -9, 10, -10]) == 5,
                "oversized input reports every discarded source pair");
            buffer.CopyTo(stereo);
            Check(stereo.SequenceEqual([7, -7, 8, -8, 9, -9, 10, -10]),
                "bounded overflow retains the newest synchronized stereo pairs");
        }
    }
    if (args.Contains("--bluetooth-handoff"))
    {
        List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
        var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties);
        var outputs = devices.Select(device => (Device: device, Endpoint: AudioRenderEndpoint.Read(device)))
            .Where(item => item.Device.IsEnabled && item.Endpoint.BluetoothContainer.HasValue && !item.Endpoint.IsHandsFree)
            .DistinctBy(item => item.Endpoint.BluetoothContainer).Take(2).Select(item => item.Device).ToArray();
        Check(outputs.Length == 2, "Two connected Bluetooth playback devices are required.");
        await player.ChangeOutputDeviceAsync(outputs[0], isBluetooth: true);
        await player.PlayAsync(main, TimeSpan.FromSeconds(2));
        for (var index = 1; index <= 4; index++)
        {
            var next = outputs[index % outputs.Length];
            var position = player.Position;
            await player.ChangeOutputDeviceAsync(next, isBluetooth: true);
            await Task.Delay(150);
            Check(TestCapture.Graph(player).PrimaryRenderDevice.Id == next.Id, "switched directly to the requested Bluetooth endpoint");
            Check(player.AudioPlayerState == AudioPlayerState.Playing && player.Position > position &&
                player.Position - position < TimeSpan.FromSeconds(1), "playing position continued after a direct switch");
        }

        await player.PauseAsync();
        var paused = player.Position;
        await player.ChangeOutputDeviceAsync(outputs[1], isBluetooth: true);
        Check(player.AudioPlayerState == AudioPlayerState.Paused && Math.Abs((player.Position - paused).TotalMilliseconds) <= 21,
            "paused position survived a direct switch");
        var captureId = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default);
        if (!string.IsNullOrEmpty(captureId) && await DeviceInformation.CreateFromIdAsync(captureId) is { } capture)
        {
            var rejected = false;
            try { await player.ChangeOutputDeviceAsync(capture, isBluetooth: true); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && TestCapture.Graph(player).PrimaryRenderDevice.Id == outputs[1].Id &&
                player.AudioPlayerState == AudioPlayerState.Paused &&
                Math.Abs((player.Position - paused).TotalMilliseconds) <= 21,
                "rejected output restores the prior Bluetooth route and paused position");
        }
        await player.ResumeAsync();
        await Task.Delay(150);
        Check(player.Position > paused, "resume on the new Bluetooth endpoint");
        Console.WriteLine("Passed four direct Bluetooth switches during playback, plus paused handoff and resume.");
        return;
    }

    if (args is ["--voice-stems", var master, var vocals, var instrumental])
    {
        await player.PlayAsync(master, TimeSpan.FromSeconds(60));
        var beforeSwitch = player.Position;
        var switchStarted = Stopwatch.GetTimestamp();
        await player.SwitchStemMixAsync(vocals, instrumental, 0, default);
        Check(player.IsStemMixing && player.AudioPlayerState == AudioPlayerState.Playing, "fixture entered live stem playback");
        var expectedPosition = beforeSwitch + Stopwatch.GetElapsedTime(switchStarted);
        Check((player.Position - expectedPosition).Duration() < TimeSpan.FromSeconds(1),
            $"fixture kept the master timeline (expected {expectedPosition}, actual {player.Position})");
        var sources = TestCapture.Sources(player);
        Check(sources.Instrumental is not null &&
            (sources.Primary.Duration - sources.Instrumental.Duration).Duration() < TimeSpan.FromMilliseconds(20),
            "fixture stems share a duration");
        player.SeekTo(TimeSpan.FromSeconds(120));
        var capture = Path.Combine(root.FullName, "stem-mix.wav");
        using (File.Create(capture)) { }
        await TestCapture.RecordAsync(player, capture, TimeSpan.FromSeconds(2));
        Check(player.Position > TimeSpan.FromSeconds(121) && new FileInfo(capture).Length > 100_000,
            "fixture rendered PCM and advanced after seeking");
        await player.PauseAsync();
        await player.SwitchToMainAsync(master, default);
        Check(!player.IsStemMixing && player.AudioPlayerState == AudioPlayerState.Paused,
            "fixture restored the master while paused");
        Console.WriteLine("PASS real-file live vocal/instrumental switch, seek, PCM render and paused master restoration");
        return;
    }

    await VerifyPlaybackFades();
    await player.PlayAsync(main);
    await Verify("original", true, true, 2500);
    var handoff = player.Position;
    await player.SwitchStemMixAsync(vocal, backing, 0, default);
    Check(player.IsStemMixing && player.AudioPlayerState == AudioPlayerState.Playing, "running mix handoff");
    await Verify("mixed handoff", true, true);
    Check(player.Position > handoff, "timeline continued");
    player.SeekTo(TimeSpan.FromSeconds(4.321));
    await Verify("running seek", true, true);
    player.StemMixBalance = -1;
    await Verify("instrumental solo", false, true);
    player.StemMixBalance = 1;
    await Verify("vocal solo", true, false);
    // Rebuild only this player's graph against the already-selected endpoint.
    // The test never changes the default device, endpoint volume or system settings.
    await player.PauseAsync();
    var endpointId = Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default);
    var endpoint = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(endpointId);
    var pausedPosition = player.Position;
    await player.ChangeOutputDeviceAsync(endpoint);
    Check(player.IsStemMixing && player.AudioPlayerState == AudioPlayerState.Paused &&
        Math.Abs((player.Position - pausedPosition).TotalMilliseconds) <= 21, "paused output rebuild");
    await player.ResumeAsync();
    await Verify("vocal solo after output rebuild", true, false);
    await player.PauseAsync();
    player.SeekTo(TimeSpan.FromSeconds(7));
    await player.SwitchToMainAsync(main, default);
    Check(player.AudioPlayerState == AudioPlayerState.Paused && Math.Abs((player.Position - TimeSpan.FromSeconds(7)).TotalMilliseconds) <= 21, "paused seek and switch");
    await player.ResumeAsync();
    await Verify("resumed original", true, true);
    using (var cancellation = new CancellationTokenSource())
    {
        cancellation.Cancel();
        try { await player.SwitchStemMixAsync(vocal, backing, 1, cancellation.Token); throw new Exception("Cancelled switch accepted"); }
        catch (OperationCanceledException) { }
    }
    try { await player.SwitchStemMixAsync(vocal, Path.Combine(root.FullName, "missing.wav"), 1, default); throw new Exception("Missing stem accepted"); }
    catch (FileNotFoundException) { }
    Check(!player.IsStemMixing && player.AudioPlayerState == AudioPlayerState.Playing, "cancel/failure preserves original");
    await Verify("original after failed switch", true, true);
    await player.PlayStemMixAsync(vocal, backing, 0);
    player.AudioPlayeRepeatMode = AudioPlayeRepeatMode.RepeatOne;
    var restart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    player.TrackRestarted += (_, _) => restart.TrySetResult();
    player.SeekTo(TimeSpan.FromSeconds(Signal.Seconds - .3));
    await restart.Task.WaitAsync(TimeSpan.FromSeconds(4));
    await Verify("mixed repeat", true, true);
    player.AudioPlayeRepeatMode = AudioPlayeRepeatMode.Off;
    var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    player.TrackEnded += (_, _) => ended.TrySetResult();
    player.SeekTo(TimeSpan.FromSeconds(Signal.Seconds - .2));
    await ended.Task.WaitAsync(TimeSpan.FromSeconds(4));
    Check(player.AudioPlayerState == AudioPlayerState.Idle, "natural end");
    // Native compressed seeks can land on different sample indices when the two
    // stems have different bitrate distributions and no FLAC seek table.
    string? preparedDirectory = null;
    if (!args.Contains("--pcm-only"))
    {
        var sparse = Path.Combine(root.FullName, "sparse-vocal.wav");
        Signal.Write(sparse, true, false, silentPrefixSeconds: 8);
        var flacVocal = await EncodeFlac(sparse);
        var flacBacking = await EncodeFlac(backing);
        await player.PlayAsync(main, TimeSpan.FromSeconds(11));
        await player.SwitchStemMixAsync(flacVocal, flacBacking, 0, default);
        await Verify("variable bitrate FLAC handoff", true, true);
        player.SeekTo(TimeSpan.FromSeconds(15.123));
        await Verify("variable bitrate FLAC seek", true, true);
        var prepared = TestCapture.Sources(player).Files ?? throw new Exception("Missing prepared stems");
        preparedDirectory = Path.GetDirectoryName(prepared.VocalsPath);
        Check(preparedDirectory is not null && prepared.VocalsPath != flacVocal, "compressed stems are seekable");
        await player.PauseAsync();
        await player.SwitchToMainAsync(main, default);
        await player.SwitchStemMixAsync(flacVocal, flacBacking, 0, default);
        Check(ReferenceEquals(prepared, TestCapture.Sources(player).Files), "prepared files reused on return");
        if (args.Contains("--seek-stress"))
        {
            await player.ResumeAsync();
            for (var attempt = 0; attempt < 64; attempt++)
            {
                if (attempt % 16 == 7)
                {
                    await player.SwitchToMainAsync(main, default);
                    await player.SwitchStemMixAsync(flacVocal, flacBacking, 0, default);
                }
                else if (attempt % 16 == 15)
                {
                    await player.StopAsync();
                    await player.PlayStemMixAsync(flacVocal, flacBacking, 0);
                }
                var seek = TimeSpan.FromMilliseconds(8500 + attempt * 1291 % 9000);
                if (attempt % 5 == 3)
                {
                    await player.PauseAsync();
                    player.SeekTo(seek);
                    await player.ResumeAsync();
                }
                else player.SeekTo(seek);
                await Verify($"repeated seek {attempt + 1:D2}", true, true, 330);
            }
        }
    }
    await player.PlayAsync(main);
    player.Dispose();
    player.Dispose();
    try
    {
        await player.PlayAsync(main);
        throw new InvalidOperationException("Disposed playback accepted a new source");
    }
    catch (ObjectDisposedException) { }
    // Window shutdown can return before the device graph and its retired decoder
    // have finished closing. Observe completion without blocking its dispatcher.
    using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
    {
        while (player.AudioPlayerState != AudioPlayerState.Idle || Directory.Exists(preparedDirectory))
            await Task.Delay(20, deadline.Token);
    }
    Console.WriteLine("PASS playback disposal and decoded-file cleanup");

    async Task VerifyPlaybackFades()
    {
        var silent = Path.Combine(root.FullName, "silent.wav");
        Signal.Write(silent, false, false);
        player.Volume = .6;
        await player.PlayAsync(silent);
        var output = TestCapture.VolumeNode(player);
        Check(output.OutgoingGain < .15, "new playback starts near silence");
        await Task.Delay(150);
        Check(output.OutgoingGain is > 0 and < .6, "playback gain increases gradually");
        player.Volume = .35;
        Check(output.OutgoingGain is > 0 and < .35, "volume changes keep the active fade");
        await Task.Delay(350);
        Check(Math.Abs(output.OutgoingGain - .35) < .001, "fade-in reaches the current volume");

        var pause = player.PauseAsync();
        await Task.Delay(150);
        Check(player.AudioPlayerState == AudioPlayerState.Playing && output.OutgoingGain is > 0 and < .35,
            "pause fades while the recording is still rendering");
        await pause;
        var position = player.Position;
        Check(player.AudioPlayerState == AudioPlayerState.Paused && output.OutgoingGain == 0,
            "pause reaches silence before stopping");
        await Task.Delay(100);
        Check(player.Position == position, "paused position is stable after the fade");
        await player.ResumeAsync();
        await Task.Delay(100);
        Check(player.Position >= position && output.OutgoingGain is > 0 and < .35, "resume fades in from the paused position");
        await player.PauseAsync();
        Check(output.OutgoingGain == 0 && player.AudioPlayerState == AudioPlayerState.Paused,
            "pause interrupts fade-in and finishes muted");
        await player.ResumeAsync();
        await Task.Delay(450);
        player.AudioPlayeRepeatMode = AudioPlayeRepeatMode.RepeatOne;
        player.SeekTo(TimeSpan.FromSeconds(Signal.Seconds - .15));
        await player.PauseAsync();
        Check(player.AudioPlayerState == AudioPlayerState.Paused && player.Position == TimeSpan.Zero,
            "pause at the repeat boundary stays paused and rewinds for resume");
        player.AudioPlayeRepeatMode = AudioPlayeRepeatMode.Off;
        await player.ResumeAsync();
        await player.StopAsync();
        player.Volume = 0;
        Console.WriteLine("PASS play, pause, resume and interrupted output fades");
    }

    async Task Verify(string label, bool expectLeft, bool expectRight, int milliseconds = 600)
    {
        var path = Path.Combine(root.FullName, label + ".wav");
        File.WriteAllBytes(path, []);
        await TestCapture.RecordAsync(player, path, TimeSpan.FromMilliseconds(milliseconds));
        var (left, right) = Signal.Read(path);
        var minimum = (milliseconds - 150) * Signal.Rate / 1000;
        Check(left.Length >= minimum, $"{label} PCM length {left.Length} >= {minimum}");
        var where = Signal.Rate / 10;
        var last = left.Length - where;
        var active = expectLeft ? left : right;
        var firstOffset = Signal.Match(active, where);
        var largestDrift = 0;
        var largestSkew = 0;
        for (var sample = where; sample + 512 < last; sample += Signal.Rate / 4)
        {
            var offset = Signal.Match(active, sample);
            largestDrift = Math.Max(largestDrift, Math.Abs(offset - firstOffset - (sample - where)));
            if (expectLeft && expectRight)
                largestSkew = Math.Max(largestSkew, Math.Abs(offset - Signal.Match(right, sample)));
        }
        var silent = 0;
        var longestSilence = 0;
        var mutedPeak = 0;
        var maxChannelDifference = 0;
        for (var sample = where; sample < last; sample++)
        {
            silent = Math.Abs((int)active[sample]) < 8 ? silent + 1 : 0;
            longestSilence = Math.Max(longestSilence, silent);
            if (expectLeft && expectRight)
                maxChannelDifference = Math.Max(maxChannelDifference, Math.Abs(left[sample] - right[sample]));
            else
                mutedPeak = Math.Max(mutedPeak, Math.Abs((int)(expectLeft ? right[sample] : left[sample])));
        }
        Console.WriteLine($"{label}: {left.Length} frames, max source jump {largestDrift}, max stereo skew {largestSkew}, longest near-silence {longestSilence}, muted peak {mutedPeak}, max channel difference {maxChannelDifference}, first source sample {firstOffset}");
        Check(largestDrift <= 1 && largestSkew <= 1 && longestSilence < Signal.Rate / 100 && mutedPeak < 8 && maxChannelDifference <= 1, label);
    }

    static async Task<string> EncodeFlac(string wav)
    {
        var flac = Path.ChangeExtension(wav, ".flac");
        var options = new System.Diagnostics.ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-nostdin", "-loglevel", "error", "-i", wav, "-c:a", "flac", flac })
            options.ArgumentList.Add(argument);
        using var encoder = System.Diagnostics.Process.Start(options) ?? throw new InvalidOperationException("FFmpeg failed to start");
        await encoder.WaitForExitAsync();
        if (encoder.ExitCode != 0) throw new InvalidOperationException($"FFmpeg exited {encoder.ExitCode}");
        return flac;
    }

    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
    }
}
finally
{
    SystemMediaTransportControlsInterop.DisposePlayer();
    root.Delete(recursive: true);
}
