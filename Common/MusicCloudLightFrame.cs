using System;
using System.Numerics;

namespace Mizon.Windows.Common;

internal readonly record struct MusicCloudLightFrame(Vector2 Center, float Glow, float Pulse, float WaveRadius, float WaveGain)
{
    internal static MusicCloudLightFrame Sample(Vector2 origin, float illumination, float tension, float pulse, double burstAge)
    {
        var center = Vector2.Clamp(origin / (float)(MusicSuggestionPull.Side / 2), new(-0.7f), new(0.7f));
        var age = burstAge - MusicCloudShockwave.Delay;
        var waveGain = age is >= 0 and < MusicCloudShockwave.Duration ? (float)MusicCloudShockwave.Gain(age) : 0;
        var radius = waveGain > 0 ? (float)MusicCloudShockwave.Radius(age) / 100 : 0;
        var glow = Math.Clamp((illumination - 0.42f) / 0.58f, 0, 1) * (0.25f + 0.40f * tension);
        return new(center, glow, pulse, radius, waveGain);
    }

    internal float BrightnessAt(Vector2 point, bool spatial)
    {
        if (!spatial) return Math.Clamp(Pulse * 0.65f + WaveGain * 0.60f - Glow * 0.28f, -0.25f, 0.85f);
        var distance = Vector2.Distance(point, Center);
        var halo = Glow * MathF.Exp(-3.2f * distance * distance);
        var shell = distance - WaveRadius;
        var ring = WaveGain * MathF.Exp(-21 * shell * shell);
        var shadow = distance - 0.60f;
        var shade = Glow * 0.30f * MathF.Exp(-1.3f * shadow * shadow);
        return Math.Clamp(halo + ring * 0.76f + Pulse * (0.23f + 0.53f * MathF.Exp(-8 * distance * distance)) - shade,
            -0.25f, 0.9f);
    }
}

internal static class MusicCloudShockwave
{
    internal const double Delay = 0.255;
    internal const double Duration = 0.92;
    internal static double Radius(double age) => 6 + 150 * (1 - Math.Exp(-3.5 * age));
    internal static double Gain(double age) => Math.Exp(-4.3 * age);
}
