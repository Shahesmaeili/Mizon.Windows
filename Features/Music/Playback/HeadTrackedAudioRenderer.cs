using System;
using System.Threading;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Numerics;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using global::WinRT;

namespace Mizon.Windows.Features.Music.Playback;

// All orientations use the same processed stereo stream and decoder clock.
internal sealed class HeadTrackedAudioRenderer : IDisposable
{
    private readonly AudioGraph _graph;
    private readonly Lock _callbackGate = new();
    private readonly Lock _cueGate = new();
    private Vector4 _targetCues;
    private Vector4 _lastReadCues;
    private readonly AudioGraphConnection _dry;
    private readonly AudioFrameOutputNode _tap;
    private readonly AudioFrameInputNode _program;
    private readonly FramePool _programFrames;
    private readonly int _quantum;
    private readonly uint _sampleRate;
    private readonly SpatialStereoBuffer _stereo;
    private readonly double _predictionSeconds;
    private Quaternion _lastOrientation = Quaternion.Identity;
    private long _turnUpdatedAt;
    private int _frames;
    private int _readyFrames;
    private long _queuedUntil;
    private bool _primed;
    private long _lostPairs;
    private int _starvations;
    private long _lastStarvedAt;
    private long _fallbackAt;
    private int _disposed;
    private int _failed;
    private double _routeGain;

    internal AudioFrameOutputNode Tap => _tap;
    internal bool IsFailed => Volatile.Read(ref _failed) != 0;
    internal bool HasAudioFrames => Volatile.Read(ref _readyFrames) >= 3 &&
        Stopwatch.GetTimestamp() < Volatile.Read(ref _queuedUntil);
    internal int FrameCount => Volatile.Read(ref _frames);
    internal long LostPairs => Interlocked.Read(ref _lostPairs);
    internal int Starvations => Volatile.Read(ref _starvations);

    internal static bool Supports(AudioGraph graph, AudioDeviceOutputNode output) =>
        graph.EncodingProperties.SampleRate is 44_100 or 48_000 && output.EncodingProperties.ChannelCount >= 2;

    internal HeadTrackedAudioRenderer(AudioGraph graph, AudioDeviceOutputNode output, AudioGraphConnection dry)
    {
        _graph = graph;
        _dry = dry;
        _quantum = graph.SamplesPerQuantum;
        _sampleRate = graph.EncodingProperties.SampleRate;
        _stereo = new(6 * _quantum, _sampleRate);
        _predictionSeconds = Math.Clamp((graph.LatencyInSamples + _quantum) / (double)_sampleRate, 0, .055);
        AudioFrameOutputNode? tap = null;
        AudioFrameInputNode? program = null;
        FramePool? programFrames = null;
        try
        {
            program = graph.CreateFrameInputNode(FloatPcm(2));
            program.OutgoingGain = 0;
            program.AddOutgoingConnection(output);
            // AudioFrameCompleted can be delivered late even after the engine has
            // consumed the audio. Extra reusable frames do not extend the native
            // playback queue, which is independently limited to two quanta.
            int poolSize = Math.Clamp(4 + (int)Math.Ceiling(0.6 * _sampleRate / _quantum), 8, 256);
            programFrames = new(program, (uint)(2 * _quantum) * 2 * sizeof(float), poolSize);
            // A frame output accumulates samples from the moment of creation,
            // even while its input is disconnected. Create it last, immediately
            // before enabling the synchronous callback.
            tap = graph.CreateFrameOutputNode(FloatPcm(2));
            _tap = tap;
            _program = program;
            _programFrames = programFrames;
            graph.QuantumStarted += SupplySpatialFrames;
        }
        catch
        {
            try { tap?.Dispose(); }
            finally { CloseProgram(programFrames, program); }
            throw;
        }
    }

    private AudioEncodingProperties FloatPcm(uint channels) =>
        new() { Subtype = MediaEncodingSubtypes.Float, SampleRate = _sampleRate, ChannelCount = channels, BitsPerSample = 32 };

