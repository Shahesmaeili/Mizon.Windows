using System.Numerics;
using Mizon.Windows.Services;

internal static class StereoFidelityChecks
{
    internal static void Run()
    {
        var buffer = new SpatialStereoBuffer(480);
        var samples = new float[960];
        double worstDb = 0;
        foreach (var degrees in new[] { -89, -65, -45, -25, -23, -15, -12, -1, 0, 1, 12, 15, 23, 25, 45, 65, 89 })
        foreach (var hz in new[] { 100, 1000, 4000, 12000, 18000, 20000 })
        foreach (var channel in new[] { 0, 1 })
        {
            var yaw = degrees * MathF.PI / 180;
            var target = SpatialStereoBuffer.GetEarCues(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
            buffer.Clear();
            double power = 0;
            // Each block has an integer number of tone cycles. Measure the held
            // pose after both the gain ramp and interpolation history settle.
            for (var block = 0; block < 2; block++)
            {
                Array.Clear(samples);
                for (var i = 0; i < 480; i++)
                    samples[2 * i + channel] = .8f * (float)Math.Sin(i * Math.Tau * hz / 48000);
                buffer.ApplyEarCues(samples, target);
            }
            for (var i = 0; i < 480; i++)
            {
                if (samples[2 * i + 1 - channel] != 0)
                    throw new InvalidDataException("A hard-panned channel leaked into the opposite ear.");
                power += (double)samples[2 * i + channel] * samples[2 * i + channel];
            }
            var far = degrees > 0 && channel == 1 || degrees < 0 && channel == 0;
            var expected = far ? 1 - .68 * Math.Abs(Math.Sin(yaw)) : 1;
            var db = 20 * Math.Log10(Math.Sqrt(power / 480 * 2) / (.8 * expected));
            worstDb = Math.Max(worstDb, Math.Abs(db));
            if (Math.Abs(db) > .05)
                throw new InvalidDataException($"Turn {degrees} deg, channel {channel}, {hz} Hz deviates {db:F3} dB from its intended gain.");
        }

        // At fixed lateral displacement, pitch, roll and a source behind the
        // head must remain distinguishable in the rendered waveform itself.
        float[] Impulse(float yaw, float pitch, float roll)
        {
            var rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);
            var cues = SpatialStereoBuffer.GetEarCues(rotation);
            buffer.Clear();
            Array.Clear(samples);
            buffer.ApplyEarCues(samples, cues);
            samples[0] = samples[1] = 1;
            buffer.ApplyEarCues(samples, cues);
            return samples[..128];
        }
        var front = Impulse(0, 0, 0);
        var behind = Impulse(MathF.PI, 0, 0);
        var up = Impulse(0, .4f, 0);
        var down = Impulse(0, -.4f, 0);
        var tilted = Impulse(0, 0, .4f);
        if (front.Zip(behind, (a, b) => MathF.Abs(a - b)).Max() < .02 ||
            up.Zip(down, (a, b) => MathF.Abs(a - b)).Max() < .01 ||
            !Enumerable.Range(0, tilted.Length / 2).Any(i => Math.Abs(tilted[2 * i] - tilted[2 * i + 1]) > .01))
            throw new InvalidDataException("Elevation, roll or front/back cues disappeared.");
        Console.WriteLine($"Held turns: 204 isolated-channel measurements, 100 Hz to 20 kHz; worst magnitude error {worstDb:F4} dB after intended attenuation, zero inactive-channel samples. Elevation, roll and rear impulse cues passed.");
    }
}
