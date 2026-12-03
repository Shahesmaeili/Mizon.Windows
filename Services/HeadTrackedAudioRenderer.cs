using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Threading;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using global::WinRT;

namespace Mizon.Windows.Services;

// Bridges the decoded stereo program into two native Windows HRTF emitters.
// The frame tap and both emitters share the playback graph and sample clock.
internal sealed class HeadTrackedAudioRenderer : IDisposable
{
    private static readonly Guid MemoryByteAccess = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
    private static readonly Vector3 LeftSpeaker = new(-0.5f, 0, 0.866f);
    private static readonly Vector3 RightSpeaker = new(0.5f, 0, 0.866f);
    private readonly AudioGraph _graph;
    private readonly AudioDeviceOutputNode _output;
    private readonly AudioGraphConnection _dry;
    private readonly AudioFrameOutputNode _tap;
    private readonly AudioFrameInputNode _left;
    private readonly AudioFrameInputNode _right;
    private readonly FramePool _leftFrames;
    private readonly FramePool _rightFrames;
    private readonly int _quantum;
    private readonly SpatialStereoBuffer _stereo;
    private readonly double _predictionSeconds;
    private Quaternion _lastOrientation;
    private int _frames;
    private int _readyFrames;
    private bool _primed;
    private long _lostPairs;
    private int _starvations;
    private int _disposed;
    private int _failed;
    private double _wet;

    internal AudioFrameOutputNode Tap => _tap;
    internal bool IsFailed => Volatile.Read(ref _failed) != 0;
    internal bool HasAudioFrames => Volatile.Read(ref _readyFrames) >= 3;
    internal int FrameCount => Volatile.Read(ref _frames);
    internal long LostPairs => Interlocked.Read(ref _lostPairs);
    internal int Starvations => Volatile.Read(ref _starvations);

    internal static bool Supports(AudioGraph graph, AudioDeviceOutputNode output) =>
        graph.EncodingProperties.SampleRate == 48_000 && output.EncodingProperties.ChannelCount >= 2;

    internal HeadTrackedAudioRenderer(AudioGraph graph, AudioDeviceOutputNode output, AudioGraphConnection dry)
    {
        _graph = graph;
        _output = output;
        _dry = dry;
        _quantum = graph.SamplesPerQuantum;
        _stereo = new(6 * _quantum);
        _predictionSeconds = Math.Clamp((graph.LatencyInSamples + _quantum) / 48_000d, 0, .055);
        AudioFrameOutputNode? tap = null;
        AudioFrameInputNode? left = null;
        AudioFrameInputNode? right = null;
        FramePool? leftFrames = null;
        FramePool? rightFrames = null;
        try
        {
            tap = graph.CreateFrameOutputNode(FloatPcm(2));
            left = CreateSpeaker(graph, output, LeftSpeaker);
            right = CreateSpeaker(graph, output, RightSpeaker);
            leftFrames = new(left, (uint)(2 * _quantum) * sizeof(float));
            rightFrames = new(right, (uint)(2 * _quantum) * sizeof(float));
            _tap = tap;
            _left = left;
            _right = right;
            _leftFrames = leftFrames;
            _rightFrames = rightFrames;
            graph.QuantumStarted += SupplySpatialFrames;
        }
        catch
        {
            try { tap?.Dispose(); }
            finally
            {
                try { CloseSpeaker(leftFrames, left); }
                finally { CloseSpeaker(rightFrames, right); }
            }
            throw;
        }
    }

    private static AudioEncodingProperties FloatPcm(uint channels) =>
        new() { Subtype = MediaEncodingSubtypes.Float, SampleRate = 48_000, ChannelCount = channels, BitsPerSample = 32 };

