using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Samples = Mizon.Windows.Features.Music.Playback.HeadTrackedAudioRenderer.FrameSamples;
using FramePool = Mizon.Windows.Features.Music.Playback.HeadTrackedAudioRenderer.FramePool;

namespace Mizon.Windows.Features.Music.Playback;

// Two overlapping, variable-delay reads change pitch while consuming exactly one
// stereo input frame per output frame. The decoder remains the transport clock.
internal sealed class VocalPitchShift(int sampleRate)
{
    private readonly int _window = Math.Max(32, sampleRate * 24 / 1000);
    private readonly float[] _history = new float[(Math.Max(32, sampleRate * 24 / 1000) + 4) * 2];
    private int _write;
    private double _phase;
    private double _ratio = 1;

    internal void Process(Span<float> samples, double targetRatio)
    {
        int length = _history.Length / 2;
        double step = 1 - Math.Exp(-1.0 / (sampleRate * .025));
        for (int i = 0; i < samples.Length; i += 2)
        {
            _history[2 * _write] = samples[i];
            _history[2 * _write + 1] = samples[i + 1];
            _ratio += (targetRatio - _ratio) * step;
            _phase += (1 - _ratio) / _window;
            _phase -= Math.Floor(_phase);
            double opposite = _phase < .5 ? _phase + .5 : _phase - .5;
            // Each head has zero weight when its read wraps around.
            float weight = (float)(1 - Math.Abs(2 * _phase - 1));
            double first = _write - _phase * _window;
            double second = _write - opposite * _window;
            samples[i] = Read(first, 0) * weight + Read(second, 0) * (1 - weight);
            samples[i + 1] = Read(first, 1) * weight + Read(second, 1) * (1 - weight);
            if (++_write == length) _write = 0;
        }

        float Read(double position, int channel)
        {
            if (position < 0) position += length;
            int index = (int)position;
            int next = index + 1 == length ? 0 : index + 1;
            float a = _history[2 * index + channel];
            return a + (_history[2 * next + channel] - a) * (float)(position - index);
        }
    }

    internal void Clear()
    {
        Array.Clear(_history);
        _write = 0;
        _phase = 0;
        _ratio = 1;
    }
}

internal sealed class VocalPitchNode : IDisposable
{
    private readonly AudioGraph _graph;
    private readonly AudioGraphConnection _dry;
    private readonly AudioFrameOutputNode _tap;
    private readonly AudioFrameInputNode _output;
    private readonly FramePool _pool;
    private readonly VocalPitchShift _shift;
    private readonly Lock _gate = new();
    private readonly int _quantum;
    private double _target = 1;
    private double _wet;
    private double _balance = 1;
    private bool _failed;
    private int _disposed;

    internal VocalPitchNode(AudioGraph graph, IAudioInputNode vocals, AudioSubmixNode mix, AudioGraphConnection dry)
    {
        _graph = graph;
        _dry = dry;
        _quantum = graph.SamplesPerQuantum;
        _shift = new((int)graph.EncodingProperties.SampleRate);
        var format = new AudioEncodingProperties
        {
            Subtype = MediaEncodingSubtypes.Float,
            SampleRate = graph.EncodingProperties.SampleRate,
            ChannelCount = 2,
            BitsPerSample = 32
        };
        _output = graph.CreateFrameInputNode(format);
        AudioFrameOutputNode? tap = null;
        FramePool? pool = null;
        try
        {
            _output.OutgoingGain = 0;
            _output.AddOutgoingConnection(mix);
            pool = new(_output, checked((uint)(_quantum * 4 * sizeof(float))), 24);
            tap = graph.CreateFrameOutputNode(format);
            vocals.AddOutgoingConnection(tap);
            _tap = tap;
            _pool = pool;
            graph.QuantumStarted += Supply;
        }
        catch
        {
            tap?.Dispose();
            HeadTrackedAudioRenderer.CloseProgram(pool, _output);
            throw;
        }
    }

    internal bool IsShifted => Volatile.Read(ref _wet) > .95;

    internal void SetPitch(double semitones) => Volatile.Write(ref _target, Math.Pow(2, semitones / 12));

    private void Supply(AudioGraph sender, object args)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_gate.TryEnter()) return;
        AudioFrame? frame = null;
        try
        {
            if (_failed || Volatile.Read(ref _disposed) != 0) return;
            using var input = Samples.Capture(_tap);
            var samples = input.ReadSamples();
            if (samples.IsEmpty || _output.QueuedSampleCount >= 2UL * (uint)_quantum || !_pool.TryRent(out frame))
            {
                if (_output.QueuedSampleCount == 0) SetWet(0);
                return;
            }
            int count = Math.Min(samples.Length, 2 * _quantum);
            double target = Volatile.Read(ref _target);
            using (var buffer = Samples.LockForWrite(frame))
            {
                var destination = buffer.WriteSamples(count);
                samples[^count..].CopyTo(destination);
                _shift.Process(destination, target);
            }
            _output.AddFrame(frame);
            frame = null;
            SetWet(target == 1 ? Math.Max(0, _wet - .2) : Math.Min(1, _wet + .2));
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException)
        {
            _failed = true;
            SetWet(0);
        }
        finally
        {
            if (frame is not null) _pool.Return(frame);
            _gate.Exit();
        }
    }

    private void SetWet(double value)
    {
        if (_wet == value) return;
        using var update = _graph.CreateBatchUpdater();
        _dry.Gain = (1 - value) * _balance;
        _output.OutgoingGain = value * _balance;
        Volatile.Write(ref _wet, value);
    }

    internal void SetGain(double gain)
    {
        lock (_gate)
        {
            _balance = gain;
            _dry.Gain = (1 - _wet) * gain;
            _output.OutgoingGain = _wet * gain;
        }
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _tap.Reset();
            _output.Reset();
            _shift.Clear();
            SetWet(0);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _graph.QuantumStarted -= Supply;
        lock (_gate) { }
        try { _tap.Dispose(); }
        finally { HeadTrackedAudioRenderer.CloseProgram(_pool, _output); }
    }
}
