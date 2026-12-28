using System.Buffers.Binary;
using System.Threading.Channels;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Integrations.Audio.AirPods;

internal static class AirPodsSessionChecks
{
    internal static async Task RunAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var transport = new PacketFixture();
        transport.Input.Writer.TryWrite([4, 0, 4, 0, 1, 0, 0]);
        await using var session = await AirPodsAapSession.ConnectAsync(transport, limit.Token);
        for (int i = 0; i < 7; i++) await transport.Output.Reader.ReadAsync(limit.Token);
        var container = Guid.NewGuid();
        var driver = AirPodsDriver.ForModel(AirPodsModel.AirPodsPro2UsbC);
        using var binding = AirPodsDriver.Bind(container, AirPodsModel.AirPodsPro2UsbC, session);
        Check(await driver.ReadAsync(Guid.NewGuid(), default, limit.Token) is null,
            "a different Windows device cannot read the active AirPods session");

        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Changed += StatusChanged;
        void StatusChanged(PlaybackAccessorySnapshot snapshot)
        {
            if (snapshot.Left.Charge == 87) arrived.TrySetResult();
        }
        try
        {
            transport.Input.Writer.TryWrite([4, 0, 4, 0, 4, 0, 1, 4, 1, 87, 2, 1]);
            await arrived.Task.WaitAsync(limit.Token);
            var exact = await driver.ReadAsync(container, default, limit.Token);
            Check(exact is { Left.Charge: 87, Right.Charge: null, AirPodsMotionAvailable: true } &&
                driver.CanTrackHeadMotion(exact, null, "AirPods"), "the selected playback driver reports exact AAP battery and motion capabilities");
        }
        finally { session.Changed -= StatusChanged; }

        Check(!await driver.SetListeningModeAsync(Guid.NewGuid(), HeadsetListeningMode.NoiseCancellation, limit.Token),
            "a different Windows device cannot issue an ANC command");
        var enable = driver.SetListeningModeAsync(container, HeadsetListeningMode.NoiseCancellation, limit.Token).AsTask();
        var request = await transport.Output.Reader.ReadAsync(limit.Token);
        Check(request.AsSpan().SequenceEqual(AirPodsAapProtocol.SetMode(HeadsetListeningMode.NoiseCancellation)),
            "serialize the specific ANC request");
        transport.Input.Writer.TryWrite(AirPodsAapProtocol.SetMode(HeadsetListeningMode.Transparency));
        Check(!enable.IsCompleted, "a different reported mode cannot confirm the write");
        transport.Input.Writer.TryWrite(AirPodsAapProtocol.SetMode(HeadsetListeningMode.NoiseCancellation));
        Check(await enable && session.Snapshot?.NoiseCancellation == true, "confirm ANC using the headset reply");

        Check(driver.GetListeningModes(container).Contains(HeadsetListeningMode.NoiseCancellation) &&
            driver.GetListeningModes(Guid.NewGuid()).Count == 0,
            "a second pair of the same model never advertises the first pair's controls");

        var pose = new HeadTrackingPose();
        using var watchStop = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var watch = driver.WatchAsync(container, new Progress<PlaybackAccessorySnapshot>(), watchStop.Token, pose);
        var start = await transport.Output.Reader.ReadAsync(limit.Token);
        Check(start is [4, 0, 4, 0, 0x17, ..], "start accessory motion once");
        transport.Input.Writer.TryWrite(MotionPacket());
        await pose.FirstSample.Task.WaitAsync(limit.Token);
        Check(pose.TryGetOrientation(out _), "validated AirPods motion reaches the renderer pose");
        await watchStop.CancelAsync();
        try { await watch; }
        catch (OperationCanceledException) when (watchStop.IsCancellationRequested) { }
        var stop = await transport.Output.Reader.ReadAsync(limit.Token);
        Check(stop is [4, 0, 4, 0, 0x17, ..] && !start.AsSpan().SequenceEqual(stop), "stop the same stream");

        var disable = driver.SetListeningModeAsync(container, HeadsetListeningMode.Off, limit.Token).AsTask();
        await transport.Output.Reader.ReadAsync(limit.Token);
        transport.Input.Writer.TryComplete();
        Check(!await disable && session.Snapshot is null &&
            await driver.ReadAsync(container, default, limit.Token) is null && driver.GetListeningModes(container).Count == 0,
            "disconnect clears the app's accessory state and rejects an unconfirmed mutation");
        Console.WriteLine("AirPods session handshake, battery, confirmed ANC, physical-pose pipeline and disconnect checks passed.");
    }

    private static byte[] MotionPacket()
    {
        var packet = new byte[76];
        new byte[] { 4, 0, 4, 0, 0x17, 0, 0, 0, 0x10, 0, 64, 0, 0x3a, 62, 8, 16, 26, 58 }.CopyTo(packet, 0);
        var sample = packet.AsSpan(18);
        sample[0] = 1;
        sample[9] = 3;
        BinaryPrimitives.WriteInt16LittleEndian(sample[20..], 12000);
        BinaryPrimitives.WriteInt16LittleEndian(sample[24..], -6000);
        return packet;
    }

    private sealed class PacketFixture : IAirPodsAapPackets
    {
        internal Channel<byte[]> Input { get; } = Channel.CreateUnbounded<byte[]>();
        internal Channel<byte[]> Output { get; } = Channel.CreateUnbounded<byte[]>();

        public async ValueTask<int> ReceiveAsync(Memory<byte> packet, CancellationToken token)
        {
            if (!await Input.Reader.WaitToReadAsync(token)) return 0;
            var bytes = await Input.Reader.ReadAsync(token);
            bytes.AsMemory().CopyTo(packet);
            return bytes.Length;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken token) =>
            Output.Writer.WriteAsync(packet.ToArray(), token);

        public ValueTask DisposeAsync()
        {
            Input.Writer.TryComplete();
            Output.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private static void Check(bool success, string behavior)
    {
        if (!success) throw new InvalidDataException(behavior);
    }
}