    private static AudioFrameInputNode CreateSpeaker(AudioGraph graph, AudioDeviceOutputNode output, Vector3 position)
    {
        var emitter = new AudioNodeEmitter(AudioNodeEmitterShape.CreateOmnidirectional(),
            AudioNodeEmitterDecayModel.CreateNatural(0.1, 1, 10, 100), AudioNodeEmitterSettings.None)
        {
            Position = position,
            SpatialAudioModel = SpatialAudioModel.ObjectBased
        };
        var input = graph.CreateFrameInputNode(FloatPcm(1), emitter);
        try
        {
            input.OutgoingGain = 0;
            input.AddOutgoingConnection(output);
            return input;
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    internal void Apply(HeadTrackingPose pose)
    {
        var hasPose = pose.TryGetOrientation(out var orientation, _predictionSeconds);
        if (hasPose && MathF.Abs(Quaternion.Dot(orientation, _lastOrientation)) < 0.999998f)
        {
            _output.Listener.Orientation = orientation;
            _lastOrientation = orientation;
        }
        var target = hasPose && HasAudioFrames && !IsFailed ? 1d : 0d;
        var wet = _wet + Math.Clamp(target - _wet, -0.5, 0.5);
        if (_wet == wet) return;
        _wet = wet;
        SetBlend(wet);
    }

    private void SetBlend(double wet)
    {
        using var update = _graph.CreateBatchUpdater();
        _left.OutgoingGain = wet * 0.65;
        _right.OutgoingGain = wet * 0.65;
        _dry.Gain = 1 - wet;
    }

    internal void Reset()
    {
        _tap.Reset();
        _left.Reset();
        _right.Reset();
        _stereo.Clear();
        _primed = false;
        Volatile.Write(ref _readyFrames, 0);
        _wet = 0;
        SetBlend(0);
    }

    private unsafe void SupplySpatialFrames(AudioGraph sender, object args)
    {
        if (Volatile.Read(ref _disposed) != 0 || IsFailed) return;
        AudioFrame? left = null;
        AudioFrame? right = null;
        try
        {
            CaptureStereo();
            var target = 2 * _quantum;
            if (!_primed && _stereo.Count < target) return;
            var leftQueued = (int)Math.Min(_left.QueuedSampleCount, (uint)target);
            var rightQueued = (int)Math.Min(_right.QueuedSampleCount, (uint)target);
            var queued = Math.Min(leftQueued, rightQueued);
            var count = Math.Min(target - Math.Max(leftQueued, rightQueued), _stereo.Count);
            if (count == 0 || !_leftFrames.TryRent(out left) || !_rightFrames.TryRent(out right))
            {
                if (_primed && queued < _quantum) ReportStarvation();
                return;
            }
            FillPair(left, right, count);
            _left.AddFrame(left);
            left = null;
            _right.AddFrame(right);
            right = null;
            _stereo.Advance(count);
            _primed = true;
            if (queued + count < _quantum) ReportStarvation();
            else if (Volatile.Read(ref _readyFrames) < 3) Interlocked.Increment(ref _readyFrames);
            Interlocked.Increment(ref _frames);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            Volatile.Write(ref _failed, 1);
        }
        finally
        {
            if (left is not null) _leftFrames.Return(left);
            if (right is not null) _rightFrames.Return(right);
        }
    }

    private unsafe void CaptureStereo()
    {
        using var frame = _tap.GetFrame();
        using var samples = frame.LockBuffer(AudioBufferAccessMode.Read);
        if (samples.Length == 0) return;
        using var source = new BufferView(samples);
        var dropped = _stereo.Append(new ReadOnlySpan<float>(source.Data, (int)samples.Length / sizeof(float)));
        if (dropped != 0) Interlocked.Add(ref _lostPairs, dropped);
    }

    private void ReportStarvation()
    {
        _primed = false;
        Volatile.Write(ref _readyFrames, 0);
        Interlocked.Increment(ref _starvations);
    }

    private unsafe void FillPair(AudioFrame leftFrame, AudioFrame rightFrame, int count)
    {
        using var left = leftFrame.LockBuffer(AudioBufferAccessMode.Write);
        using var right = rightFrame.LockBuffer(AudioBufferAccessMode.Write);
        using var leftData = new BufferView(left);
        using var rightData = new BufferView(right);
        var bytes = (uint)count * sizeof(float);
        if (bytes > leftData.Capacity || bytes > rightData.Capacity) throw new InvalidOperationException("Invalid audio buffer capacity.");
        _stereo.CopyTo(new Span<float>(leftData.Data, count), new Span<float>(rightData.Data, count));
        left.Length = right.Length = bytes;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _graph.QuantumStarted -= SupplySpatialFrames;
        try
        {
            SetBlend(0);
        }
        finally
        {
            try { _tap.Dispose(); }
            finally
            {
                try { CloseSpeaker(_leftFrames, _left); }
                finally { CloseSpeaker(_rightFrames, _right); }
            }
        }
    }

    private static void CloseSpeaker(FramePool? pool, AudioFrameInputNode? node)
    {
        try { pool?.Disconnect(); }
        finally
        {
            try { node?.Dispose(); }
            finally { pool?.Dispose(); }
        }
    }

    private sealed class FramePool : IDisposable
    {
        private readonly AudioFrameInputNode _node;
        private readonly AudioFrame[] _owned = new AudioFrame[4];
        private readonly ConcurrentQueue<AudioFrame> _available = new();

        internal FramePool(AudioFrameInputNode node, uint capacity)
        {
            _node = node;
            try
            {
                for (var index = 0; index < _owned.Length; index++)
                {
                    var frame = new AudioFrame(capacity);
                    _owned[index] = frame;
                    _available.Enqueue(frame);
                }
                node.AudioFrameCompleted += OnCompleted;
            }
            catch { Dispose(); throw; }
        }

        internal bool TryRent([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out AudioFrame? frame) =>
            _available.TryDequeue(out frame);

        internal void Return(AudioFrame frame) => _available.Enqueue(frame);

        private void OnCompleted(AudioFrameInputNode sender, AudioFrameCompletedEventArgs args) => Return(args.Frame);

        internal void Disconnect() => _node.AudioFrameCompleted -= OnCompleted;

        // The owner closes the frame input node before releasing its buffers.
        public void Dispose()
        {
            foreach (var frame in _owned) frame?.Dispose();
        }
    }

    private readonly unsafe ref struct BufferView
    {
        private readonly global::Windows.Foundation.IMemoryBufferReference _reference;
        private readonly nint _access;
        internal byte* Data { get; }
        internal uint Capacity { get; }

        internal BufferView(AudioBuffer buffer)
        {
            _reference = buffer.CreateReference();
            try
            {
                nint pointer = ((IWinRTObject)_reference).NativeObject.ThisPtr;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(pointer, in MemoryByteAccess, out _access));
                try
                {
                    var getBuffer = (delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(nint**)_access)[3];
                    byte* data;
                    uint capacity;
                    Marshal.ThrowExceptionForHR(getBuffer(_access, &data, &capacity));
                    Data = data;
                    Capacity = capacity;
                }
                catch { Marshal.Release(_access); throw; }
            }
            catch { _reference.Dispose(); throw; }
        }

        public void Dispose()
        {
            Marshal.Release(_access);
            _reference.Dispose();
        }
    }
}
