using Mizon.Windows.Common;

internal static class MusicSuggestionSoundTests
{
    internal static void Run(Action<bool, string> check)
    {
        const int Rate = 48_000;
        var samples = new float[Rate / 20 * MusicSuggestionSynth.Channels];

        float Peak(MusicSuggestionSynth sound, double time)
        {
            sound.Render(samples, Rate, time);
            var peak = 0f;
            for (var index = 0; index < samples.Length; index += MusicSuggestionSynth.Channels)
            {
                var left = samples[index];
                var right = samples[index + 1];
                var magnitude = MathF.Sqrt(left * left + right * right);
                if (!float.IsFinite(magnitude) || magnitude > 0.32001f)
                    throw new InvalidOperationException("The firework effect exceeded its bounded output.");
                peak = MathF.Max(peak, magnitude);
            }
            return peak;
        }

        var sound = new MusicSuggestionSynth();
        check(Peak(sound, 0) == 0, "The idle cloud is silent.");

        var smallPull = new MusicSuggestionSynth();
        smallPull.SetPull(0.16f, 0, 0.2f);
        sound.SetPull(0.96f, 0.85f, 0.8f);
        check(Peak(sound, 0.06) > Peak(smallPull, 0.06) * 2, "Stretch, size and motion make the fuse more energetic.");
        CheckMotionParameter(0.9f, 0.2f, "Speed affects the sound at the same stretch.");
        CheckMotionParameter(0, 0.9f, "Cloud size affects the sound at the same stretch.");

        var tear = new MusicSuggestionSynth();
        tear.Play(MusicSuggestionSoundCue.Tear, 1, 1);
        check(Peak(tear, 0.90) == 0 && Peak(tear, 1) > 0.09f, "The tear starts on its event, never before it.");
        check(Peak(tear, 1.29) > Peak(tear, 1.20) * 1.6f, "The delayed crackle follows the visual shockwave.");
        check(Peak(tear, 1.81) == 0, "The fireworks stop emitting when the tear tail ends.");

        foreach (var cue in new[] { MusicSuggestionSoundCue.Grab, MusicSuggestionSoundCue.Release,
                     MusicSuggestionSoundCue.Arrive, MusicSuggestionSoundCue.Next, MusicSuggestionSoundCue.Dismiss })
        {
            sound.Reset();
            sound.Play(cue, 2, 0.70f);
            check(Peak(sound, 2) > 0.01f, $"{cue} produces its own transient.");
            check(Peak(sound, 2.52) == 0, $"{cue} does not replay a stale transient.");
        }

        sound.SetPull(1, 1, 1);
        sound.Play(MusicSuggestionSoundCue.Tear, 3, 1);
        sound.Reset();
        check(Peak(sound, 3) == 0, "Cancellation clears both the fuse and the pending tear.");

        var centered = new MusicSuggestionSynth();
        var panned = new MusicSuggestionSynth();
        centered.SetPull(0.65f, 0.5f, 0.7f);
        panned.SetPull(0.65f, 0.5f, 0.7f);
        panned.SetPan(-1);
        var center = ChannelPower(centered, 4);
        var transition = ChannelPower(panned, 4);
        check(center.Left == center.Right, "Direct activation has equal left and right gain.");
        check(Math.Abs(transition.Left + transition.Right - center.Left - center.Right) < 0.0001,
            "Panning preserves total power for the same generated signal.");
        var left = ChannelPower(panned, 4.05);
        check(left.Left > 8 * left.Right, "Pulling left emphasizes the left channel.");
        panned.SetPan(1);
        ChannelPower(panned, 4.10);
        var right = ChannelPower(panned, 4.15);
        check(right.Right > 8 * right.Left, "Reversing the pull moves the same sound to the right.");
        panned.SetPan(0.45f);
        ChannelPower(panned, 4.20);
        var partial = ChannelPower(panned, 4.25);
        check(partial.Right > partial.Left && partial.Right < 4 * partial.Left,
            "A partial pull produces intermediate balance.");
        panned.SetPan(1);
        ChannelPower(panned, 4.30);
        panned.Play(MusicSuggestionSoundCue.Release, 4.35, 0.85f);
        var release = ChannelPower(panned, 4.35);
        for (var frame = 1; frame < 7; frame++) ChannelPower(panned, 4.35 + frame * 0.05);
        var returned = ChannelPower(panned, 4.70);
        check(release.Right > 5 * release.Left && returned.Right < 3 * returned.Left,
            "The release starts on the same side and returns toward center.");

        (double Left, double Right) ChannelPower(MusicSuggestionSynth synth, double time)
        {
            synth.Render(samples, Rate, time);
            double left = 0;
            double right = 0;
            for (var index = 0; index < samples.Length; index += MusicSuggestionSynth.Channels)
            {
                left += samples[index] * samples[index];
                right += samples[index + 1] * samples[index + 1];
            }
            return (left, right);
        }

        void CheckMotionParameter(float speed, float size, string message)
        {
            var baseline = new MusicSuggestionSynth();
            var changed = new MusicSuggestionSynth();
            baseline.SetPull(0.40f, 0, 0.2f);
            changed.SetPull(0.40f, speed, size);
            check(Peak(changed, 0.06) > Peak(baseline, 0.06) * 1.08f, message);
        }
    }
}
