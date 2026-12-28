#if START_CLOUD_XAML
using Windows.System;
using AppLog = StartCloudDiagnostics;
#else
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Dispatching;
#endif
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using WinRT;

namespace Mizon.Windows.Features.Music.Suggestions;

// A local UI sound generator on the default sound-effects device. Music playback
// retains its existing device, mixer, transport and SMTC ownership.
internal sealed class MusicSuggestionAudio
{
    private static readonly Guid MemoryBufferByteAccess = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _stop;
    private readonly MusicSuggestionSynth _synth = new();
    private AudioGraph? _graph;
    private AudioFrameInputNode? _input;
    private bool _preparing, _prepareRequested, _playing, _rendering;
    private int _generation, _rate, _renderFault;

    internal MusicSuggestionAudio(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _stop = dispatcher.CreateTimer();
        _stop.IsRepeating = false;
        _stop.Tick += (_, _) => Cancel();
    }

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    internal void Prepare()
    {
        _prepareRequested = true;
        if (_graph is not null || _preparing) return;
        _preparing = true;
        _ = PrepareAsync(_generation);
    }

    internal void Play(MusicSuggestionSoundCue cue, float strength = 1)
    {
        _synth.Play(cue, Now, strength);
        _playing = true;
        _stop.Stop();
        if (cue != MusicSuggestionSoundCue.Grab)
        {
            _stop.Interval = TimeSpan.FromSeconds(cue switch
            {
                MusicSuggestionSoundCue.Tear => 0.84,
                MusicSuggestionSoundCue.Release => 0.50,
                MusicSuggestionSoundCue.Arrive => 0.49,
                _ => 0.23
            });
            _stop.Start();
        }
        Prepare();
        StartIfNeeded();
    }

    internal void SetPull(float stretch, float speed, float size) => _synth.SetPull(stretch, speed, size);

    internal void SetPan(float horizontalPull) => _synth.SetPan(horizontalPull);

    internal void Cancel()
    {
        _stop.Stop();
        _playing = false;
        _synth.Reset();
        if (!Volatile.Read(ref _rendering)) return;
        Volatile.Write(ref _rendering, false);
        try
        {
            _graph?.Stop();
            _input?.DiscardQueuedFrames();
        }
        catch (Exception error) when (IsAudioFailure(error))
        {
            ReleaseGraph();
        }
    }

    internal void Suspend()
    {
        ++_generation;
        _prepareRequested = false;
        Cancel();
        ReleaseGraph();
    }

    private async Task PrepareAsync(int generation)
    {
        AudioGraph? graph = null;
        try
        {
            var settings = new AudioGraphSettings(AudioRenderCategory.SoundEffects)
            {
                QuantumSizeSelectionMode = QuantumSizeSelectionMode.LowestLatency
            };
            var result = await AudioGraph.CreateAsync(settings);
            if (result.Status != AudioGraphCreationStatus.Success) return;
            graph = result.Graph;
            if (generation != _generation) return;

            var device = await graph.CreateDeviceOutputNodeAsync();
            if (device.Status != AudioDeviceNodeCreationStatus.Success) return;
            if (generation != _generation) return;

            var encoding = graph.EncodingProperties;
            encoding.ChannelCount = MusicSuggestionSynth.Channels;
            encoding.BitsPerSample = 32;
            encoding.Subtype = MediaEncodingSubtypes.Float;
            var input = graph.CreateFrameInputNode(encoding);
            input.AddOutgoingConnection(device.DeviceOutputNode);
            input.QuantumStarted += FillQuantum;
            input.AudioFrameCompleted += FrameCompleted;
            graph.UnrecoverableErrorOccurred += GraphFailed;

            _rate = (int)encoding.SampleRate;
            _renderFault = 0;
            _graph = graph;
            Volatile.Write(ref _input, input);
            graph = null;
            StartIfNeeded();
        }
        catch (Exception error) when (IsAudioFailure(error))
        {
            AppLog.Error("Music suggestion sound could not initialize.", error);
        }
        finally
        {
            CloseGraph(graph);
            _preparing = false;
            if (generation != _generation && _prepareRequested) Prepare();
        }
    }

