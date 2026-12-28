using Mizon.Windows.Features.Music.Playback;
using System.Numerics;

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
            for (var block = 0; block < 10; block++)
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
        CheckSingleReportReversals();
        VerifyDelayAtDeviceRates();
    }

    private static void VerifyDelayAtDeviceRates()
    {
        foreach (uint rate in new uint[] { 44_100, 48_000 })
        {
            var renderer = new SpatialStereoBuffer(480, rate);
            float[] stereo = new float[960];
            var cues = new Vector4(1, 0, 0, 0);
            for (int i = 0; i < 10; i++) renderer.ApplyEarCues(stereo, cues);
            stereo[0] = stereo[1] = 1;
            renderer.ApplyEarCues(stereo, cues);
            int left = 0, right = 0;
            for (int i = 1; i < stereo.Length / 2; i++)
            {
                if (MathF.Abs(stereo[i * 2]) > MathF.Abs(stereo[left * 2])) left = i;
                if (MathF.Abs(stereo[i * 2 + 1]) > MathF.Abs(stereo[right * 2 + 1])) right = i;
            }
            if (Math.Abs(right - left - rate * .0006) > .6)
                throw new InvalidDataException($"The interaural delay changed at {rate} Hz.");
        }
        Console.WriteLine("Spatial interaural timing passed at both 44.1 and 48 kHz.");
    }

    private static void CheckSingleReportReversals()
    {
        const int packet = 480;
        var probe = new float[packet];
        var random = new Random(7155948);
        var filtered = 0f;
        for (var i = 0; i < probe.Length; i++)
            probe[i] = filtered = .6f * filtered + .4f * (float)(random.NextDouble() * 2 - 1);

        var renderer = new SpatialStereoBuffer(packet);
        int[] chunkSizes = [17, 799, 92, 3, 960, 257, 480];
        var chunk = new float[2 * chunkSizes.Max()];
        var capture = new float[2 * packet * 52];
        foreach (var direction in new[] { -1, 1 })
        {
            renderer.Clear();
            var position = 0;
            var chunkIndex = 0;
            // Deliver exactly one abrupt report after a hold. Break the stream
            // into variable quantum sizes independent of either the radio or
            // the 10 ms output measurement, including a three-frame callback.
            foreach (var (end, sign) in new[] { (packet * 18 + 137, -direction), (capture.Length / 2, direction) })
            {
                var target = SpatialStereoBuffer.GetEarCues(
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, sign * 65 * MathF.PI / 180));
                while (position < end)
                {
                    int frames = Math.Min(end - position, chunkSizes[chunkIndex++ % chunkSizes.Length]);
                    for (int i = 0; i < frames; i++)
                        chunk[2 * i] = chunk[2 * i + 1] = probe[(position + i) % packet];
                    var block = chunk.AsSpan(0, frames * 2);
                    renderer.ApplyEarCues(block, target);
                    block.CopyTo(capture.AsSpan(position * 2));
                    position += frames;
                }
            }

            var worstStep = 0d;
            var fewestBands = 5;
            foreach (var offset in new[] { 0, 61, 197, 313, 473 })
            for (var ear = 0; ear < 2; ear++)
            {
                var levels = new double[35];
                for (int i = 0; i < levels.Length; i++)
                {
                    var first = (15 + i) * packet + offset;
                    var power = 0d;
                    for (var j = 0; j < packet; j++)
                    {
                        var v = capture[(first + j) * 2 + ear];
                        power += v * v;
                    }
                    levels[i] = 10 * Math.Log10(power / packet);
                }
                var span = levels[^1] - levels[0];
                if (Math.Abs(span) < 8 || Math.Abs(levels[^5] - levels[^1]) > .05)
                    throw new InvalidDataException("A single reversed heading failed to settle within 250 ms.");
                worstStep = Math.Max(worstStep, levels.Zip(levels.Skip(1), (a, b) => Math.Abs(b - a)).Max());
                var bands = levels.Select(db => (db - levels[0]) / span)
                    .Where(progress => progress is >= .1 and <= .9).Select(progress => (int)(progress * 5)).Distinct().Count();
                fewestBands = Math.Min(fewestBands, bands);
            }
            Console.WriteLine($"Single irregular report to {direction * 65} deg: worst 10 ms step {worstStep:F2} dB; minimum {fewestBands} intermediate bands across both ears.");
            if (worstStep > 2 || fewestBands < 4)
                throw new InvalidDataException("The audio-frame envelope depends on radio or callback timing.");
        }

        // An ordinary one-degree update still starts on the first rendered
        // sample and completes within its original 10 ms block.
        renderer.Clear();
        var small = SpatialStereoBuffer.GetEarCues(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 180));
        var mono = chunk.AsSpan(0, packet * 2);
        mono.Fill(.5f);
        renderer.ApplyEarCues(mono, default);
        mono.Fill(.5f);
        renderer.ApplyEarCues(mono, small);
        if (mono[1] >= .5f || Math.Abs(mono[^1] - .5f * (1 - .68f * small.X)) > .00001f)
            throw new InvalidDataException("A small tracking adjustment was unnecessarily delayed.");
    }
}
