using System;
using System.Numerics;

namespace Mizon.Windows.Common;

internal enum MusicCloudLightLayout
{
    Peripheral,
    PerKeyKeyboard,
    SingleZone
}

internal readonly record struct MusicCloudLightFrame(Vector2 Center, float Glow, float PulseStrength, double PulseAge, double WaveAge)
{
    internal const double PulseDuration = 0.48;
    internal const double WaveDuration = 1.15;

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
            MusicCloudLightLayout.SingleZone => PulseStrength * Envelope(PulseAge, 0.14, PulseDuration, 0.28f),
            MusicCloudLightLayout.PerKeyKeyboard => PulseStrength * Envelope(PulseAge, 0.07, 0.32, 0.52f),
            _ => PulseAge < 0.18 ? PulseStrength * (float)Math.Exp(-14 * PulseAge) : 0
        };

        if (layout == MusicCloudLightLayout.SingleZone)
        {
            var wash = Envelope(WaveAge, 0.22, WaveDuration, 0.10f);
            return new(Center, Glow, pulse, 0, wash, 0);
        }

        if (layout == MusicCloudLightLayout.PerKeyKeyboard)
        {
            var wave = Envelope(WaveAge, 0.085, WaveDuration, 0.50f);
            // Normalize to the far corner from the grab point so an off-center wave
            // reaches the opposite side while it still has enough light to be seen.
            var reach = (Vector2.Abs(Center) + Vector2.One).Length();
            var progress = Math.Clamp(WaveAge / 0.84, 0, 1);
            var radius = wave > 0 ? reach * (1 - (float)Math.Pow(1 - progress, 1.25)) : 0;
            return new(Center, Glow, pulse, radius, wave, 9.0f);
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

    internal bool TrySubmit(long milliseconds, MusicCloudLightLayout layout)
    {
        if (milliseconds < _nextFrame) return false;
        _nextFrame = milliseconds + (layout switch
        {
            MusicCloudLightLayout.SingleZone => 90,
            MusicCloudLightLayout.PerKeyKeyboard => 40,
            _ => 33
        });
        return true;
    }
}

internal static class MusicCloudShockwave
{
    internal const double Delay = 0.255;
    internal const double Duration = 0.92;
    internal static double Radius(double age) => 6 + 150 * (1 - Math.Exp(-3.5 * age));
    internal static double Gain(double age) => Math.Exp(-4.3 * age);
}
