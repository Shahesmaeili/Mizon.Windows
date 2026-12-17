using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Mizon.API;
using Mizon.API.AudioFingerprinting;
using Mizon.Windows.Features.Music.Playback;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Media.Render;

namespace Mizon.Windows.Shell.Search;

internal sealed class MicrophoneFingerprintCapture : IDisposable
{
    private const int CaptureSamples = AudioFingerprintExtractor.SampleRate * 10;
    private readonly AudioGraph _graph;
    private readonly AudioDeviceInputNode _microphone;
    private readonly AudioFrameOutputNode _tap;
    private readonly Lock _graphLifetime = new();
    private bool _graphRunning;
    private readonly Channel<AudioBlock> _audio = Channel.CreateBounded<AudioBlock>(new BoundedChannelOptions(64)
    {
        SingleReader = true,
        SingleWriter = true,
        AllowSynchronousContinuations = false,
    });

    private MicrophoneFingerprintCapture(AudioGraph graph, AudioDeviceInputNode microphone, AudioFrameOutputNode tap)
    {
        _graph = graph;
        _microphone = microphone;
        _tap = tap;
    }

    private static async Task<MicrophoneFingerprintCapture> OpenAsync(CancellationToken token)
    {
        var settings = new AudioGraphSettings(AudioRenderCategory.Media)
        {
            QuantumSizeSelectionMode = QuantumSizeSelectionMode.SystemDefault,
        };
        var created = await AudioGraph.CreateAsync(settings).AsTask(token).ConfigureAwait(false);
        if (created.Status != AudioGraphCreationStatus.Success)
            throw new MicrophoneUnavailableException();

        var graph = created.Graph;
        AudioDeviceInputNode? microphone = null;
        AudioFrameOutputNode? tap = null;
        try
        {
            var input = await graph.CreateDeviceInputNodeAsync(MediaCategory.Media).AsTask(token).ConfigureAwait(false);
            if (input.Status != AudioDeviceNodeCreationStatus.Success)
                throw new MicrophoneUnavailableException();
            microphone = input.DeviceInputNode;
            var encoding = AudioEncodingProperties.CreatePcm(AudioFingerprintExtractor.SampleRate, 1, 32);
            encoding.Subtype = MediaEncodingSubtypes.Float;
            tap = graph.CreateFrameOutputNode(encoding);
            microphone.AddOutgoingConnection(tap);
            return new(graph, microphone, tap);
        }
        catch
        {
            tap?.Dispose();
            microphone?.Dispose();
            graph.Dispose();
            throw;
        }
    }

    private static async Task<MicrophoneFingerprintCapture?> OpenWhenReadyAsync(Task permitted, CancellationToken finish,
        CancellationToken token)
    {
        using var start = CancellationTokenSource.CreateLinkedTokenSource(finish, token);
        try
        {
            await permitted.WaitAsync(start.Token).ConfigureAwait(false);
            return await OpenAsync(start.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (finish.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return null;
        }
    }

    private delegate void ProcessAudio(ReadOnlySpan<float> samples);

    internal static async IAsyncEnumerable<AudioFingerprintBatch> ReadAsync(Task permissionToRecord,
        RecognitionLevelMeter level, CancellationToken finish, [EnumeratorCancellation] CancellationToken token)
    {
        var points = new List<AudioFingerprintPoint>(250);
        var extractor = new AudioFingerprintExtractor(points.Add);
        int sequence = 0;
        try
        {
            await foreach (var _ in ReadCoreAsync(permissionToRecord, level, finish, extractor.Append,
                () => points.Count != 0, token).ConfigureAwait(false))
                while (points.Count != 0)
                    yield return TakeBatch(points, sequence++);
        }
        finally { extractor.ClearAudio(); }
    }

    internal static async IAsyncEnumerable<MelodyPitchBatch> ReadMelodyAsync(Task permissionToRecord,
        RecognitionLevelMeter level, CancellationToken finish, [EnumeratorCancellation] CancellationToken token)
    {
        var pitches = new List<int>(40);
        var extractor = new MelodyPitchExtractor();
        await foreach (var sequence in ReadCoreAsync(permissionToRecord, level, finish,
            pcm => extractor.Add(pcm, pitches), () => pitches.Count != 0, token).ConfigureAwait(false))
        {
            yield return new(sequence, pitches.ToArray());
            pitches.Clear();
        }
    }

    private static async IAsyncEnumerable<int> ReadCoreAsync(Task permissionToRecord,
        RecognitionLevelMeter level, CancellationToken finish, ProcessAudio process, Func<bool> hasOutput,
        [EnumeratorCancellation] CancellationToken token)
    {
        // An unavailable or incompatible server never opens the microphone.
        using var capture = await OpenWhenReadyAsync(permissionToRecord, finish, token).ConfigureAwait(false);
        if (capture is null || finish.IsCancellationRequested)
            yield break;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var stopCapture = finish.UnsafeRegister(static state => ((MicrophoneFingerprintCapture)state!).StopAcceptingAudio(), capture);
        using var stopConnection = token.UnsafeRegister(static state => ((MicrophoneFingerprintCapture)state!).StopAcceptingAudio(), capture);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));

        var samples = 0;
        var lastSentAt = 0;
        var sequence = 0;
        capture._graph.QuantumStarted += capture.ReadQuantum;
        capture._graph.UnrecoverableErrorOccurred += capture.AudioGraphFailed;
        try
        {
            if (capture.TryStartGraph(level, finish, token))
            {
                while (samples < CaptureSamples && await capture._audio.Reader.WaitToReadAsync(deadline.Token).ConfigureAwait(false))
                {
                    if (!capture._audio.Reader.TryRead(out var block))
                        continue;

                    try
                    {
                        var count = Math.Min(block.Length, CaptureSamples - samples);
                        var pcm = block.Samples.AsSpan(0, count);
                        level.Observe(pcm);
                        process(pcm);
                        samples += count;
                    }
                    finally { Release(block); }

                    if (hasOutput() && samples - lastSentAt >= AudioFingerprintExtractor.SampleRate / 3)
                    {
                        lastSentAt = samples;
                        yield return sequence++;
                    }
                }
            }

            level.Stop();
            capture.StopAcceptingAudio();
            if (hasOutput())
                yield return sequence++;
        }
        finally
        {
            level.Stop();
        }
    }

