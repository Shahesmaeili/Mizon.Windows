using Mizon.Windows.Features.Music.Playback;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Windows.Media.Transcoding;

internal static class TestCapture
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_audioGraph")]
    internal static extern ref AudioGraph Graph(AudioPlayerService player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_deviceOutputNode")]
    internal static extern ref AudioDeviceOutputNode DeviceOutput(AudioPlayerService player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_volumeNode")]
    internal static extern ref IAudioNode VolumeNode(AudioPlayerService player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_spatialRenderer")]
    internal static extern ref HeadTrackedAudioRenderer? SpatialRenderer(AudioPlayerService player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_headTracking")]
    internal static extern ref HeadTrackingPose? ActivePose(AudioPlayerService player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_callbackGate")]
    private static extern ref Lock RenderGate(HeadTrackedAudioRenderer renderer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastReadCues")]
    private static extern ref Vector4 AppliedCues(HeadTrackedAudioRenderer renderer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_program")]
    internal static extern ref AudioFrameInputNode StereoOutput(HeadTrackedAudioRenderer renderer);

    internal static float RenderedPan(HeadTrackedAudioRenderer renderer)
    {
        lock (RenderGate(renderer)) return AppliedCues(renderer).X;
    }

    // The fixture separates the two channels before they enter the real
    // service. The PCM sink sees the same mixed samples as its speaker connection.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_sources")]
    internal static extern ref AudioTrackSources Sources(AudioPlayerService player);

    private static IAudioInputNode CurrentOutput(AudioPlayerService player)
    {
        var sources = Sources(player);
        return (IAudioInputNode?)sources.Mixer ?? sources.Primary.Node;
    }

    internal static async Task RecordAsync(AudioPlayerService player, string path, TimeSpan duration)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var format = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
        format.Audio = AudioEncodingProperties.CreatePcm(Signal.Rate, 2, 16);
        var result = await Graph(player).CreateFileOutputNodeAsync(file, format);
        if (result.Status != AudioFileNodeCreationStatus.Success)
            throw new InvalidOperationException($"Capture sink creation failed: {result.Status}");

        var sink = result.FileOutputNode;
        var source = CurrentOutput(player);
        source.AddOutgoingConnection(sink);
        try { await Task.Delay(duration); }
        finally { source.RemoveOutgoingConnection(sink); }

        // FinalizeAsync closes the native file-output node, including its encoder.
        var error = await sink.FinalizeAsync();
        if (error != TranscodeFailureReason.None)
            throw new InvalidOperationException($"PCM sink failed: {error}");
    }
}
