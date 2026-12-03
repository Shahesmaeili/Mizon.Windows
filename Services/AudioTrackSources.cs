using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Audio;
using Windows.Media.Core;
using Windows.Storage;

namespace Mizon.Windows.Services;

/// <summary>One recording on a single AudioGraph, either a master or its two time-aligned stems.</summary>
internal sealed class AudioTrackSources : IDisposable
{
    private readonly AudioGraph _graph;
    private readonly AudioTrackInput _completionInput;
    private readonly Action<AudioTrackSources, int> _completed;
    private int _epoch;
    private HeadTrackedAudioRenderer? _spatial;

    internal AudioTrackInput Primary { get; }
    internal AudioTrackInput? Instrumental { get; }
    internal AudioSubmixNode? Mixer { get; }
    internal SeekableStemFiles? Files { get; }
    internal TimeSpan Duration { get; }
    internal TimeSpan Position => Primary.Position;
    internal int Epoch => Volatile.Read(ref _epoch);
    internal bool SpatialRenderFailed => _spatial?.IsFailed == true;
    internal bool HasSpatialFrames => _spatial?.HasAudioFrames == true;
    internal int SpatialFrameCount => _spatial?.FrameCount ?? 0;

    private AudioTrackSources(AudioGraph graph, AudioTrackInput primary, AudioTrackInput? instrumental,
        AudioSubmixNode? mixer, SeekableStemFiles? files, Action<AudioTrackSources, int> completed)
    {
        _graph = graph;
        Primary = primary;
        Instrumental = instrumental;
        Mixer = mixer;
        Files = files;
        _completed = completed;
        _completionInput = instrumental is not null && instrumental.Duration > TimeSpan.Zero &&
            (primary.Duration == TimeSpan.Zero || instrumental.Duration < primary.Duration) ? instrumental : primary;
        Duration = _completionInput.Duration;
        _completionInput.Completed += OnCompleted;
    }

    internal static async Task<AudioTrackSources> OpenAsync(AudioGraph graph, AudioDeviceOutputNode output,
        string path, string? instrumentalPath, SeekableStemFiles? cached, Action<AudioTrackSources, int> completed, CancellationToken token)
    {
        SeekableStemFiles? files = null;
        AudioTrackInput? primary = null;
        AudioTrackInput? instrumental = null;
        AudioSubmixNode? mixer = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (instrumentalPath is not null)
                files = await SeekableStemFiles.PrepareAsync(path, instrumentalPath, cached, token);
            primary = await AudioTrackInput.OpenAsync(graph, files?.VocalsPath ?? path);
            if (instrumentalPath is null)
                primary.Node.AddOutgoingConnection(output);
            else
            {
                instrumental = await AudioTrackInput.OpenAsync(graph, files!.InstrumentalPath);
                token.ThrowIfCancellationRequested();
                mixer = graph.CreateSubmixNode();
                primary.Node.AddOutgoingConnection(mixer);
                instrumental.Node.AddOutgoingConnection(mixer);
                mixer.AddOutgoingConnection(output);
            }

            return new(graph, primary, instrumental, mixer, files, completed);
        }
        catch
        {
            primary?.Dispose();
            instrumental?.Dispose();
            mixer?.Dispose();
            files?.Release();
            throw;
        }
    }

    // The device graph is stopped during positioning and activation. Neither decoder can
    // submit audio between the two seeks. Ordinary pause/resume never seeks a decoder.
    internal void Activate(TimeSpan position, double balance)
    {
        if (Instrumental is null && position == TimeSpan.Zero)
            Primary.Node.Start();
        else
            Seek(position);
        SetBalance(balance);
    }

    internal void Seek(TimeSpan position)
    {
        Interlocked.Increment(ref _epoch);
        _spatial?.Reset();
        if (Instrumental is not { } instrumental)
        {
            Primary.Seek(position);
            Primary.Node.Start();
            return;
        }

        // Commit the stop first so both decoders discard the previous quantum.
        // A separate batched start arms the two refilled nodes on the same boundary.
        using (_graph.CreateBatchUpdater())
        {
            Primary.Node.Stop();
            instrumental.Node.Stop();
        }
        Primary.Node.Reset();
        instrumental.Node.Reset();
        Mixer?.Reset();
        Primary.Seek(position);
        instrumental.Seek(position);
        using (_graph.CreateBatchUpdater())
        {
            Primary.Node.Start();
            instrumental.Node.Start();
        }
    }

    internal void Stop()
    {
        Primary.Node.Stop();
        Instrumental?.Node.Stop();
    }

    internal void Start()
    {
        Primary.Node.Start();
        Instrumental?.Node.Start();
    }

    internal void SetBalance(double balance)
    {
        if (Instrumental is not { } instrumental)
            return;

        using var update = _graph.CreateBatchUpdater();
        Primary.Node.OutgoingGain = Math.Min(1d, 1d + balance);
        instrumental.Node.OutgoingGain = Math.Min(1d, 1d - balance);
    }

    private void OnCompleted() => _completed(this, Epoch);

    internal void StartSpatialRendering(AudioDeviceOutputNode output)
    {
        if (_spatial is not null) return;
        var source = (IAudioInputNode?)Mixer ?? Primary.Node;
        var dry = source.OutgoingConnections.First(connection => connection.Destination.Equals(output));
        var spatial = new HeadTrackedAudioRenderer(_graph, output, dry);
        try
        {
            source.AddOutgoingConnection(spatial.Tap);
            _spatial = spatial;
        }
        catch
        {
            spatial.Dispose();
            throw;
        }
    }

    internal void UpdateSpatialOrientation(HeadTrackingPose pose) => _spatial?.Apply(pose);

    internal void StopSpatialRendering()
    {
        var spatial = _spatial;
        _spatial = null;
        if (spatial is null) return;
        try { ((IAudioInputNode?)Mixer ?? Primary.Node).RemoveOutgoingConnection(spatial.Tap); }
        finally { spatial.Dispose(); }
    }

    public void Dispose()
    {
        _completionInput.Completed -= OnCompleted;
        try { StopSpatialRendering(); }
        finally
        {
            try { Primary.Dispose(); }
            finally
            {
                try { Instrumental?.Dispose(); }
                finally
                {
                    try { Mixer?.Dispose(); }
                    finally { Files?.Release(); }
                }
            }
        }
    }
}

