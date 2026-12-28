using Mizon.Windows.Features.Music.Suggestions;
using System.Numerics;

internal static class MusicCloudTests
{
    internal static void Run(Action<bool, string> check)
    {
        VerifyFrameCadence(check);
        VerifyParticleExpiry(check);
        VerifyFrameGate(check);
        VerifyPressAndReturn(check);
        VerifyDelayedFilaments(check);
        VerifyBurstReuse(check);
        VerifyFeedback(check);
        VerifyLights(check);
        VerifyRecovery(check);
    }

    private static void VerifyFrameCadence(Action<bool, string> check)
    {
        foreach (var refresh in new[] { 30, 60, 90, 120, 144, 165, 240 })
        {
            var clock = new MusicCloudFrameCadence();
            var accepted = 0;
            for (var i = 0; i < refresh * 2; i++)
            {
                var now = 100 + (double)i / refresh;
                if (clock.TrySchedule(now)) accepted++;
                check(!clock.TrySchedule(now), "Duplicate callbacks cannot enqueue two frames.");
            }
            check(accepted == 2 * Math.Min(refresh, 60), "Presentation keeps the original animation budget.");
            check(clock.TrySchedule(110) && !clock.TrySchedule(110.001) && clock.TrySchedule(110.017),
                "A stalled dispatcher resumes with a live sample and no catch-up work.");
            check(clock.TrySchedule(0) && !clock.TrySchedule(0), "Resetting the compositor clock cannot stall rendering.");
            clock = default;
            check(clock.TrySchedule(110.018), "A reattached surface can paint immediately.");
        }
    }

