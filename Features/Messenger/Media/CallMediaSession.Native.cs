using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Mizon.Windows.Features.Messenger.Media;

internal sealed partial class CallMediaSession
{
    private const string Bridge = "Mizon.MediaBridge.dll";
    private uint _lastDecoded;

    [LibraryImport(Bridge, EntryPoint = "Sound")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int Sound(nint context, delegate* unmanaged<nint, int> running,
        delegate* unmanaged<nint, float*, float*, void> exchange);

    [LibraryImport(Bridge, EntryPoint = "Camera")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int Camera(nint context, delegate* unmanaged<nint, int> running,
        delegate* unmanaged<nint, byte*, int, int, int, void> sink, int attempt);

    [LibraryImport(Bridge, EntryPoint = "Decode")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int Decode(nint context, delegate* unmanaged<nint, byte*, int, int> read,
        delegate* unmanaged<nint, byte*, int, int, int, void> sink);

    private unsafe int RunSound() => WithContext(context => Sound(context, &Running, &Exchange));
    private unsafe int OpenCamera(int attempt) =>
        WithContext(context => Camera(context, &Running, &Encoded, attempt));
    private unsafe int RunDecoder() => WithContext(context => Decode(context, &Read, &Decoded));

    private int WithContext(Func<nint, int> run)
    {
        var handle = GCHandle.Alloc(this);
        try { return run(GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
    }

    private static CallMediaSession Owner(nint context) =>
        (CallMediaSession)GCHandle.FromIntPtr(context).Target!;

    [UnmanagedCallersOnly]
    private static int Running(nint context) => Owner(context)._stop.IsCancellationRequested ? 0 : 1;

    [UnmanagedCallersOnly]
    private static unsafe void Exchange(nint context, float* input, float* output)
    {
        var session = Owner(context);
        try
        {
            if (input != null) session.CaptureAudio(new ReadOnlySpan<float>(input, CallPackets.StereoSamples));
            if (output != null) session._receiver.Play(new Span<float>(output, CallPackets.StereoSamples));
        }
        catch (Exception) { session.Fail(); }
    }

    [UnmanagedCallersOnly]
    private static unsafe void Encoded(nint context, byte* data, int count, int unusedWidth, int unusedHeight)
    {
        var session = Owner(context);
        try { session.CaptureVideo(new ReadOnlySpan<byte>(data, count)); }
        catch (Exception) { session.Fail(); }
    }

    [UnmanagedCallersOnly]
    private static unsafe int Read(nint context, byte* buffer, int capacity)
    {
        var session = Owner(context);
        try
        {
            var reader = session._videoIn.Reader;
            var token = session._stop.Token;
            while (!token.IsCancellationRequested)
            {
                // Only the dedicated decoder worker blocks here. Skip dependent
                // pictures after a dropped frame until the next independent IDR.
                if (!reader.TryRead(out var frame))
                    frame = reader.ReadAsync(token).AsTask().GetAwaiter().GetResult();
                if ((session._lastDecoded == 0 || session._lastDecoded + 1 != frame.Sequence) &&
                    !CallPackets.IsKeyFrame(frame.Data)) continue;
                if (frame.Data.Length > capacity) continue;
                session._lastDecoded = frame.Sequence;
                frame.Data.CopyTo(new Span<byte>(buffer, capacity));
                return frame.Data.Length;
            }
        }
        catch (OperationCanceledException) when (session._stop.IsCancellationRequested) { }
        catch (ChannelClosedException) { }
        catch (Exception) { session.Fail(); }
        return 0;
    }

    [UnmanagedCallersOnly]
    private static unsafe void Decoded(nint context, byte* data, int count, int width, int height)
    {
        var session = Owner(context);
        try
        {
            if (!session._stop.IsCancellationRequested &&
                width is > 0 and <= 1280 && height is > 0 and <= 736 && count == width * height * 4)
                session.Present(new ReadOnlySpan<byte>(data, count), width, height);
        }
        catch (Exception) { session.Fail(); }
    }

    private void Present(ReadOnlySpan<byte> pixels, int width, int height) => render(pixels, width, height);
}
