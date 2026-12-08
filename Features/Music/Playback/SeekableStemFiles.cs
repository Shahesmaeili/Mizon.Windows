using System;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.IO;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Mizon.Windows.Features.Music.Playback;

/// <summary>One prepared stem pair shared by the graph and its owner's one-song cache.</summary>
internal sealed class SeekableStemFiles
{
    private readonly record struct SourceFile(string Path, long Length, long WriteTicks)
    {
        internal static SourceFile Read(string path)
        {
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
                return new(path, 0, 0); // External media URI, kept as a streaming input.
            var file = new FileInfo(uri is { IsFile: true } ? uri.LocalPath : path);
            return new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
        }
    }

    private readonly SourceFile _vocals;
    private readonly SourceFile _instrumental;
    private readonly string? _directory;
    private readonly FileStream? _lease;
    private int _references = 1;
    internal string VocalsPath { get; }
    internal string InstrumentalPath { get; }

    private SeekableStemFiles(SourceFile vocals, SourceFile instrumental, string vocalsPath, string instrumentalPath,
        string? directory = null, FileStream? lease = null)
    {
        _vocals = vocals;
        _instrumental = instrumental;
        VocalsPath = vocalsPath;
        InstrumentalPath = instrumentalPath;
        _directory = directory;
        _lease = lease;
    }

    internal SeekableStemFiles Retain()
    {
        Interlocked.Increment(ref _references);
        return this;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _references) != 0 || _directory is null) return;
        _lease?.Dispose();
        DeleteScratch(_directory);
    }

    internal static async Task<SeekableStemFiles> PrepareAsync(string vocalsPath, string instrumentalPath,
        SeekableStemFiles? cached, CancellationToken token)
    {
        // Metadata and file signatures can incur disk I/O. Keep them off the WinUI dispatcher.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        token.ThrowIfCancellationRequested();
        var vocals = SourceFile.Read(vocalsPath);
        var instrumental = SourceFile.Read(instrumentalPath);
        if (cached is not null && cached._vocals == vocals && cached._instrumental == instrumental)
            return cached.Retain();

        var decodeVocals = NeedsPcm(vocals);
        var decodeInstrumental = NeedsPcm(instrumental);
        if (!decodeVocals && !decodeInstrumental)
            return new(vocals, instrumental, vocals.Path, instrumental.Path);

        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Mizon.StemAudio"));
        ReapOrphanedSessions(root);
        var directory = Directory.CreateDirectory(Path.Combine(root.FullName, Guid.NewGuid().ToString("N"))).FullName;
        var lease = new FileStream(Path.Combine(directory, "lease"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(directory);
            // Keep at most one decoder working ahead of the live graph. Do not retain decoded samples in RAM.
            var preparedVocals = decodeVocals ? await DecodeAsync(vocals.Path, folder, "vocal.wav", token) : vocals.Path;
            var preparedInstrumental = decodeInstrumental ? await DecodeAsync(instrumental.Path, folder, "music.wav", token) : instrumental.Path;
            token.ThrowIfCancellationRequested();
            return new(vocals, instrumental, preparedVocals, preparedInstrumental, directory, lease);
        }
        catch
        {
            lease.Dispose();
            DeleteScratch(directory);
            throw;
        }
    }

    private static bool NeedsPcm(SourceFile source)
    {
        if (source.WriteTicks == 0) return false;
        using var stream = File.OpenRead(source.Path);
        // Inspect the actual container. Cache filenames can have arbitrary extensions.
        Span<byte> header = stackalloc byte[12];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length ||
            !header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8)) return true;

        Span<byte> chunk = stackalloc byte[8];
        Span<byte> format = stackalloc byte[40];
        while (stream.ReadAtLeast(chunk, chunk.Length, throwOnEndOfStream: false) == chunk.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (length > stream.Length - stream.Position) return true;
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (length < 16) return true;
                stream.ReadExactly(format[..(int)Math.Min(length, 40)]);
                var tag = BinaryPrimitives.ReadUInt16LittleEndian(format);
                if (tag == 0xfffe && length >= 40)
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(format[24..]);
                return tag is not (1 or 3); // integer PCM or IEEE float
            }
            stream.Seek(length + (long)(length & 1), SeekOrigin.Current);
        }
        return true;
    }

    private static async Task<string> DecodeAsync(string path, StorageFolder folder, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var source = await StorageFile.GetFileFromPathAsync(path);
        using var inputFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var input = inputFile.AsRandomAccessStream();
        using var metadataFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
        using var metadata = metadataFile.AsRandomAccessStream();
        var properties = (await MediaEncodingProfile.CreateFromStreamAsync(metadata)).Audio;
        var rate = properties.SampleRate;
        var channels = properties.ChannelCount;
        var bits = properties.BitsPerSample > 16 ? 24u : 16u;
        var duration = (await source.Properties.GetMusicPropertiesAsync()).Duration;
        var expectedBytes = duration.TotalSeconds * rate * channels * (bits / 8);
        if (expectedBytes > uint.MaxValue - 4096)
            throw new IOException("The decoded stem exceeds the PCM WAV container limit.");

        var destination = await folder.CreateFileAsync(name, CreationCollisionOption.FailIfExists);
        using var output = await destination.OpenAsync(FileAccessMode.ReadWrite);
        var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
        profile.Audio = AudioEncodingProperties.CreatePcm(rate, channels, bits);
        var transcoder = new MediaTranscoder();
        var op = await transcoder.PrepareStreamTranscodeAsync(input, output, profile).AsTask(token).ConfigureAwait(false);
        if (!op.CanTranscode)
            throw new InvalidOperationException($"Unable to prepare a seekable stem: {op.FailureReason}.");
        await op.TranscodeAsync().AsTask(token).ConfigureAwait(false);
        return destination.Path;
    }

    private static void ReapOrphanedSessions(DirectoryInfo root)
    {
        foreach (var directory in root.EnumerateDirectories())
        {
            if (!Guid.TryParseExact(directory.Name, "N", out _) ||
                (directory.Attributes & System.IO.FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                // A live process holds this uniquely named session with an exclusive handle.
                using (File.Open(Path.Combine(directory.FullName, "lease"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                DeleteScratch(directory.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void DeleteScratch(string directory)
    {
        try
        {
            File.Delete(Path.Combine(directory, "vocal.wav"));
            File.Delete(Path.Combine(directory, "music.wav"));
            File.Delete(Path.Combine(directory, "lease"));
            Directory.Delete(directory);
        }
        catch (IOException) { /* Another cleanup or an open decoder can win the race. */ }
        catch (UnauthorizedAccessException) { }
    }
}
