using System.Threading.Channels;

namespace Mizon.Windows.Features.Messenger.Media;

internal delegate void RenderVideo(ReadOnlySpan<byte> pixels, int width, int height);

/// <summary>
/// Owned by a single accepted call. No camera or decoder is created for audio
/// calls. Device callbacks never wait for the UI, network or a free queue slot.
/// </summary>
internal sealed partial class CallMediaSession(
    bool video,
    Func<byte[], CancellationToken, Task> send,
    RenderVideo render,
    Action failed) : IAsyncDisposable
{
    private static readonly SemaphoreSlim CameraGate = new(1, 1);
    private static long _cameraReleased;
    private readonly CancellationTokenSource _stop = new();
    private readonly CallReceiver _receiver = new(video);
    private readonly Channel<(int Generation, byte[] Packet)> _audioOut = Queue<(int, byte[])>(4);
    private readonly Channel<VideoFrame> _videoOut = Queue<VideoFrame>(3);
    private readonly Channel<VideoFrame> _videoIn = Queue<VideoFrame>(3);
    private readonly List<Task> _workers = [];
    private Task? _shutdown;
    private int _generation;
    private int _lastCapture;
    private int _failure;
    private uint _voiceSequence;
    private uint _pictureSequence;

    private static Channel<T> Queue<T>(int capacity) =>
        Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

    internal bool IsMuted => (Volatile.Read(ref _generation) & 1) != 0;

    // UI-owned. Changing the generation invalidates audio still queued locally,
    // even if the user unmutes before a delayed send can resume.
    internal void SetMuted(bool muted)
    {
        if (IsMuted != muted) Interlocked.Increment(ref _generation);
    }

    internal void Start()
    {
        StartRelay();
        StartDevice(RunSound);
        if (!video) return;
        StartDevice(RunCamera);
        StartDevice(RunDecoder);
    }

    internal void StartRelay()
    {
        ObjectDisposedException.ThrowIf(_shutdown is not null, this);
        if (_workers.Count != 0) throw new InvalidOperationException();
        _workers.Add(Task.Run(() => TransmitAsync(CallPackets.Audio)));
        if (video) _workers.Add(Task.Run(() => TransmitAsync(CallPackets.Video)));
    }

    private void StartDevice(Func<int> worker)
    {
        _workers.Add(Task.Factory.StartNew(() =>
        {
            try
            {
                if (!_stop.IsCancellationRequested && worker() != 0) Fail();
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception) { Fail(); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
    }

    internal void Receive(byte[] packet)
    {
        if (!_stop.IsCancellationRequested && _receiver.Accept(packet) is { } frame)
            _videoIn.Writer.TryWrite(frame);
    }

    internal void CaptureAudio(ReadOnlySpan<float> samples)
    {
        int generation = Volatile.Read(ref _generation);
        bool changed = generation != _lastCapture;
        _lastCapture = generation;
        if (changed || (generation & 1) != 0 || _stop.IsCancellationRequested) return;
        _audioOut.Writer.TryWrite((generation, CallPackets.EncodeAudio(++_voiceSequence, samples)));
    }

    internal void CaptureVideo(ReadOnlySpan<byte> frame)
    {
        uint sequence = ++_pictureSequence;
        if (video && !_stop.IsCancellationRequested && frame.Length is > 0 and <= CallPackets.MaxVideo)
            _videoOut.Writer.TryWrite(new VideoFrame(sequence, frame.ToArray()));
    }

    private async Task TransmitAsync(byte kind)
    {
        var token = _stop.Token;
        try
        {
            if (kind == CallPackets.Audio)
            {
                await foreach (var item in _audioOut.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Generation == Volatile.Read(ref _generation))
                        await send(item.Packet, token).ConfigureAwait(false);
                }
                return;
            }

            await foreach (var frame in _videoOut.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                for (int i = 0; i * CallPackets.Payload < frame.Data.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    await send(CallPackets.VideoFragment(frame.Sequence, frame.Data, i), token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Fail(); }
    }

    private int RunCamera()
    {
        var token = _stop.Token;
        CameraGate.Wait(token);
        try
        {
            // Some USB cameras need time after the previous Shutdown before they
            // can reopen. Keep the prototype's retry policy for transient errors.
            long gap = Environment.TickCount64 - _cameraReleased;
            if (_cameraReleased != 0 && gap < 2000) token.WaitHandle.WaitOne((int)(2000 - gap));
            return RetryCamera(OpenCamera, token, () => token.WaitHandle.WaitOne(2500));
        }
        finally
        {
            _cameraReleased = Environment.TickCount64;
            CameraGate.Release();
        }
    }

    internal static int RetryCamera(Func<int, int> open, CancellationToken token, Action wait)
    {
        for (int attempt = 0; !token.IsCancellationRequested; attempt++)
        {
            int hr = open(attempt);
            if (attempt == 3 || token.IsCancellationRequested ||
                (uint)hr is not (0x8007001F or 0xC00D36B4 or 0x80004005 or 0xC00D3704 or 0x800700AA))
                return hr;
            wait();
        }
        return 0;
    }

    private void Fail()
    {
        if (_stop.IsCancellationRequested || Interlocked.Exchange(ref _failure, 1) != 0) return;
        _stop.Cancel();
        failed();
    }

    public ValueTask DisposeAsync() => new(_shutdown ??= StopAsync());

    private async Task StopAsync()
    {
        _stop.Cancel();
        _audioOut.Writer.TryComplete();
        _videoOut.Writer.TryComplete();
        _videoIn.Writer.TryComplete();
        try { await Task.WhenAll(_workers).ConfigureAwait(false); }
        finally { _stop.Dispose(); }
    }
}
