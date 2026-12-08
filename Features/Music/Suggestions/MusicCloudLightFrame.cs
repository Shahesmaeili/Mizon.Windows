using System;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Suggestions;

internal enum MusicCloudLightLayout
{
    Peripheral,
    PerKeyKeyboard,
    SingleZone
}

internal readonly record struct MusicCloudLightFrame(Vector2 Center, float Glow, float PulseStrength, double PulseAge, double WaveAge)
{
    internal const double PulseDuration = 0.74;
    internal const double WaveDuration = 1.60;
    internal const double SettleDuration = 0.52;

    internal static MusicCloudLightFrame Sample(Vector2 origin, float illumination, float tension,
        float pulseStrength, double pulseAge, double burstAge)
    {
        var center = Vector2.Clamp(origin / (float)(MusicSuggestionPull.Side / 2), new(-0.7f), new(0.7f));
        var glow = Math.Clamp((illumination - 0.42f) / 0.58f, 0, 1) * (0.25f + 0.40f * tension);
        return new(center, glow, pulseStrength, pulseAge, burstAge - MusicCloudShockwave.Delay);
    }

    internal MusicCloudLightSample Resolve(MusicCloudLightLayout layout)
    {
        var pulse = PulseAge < 0 ? 0 : layout switch
        {
            MusicCloudLightLayout.SingleZone => PulseStrength * Envelope(PulseAge, 0.25, PulseDuration, 0.10f),
            MusicCloudLightLayout.PerKeyKeyboard => PulseStrength * Envelope(PulseAge, 0.15, 0.58, 0.28f),
            _ => PulseAge < 0.18 ? PulseStrength * (float)Math.Exp(-14 * PulseAge) : 0
        };

        if (layout == MusicCloudLightLayout.SingleZone)
        {
            var wash = Envelope(WaveAge, 0.40, WaveDuration, 0);
            return new(Center, Glow, pulse, 0, wash, 0);
        }

        if (layout == MusicCloudLightLayout.PerKeyKeyboard)
        {
            var wave = Envelope(WaveAge, 0.19, WaveDuration, 0);
            // Normalize to the far corner from the grab point so an off-center wave
            // reaches the opposite side while it still has enough light to be seen.
            var reach = (Vector2.Abs(Center) + Vector2.One).Length();
            var progress = Math.Clamp(WaveAge / 1.18, 0, 1);
            var radius = wave > 0 ? reach * (1 - (float)Math.Pow(1 - progress, 1.25)) : 0;
            return new(Center, Glow, pulse, radius, wave, 7.5f);
        }

        var gain = WaveAge is >= 0 and < MusicCloudShockwave.Duration ? (float)MusicCloudShockwave.Gain(WaveAge) : 0;
        var waveRadius = gain > 0 ? (float)MusicCloudShockwave.Radius(WaveAge) / 100 : 0;
        return new(Center, Glow, pulse, waveRadius, gain, 21);
    }

    private static float Envelope(double age, double attack, double duration, float onset)
    {
        if (age < 0 || age >= duration) return 0;
        if (age < attack) return onset + (1 - onset) * (float)MusicCloudBurst.Smooth(age / attack);
        return 1 - (float)MusicCloudBurst.Smooth((age - attack) / (duration - attack));
    }
}

internal readonly record struct MusicCloudLightSample(
    Vector2 Center, float Glow, float Pulse, float WaveRadius, float WaveGain, float WaveWidth)
{
    internal float BrightnessAt(Vector2 point, bool spatial)
    {
        if (!spatial || WaveWidth == 0)
            return Math.Clamp(Pulse * 0.55f + WaveGain * 0.50f - Glow * 0.28f, -0.25f, 0.85f);

        var distance = Vector2.Distance(point, Center);
        var halo = Glow * MathF.Exp(-3.2f * distance * distance);
        var shell = distance - WaveRadius;
        var ring = WaveGain * MathF.Exp(-WaveWidth * shell * shell);
        var shadow = distance - 0.60f;
        var shade = Glow * 0.30f * MathF.Exp(-1.3f * shadow * shadow);
        return Math.Clamp(halo + ring * 0.76f + Pulse * (0.23f + 0.53f * MathF.Exp(-8 * distance * distance)) - shade,
            -0.25f, 0.9f);
    }
}

internal struct MusicCloudLightCadence
{
    private long _nextFrame;
    private long _lastFrame;

    internal bool TrySubmit(long milliseconds, MusicCloudLightLayout layout, out float seconds)
    {
        seconds = 0;
        if (milliseconds < _nextFrame) return false;
        var interval = layout switch
        {
            MusicCloudLightLayout.SingleZone => 110,
            MusicCloudLightLayout.PerKeyKeyboard => 50,
            _ => 33
        };
        seconds = _nextFrame == 0 ? 0.025f : Math.Min(milliseconds - _lastFrame, 140) / 1000f;
        _lastFrame = milliseconds;
        _nextFrame = milliseconds + interval;
        return true;
    }

    internal static float Blend(float previous, float target, float seconds, MusicCloudLightLayout layout)
    {
        if (layout == MusicCloudLightLayout.Peripheral) return target;
        var rising = Math.Abs(target) > Math.Abs(previous) && target * previous >= 0;
        var response = layout == MusicCloudLightLayout.SingleZone
            ? (rising ? 0.22f : 0.31f)
            : (rising ? 0.135f : 0.225f);
        var change = (target - previous) * (1 - MathF.Exp(-seconds / response));
        var step = seconds * (layout == MusicCloudLightLayout.SingleZone ? 0.53f : 0.86f);
        return previous + Math.Clamp(change, -step, step);
    }
}

internal static class MusicCloudShockwave
{
    internal const double Delay = 0.255;
    internal const double Duration = 0.92;
    internal static double Radius(double age) => 6 + 150 * (1 - Math.Exp(-3.5 * age));
    internal static double Gain(double age) => Math.Exp(-4.3 * age);
}
