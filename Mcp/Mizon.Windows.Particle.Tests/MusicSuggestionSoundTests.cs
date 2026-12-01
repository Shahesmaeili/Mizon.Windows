using Mizon.Windows.Common;

internal static class MusicSuggestionSoundTests
{
    internal static void Run(Action<bool, string> check)
    {
        const int Rate = 48_000;
        var samples = new float[Rate / 20];

        float Peak(MusicSuggestionSynth sound, double time)
        {
            sound.Render(samples, Rate, time);
            var peak = 0f;
            foreach (var sample in samples)
            {
                if (!float.IsFinite(sample) || MathF.Abs(sample) > 0.32f)
                    throw new InvalidOperationException("The firework effect exceeded its bounded output.");
                peak = MathF.Max(peak, MathF.Abs(sample));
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
