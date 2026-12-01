using Mizon.Windows.Common;
using System.Numerics;

internal static class MusicCloudTests
{
    internal static void Run(Action<bool, string> check)
    {
        VerifyFrameGate(check);
        VerifyPressAndReturn(check);
        VerifyDelayedFilaments(check);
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
