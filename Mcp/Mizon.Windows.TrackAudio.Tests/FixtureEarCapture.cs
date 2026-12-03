using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

internal readonly record struct EarPower(double StartMs, double DurationMs, double Left, double Right,
    int LeftRisingCrossings, int PeakLeft, int PeakRight, int PeakFrameLeft, int PeakFrameRight);

// WASAPI process loopback after the player's stereo rendering. The fixed target is this
// fixture's own process. Only per-packet signal measurements are retained.
internal static partial class FixtureEarCapture
{
    internal static double ClockMs => Stopwatch.GetElapsedTime(0).TotalMilliseconds;

    internal static Task<List<EarPower>> Start(TaskCompletionSource ready, CancellationToken stop) =>
        Task.Factory.StartNew(() =>
        {
            try { return Capture(ready, stop); }
            catch (Exception error) { ready.TrySetException(error); throw; }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static unsafe List<EarPower> Capture(TaskCompletionSource ready, CancellationToken stop)
    {
        var client = Activate();
        try
        {
            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Signal.Rate, BytesPerSecond = Signal.Rate * 4, BlockAlign = 4, Bits = 16 };
            const uint loopbackWithEventAndConversion = 0x00020000 | 0x00040000 | 0x80000000;
            client.Initialize(0, loopbackWithEventAndConversion, 0, 0, &format, 0);
            using var signal = new AutoResetEvent(false);
            client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            client.GetService(typeof(IFixturePacketReader).GUID, out var capturePointer);
            var reader = Wrap<IFixturePacketReader>(capturePointer);
            try
            {
                List<EarPower> result = [];
                client.Start();
                try
                {
                    ready.TrySetResult();
                    WaitHandle[] handles = [signal, stop.WaitHandle];
                    while (WaitHandle.WaitAny(handles, TimeSpan.FromSeconds(2)) == 0)
                    {
                        reader.GetNextPacketSize(out var next);
                        while (next != 0)
                        {
                            reader.GetBuffer(out var data, out var count, out var flags, out _, out var qpc100ns);
                            try
                            {
                                if ((flags & 4) != 0) throw new InvalidDataException("WASAPI could not timestamp the digital playback packet.");
                                double left = 0, right = 0;
                                var crossings = 0;
                                int peakLeft = 0, peakRight = 0, atLeft = 0, atRight = 0;
                                if ((flags & 2) == 0)
                                {
                                    var samples = new ReadOnlySpan<short>((void*)data, checked((int)count * 2));
                                    for (var i = 0; i < samples.Length; i += 2)
                                    {
                                        left += (double)samples[i] * samples[i];
                                        right += (double)samples[i + 1] * samples[i + 1];
                                        if (i >= 2 && samples[i - 2] <= 0 && samples[i] > 0) crossings++;
                                        int l = Math.Abs((int)samples[i]), r = Math.Abs((int)samples[i + 1]);
                                        if (l > peakLeft) { peakLeft = l; atLeft = i / 2; }
                                        if (r > peakRight) { peakRight = r; atRight = i / 2; }
                                    }
                                }
                                if (count != 0) result.Add(new(qpc100ns / 10_000d, count * 1000d / Signal.Rate, left / count, right / count,
                                    crossings, peakLeft, peakRight, atLeft, atRight));
                            }
                            finally { reader.ReleaseBuffer(count); }
                            reader.GetNextPacketSize(out next);
                        }
                    }
                    if (!stop.IsCancellationRequested) throw new TimeoutException("WASAPI stopped delivering playback packets.");
                    return result;
                }
                finally { client.Stop(); }
            }
            finally { ((ComObject)(object)reader).FinalRelease(); }
        }
        finally { ((ComObject)(object)client).FinalRelease(); }
    }

    private static unsafe IFixtureAudioClient Activate()
    {
        var completed = new FixtureCaptureActivation();
        int* selection = stackalloc int[3] { 1, Environment.ProcessId, 0 }; // Process loopback, include this PID.
        var variant = new BlobVariant { Type = 65, Size = 3 * sizeof(int), Data = (nint)selection };
        var callback = ComInterfaceMarshaller<IFixtureCaptureCompletion>.ConvertToUnmanaged(completed);
        try
        {
            var status = ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", typeof(IFixtureAudioClient).GUID, &variant, callback, out var request);
            Marshal.ThrowExceptionForHR(status);
            try
            {
                var timeout = new TimeoutException("Windows did not activate this fixture's audio capture.");
                using var expiry = new Timer(_ => completed.Result.TrySetException(timeout), null, 5000, Timeout.Infinite);
                return Wrap<IFixtureAudioClient>(completed.Result.Task.GetAwaiter().GetResult());
            }
            finally { Marshal.Release(request); }
        }
        finally { ComInterfaceMarshaller<IFixtureCaptureCompletion>.Free(callback); }
    }

    private static unsafe T Wrap<T>(nint owned) where T : class
    {
        try { return UniqueComInterfaceMarshaller<T>.ConvertToManaged((void*)owned)!; }
        finally { Marshal.Release(owned); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant { public ushort Type, Reserved1, Reserved2, Reserved3; public uint Size; public nint Data; }

    [LibraryImport("Mmdevapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int ActivateAudioInterfaceAsync(string path, in Guid iid, BlobVariant* activation,
        void* completion, out nint request);
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormat { public ushort Tag, Channels; public int Rate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }

[GeneratedComInterface, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
internal unsafe partial interface IFixtureAudioClient
{
    void Initialize(int mode, uint flags, long duration, long periodicity, WaveFormat* format, nint session);
    void GetBufferSize(out uint size);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint padding);
    void IsFormatSupported(int mode, nint format, out nint closest);
    void GetMixFormat(out nint format);
    void GetDevicePeriod(out long normal, out long minimum);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(nint signal);
    void GetService(in Guid iid, out nint service);
}

[GeneratedComInterface, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
internal partial interface IFixturePacketReader
{
    void GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong qpc);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint count);
}

[GeneratedComInterface, Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
internal partial interface IFixtureCaptureCompletion { void ActivateCompleted(IFixtureActivationRequest operation); }

[GeneratedComInterface, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
internal partial interface IFixtureActivationRequest { void GetActivateResult(out int result, out nint client); }

[GeneratedComInterface, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
internal partial interface IFixtureAgile { }

[GeneratedComClass]
internal sealed partial class FixtureCaptureActivation : IFixtureCaptureCompletion, IFixtureAgile
{
    internal TaskCompletionSource<nint> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ActivateCompleted(IFixtureActivationRequest operation)
    {
        try
        {
            operation.GetActivateResult(out var error, out var client);
            Marshal.ThrowExceptionForHR(error);
            if (!Result.TrySetResult(client)) Marshal.Release(client);
        }
        catch (Exception error) { Result.TrySetException(error); }
    }
}
