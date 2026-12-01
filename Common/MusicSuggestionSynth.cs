using System;
using System.Threading;

namespace Mizon.Windows.Common;

internal enum MusicSuggestionSoundCue { Grab, Release, Tear, Arrive, Next, Dismiss }

internal sealed class MusicSuggestionSynth
{
    internal const int Channels = 2;
    private const float ReleaseDuration = 0.44f;
    private sealed record Cue(MusicSuggestionSoundCue Kind, double Start, float Strength);

    private Cue? _cue, _tear;
    private int _pull, _reset, _renderedReset;
    private uint _noise = 0x637eda5b;
    private float _low, _previous, _fuseLevel, _spark, _pan, _smoothedPan;

    internal void SetPull(float stretch, float speed, float size) => Volatile.Write(ref _pull,
        (1 << 24) | Quantize(stretch) | (Quantize(speed) << 8) | (Quantize(size) << 16));

    internal void SetPan(float horizontalPull) => Volatile.Write(ref _pan,
        float.IsFinite(horizontalPull) ? Math.Clamp(horizontalPull, -0.92f, 0.92f) : 0);

    internal void Play(MusicSuggestionSoundCue kind, double now, float strength)
    {
        if (kind is MusicSuggestionSoundCue.Release or MusicSuggestionSoundCue.Tear)
            Volatile.Write(ref _pull, 0);
        var cue = new Cue(kind, now, Math.Clamp(strength, 0, 1));
        if (kind == MusicSuggestionSoundCue.Tear) Volatile.Write(ref _tear, cue);
        else Volatile.Write(ref _cue, cue);
    }

    internal void Reset()
    {
        Volatile.Write(ref _pull, 0);
        Volatile.Write(ref _pan, 0);
        Volatile.Write(ref _cue, null);
        Volatile.Write(ref _tear, null);
        Interlocked.Increment(ref _reset);
    }

    internal void Render(Span<float> samples, int sampleRate, double now)
    {
        var reset = Volatile.Read(ref _reset);
        if (reset != _renderedReset)
        {
            _renderedReset = reset;
            _low = _previous = _fuseLevel = _spark = _smoothedPan = 0;
        }

        var pull = Volatile.Read(ref _pull);
        var cue = Volatile.Read(ref _cue);
        var tear = Volatile.Read(ref _tear);
        var pan = Volatile.Read(ref _pan);
        if (cue is { Kind: MusicSuggestionSoundCue.Release })
            pan *= 1 - (float)Math.Clamp((now - cue.Start) / ReleaseDuration, 0, 1);
        var stretch = (pull & 255) / 255f;
        var speed = ((pull >> 8) & 255) / 255f;
        var size = ((pull >> 16) & 255) / 255f;
        var target = pull == 0 ? 0 : 0.012f + 0.07f * stretch + 0.045f * speed + 0.018f * size;
        var sparkRate = (18 + 100 * stretch + 135 * speed) / sampleRate;
        var step = 1d / sampleRate;
        var smooth = 1 - MathF.Exp(-110f / sampleRate);
        var panSmooth = 1 - MathF.Exp(-52f / sampleRate);
        var sparkDecay = MathF.Exp(-1150f / sampleRate);
        for (var index = 0; index + 1 < samples.Length; index += Channels)
        {
            var age = now + (index / Channels) * step;
            var noise = NextNoise();
            var bright = noise - _previous;
            _previous = noise;
            _low += (noise - _low) * 0.17f;
            _fuseLevel += (target - _fuseLevel) * smooth;

            if (noise > 1 - 2 * sparkRate) _spark = 1;
            _spark *= sparkDecay;
            var fuse = _fuseLevel * (bright * (0.30f + 0.24f * stretch) + noise * _spark * 0.68f);
            var transient = Envelope(tear, age, out var echo) + Envelope(cue, age, out _);
            var sample = Math.Clamp(fuse + transient * (bright * 0.67f + _low * 0.82f)
                + echo * (_low * 0.8f + noise * _spark * 0.45f), -0.32f, 0.32f);

            // Constant-power panning keeps a fast change of direction from changing the total level.
            _smoothedPan += (pan - _smoothedPan) * panSmooth;
            samples[index] = sample * MathF.Sqrt(0.5f * (1 - _smoothedPan));
            samples[index + 1] = sample * MathF.Sqrt(0.5f * (1 + _smoothedPan));
        }
    }

    private static float Envelope(Cue? cue, double now, out float echo)
    {
        echo = 0;
        if (cue is null || now < cue.Start) return 0;
        var age = (float)(now - cue.Start);
        var level = (0.45f + 0.55f * cue.Strength);
        if (cue.Kind == MusicSuggestionSoundCue.Tear)
        {
            echo = 0.12f * level * Fade(age - (float)MusicCloudShockwave.Delay, 0.52f, 0.035f);
            return level * (0.19f * Fade(age, 0.095f, 0.003f) + 0.065f * Fade(age, 0.38f, 0.010f));
        }

        return level * (cue.Kind switch
        {
            MusicSuggestionSoundCue.Grab => 0.085f * Fade(age, 0.14f, 0.010f),
            MusicSuggestionSoundCue.Release => 0.10f * Fade(age, ReleaseDuration, 0.026f),
            MusicSuggestionSoundCue.Arrive => 0.077f * Fade(age, 0.20f, 0.015f)
                + 0.034f * Fade(age - 0.10f, 0.26f, 0.037f),
            MusicSuggestionSoundCue.Next => 0.050f * Fade(age, 0.125f, 0.012f),
            MusicSuggestionSoundCue.Dismiss => 0.043f * Fade(age, 0.16f, 0.026f),
            _ => 0
        });
    }

    private static float Fade(float age, float duration, float attack)
    {
        if (age < 0 || age >= duration) return 0;
        var tail = 1 - age / duration;
        return MathF.Min(1, age / attack) * tail * tail;
    }

    private float NextNoise()
    {
        _noise ^= _noise << 13;
        _noise ^= _noise >> 17;
        _noise ^= _noise << 5;
        return (_noise >> 8) * (2f / 16777216f) - 1;
    }

    private static int Quantize(float value) => (int)(Math.Clamp(value, 0, 1) * 255);
}
