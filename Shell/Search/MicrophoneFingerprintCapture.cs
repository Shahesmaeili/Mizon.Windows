using System.Buffers;
using System.Runtime.CompilerServices;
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

    internal static async IAsyncEnumerable<AudioFingerprintBatch> ReadAsync(Task permissionToRecord,
        [EnumeratorCancellation] CancellationToken token)
    {
        // An unavailable or incompatible server never opens the microphone.
        await permissionToRecord.WaitAsync(token).ConfigureAwait(false);
        using var capture = await OpenAsync(token).ConfigureAwait(false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));

        var points = new List<AudioFingerprintPoint>(250);
        var extractor = new AudioFingerprintExtractor(points.Add);
        var samples = 0;
        var lastSentAt = 0;
        var sequence = 0;
        capture._graph.QuantumStarted += capture.ReadQuantum;
        capture._graph.UnrecoverableErrorOccurred += capture.AudioGraphFailed;
        try
        {
            capture._graph.Start();
            while (samples < CaptureSamples && await capture._audio.Reader.WaitToReadAsync(deadline.Token).ConfigureAwait(false))
            {
                if (!capture._audio.Reader.TryRead(out var block))
                    continue;

                try
                {
                    var count = Math.Min(block.Length, CaptureSamples - samples);
                    extractor.Append(block.Samples.AsSpan(0, count));
                    samples += count;
                }
                finally { Release(block); }

                if (points.Count >= 384 || (points.Count != 0 && samples - lastSentAt >= AudioFingerprintExtractor.SampleRate / 3))
                {
                    lastSentAt = samples;
                    yield return TakeBatch(points, sequence++);
                }
            }

            while (points.Count != 0)
                yield return TakeBatch(points, sequence++);
        }
        finally { extractor.ClearAudio(); }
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
        _audio.Writer.TryComplete();
        try { _graph.Stop(); }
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
