using Microsoft.UI.Composition;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Playback;

internal static class CoverWaveformSpring
{
    internal static void Apply(Visual visual, ref SpringVector3NaturalMotionAnimation? spring, float intensity)
    {
        if (spring is null)
        {
            spring = visual.Compositor.CreateSpringVector3Animation();
            spring.Target = "Scale";
            spring.DampingRatio = 0.01f;
            spring.Period = TimeSpan.FromMilliseconds(5);
        }

        spring.FinalValue = new Vector3(1f + Math.Clamp(intensity, 0f, 1f) * 0.10f);
        visual.StartAnimation("Scale", spring);
    }
}
