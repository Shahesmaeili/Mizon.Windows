using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Mizon.Windows.Features.Authentication.Gamepad;

namespace Mizon.Windows.Features.Messenger.Media;

// These methods exist only in this test binary. The bridge's pattern export is
// also compiled only here. The suite never starts Sound or Camera.
internal sealed partial class CallMediaSession
{
    private readonly List<byte[]> _patterns = [];

    [LibraryImport(Bridge, EntryPoint = "Pattern")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int Pattern(nint context, delegate* unmanaged<nint, byte*, int, int, int, void> emit);

    [UnmanagedCallersOnly]
    private static unsafe void Collect(nint context, byte* data, int count, int width, int height)
        => Owner(context)._patterns.Add(new ReadOnlySpan<byte>(data, count).ToArray());

    internal unsafe List<byte[]> Patterns()
    {
        var hr = WithContext(context => Pattern(context, &Collect));
        if (hr != 0) throw new InvalidOperationException($"Pattern 0x{hr:X8}");
        return _patterns;
    }

    internal Task<int> TestDecodeAsync() => Task.Run(RunDecoder);
    internal void FinishDecode() => _videoIn.Writer.Complete();
    internal bool FrameTaken => _videoIn.Reader.Count == 0;
}

internal static class Program
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static int _checks;

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
        _checks++;
    }

    public static async Task Main()
    {
        CheckController();
        CheckAudio();
        CheckFragments();
        CheckRetries();
        await CheckMuteAsync();
        await CheckFailureAsync();
        await CheckVideoAsync();
        Console.WriteLine($"Messenger media passed {_checks} checks.");
    }

    private static void CheckController()
    {
        var input = new AuthGamepadInputReducer();
        var accept = new AuthGamepadReading(AuthGamepadButtons.A);
        Check(!input.TryRead(accept, 0, out _), "held A on activation");
        input.TryRead(default, 10, out _);
        Check(input.TryRead(accept, 20, out var a) &&
            CallNavigation.Resolve(a, true, false, false) == CallCommand.ToggleMute, "A on microphone");
        Check(!input.TryRead(accept, 800, out _), "held A toggled twice");
        Check(CallNavigation.Resolve(a, true, false, null) == CallCommand.FocusMute, "A without focus");
        Check(CallNavigation.Resolve(a, true, true, true) == CallCommand.HangUp, "A on end");
        Check(!input.TryRead(new(LeftX: .25), 900, out _), "dead zone");
        Check(input.TryRead(new(LeftX: .75), 910, out var right) &&
            CallNavigation.Resolve(right, true, false, null) == CallCommand.FocusHangUp &&
            CallNavigation.Resolve(right, true, true, null) == CallCommand.FocusMute, "mirrored focus");
        Check(input.TryRead(new(AuthGamepadButtons.X), 950, out var x) &&
            CallNavigation.Resolve(x, true, true, true) == CallCommand.ToggleMute, "X");
        Check(input.TryRead(new(AuthGamepadButtons.B), 960, out var back) &&
            CallNavigation.Resolve(back, false, false, true) == CallCommand.None &&
            CallNavigation.Resolve(back, true, true, false) == CallCommand.HangUp, "B and inactive surface");
        input.Reset();
        Check(!input.TryRead(new(AuthGamepadButtons.B), 990, out _), "B on reconnect");
    }

    private static void CheckAudio()
    {
        Check(CallPackets.MuLaw(0) == 255 && CallPackets.MuLaw(-32768) == 0 &&
            CallPackets.MuLaw(32767) == 128 && CallPackets.Pcm(255) == 0, "companding limits");
        float[] samples = new float[CallPackets.StereoSamples];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)(.6 * Math.Sin(2 * Math.PI * (i / 2) * 400 / 48000));
        var encoded = CallPackets.EncodeAudio(1, samples);
        Check(encoded is [1, 1, 0, 0, 0, 1, 0, 1, ..] && encoded.Length == 488, "audio header");
        var rx = new CallReceiver(false);
        var output = new float[samples.Length];
        rx.Accept(encoded);
        rx.Accept(encoded);
        rx.Accept(encoded[..^1]);
        rx.Play(output);
        Check(Array.TrueForAll(output, sample => sample == 0), "rejected duplicates and jitter priming");
        rx.Accept(CallPackets.EncodeAudio(2, samples));
        rx.Play(output);
        double error = 0;
        for (int i = 0; i < samples.Length; i++) error += Math.Abs(samples[i] - output[i]);
        Check(error / samples.Length < .02, "tone fidelity");
        rx.Play(output);
        rx.Play(output);
        Check(Array.TrueForAll(output, sample => sample == 0), "underrun silence");
        Array.Fill(samples, float.NaN);
        Check(CallPackets.EncodeAudio(3, samples)[8] == 255, "nonfinite capture");
    }

    private static void CheckFragments()
    {
        var source = new byte[CallPackets.MaxVideo];
        new Random(123).NextBytes(source);
        var rx = new CallReceiver(true);
        var voiceOnly = new CallReceiver(false);
        for (int i = 31; i >= 0; i--)
        {
            var packet = CallPackets.VideoFragment(1, source, i);
            Check(packet.Length == 18000 && packet[6] == i && packet[7] == 32, "fragment header");
            Check(voiceOnly.Accept(packet) is null, "voice-only video rejection");
            var result = rx.Accept(packet);
            Check(i != 0 ? result is null : result?.Data.AsSpan().SequenceEqual(source) == true, "reassembly");
            Check(rx.Accept(packet) is null, "duplicate fragment");
        }
        var invalid = CallPackets.VideoFragment(2, [1], 0);
        invalid[7] = 33;
        Check(rx.Accept(invalid) is null, "fragment count");
        invalid[7] = 2;
        Check(rx.Accept(invalid) is null, "short nonfinal fragment");
        Check(rx.Accept(CallPackets.VideoFragment(2, [0, 0, 1, 5], 0)) is { } key &&
            CallPackets.IsKeyFrame(key.Data), "valid IDR after malformed packets");
    }

    private static void CheckRetries()
    {
        const int transient = unchecked((int)0x8007001F);
        const int denied = unchecked((int)0x80070005);
        int opens = 0;
        int hr = CallMediaSession.RetryCamera(_ => ++opens == 3 ? 0 : transient, default, () => { });
        Check(hr == 0 && opens == 3, "transient retry");
        using var stop = new CancellationTokenSource();
        opens = 0;
        CallMediaSession.RetryCamera(_ => { opens++; return transient; }, stop.Token, stop.Cancel);
        Check(opens == 1, "retry cancellation");
        opens = 0;
        hr = CallMediaSession.RetryCamera(_ => { opens++; return denied; }, default, () => { });
        Check(opens == 1 && hr == denied, "no retry on denied camera");
    }

    private static async Task CheckMuteAsync()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var packets = new ConcurrentQueue<byte[]>();
        int failures = 0;
        var session = new CallMediaSession(false, async (packet, token) =>
        {
            packets.Enqueue(packet);
            if (pending.TrySetResult()) await release.Task.WaitAsync(token);
            else
            {
                fresh.TrySetResult();
                await Task.Delay(-1, token);
            }
        }, (_, _, _) => { }, () => Interlocked.Increment(ref failures));
        session.StartRelay();
        var samples = new float[CallPackets.StereoSamples];
        session.CaptureAudio(samples);
        await pending.Task.WaitAsync(Timeout);
        for (int i = 0; i < 12; i++) session.CaptureAudio(samples);
        session.SetMuted(true);
        session.CaptureAudio(samples);
        session.SetMuted(false);
        session.CaptureAudio(samples);
        Array.Fill(samples, .5f);
        session.CaptureAudio(samples);
        release.SetResult();
        await fresh.Task.WaitAsync(Timeout);
        await session.DisposeAsync().AsTask().WaitAsync(Timeout);
        await session.DisposeAsync();
        session.CaptureAudio(samples);
        Check(failures == 0 && packets.ToArray() is [_, var last] && last[8] == CallPackets.MuLaw(16384),
            "mute discards stale samples and disposal cancels a pending send");
    }

    private static async Task CheckFailureAsync()
    {
        var failure = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int failures = 0;
        var session = new CallMediaSession(true, (_, _) => throw new InvalidOperationException(),
            (_, _, _) => { }, () => { Interlocked.Increment(ref failures); failure.TrySetResult(); });
        session.StartRelay();
        session.CaptureAudio(new float[CallPackets.StereoSamples]);
        session.CaptureVideo([0, 0, 1, 5]);
        await failure.Task.WaitAsync(Timeout);
        await session.DisposeAsync();
        Check(failures == 1, "one failure notification across workers");
    }

    private static async Task CheckVideoAsync()
    {
        int pictures = 0, failures = 0;
        await using var session = new CallMediaSession(true, (_, _) => Task.CompletedTask,
            (pixels, w, h) =>
            {
                if (w == 1280 && h == 720 && pixels.Length == w * h * 4 && pixels[3] == 255) pictures++;
            }, () => failures++);
        var frames = session.Patterns();
        Check(frames.Count == 60 && frames.FindAll(f => CallPackets.IsKeyFrame(f)).Count >= 2, "H.264 keyframes");
        var decode = session.TestDecodeAsync();
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            for (int part = (frame.Length - 1) / CallPackets.Payload; part >= 0; part--)
                session.Receive(CallPackets.VideoFragment((uint)(i + 1), frame, part));
            Check(SpinWait.SpinUntil(() => session.FrameTaken, Timeout), "decoder read");
        }
        session.FinishDecode();
        int hr = await decode.WaitAsync(Timeout);
        Check(hr == 0 && pictures == frames.Count && failures == 0, $"native roundtrip {pictures}, hr=0x{hr:X8}");
        Console.WriteLine($"H.264 1280×720 synthetic roundtrip {pictures}/{frames.Count} frames.");
    }
}
