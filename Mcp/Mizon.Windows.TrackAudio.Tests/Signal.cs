using System.Buffers.Binary;

internal static class Signal
{
    internal const int Rate = 48000;
    internal const int Seconds = 20;
    private static readonly short[] Reference = Generate();

    private static short[] Generate()
    {
        // An aperiodic, band-limited signal gives every capture window its own
        // fingerprint, including windows on either side of a seek or a repeat.
        var samples = new short[Rate * Seconds];
        var random = new Random(7155948);
        var filtered = 0d;
        for (var i = 0; i < samples.Length; i++)
        {
            filtered = 0.6 * filtered + 0.4 * random.Next(-12000, 12001);
            samples[i] = (short)filtered;
        }
        return samples;
    }

    internal static void Write(string path, bool left, bool right, int silentPrefixSeconds = 0, int repetitions = 1,
        bool steadyProbe = false, int probeHz = 0)
    {
        using var writer = new BinaryWriter(File.Create(path));
        var frames = checked(Reference.Length * repetitions);
        // A 10 ms periodic broadband probe gives every digital capture packet
        // the same source spectrum and power while comparing absolute ear levels.
        var period = steadyProbe ? Rate / 100 : Reference.Length;
        var source = Reference;
        if (probeHz != 0)
        {
            period = Rate / 100;
            source = new short[period];
            for (int i = 0; i < period; i++) source[i] = (short)(6000 * Math.Sin(Math.Tau * probeHz * i / Rate));
        }
        writer.Write("RIFF"u8);
        writer.Write(36 + 4 * frames);
        writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)2);
        writer.Write(Rate); writer.Write(Rate * 4); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(frames * 4);
        for (int i = 0; i < frames; ++i)
        {
            var value = i < silentPrefixSeconds * Rate ? (short)0 : source[i % period];
            writer.Write(left ? value : (short)0);
            writer.Write(right ? value : (short)0);
        }
    }

    internal static (short[] Left, short[] Right) Read(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.BaseStream.Position = 12;
        var validFormat = false;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            var id = reader.ReadInt32();
            var size = reader.ReadUInt32();
            var next = reader.BaseStream.Position + size + (size & 1);
            if (id == 0x20746d66)
            {
                var format = reader.ReadUInt16();
                validFormat = format is 1 or 0xfffe && reader.ReadUInt16() == 2 &&
                    reader.ReadInt32() == Rate && reader.ReadInt32() == Rate * 4 &&
                    reader.ReadUInt16() == 4 && reader.ReadUInt16() == 16;
            }
            if (id == 0x61746164 && validFormat)
            {
                var bytes = reader.ReadBytes(checked((int)size));
                if (bytes.Length != size) throw new InvalidDataException("Incomplete WAVE data");
                var left = new short[bytes.Length / 4];
                var right = new short[left.Length];
                for (var i = 0; i < left.Length; i++)
                {
                    left[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(4 * i));
                    right[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(4 * i + 2));
                }
                return (left, right);
            }
            reader.BaseStream.Position = next;
        }
        throw new InvalidDataException("Expected 48 kHz stereo 16-bit PCM");
    }

    internal static int Match(short[] capture, int at)
    {
        // First identify candidates with sparse taps, then verify the entire
        // block. Source offsets are recovered independently of the player clock.
        const int stride = 17, taps = 16, block = stride * taps;
        double energy = 0;
        for (var i = 0; i < block; i += stride) energy += (double)capture[at + i] * capture[at + i];
        if (energy == 0) throw new InvalidDataException("Silent fingerprint");
        var best = 0d;
        var bestIndex = -1;
        for (var start = 0; start + block <= Reference.Length; start++)
        {
            double dot = 0, power = 0;
            for (var offset = 0; offset < block; offset += stride)
            {
                var input = Reference[start + offset];
                dot += (double)input * capture[at + offset];
                power += (double)input * input;
            }
            if (dot <= 0 || dot * dot < 0.95 * power * energy) continue;
            double sum = 0, refPower = 0, capturedPower = 0;
            for (var k = 0; k < block; k++)
            {
                var input = Reference[start + k];
                var output = capture[at + k];
                sum += (double)input * output;
                refPower += (double)input * input;
                capturedPower += (double)output * output;
            }
            var score = sum / Math.Sqrt(refPower * capturedPower);
            if (score > best) { best = score; bestIndex = start; }
            if (score > .9999) return start;
        }
        if (best < .985) throw new InvalidDataException($"Source fingerprint not found at {at}, correlation {best:F4}");
        return bestIndex;
    }
}