    private void StartIfNeeded()
    {
        if (!_playing || _graph is not { } graph || Volatile.Read(ref _rendering)) return;
        try
        {
            Volatile.Write(ref _rendering, true);
            graph.Start();
        }
        catch (Exception error) when (IsAudioFailure(error))
        {
            Suspend();
            AppLog.Error("Music suggestion sound could not start.", error);
        }
    }

    private void FillQuantum(AudioFrameInputNode sender, FrameInputNodeQuantumStartedEventArgs args)
    {
        if (!Volatile.Read(ref _rendering) || !ReferenceEquals(sender, Volatile.Read(ref _input))) return;
        AudioFrame? frame = null;
        try
        {
            // RequiredSamples counts frames per channel. The PCM buffer interleaves both channels.
            var count = args.RequiredSamples * MusicSuggestionSynth.Channels;
            if (count <= 0) return;
            frame = new AudioFrame((uint)count * sizeof(float));
            FillFrame(frame, count);
            if (!Volatile.Read(ref _rendering) || !ReferenceEquals(sender, Volatile.Read(ref _input))) return;
            sender.AddFrame(frame);
            frame = null; // AudioFrameCompleted releases the submitted buffer.
        }
        catch (Exception error) when (IsAudioFailure(error))
        {
            if (Interlocked.Exchange(ref _renderFault, 1) == 0)
                _dispatcher.TryEnqueue(() =>
                {
                    if (!ReferenceEquals(sender, _input)) return;
                    Suspend();
                    AppLog.Error("Music suggestion sound could not render.", error);
                });
        }
        finally { frame?.Dispose(); }
    }

    private static void FrameCompleted(AudioFrameInputNode sender, AudioFrameCompletedEventArgs args)
    {
        try { args.Frame.Dispose(); }
        catch (ObjectDisposedException) { }
    }

    private unsafe void FillFrame(AudioFrame frame, int count)
    {
        using var buffer = frame.LockBuffer(AudioBufferAccessMode.Write);
        using var reference = buffer.CreateReference();
        var native = ((IWinRTObject)reference).NativeObject;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native.ThisPtr, in MemoryBufferByteAccess, out var access));
        try
        {
            // IMemoryBufferByteAccess adds GetBuffer directly after IUnknown.
            var getBuffer = (delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(nint**)access)[3];
            byte* data;
            uint capacity;
            Marshal.ThrowExceptionForHR(getBuffer(access, &data, &capacity));
            var byteCount = (uint)count * sizeof(float);
            if (byteCount > capacity) throw new InvalidOperationException("The sound buffer is too small.");
            _synth.Render(new Span<float>(data, count), _rate, Now);
            buffer.Length = byteCount;
        }
        finally { Marshal.Release(access); }
    }

    private void GraphFailed(AudioGraph sender, AudioGraphUnrecoverableErrorOccurredEventArgs args) =>
        _dispatcher.TryEnqueue(() => { if (ReferenceEquals(sender, _graph)) Suspend(); });

    private void ReleaseGraph()
    {
        var graph = _graph;
        var input = Interlocked.Exchange(ref _input, null);
        _graph = null;
        if (graph is null) return;
        try
        {
            graph.UnrecoverableErrorOccurred -= GraphFailed;
            if (input is not null)
            {
                input.QuantumStarted -= FillQuantum;
                input.AudioFrameCompleted -= FrameCompleted;
            }
        }
        catch (Exception error) when (IsAudioFailure(error)) { }
        finally { CloseGraph(graph); }
    }

    // Closing the graph also closes its device and frame nodes.
    private static void CloseGraph(AudioGraph? graph)
    {
        try { graph?.Dispose(); }
        catch (Exception error) when (IsAudioFailure(error))
        {
            AppLog.Error("Music suggestion audio graph could not close.", error);
        }
    }

    private static bool IsAudioFailure(Exception error) =>
        error is COMException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException;
}