internal sealed class AudioTrackInput : IDisposable
{
    private readonly AudioFileInputNode? _file;
    private readonly MediaSourceAudioInputNode? _stream;
    private readonly MediaSource? _media;
    internal IAudioInputNode Node { get; }
    internal TimeSpan Duration { get; }
    internal TimeSpan Position => _file?.Position ?? _stream!.Position;
    internal event Action? Completed;

    private AudioTrackInput(AudioFileInputNode file)
    {
        Node = _file = file;
        Duration = file.Duration;
        file.FileCompleted += OnFileCompleted;
    }

    private AudioTrackInput(MediaSourceAudioInputNode stream, MediaSource media)
    {
        Node = _stream = stream;
        _media = media;
        Duration = stream.Duration;
        stream.MediaSourceCompleted += OnMediaCompleted;
    }

    internal static async Task<AudioTrackInput> OpenAsync(AudioGraph graph, string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            return await OpenMediaSourceAsync(graph, MediaSource.CreateFromUri(uri));

        var file = await StorageFile.GetFileFromPathAsync(uri is { IsFile: true } ? uri.LocalPath : path);
        var result = await graph.CreateFileInputNodeAsync(file);
        if (result.Status is AudioFileNodeCreationStatus.InvalidFileType or AudioFileNodeCreationStatus.FormatNotSupported)
            return await OpenMediaSourceAsync(graph, MediaSource.CreateFromStorageFile(file));
        if (result.Status != AudioFileNodeCreationStatus.Success)
            throw new InvalidOperationException($"Unable to open the audio file: {result.Status}.");

        var input = result.FileInputNode;
        try
        {
            // Nodes are born started, even when opened while the old track is playing.
            input.Stop();
            return new(input);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    private static async Task<AudioTrackInput> OpenMediaSourceAsync(AudioGraph graph, MediaSource media)
    {
        MediaSourceAudioInputNode? node = null;
        try
        {
            var opened = await graph.CreateMediaSourceAudioInputNodeAsync(media);
            if (opened.Status != MediaSourceAudioInputNodeCreationStatus.Success)
                throw new InvalidOperationException($"Unable to open the audio stream: {opened.Status}.");
            node = opened.Node;
            node.Stop();
            return new(node, media);
        }
        catch
        {
            node?.Dispose();
            media.Dispose();
            throw;
        }
    }

    internal void Seek(TimeSpan position)
    {
        if (_file is not null)
            _file.Seek(position);
        else
            _stream!.Seek(position);
    }

    private void OnFileCompleted(AudioFileInputNode sender, object args) => Completed?.Invoke();
    private void OnMediaCompleted(MediaSourceAudioInputNode sender, object args) => Completed?.Invoke();

    public void Dispose()
    {
        if (_file is not null)
            _file.FileCompleted -= OnFileCompleted;
        if (_stream is not null)
            _stream.MediaSourceCompleted -= OnMediaCompleted;
        try
        {
            Node.Dispose();
        }
        finally
        {
            _media?.Dispose();
        }
    }
}
