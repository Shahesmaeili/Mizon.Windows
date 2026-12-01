using Mizon.Windows.Common;
using System.Numerics;

internal static class MusicCloudTests
{
    internal static void Run(Action<bool, string> check)
    {
        VerifyFrameGate(check);
        VerifyPressAndReturn(check);
        VerifyDelayedFilaments(check);
        VerifyFeedback(check);
        VerifyLights(check);
    }

    private static void VerifyFeedback(Action<bool, string> check)
    {
        var feedback = new MusicSuggestionFeedback();
        check(feedback.Begin(0) == MusicSuggestionPulse.Alignment, "Press plays a Mac alignment tap.");
        check(feedback.Move(0.45, 0.1) == MusicSuggestionPulse.Alignment && feedback.Hold(2) == MusicSuggestionPulse.None,
            "At 45 percent the step can tick while the held pointer remains silent.");
        check(feedback.Move(0.5, 2.1) == MusicSuggestionPulse.Alignment
            && feedback.Hold(2.47) == MusicSuggestionPulse.None
            && feedback.Hold(2.50) == MusicSuggestionPulse.Generic
            && feedback.Hold(2.52) == MusicSuggestionPulse.None
            && feedback.Hold(2.90) == MusicSuggestionPulse.Generic,
            "A half-strength hold repeats at the Mac interval without new movement.");
        check(feedback.Move(0.95, 3) == MusicSuggestionPulse.Alignment
            && feedback.Hold(3.10) == MusicSuggestionPulse.None
            && feedback.Hold(3.12) == MusicSuggestionPulse.Generic,
            "Near the threshold, the hold ticks faster.");
        feedback.Begin(0);
        check(feedback.Move(0.7, 0.02) == MusicSuggestionPulse.None
            && feedback.Move(0.7, 0.04) == MusicSuggestionPulse.None
            && feedback.Move(0.6, 0.05) == MusicSuggestionPulse.Alignment
            && feedback.Move(0.8, 0.1) == MusicSuggestionPulse.Alignment,
            "Movement ticks in both directions and remembers steps suppressed by the 30 ms cooldown.");
        check(feedback.End() == MusicSuggestionPulse.Generic && feedback.Hold(10) == MusicSuggestionPulse.None,
            "Short release plays one pulse and clears the held feedback.");
        feedback.Begin(0);
        check(feedback.Move(0.15, 0.3) == MusicSuggestionPulse.None && feedback.End() == MusicSuggestionPulse.None,
            "A release at the lower boundary has no extra tap.");
        feedback.Begin(0);
        feedback.Move(1, 0.3);
        check(feedback.Hold(0.8) == MusicSuggestionPulse.None
            && feedback.Tear(1) == MusicSuggestionPulse.LevelChange
            && feedback.Hold(2) == MusicSuggestionPulse.None && feedback.End() == MusicSuggestionPulse.None,
            "A confirmed tear plays once, suppresses the hold and leaves release silent.");
        feedback.Begin(0);
        feedback.Move(0.8, 0.5);
        feedback = default;
        check(feedback.Hold(2) == MusicSuggestionPulse.None && feedback.End() == MusicSuggestionPulse.None,
            "Cancel drops feedback without sending release or later pulses.");
    }

