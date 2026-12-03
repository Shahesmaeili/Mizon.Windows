using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Threading;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using global::WinRT;

namespace Mizon.Windows.Services;

// The uncolored stereo bed and both Windows HRTF emitters are fed the same
// samples on the same graph clock. Only the fallback uses the original bus.
internal sealed class HeadTrackedAudioRenderer : IDisposable
{
    private static readonly Vector3 LeftSpeaker = new(-0.5f, 0, 0.866f);
    private static readonly Vector3 RightSpeaker = new(0.5f, 0, 0.866f);
    private readonly AudioGraph _graph;
    private readonly Lock _callbackGate = new();
    private readonly AudioDeviceOutputNode _output;
    private readonly AudioGraphConnection _dry;
    private readonly AudioFrameOutputNode _tap;
    private readonly AudioFrameInputNode _left;
    private readonly AudioFrameInputNode _right;
    private readonly AudioFrameInputNode _program;
    private readonly FramePool _leftFrames;
    private readonly FramePool _rightFrames;
    private readonly FramePool _programFrames;
    private readonly int _quantum;
    private readonly SpatialStereoBuffer _stereo;
    private readonly double _predictionSeconds;
    private Quaternion _lastOrientation = Quaternion.Identity;
    private long _turnUpdatedAt;
    private long _mixUpdatedAt;
    private int _frames;
    private int _readyFrames;
    private long _queuedUntil;
    private bool _primed;
    private long _lostPairs;
    private int _starvations;
    private int _disposed;
    private int _failed;
    private double _routeGain;
    private double _spatialMix;
    private double _speakerGain = 1;
    private bool _wideScene;
    private float _stereoTurn;

