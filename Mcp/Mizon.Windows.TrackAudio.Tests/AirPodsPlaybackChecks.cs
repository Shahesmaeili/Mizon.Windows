using System.Buffers.Binary;
using System.IO.Pipes;
using System.Numerics;
using System.Runtime.InteropServices;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Integrations.Audio.AirPods;
using Windows.Devices.Enumeration;
using Windows.Media;
using Windows.Media.Devices;
using Windows.Media.Audio;
using Windows.Media.Render;
using Windows.Storage;

internal static partial class AirPodsPlaybackChecks
{
    internal static async Task VerifyRenderClockAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Media)
            { DesiredRenderDeviceAudioProcessing = AudioProcessing.Raw });
        if (result.Status != AudioGraphCreationStatus.Success)
            throw new InvalidOperationException($"Raw graph creation failed: {result.Status}.", result.ExtendedError);
        using var graph = result.Graph;
        var rendered = await graph.CreateDeviceOutputNodeAsync();
        if (rendered.Status != AudioDeviceNodeCreationStatus.Success)
            throw new InvalidOperationException($"Raw output creation failed: {rendered.Status}.", rendered.ExtendedError);
        using var output = rendered.DeviceOutputNode;
        using var bus = graph.CreateSubmixNode();
        bus.AddOutgoingConnection(output);

        graph.Start();
        var stalled = AudioPlayerService.IsRenderClockRunningAsync(graph, limit.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(450), limit.Token);
        graph.Stop();
        if (await stalled) throw new InvalidOperationException("A stalled decoder clock was marked ready.");

        graph.Start();
        if (!await AudioPlayerService.IsRenderClockRunningAsync(graph, limit.Token))
            throw new InvalidOperationException("The live silent render clock was not recognized.");
        graph.Stop();

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        try { await AudioPlayerService.IsRenderClockRunningAsync(graph, cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Console.WriteLine("PASS silent render-clock readiness, mid-start stall, and cancellation on a real Raw graph.");
            return;
        }
        throw new InvalidOperationException("Render-clock readiness ignored cancellation.");
    }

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

    internal static async Task VerifyVirtualStereoFirstAsync(AudioPlayerService player, string track, string pipeName)
    {
        if (!Guid.TryParseExact(pipeName, "N", out _))
            throw new ArgumentException("Expected a test-specific pipe name.");

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(205));
        await using var pipe = new NamedPipeServerStream($"Mizon.AirPods.StereoFixture.{pipeName}", PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(limit.Token);
        var signal = new byte[1];
        await pipe.ReadExactlyAsync(signal, limit.Token);
        if (signal[0] != 0x55) throw new InvalidDataException("Expected a virtual-radio attach notification.");

        using var inspect = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        inspect.CancelAfter(TimeSpan.FromSeconds(130));
        var selected = await FindVirtualOutputAsync(inspect.Token);
        var endpointVolume = AudioEndpointVolumeReader.TryGetState(selected.Id);
        Console.WriteLine($"Virtual endpoint: master {endpointVolume?.Percentage}%, mute {endpointVolume?.IsMuted}.");
        if (endpointVolume is { IsSilent: true })
            throw new InvalidOperationException("The selected temporary stereo endpoint is muted or at zero master volume.");

        if (AudioRenderEndpoint.Read(selected) is not { BluetoothContainer: { } container, AirPods: { } model, AccessoryDriver: { } driver })
            throw new InvalidOperationException("The virtual stereo endpoint has no supported AirPods identity.");

        await player.ChangeOutputDeviceAsync(selected, isBluetooth: true);
        await player.PlayAsync(track);
        if (TestCapture.Graph(player).RenderDeviceAudioProcessing != AudioProcessing.Raw)
            throw new InvalidOperationException("The product player did not select Raw for the verified virtual radio.");
        try { await VerifyBaselineBeforeMotionAsync(player, limit.Token); }
        catch (InvalidDataException)
        {
            player.Dispose();
            while (TestCapture.Graph(player) is not null) await Task.Delay(30, limit.Token);
            await MeasureRawGraphAsync(selected, track, limit.Token);
            throw;
        }
        signal[0] = 1;
        await pipe.WriteAsync(signal, limit.Token);

        await using var accessory = await AirPodsAapSession.ConnectAsync(new FixturePackets(pipe), limit.Token);
        using var binding = AirPodsDriver.Bind(container, model, accessory);
        var initial = await WaitForAccessoryAsync(driver, container, limit.Token);
        Console.WriteLine($"Exact driver battery: left {initial.Left.Charge}%, right {initial.Right.Charge}%, case {initial.CaseCharge}%.");
        var desired = initial.ListeningMode == HeadsetListeningMode.NoiseCancellation
            ? HeadsetListeningMode.Transparency : HeadsetListeningMode.NoiseCancellation;
        try
        {
            if (!await driver.SetListeningModeAsync(container, desired, limit.Token))
                throw new InvalidOperationException("The physical AirPods did not acknowledge the playback driver's mode change.");
            Console.WriteLine("The selected playback driver confirmed the AirPods listening-mode change.");
            await CheckPhysicalMotionWhilePlayingAsync(player, selected, driver, container, limit.Token);
        }
        finally
        {
            if (initial.ListeningMode is { } original && !accessory.Completion.IsCompleted)
                await driver.SetListeningModeAsync(container, original, CancellationToken.None);
        }
    }

    private static async Task<PlaybackAccessorySnapshot> WaitForAccessoryAsync(IPlaybackAccessoryDriver driver, Guid container,
        CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        while (true)
        {
            var snapshot = await driver.ReadAsync(container, default, limit.Token);
            if (snapshot is { Left.Charge: not null, Right.Charge: not null, ListeningMode: not null })
                return snapshot.Value;
            await Task.Delay(150, limit.Token);
        }
    }

    private static async Task CheckPhysicalMotionWhilePlayingAsync(AudioPlayerService player, DeviceInformation output,
        IPlaybackAccessoryDriver driver, Guid container, CancellationToken token)
    {
        var playback = (IAudioPlayerService)player;
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = FixtureEarCapture.Start(ready, stop.Token);
        double start = 0, end = 0;
        var samples = 0;
        var maxPan = 0f;
        try
        {
            await ready.Task.WaitAsync(token);
            if (!await playback.SetHeadTrackedPlaybackAsync(output.Id, container, driver, true, token))
                throw new InvalidOperationException("The selected AirPods stereo endpoint refused live spatial rendering.");
            Console.WriteLine("The shared AirPods playback driver and physical motion are active together.");
            start = FixtureEarCapture.ClockMs;
            for (int i = 0; i < 80; i++)
            {
                if (TestCapture.ActivePose(player)?.TryGetOrientation(out _) == true) samples++;
                if (TestCapture.SpatialRenderer(player) is { } renderer)
                    maxPan = Math.Max(maxPan, Math.Abs(TestCapture.RenderedPan(renderer)));
                await Task.Delay(150, token);
            }
            end = FixtureEarCapture.ClockMs;
        }
        finally
        {
            player.Volume = 0;
            playback.SetHeadTracking(output.Id, null);
            stop.Cancel();
        }

        SpatialEarChecks.CheckContinuity(await recording, start + 450, end - 45);
        Console.WriteLine($"Real-sensor playback kept {samples}/80 fresh samples and a maximum spatial cue of {maxPan:F3}.");
        if (samples < 78 || maxPan < .05f)
            throw new InvalidOperationException("The stereo stream did not follow enough physical head movement.");
    }

    private sealed class FixturePackets(Stream pipe) : IAirPodsAapPackets
    {
        private readonly byte[] _length = new byte[2];

        public async ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token)
        {
            await pipe.ReadExactlyAsync(_length, token);
            int length = BinaryPrimitives.ReadUInt16LittleEndian(_length);
            if (length <= 0 || length > packet.Length) throw new InvalidDataException("Invalid fixture packet size.");
            await pipe.ReadExactlyAsync(packet[..length], token);
            return length;
        }

        public async ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            byte[] frame = new byte[packet.Length + 2];
            BinaryPrimitives.WriteUInt16LittleEndian(frame, checked((ushort)packet.Length));
            packet.CopyTo(frame.AsMemory(2));
            await pipe.WriteAsync(frame, token);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task VerifyBaselineBeforeMotionAsync(AudioPlayerService player, CancellationToken token)
    {
        using var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = FixtureEarCapture.Start(ready, stop.Token);
        double start = 0, end = 0;
        try
        {
            await ready.Task.WaitAsync(token);
            player.Volume = .12;
            await Task.Delay(TimeSpan.FromSeconds(1), token);
            start = FixtureEarCapture.ClockMs;
            var position = player.Position;
            await Task.Delay(TimeSpan.FromSeconds(4), token);
            end = FixtureEarCapture.ClockMs;
            Console.WriteLine($"Player clock advanced {(player.Position - position).TotalMilliseconds:F0} ms, " +
                $"completed quanta {TestCapture.Graph(player).CompletedQuantumCount}, endpoint gain {TestCapture.DeviceOutput(player).OutgoingGain:F3}, " +
                $"graph rate {TestCapture.Graph(player).EncodingProperties.SampleRate}.");
            if (Math.Abs(TestCapture.VolumeNode(player).OutgoingGain - player.Volume) > .001 ||
                TestCapture.DeviceOutput(player).OutgoingGain != 1)
                throw new InvalidDataException("Raw stereo did not apply volume on the playback bus.");
        }
        finally { stop.Cancel(); }

        var frames = await recording;
        var measured = frames.Where(p => p.StartMs < end && p.StartMs + p.DurationMs > start).ToArray();
        Console.WriteLine($"Windows process loopback: {measured.Length} packets, {measured.Count(p => p.Left + p.Right > 9)} above the signal floor.");
        SpatialEarChecks.CheckContinuity(frames, start + 350, end - 45);
        Console.WriteLine("The virtual stereo endpoint rendered measured PCM before opening AAP.");
    }

    private static async Task<DeviceInformation> FindVirtualOutputAsync(CancellationToken token)
    {
        List<string> properties = ["System.Devices.ContainerId", "System.Devices.DeviceInstanceId"];
        int iteration = 0;
        while (true)
        {
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), properties).AsTask(token);
            int named = 0, enabled = 0, virtualProfiles = 0, recognized = 0;
            DeviceInformation? selected = null;
            foreach (var device in outputs)
            {
                if (device.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)) named++;
                else if (AudioRenderEndpoint.Read(device).AirPods is null) continue;
                if (device.IsEnabled) enabled++;
                var endpoint = AudioRenderEndpoint.Read(device);
                var isVirtual = IsVirtualRadioEndpoint(device);
                if (isVirtual) virtualProfiles++;
                if (endpoint.AirPods.HasValue) recognized++;
                if (!device.IsEnabled || !isVirtual || endpoint.IsHandsFree || endpoint.AirPods is null) continue;
                if (selected is not null)
                    throw new InvalidOperationException("Two identified virtual AirPods stereo endpoints are active.");
                selected = device;
            }
            if (iteration++ % 5 == 0 || selected is not null)
                Console.WriteLine($"AirPods endpoints: reports {named}, enabled {enabled}, USB/IP {virtualProfiles}, identified {recognized}.");
            if (selected is not null) return selected;
            await Task.Delay(500, token);
        }
    }

    private static unsafe bool IsVirtualRadioEndpoint(DeviceInformation output)
    {
        if (!output.Properties.TryGetValue("System.Devices.DeviceInstanceId", out var value) || value is not string instance ||
            LocateDevNode(out uint node, instance, 0) != 0) return false;

        Span<char> id = stackalloc char[200];
        for (int depth = 0; depth < 10; depth++)
        {
            fixed (char* buffer = id)
            {
                if (GetDeviceId(node, buffer, (uint)id.Length, 0) != 0) return false;
            }
            if (id.StartsWith("ROOT\\DEVGEN\\MIZONAAPUSBIPTEST1204", StringComparison.OrdinalIgnoreCase)) return true;
            if (GetParent(out node, node, 0) != 0) return false;
        }
        return false;
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint LocateDevNode(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint GetParent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static unsafe partial uint GetDeviceId(uint node, char* buffer, uint size, uint flags);

    internal static async Task MeasureRawGraphAsync(DeviceInformation endpoint, string track, CancellationToken token)
    {
        foreach (var (useBus, stopBeforeStart, initiallySilent) in
                 new (bool, bool, bool)[] { (false, false, false), (true, false, false), (false, true, false), (true, true, true) })
        {
            var settings = new AudioGraphSettings(AudioRenderCategory.Media)
            {
                PrimaryRenderDevice = endpoint,
                DesiredRenderDeviceAudioProcessing = AudioProcessing.Raw
            };
            var opened = await AudioGraph.CreateAsync(settings);
            if (opened.Status != AudioGraphCreationStatus.Success)
                throw new InvalidOperationException($"Raw test graph failed: {opened.Status}.");
            using var graph = opened.Graph;
            var rendered = await graph.CreateDeviceOutputNodeAsync();
            if (rendered.Status != AudioDeviceNodeCreationStatus.Success)
                throw new InvalidOperationException($"Raw test output failed: {rendered.Status}.");
            using var output = rendered.DeviceOutputNode;
            var decoded = await graph.CreateFileInputNodeAsync(await StorageFile.GetFileFromPathAsync(track));
            if (decoded.Status != AudioFileNodeCreationStatus.Success)
                throw new InvalidOperationException($"Raw test source failed: {decoded.Status}.");
            using var input = decoded.FileInputNode;
            using var bus = useBus ? graph.CreateSubmixNode() : null;
            if (stopBeforeStart) input.Stop();
            if (bus is not null)
            {
                input.AddOutgoingConnection(bus);
                bus.AddOutgoingConnection(output);
            }
            else input.AddOutgoingConnection(output);
            input.OutgoingGain = .055;
            if (initiallySilent) output.OutgoingGain = 0;
            input.Start();
            graph.Start();
            if (initiallySilent)
            {
                await Task.Delay(350, token);
                output.OutgoingGain = 1;
            }
            await Task.Delay(1000, token);
            Console.WriteLine($"Raw source with bus={useBus}, prepared stopped={stopBeforeStart}, endpoint initially muted={initiallySilent}: " +
                $"clock {input.Position.TotalMilliseconds:F0} ms, rate {graph.EncodingProperties.SampleRate}, quanta {graph.CompletedQuantumCount}.");
            graph.Stop();
        }
    }

    internal static async Task RunRawMatrixAsync(string track)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        await MeasureRawGraphAsync(await FindOutputAsync(limit.Token), track, limit.Token);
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