    private static void VerifyParticleExpiry(Action<bool, string> check)
    {
        var activity = new MusicCloudActivity();
        Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
        MusicCloudProjection.Project(dots, 10, -1, default, -1, null);
        Span<Vector3> rests = stackalloc Vector3[dots.Length];
        var previous = new List<MusicCloudActivity.Mote>();
        var expired = 0;
        for (var frame = 0; frame < 180; frame++)
        {
            var now = 10 + frame / 60d;
            activity.Motion.Advance(now, frame < 60 ? 1 : 0, Vector2.Zero, rests);
            activity.Advance(now, -1, default, default, null, dots);
            var index = 0;
            foreach (var mote in previous)
            {
                if (now - mote.Birth >= mote.Life) expired++;
                else check(activity.Motes[index++] == mote, "Survivors keep their original draw order before new arrivals.");
            }
            previous.Clear();
            foreach (ref readonly var mote in activity.Motes) previous.Add(mote);
        }
        check(expired > 300 && activity.Motes.IsEmpty, "A sustained pull expires every particle after release.");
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
        const MusicCloudLightLayout keyboard = MusicCloudLightLayout.PerKeyKeyboard;
        const MusicCloudLightLayout oneZone = MusicCloudLightLayout.SingleZone;
        const MusicCloudLightLayout peripheral = MusicCloudLightLayout.Peripheral;
        var shade = MusicCloudLightFrame.Sample(new(28, 0), 1, 0.9f, 0, -1, -1).Resolve(keyboard);
        check(shade.BrightnessAt(new(0.5f, 0), true) > shade.BrightnessAt(new(-0.5f, 0), true)
            && shade.BrightnessAt(new(-1, 0), true) < 0,
            "The glow follows the drag and casts a softer shadow on LEDs away from it.");

        var preBurst = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, -1, MusicCloudShockwave.Delay - 0.01);
        var near = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, -1, MusicCloudShockwave.Delay + 0.19);
        var far = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0, -1, MusicCloudShockwave.Delay + 0.90);
        var nearKeys = near.Resolve(keyboard);
        var farKeys = far.Resolve(keyboard);
        check(preBurst.Resolve(keyboard).WaveGain == 0 && preBurst.Resolve(oneZone).WaveGain == 0
            && nearKeys.WaveRadius < farKeys.WaveRadius
            && nearKeys.BrightnessAt(new(0.2f, 0), true) > nearKeys.BrightnessAt(new(1, 0), true)
            && farKeys.BrightnessAt(new(1, 0), true) > farKeys.BrightnessAt(new(0.2f, 0), true),
            "The keyboard ring starts on the visual trigger and moves outward over a readable interval.");
        check(nearKeys.WaveWidth < near.Resolve(peripheral).WaveWidth
            && farKeys.WaveRadius < far.Resolve(peripheral).WaveRadius,
            "The per-key wave has a broader, slower front than the peripheral wave.");
        var diagonal = MusicCloudLightFrame.Sample(new(42, -42), 0.42f, 0, 0, -1,
            MusicCloudShockwave.Delay + 1.05).Resolve(keyboard);
        check(diagonal.BrightnessAt(new(-1, 1), true) > 0.12f
            && diagonal.BrightnessAt(new(-1, 1), true) > diagonal.BrightnessAt(diagonal.Center, true),
            "An off-center tear sends the visible wave to the far end of the keyboard.");

        var start = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0.8f, 0, -1).Resolve(oneZone);
        var peak = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0.8f, 0.25, -1).Resolve(oneZone);
        var tail = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0.8f, 0.54, -1).Resolve(oneZone);
        check(start.Pulse < peak.Pulse && tail.Pulse < peak.Pulse && tail.Pulse > start.Pulse
            && peak.BrightnessAt(new(-1, 0), false) == peak.BrightnessAt(new(1, 0), false),
            "One-zone keyboards ramp up and fade over successive device frames.");
        var completed = MusicCloudLightFrame.Sample(Vector2.Zero, 0.42f, 0, 0.8f, MusicCloudLightFrame.PulseDuration + 0.01,
            MusicCloudShockwave.Delay + MusicCloudLightFrame.WaveDuration + 0.01);
        check(completed.Resolve(keyboard).BrightnessAt(Vector2.Zero, true) == 0
            && completed.Resolve(oneZone).BrightnessAt(Vector2.Zero, false) == 0,
            "After the final phase there is no additional color or brightness.");

        var keys = new MusicCloudLightCadence();
        var zone = new MusicCloudLightCadence();
        check(keys.TrySubmit(0, keyboard, out _) && zone.TrySubmit(0, oneZone, out _)
            && !keys.TrySubmit(49, keyboard, out _) && keys.TrySubmit(50, keyboard, out _)
            && !zone.TrySubmit(109, oneZone, out _) && zone.TrySubmit(110, oneZone, out _),
            "Each keyboard controller enforces its cadence independently.");
        check(!zone.TrySubmit(111, oneZone, out _) && zone.TrySubmit(700, oneZone, out var elapsed)
            && elapsed == 0.14f && !zone.TrySubmit(701, oneZone, out _),
            "Late updates consume the newest sample without replaying a backlog or jumping to its gain.");

        var initial = MusicCloudLightCadence.Blend(0, 0.8f, 0.05f, keyboard);
        var brighter = MusicCloudLightCadence.Blend(initial, 0.8f, 0.05f, keyboard);
        var falling = MusicCloudLightCadence.Blend(brighter, 0, 0.05f, keyboard);
        check(initial is > 0 and < 0.3f && brighter > initial && brighter < 0.8f && falling > 0 && falling < brighter,
            "The same RGB key ramps up and fades through intermediate gains.");
        var stationary = MusicCloudLightCadence.Blend(0, 0.8f, 0.05f, oneZone);
        check(stationary < initial && MusicCloudLightCadence.Blend(0, 0.8f, 0.05f, peripheral) == 0.8f,
            "The single-zone envelope is more gradual and the fast peripheral can follow immediately.");
        var limited = MusicCloudLightCadence.Blend(0, 0.9f, 0.14f, oneZone);
        check(limited <= 0.075f && MusicCloudLightCadence.Blend(limited, -0.25f, 0.14f, oneZone) >= 0,
            "A slow controller limits the size of one update even for skipped frames or a reversal.");
    }

    private static void VerifyRecovery(Action<bool, string> check)
    {
        var collapse = MusicSuggestionPull.CollapseSeconds;
        var before = MusicCloudRecovery.Compression(collapse - 0.001);
        var after = MusicCloudRecovery.Compression(collapse + 0.001);
        check(Math.Abs(before - after) < 0.001 && before > 0.999 && after > 0.999,
            "The field radius is continuous as the suggestions card opens.");
        check(MusicCloudRecovery.Compression(collapse + 0.18) > MusicCloudRecovery.Compression(collapse + 0.4)
            && MusicCloudRecovery.Compression(collapse + 0.4) > 0
            && MusicCloudRecovery.Compression(collapse + 0.65) == 0,
            "The compressed field eases back to its idle orbit over successive frames.");
        check(MusicCloudRecovery.BurstOpacity(1.46) > MusicCloudRecovery.BurstOpacity(1.78)
            && MusicCloudRecovery.BurstOpacity(MusicSuggestionPull.BurstSeconds - 0.005) < 0.001
            && MusicCloudRecovery.BurstOpacity(MusicSuggestionPull.BurstSeconds) == 0,
            "Returning motes reach zero opacity before the burst surface is removed.");
    }

    private static void VerifyFrameGate(Action<bool, string> check)
    {
        var gate = new MusicCloudTearGate();
        const float formerDistance = 183.744f;
        var shorterPull = MusicSuggestionPull.FromTranslation(new(formerDistance, 0));
        check(Math.Abs(shorterPull.Strength - 2d / 3) < 0.00001
            && MusicSuggestionPull.FromTranslation(new(275, 0)).Strength < 1
            && MusicSuggestionPull.FromTranslation(new(276, 0)).Strength == 1,
            "The trigger needs one and a half times the former pointer travel.");
        gate.Begin(0);
        gate.Update(shorterPull.Strength, 0.02);
        check(!gate.TrySample(0.04), "Holding at the former threshold stays in the pull state.");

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
        check(motion.Grabbed == selected && motion.Energy == 0.5 && motion.Impacts.Length == 1,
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
        check(motion.Grabbed < 0 && motion.Impacts.IsEmpty && motion.Energy == 0,
            "Reset clears physics and charged impacts.");
    }

    private static void VerifyBurstReuse(Action<bool, string> check)
    {
        var source = new MusicCloudActivity();
        var reference = new MusicCloudActivity();
        Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
        MusicCloudProjection.Project(dots, 15, -1, default, -1, null);
        var pointer = new Vector2(220, -146);
        var burst = new MusicCloudBurst(pointer, dots, source);
        _ = new MusicCloudBurst(pointer, dots, reference);
        burst.Step(0.35, dots, pointer);
        check(!burst.TryRestart(null, dots, source), "A burst with a different trail layout requires fresh storage.");
        check(burst.TryRestart(-pointer, dots, source), "The next pull can reuse the existing particle buffers.");
        var fresh = new MusicCloudBurst(-pointer, dots, reference);
        check(burst.Age == 0 && burst.ImpactNode == fresh.ImpactNode, "Reusing storage resets the clock and keeps the seed sequence.");
        for (var frame = 1; frame <= 90; frame++)
        {
            burst.Step(frame / 60d, dots, -pointer);
            fresh.Step(frame / 60d, dots, -pointer);
            check(burst.Motes.SequenceEqual(fresh.Motes) && burst.Filaments.SequenceEqual(fresh.Filaments),
                "A reused burst follows the same simulation as a newly allocated one.");
            for (var i = 0; i < burst.Filaments.Length; i++)
                for (var step = 0; step < burst.Filaments[i].Samples; step++)
                    check(burst.TrailPoint(i, step) == fresh.TrailPoint(i, step), "Only the new pointer's trail is visible.");
        }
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