    internal bool Apply(HeadTrackingPose pose)
    {
        var hasPose = pose.TryGetOrientation(out var orientation, _predictionSeconds);
        // The Bluetooth sensor and audio output have separate lifetimes. A
        // motion-report gap recenters gently on the same streaming timeline.
        bool moving = MoveListener(hasPose ? orientation : Quaternion.Identity);
        var framesReady = HasAudioFrames && !IsFailed;
        // Isolated and clustered scheduling gaps both need an immediate dry
        // route. After a gap, wait for a continuous run of healthy quanta
        // before restoring direction. Switching on every brief recovery
        // alternates two different decoder delays and audible stereo images.
        if (!framesReady && (_routeGain > 0 || _fallbackAt != 0))
            _fallbackAt = Stopwatch.GetTimestamp();
        if (framesReady && _fallbackAt != 0)
        {
            long since = Math.Max(_fallbackAt, Volatile.Read(ref _lastStarvedAt));
            framesReady = Stopwatch.GetElapsedTime(since) >= TimeSpan.FromMilliseconds(140);
            if (framesReady) _fallbackAt = 0;
        }
        var target = framesReady ? 1d : 0d;
        // The native decoder is still running if the spatial frame pump falls
        // behind. Restore it as soon as the queued audio runs out.
        var routeGain = framesReady ? Math.Min(1, _routeGain + .5) : 0;
        if (_routeGain != routeGain) SetRouteGain(routeGain);
        return moving || routeGain != target;
    }

    // Reversals continue from the currently audible direction, even when
    // several sensor packets arrive in one Bluetooth transmission.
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
        var cues = SpatialStereoBuffer.GetEarCues(target);
        lock (_cueGate) _targetCues = cues;
        _lastOrientation = target;
        return moving;
    }

    private void SetRouteGain(double routeGain)
    {
        using var update = _graph.CreateBatchUpdater();
        _program.OutgoingGain = routeGain;
        _dry.Gain = 1 - routeGain;
        _routeGain = routeGain;
    }

    internal void Reset()
    {
        // The player stops the graph before resetting. Finish any callback
        // already borrowing a frame before discarding the queued stereo audio.
        lock (_callbackGate)
        {
            _tap.Reset();
            _program.Reset();
            _stereo.Clear();
            _primed = false;
            Volatile.Write(ref _queuedUntil, 0);
            Volatile.Write(ref _readyFrames, 0);
        }
        _fallbackAt = 0;
        SetRouteGain(0);
    }

    private void SupplySpatialFrames(AudioGraph sender, object args)
    {
        if (Volatile.Read(ref _disposed) != 0 || IsFailed || !_callbackGate.TryEnter()) return;
        AudioFrame? program = null;
        try
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            CaptureStereo();
            var target = 2 * _quantum;
            if (!_primed && _stereo.Count < target) return;
            var queued = (int)Math.Min(_program.QueuedSampleCount, (uint)target);
            var previousDeadline = Volatile.Read(ref _queuedUntil);
            if (queued == 0 && previousDeadline != 0 && Stopwatch.GetTimestamp() >= previousDeadline)
            {
                // The fallback has played this part of the track. Resume at
                // the decoder's current timeline, never replay the stale tap.
                if (_stereo.Count > target)
                    _stereo.Advance(_stereo.Count - target);
                if (_primed) ReportStarvation();
            }
            var count = Math.Min(target - queued, _stereo.Count);
            if (count == 0 || !_programFrames.TryRent(out program))
            {
                if (_primed && queued < _quantum) ReportStarvation();
                return;
            }
            FillFrame(program, count);
            _program.AddFrame(program);
            program = null;
            _stereo.Advance(count);
            _primed = true;
            // Read by the control worker even if no more callback is delivered.
            Volatile.Write(ref _queuedUntil, Stopwatch.GetTimestamp() +
                (long)((queued + (long)count) * Stopwatch.Frequency / _sampleRate));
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
        Volatile.Write(ref _lastStarvedAt, Stopwatch.GetTimestamp());
        Volatile.Write(ref _readyFrames, 0);
        Interlocked.Increment(ref _starvations);
    }

    private void FillFrame(AudioFrame frame, int count)
    {
        using var buffer = FrameSamples.LockForWrite(frame);
        var samples = buffer.WriteSamples(count * 2);
        _stereo.CopyTo(samples);
        // Keep the entire orientation coherent and never block the audio thread
        // if the control worker is preempted while publishing a sensor sample.
        if (_cueGate.TryEnter())
        {
            _lastReadCues = _targetCues;
            _cueGate.Exit();
        }
        _stereo.ApplyEarCues(samples, _lastReadCues);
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
            SetRouteGain(0);
        }
        finally
        {
            try { _tap.Dispose(); }
            finally { CloseProgram(_programFrames, _program); }
        }
    }

    internal static void CloseProgram(FramePool? pool, AudioFrameInputNode? node)
    {
        try { pool?.Disconnect(); }
        finally
        {
            try { node?.Dispose(); }
            finally { pool?.Dispose(); }
        }
    }

    internal sealed class FramePool : IDisposable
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
    internal readonly unsafe ref struct FrameSamples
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