    private bool TryStartGraph(RecognitionLevelMeter level, CancellationToken finish, CancellationToken connection)
    {
        lock (_graphLifetime)
        {
            if (finish.IsCancellationRequested || connection.IsCancellationRequested)
                return false;
            _graph.Start();
            _graphRunning = true;
            level.Start();
            return true;
        }
    }

    private void StopAcceptingAudio()
    {
        _audio.Writer.TryComplete();
        lock (_graphLifetime)
        {
            if (!_graphRunning)
                return;
            _graphRunning = false;
            try { _graph.Stop(); }
            catch (Exception error) when (error is COMException or InvalidOperationException)
            {
                // Disposing the nodes and graph also releases a device invalidated during capture.
            }
        }
    }

    private static AudioFingerprintBatch TakeBatch(List<AudioFingerprintPoint> points, int sequence)
    {
        var count = Math.Min(384, points.Count);
        var hashes = new ulong[count];
        var frames = new int[count];
        for (var index = 0; index < count; index++)
        {
            hashes[index] = points[index].Hash;
            frames[index] = points[index].Frame;
        }
        points.RemoveRange(0, count);
        return new(sequence, hashes, frames);
    }

    private void ReadQuantum(AudioGraph sender, object args)
    {
        try
        {
            using var frame = HeadTrackedAudioRenderer.FrameSamples.Capture(_tap);
            var samples = frame.ReadSamples();
            if (samples.IsEmpty)
                return;
            var buffer = ArrayPool<float>.Shared.Rent(samples.Length);
            samples.CopyTo(buffer);
            var block = new AudioBlock(buffer, samples.Length);
            if (!_audio.Writer.TryWrite(block))
            {
                Release(block);
                _audio.Writer.TryComplete(new MicrophoneUnavailableException());
            }
        }
        catch (Exception)
        {
            _audio.Writer.TryComplete(new MicrophoneUnavailableException());
        }
    }

    private void AudioGraphFailed(AudioGraph graph, AudioGraphUnrecoverableErrorOccurredEventArgs args) =>
        _audio.Writer.TryComplete(new MicrophoneUnavailableException());

    private static void Release(AudioBlock block)
    {
        block.Samples.AsSpan(0, block.Length).Clear();
        ArrayPool<float>.Shared.Return(block.Samples);
    }

    public void Dispose()
    {
        _graph.QuantumStarted -= ReadQuantum;
        _graph.UnrecoverableErrorOccurred -= AudioGraphFailed;
        try { StopAcceptingAudio(); }
        finally
        {
            try { _tap.Dispose(); }
            finally
            {
                try { _microphone.Dispose(); }
                finally
                {
                    try { _graph.Dispose(); }
                    finally
                    {
                        while (_audio.Reader.TryRead(out var block))
                            Release(block);
                    }
                }
            }
        }
    }

    private readonly record struct AudioBlock(float[] Samples, int Length);
}

internal sealed class MicrophoneUnavailableException : Exception;