    internal AudioFrameOutputNode Tap => _tap;
    internal bool IsFailed => Volatile.Read(ref _failed) != 0;
    internal bool HasAudioFrames => Volatile.Read(ref _readyFrames) >= 3 &&
        Stopwatch.GetTimestamp() < Volatile.Read(ref _queuedUntil);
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
        AudioFrameInputNode? program = null;
        FramePool? leftFrames = null;
        FramePool? rightFrames = null;
        FramePool? programFrames = null;
        try
        {
            left = CreateSpeaker(graph, output, LeftSpeaker);
            right = CreateSpeaker(graph, output, RightSpeaker);
            program = graph.CreateFrameInputNode(FloatPcm(2));
            program.OutgoingGain = 0;
            program.AddOutgoingConnection(output);
            // AudioFrameCompleted can be delivered late even after the engine has
            // consumed the audio. Extra reusable frames do not extend the native
            // playback queue, which is independently limited to two quanta.
            int poolSize = Math.Clamp(4 + (int)Math.Ceiling(0.6 * 48_000 / _quantum), 8, 256);
            leftFrames = new(left, (uint)(2 * _quantum) * sizeof(float), poolSize);
            rightFrames = new(right, (uint)(2 * _quantum) * sizeof(float), poolSize);
            programFrames = new(program, (uint)(2 * _quantum) * 2 * sizeof(float), poolSize);
            // A frame output accumulates samples from the moment of creation,
            // even while its input is disconnected. Create it last, immediately
            // before enabling the synchronous callback.
            tap = graph.CreateFrameOutputNode(FloatPcm(2));
            _tap = tap;
            _left = left;
            _right = right;
            _program = program;
            _leftFrames = leftFrames;
            _rightFrames = rightFrames;
            _programFrames = programFrames;
            graph.QuantumStarted += SupplySpatialFrames;
        }
        catch
        {
            try { tap?.Dispose(); }
            finally
            {
                try { CloseSpeaker(leftFrames, left); }
                finally
                {
                    try { CloseSpeaker(rightFrames, right); }
                    finally { CloseSpeaker(programFrames, program); }
                }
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

    internal bool Apply(HeadTrackingPose pose)
    {
        var hasPose = pose.TryGetOrientation(out var orientation, _predictionSeconds);
        bool moving = hasPose && MoveListener(orientation);
        if (!hasPose) _turnUpdatedAt = 0;
        var framesReady = HasAudioFrames;
        var target = hasPose && framesReady && !IsFailed ? 1d : 0d;
        // The native decoder is still running if the spatial frame pump falls
        // behind. Restore it as soon as the queued audio runs out.
        var routeGain = framesReady ? _routeGain + Math.Clamp(target - _routeGain, -0.5, 0.5) : 0;
        // The native HRTF has its own frequency-dependent delay. Holding a
        // parallel mix of it and unfiltered stereo can notch the music. Small
        // turns use relative ear level and arrival time on the stereo pair.
        // For wider turns, hand the entire scene to the native 3D emitters.
        var angle = hasPose ? 2 * Math.Acos(Math.Min(Math.Abs(orientation.W), 1f)) : 0;
        var degrees = angle * (180 / Math.PI);
        // A stereo arrival-time cue describes horizontal displacement. Use
        // the full spatial model for pitch, roll, and diagonal head movement.
        // UnitY's displacement is independent of yaw, including at the seam.
        var upright = hasPose ? Vector3.Transform(Vector3.UnitY, orientation).Y : 1f;
        _wideScene = _wideScene ? degrees >= 15 || upright <= .999391f   // 2 degrees of tilt
                                : degrees >= 23 || upright <= .997564f;  // 4 degrees of tilt
        var spatial = _wideScene ? 1d : 0d;
        var pan = -Vector3.Transform(Vector3.UnitZ, Quaternion.Conjugate(_lastOrientation)).X;
        Volatile.Write(ref _stereoTurn, Math.Abs(pan) < .001f ? 0f : Math.Clamp(pan, -1, 1));
        // Reserve headroom as the virtual speakers approach the near ear.
        // At the reference pose the stereo pair remains at unity gain.
        var speakerGain = _wideScene || _spatialMix > 0
            ? Math.Pow(10, -6 * Math.Sin(Math.Min(angle, Math.PI / 2)) / 20) : 1;
        var blending = Math.Abs(spatial - _spatialMix) > .001 || Math.Abs(speakerGain - _speakerGain) > .001;
        if (blending)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = _mixUpdatedAt == 0 ? .006 : Math.Min(.012, Stopwatch.GetElapsedTime(_mixUpdatedAt, now).TotalSeconds);
            var step = 1 - Math.Exp(-elapsed / .030);
            spatial = _spatialMix + (spatial - _spatialMix) * step;
            speakerGain = _speakerGain + (speakerGain - _speakerGain) * step;
            _mixUpdatedAt = now;
        }
        else _mixUpdatedAt = 0;
        if (_routeGain != routeGain || _spatialMix != spatial || _speakerGain != speakerGain)
        {
            SetBlend(routeGain, spatial, speakerGain);
        }
        return moving || blending;
    }

    // Interpolate the listener that actually drives both ears' HRTF. Leave the
    // sensor estimate and the master volume alone. Reversals continue from
    // the currently audible direction, even if several packets arrive at once.
    private bool MoveListener(Quaternion target)
    {
        var dot = Quaternion.Dot(_lastOrientation, target);
        if (dot < 0) target = Quaternion.Negate(target);
        if (_lastOrientation == target)
        {
            _turnUpdatedAt = 0;
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        var radians = 2 * MathF.Acos(Math.Min(MathF.Abs(dot), 1f));
        var moving = _routeGain > 0 && radians > .005f;
        if (moving)
        {
            // Idle time is never charged to a new turn. Even a delayed control
            // wake or an isolated large radio packet cannot jump across the mix.
            var elapsed = _turnUpdatedAt == 0 ? .005 : Math.Min(Stopwatch.GetElapsedTime(_turnUpdatedAt, now).TotalSeconds, .012);
            // A 10 ms response follows small turns promptly. The speed limit
            // spreads a large reversal over multiple audio quanta.
            const double maxRadiansPerSecond = 6 * Math.PI;
            var fraction = (float)Math.Min(1 - Math.Exp(-elapsed / .010), maxRadiansPerSecond * elapsed / radians);
            target = Quaternion.Normalize(Quaternion.Slerp(_lastOrientation, target, fraction));
            _turnUpdatedAt = now;
        }
        else _turnUpdatedAt = 0;
        _output.Listener.Orientation = target;
        _lastOrientation = target;
        return moving;
    }

    private void SetBlend(double routeGain, double spatial, double speakerGain = 1)
    {
        using var update = _graph.CreateBatchUpdater();
        _left.OutgoingGain = routeGain * spatial * speakerGain;
        _right.OutgoingGain = routeGain * spatial * speakerGain;
        _program.OutgoingGain = routeGain * (1 - spatial);
        _dry.Gain = 1 - routeGain;
        _routeGain = routeGain;
        _spatialMix = spatial;
        _speakerGain = speakerGain;
    }

    internal void Reset()
    {
        // The player stops the graph before resetting. Finish any callback
        // already borrowing a frame before discarding the two native queues.
        lock (_callbackGate)
        {
            _tap.Reset();
            _left.Reset();
            _right.Reset();
            _program.Reset();
            _stereo.Clear();
            _primed = false;
            Volatile.Write(ref _queuedUntil, 0);
            Volatile.Write(ref _readyFrames, 0);
        }
        _mixUpdatedAt = 0;
        SetBlend(0, 0);
    }

    private void SupplySpatialFrames(AudioGraph sender, object args)
    {
        if (Volatile.Read(ref _disposed) != 0 || IsFailed || !_callbackGate.TryEnter()) return;
        AudioFrame? left = null;
        AudioFrame? right = null;
        AudioFrame? program = null;
        try
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            CaptureStereo();
            var target = 2 * _quantum;
            if (!_primed && _stereo.Count < target) return;
            var leftQueued = (int)Math.Min(_left.QueuedSampleCount, (uint)target);
            var rightQueued = (int)Math.Min(_right.QueuedSampleCount, (uint)target);
            var programQueued = (int)Math.Min(_program.QueuedSampleCount, (uint)target);
            var queued = Math.Min(programQueued, Math.Min(leftQueued, rightQueued));
            var previousDeadline = Volatile.Read(ref _queuedUntil);
            if (queued == 0 && previousDeadline != 0 && Stopwatch.GetTimestamp() >= previousDeadline)
            {
                // The fallback has played this part of the track. Resume at
                // the decoder's current timeline, never replay the stale tap.
                if (_stereo.Count > target)
                    _stereo.Advance(_stereo.Count - target);
                if (_primed) ReportStarvation();
            }
            var count = Math.Min(target - Math.Max(programQueued, Math.Max(leftQueued, rightQueued)), _stereo.Count);
            if (count == 0 || !_leftFrames.TryRent(out left) || !_rightFrames.TryRent(out right) || !_programFrames.TryRent(out program))
            {
                if (_primed && queued < _quantum) ReportStarvation();
                return;
            }
            FillFrames(left, right, program, count);
            _left.AddFrame(left);
            left = null;
            _right.AddFrame(right);
            right = null;
            _program.AddFrame(program);
            program = null;
            _stereo.Advance(count);
            _primed = true;
            // Read by the control worker even if no more callback is delivered.
            Volatile.Write(ref _queuedUntil, Stopwatch.GetTimestamp() +
                (long)((queued + (long)count) * Stopwatch.Frequency / 48_000));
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
            if (program is not null) _programFrames.Return(program);
            _callbackGate.Exit();
        }
    }

    private void CaptureStereo()
    {
        using var source = FrameSamples.Capture(_tap);
        var dropped = _stereo.Append(source.ReadSamples());
        if (dropped != 0) Interlocked.Add(ref _lostPairs, dropped);
    }

    private void ReportStarvation()
    {
        _primed = false;
        Volatile.Write(ref _readyFrames, 0);
        Interlocked.Increment(ref _starvations);
    }

    private void FillFrames(AudioFrame leftFrame, AudioFrame rightFrame, AudioFrame stereoFrame, int count)
    {
        using var left = FrameSamples.LockForWrite(leftFrame);
        using var right = FrameSamples.LockForWrite(rightFrame);
        using var stereo = FrameSamples.LockForWrite(stereoFrame);
        var program = stereo.WriteSamples(count * 2);
        _stereo.CopyTo(program, left.WriteSamples(count), right.WriteSamples(count));
        _stereo.ApplyEarCues(program, Volatile.Read(ref _stereoTurn));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _graph.QuantumStarted -= SupplySpatialFrames;
        // Drain the callback that observed the previous generation. New
        // callbacks see _disposed; no native buffer stays borrowed at close.
        lock (_callbackGate) { }
        try
        {
            SetBlend(0, 0);
        }
        finally
        {
            try { _tap.Dispose(); }
            finally
            {
                try { CloseSpeaker(_leftFrames, _left); }
                finally
                {
                    try { CloseSpeaker(_rightFrames, _right); }
                    finally { CloseSpeaker(_programFrames, _program); }
                }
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
        private readonly AudioFrame[] _owned;
        private readonly ConcurrentQueue<AudioFrame> _available = new();

        internal FramePool(AudioFrameInputNode node, uint capacity, int count)
        {
            _node = node;
            _owned = new AudioFrame[count];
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

    // AudioFrame.LockBuffer and IMemoryBuffer.CreateReference return short-lived
    // WinRT objects. Use their SDK interfaces directly in the real-time callback
    // so that no managed projections or finalizers accumulate each quantum.
    private readonly unsafe ref struct FrameSamples
    {
        private static readonly Guid AudioFrameId = new("e36ac304-aab2-4277-9ed0-43cedf8e29c6");
        private static readonly Guid FrameOutputNodeId = new("b847371b-3299-45f5-88b3-c9d12a3f1cc8");
        private static readonly Guid MemoryBufferId = new("fbc4dd2a-245b-11e4-af98-689423260cf8");
        private static readonly Guid MemoryByteAccessId = new("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d");
        private static readonly Guid ClosableId = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
        private readonly nint _ownedCapture;
        private readonly nint _buffer;
        private readonly nint _reference;
        private readonly float* _samples;
        private readonly uint _capacity;

        internal static FrameSamples Capture(AudioFrameOutputNode tap)
        {
            nint output = Query(((IWinRTObject)tap).NativeObject.ThisPtr, in FrameOutputNodeId);
            try
            {
                var getFrame = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)output)[6];
                nint frame = 0;
                Marshal.ThrowExceptionForHR(getFrame(output, &frame));
                return new(frame, AudioBufferAccessMode.Read, frame);
            }
            finally { Marshal.Release(output); }
        }

        internal static FrameSamples LockForWrite(AudioFrame frame)
        {
            nint nativeFrame = Query(((IWinRTObject)frame).NativeObject.ThisPtr, in AudioFrameId);
            try { return new(nativeFrame, AudioBufferAccessMode.Write, 0); }
            finally { Marshal.Release(nativeFrame); }
        }

        private FrameSamples(nint nativeFrame, AudioBufferAccessMode accessMode, nint ownedCapture)
        {
            this = default;
            _ownedCapture = ownedCapture;
            try
            {
                // IAudioFrame::LockBuffer. IInspectable has six ABI slots.
                var lockBuffer = (delegate* unmanaged[Stdcall]<nint, AudioBufferAccessMode, nint*, int>)(*(nint**)nativeFrame)[6];
                nint buffer = 0;
                Marshal.ThrowExceptionForHR(lockBuffer(nativeFrame, accessMode, &buffer));
                _buffer = buffer;
                var memory = Query(_buffer, in MemoryBufferId);
                try
                {
                    var createReference = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)memory)[6];
                    nint reference = 0;
                    Marshal.ThrowExceptionForHR(createReference(memory, &reference));
                    _reference = reference;
                }
                finally { Marshal.Release(memory); }
                var access = Query(_reference, in MemoryByteAccessId);
                try
                {
                    // IMemoryBufferByteAccess derives from IUnknown.
                    var getBuffer = (delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(nint**)access)[3];
                    byte* data;
                    uint capacity;
                    Marshal.ThrowExceptionForHR(getBuffer(access, &data, &capacity));
                    _samples = (float*)data;
                    _capacity = capacity;
                }
                finally { Marshal.Release(access); }
            }
            catch { Dispose(); throw; }
        }

        internal ReadOnlySpan<float> ReadSamples()
        {
            var getLength = (delegate* unmanaged[Stdcall]<nint, uint*, int>)(*(nint**)_buffer)[7];
            uint length;
            Marshal.ThrowExceptionForHR(getLength(_buffer, &length));
            if (length > _capacity) throw new InvalidOperationException("Invalid captured audio length.");
            return new(_samples, checked((int)(length / sizeof(float))));
        }

        internal Span<float> WriteSamples(int count)
        {
            uint bytes = checked((uint)count * sizeof(float));
            if (bytes > _capacity) throw new InvalidOperationException("Invalid audio frame capacity.");
            var setLength = (delegate* unmanaged[Stdcall]<nint, uint, int>)(*(nint**)_buffer)[8];
            Marshal.ThrowExceptionForHR(setLength(_buffer, bytes));
            return new(_samples, count);
        }

        private static nint Query(nint unknown, in Guid iid)
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out var result));
            return result;
        }

        public void Dispose()
        {
            try { Close(_reference); }
            finally
            {
                try { Close(_buffer); }
                finally { Close(_ownedCapture); }
            }
        }

        private static void Close(nint owned)
        {
            if (owned == 0) return;
            try
            {
                var closable = Query(owned, in ClosableId);
                try
                {
                    var close = (delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)closable)[6];
                    Marshal.ThrowExceptionForHR(close(closable));
                }
                finally { Marshal.Release(closable); }
            }
            finally { Marshal.Release(owned); }
        }
    }
}