    private static void VerifyLights(Action<bool, string> check)
    {
        var shade = MusicCloudLightFrame.Sample(new(28, 0), 1, 0.9f, 0, -1);
        check(shade.BrightnessAt(new(0.5f, 0), true) > shade.BrightnessAt(new(-0.5f, 0), true)
            && shade.BrightnessAt(new(-1, 0), true) < 0,
            "The glow follows the drag and casts a softer shadow on LEDs away from it.");
        var preBurst = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, MusicCloudShockwave.Delay - 0.01);
        var near = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, MusicCloudShockwave.Delay + 0.02);
        var far = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, MusicCloudShockwave.Delay + 0.26);
        check(preBurst.WaveGain == 0 && near.WaveRadius < far.WaveRadius
            && near.BrightnessAt(new(0.2f, 0), true) > near.BrightnessAt(new(1, 0), true)
            && far.BrightnessAt(new(1, 0), true) > far.BrightnessAt(new(0.2f, 0), true),
            "The LED ring starts on the visual shockwave clock and travels outward.");
        var oneZone = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0.8f, -1);
        check(oneZone.BrightnessAt(new(-1, 0), false) == oneZone.BrightnessAt(new(1, 0), false)
            && oneZone.BrightnessAt(Vector2.Zero, false) > 0.5f,
            "A single-zone device plays the same pulse without relying on spatial coordinates.");
        var completed = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0,
            MusicCloudShockwave.Delay + MusicCloudShockwave.Duration + 0.01);
        check(completed.BrightnessAt(Vector2.Zero, true) == 0 && completed.BrightnessAt(Vector2.Zero, false) == 0,
            "After the final phase there is no additional color or brightness.");
    }

    private static void VerifyFrameGate(Action<bool, string> check)
    {
        var gate = new MusicCloudTearGate();
        gate.Begin(1);
        gate.Update(1, 1.029);
        check(!gate.TrySample(1.02), "A stale display tick cannot sample a newer pointer crossing.");
        gate.End();
        check(!gate.TrySample(1.032), "A 109%-style fast release before the next display frame never tears the cloud.");

        gate.Begin(2);
        gate.Update(1, 2.013);
        gate.Update(0.94, 2.016);
        check(!gate.TrySample(2.017), "Retreating to 94% between frames cancels a crossing.");
        gate.Update(1, 2.025);
        check(!gate.TrySample(2.017), "Dispatching the same frame twice cannot arm.");
        check(gate.TrySample(2.033) && !gate.TrySample(2.050), "A held crossing tears once on its first live frame.");
    }

    private static void VerifyPressAndReturn(Action<bool, string> check)
    {
        var motion = new MusicCloudDynamics();
        Span<Vector3> rests = stackalloc Vector3[MusicCloudProjection.Count];
        Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
        MusicCloudProjection.Project(dots, 1, -1, default, -1, motion);
        var selected = MusicCloudProjection.FindNode(Vector2.Zero, 1, motion);
        check(selected >= 0, "A pointer on the cluster can pick a projected neuron.");
        motion.BeginGrab(selected, dots[selected].Point, 1);
        check(motion.Grabbed == selected && motion.Energy == 0.5 && motion.Impacts.Count == 1,
            "Pressing without moving lights the cloud and starts an impulse.");

        for (var frame = 1; frame <= 45; frame++)
            motion.Advance(1 + frame / 60d, 0.8, new(40, -8), rests);
        check(motion.Tension is > 0.76 and < 0.81 && motion.OrbitWarp > 0.1,
            "A held graded pull continuously builds tension and speeds up the orbit.");
        MusicCloudProjection.Project(dots, 1.75, selected, new(40, -8), -1, motion);
        var held = dots[selected].Point;
        motion.Release(1.75, new(new(40, -8), new(15, 3)));
        MusicCloudProjection.Project(dots, 1.75, -1, default, -1, motion);
        check(motion.IsReturning(1.76) && Vector2.Distance(held, dots[selected].Point) < 3,
            "Release transfers the tip position and spring velocity into the return simulation.");
        motion.Advance(1.766, 0, default, rests);
        MusicCloudProjection.Project(dots, 1.766, -1, default, -1, motion);
        var returningPoint = dots[selected].Point;
        check(MusicCloudProjection.FindNode(returningPoint, 1.766, motion) == selected,
            "Picking during the return uses the rendered positions, including dynamic offsets.");
        motion.BeginGrab(selected, returningPoint, 1.766);
        check(motion.Grabbed == selected && !motion.IsReturning(1.767),
            "Regrabbing a returning neuron pins it to the newly rendered position.");
        motion.Reset();
        check(motion.Grabbed < 0 && motion.Impacts.Count == 0 && motion.Energy == 0,
            "Reset clears physics and charged impacts.");
    }

    private static void VerifyDelayedFilaments(Action<bool, string> check)
    {
        var activity = new MusicCloudActivity();
        Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
        MusicCloudProjection.Project(dots, 4, -1, default, -1, null);
        var a = new Vector2(158, 108);
        var b = new Vector2(176, 113);
        var burst = new MusicCloudBurst(a, dots, activity);
        check(burst.Filaments.Length == 150 && burst.Motes.Length == 800,
            "Burst and trail counts are bounded by the matching Mac defaults.");

        burst.Step(0.04, dots, a);
        var early = 0;
        var late = 0;
        for (var index = 0; index < burst.Filaments.Length; index++)
        {
            if (burst.Filaments[index].Samples == 0) continue;
            early++;
            check(burst.TrailPoint(index, 0) == a, "Early strands begin at the pointer sampled on launch.");
        }
        burst.Step(0.10, dots, b);
        for (var index = 0; index < burst.Filaments.Length; index++)
        {
            ref readonly var filament = ref burst.Filaments[index];
            if (filament.Start <= 0.04 || filament.Samples == 0) continue;
            late++;
            check(burst.TrailPoint(index, 0) == b, "Delayed strands launch from the new raw pointer.");
        }
        check(early > 0 && late > 0, "The same burst launches both early and delayed strands.");
        check(new MusicCloudBurst(null, dots, activity).Filaments.IsEmpty, "A burst without a pointer has no orbital strands.");
    }
}
