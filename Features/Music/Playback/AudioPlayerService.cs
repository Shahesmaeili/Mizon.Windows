using System;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Taskbar;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Mizon.Windows.Integrations.Audio.AirPods;
using Windows.Devices.Enumeration;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Render;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Mizon.Windows.Features.Music.Playback;


public class TrackEndedEventArgs : EventArgs { }
public class PositionUpdatedEventArgs : EventArgs
{
    public TimeSpan Position { get; }
    public PositionUpdatedEventArgs(TimeSpan position)
        => Position = position;
}

public class StateUpdatedEventArgs : EventArgs
{
    public AudioPlayerState AudioPlayerState { get; }
    public StateUpdatedEventArgs(AudioPlayerState audioPlayerState)
        => AudioPlayerState = audioPlayerState;
}

public sealed class NowPlayingMetadata
{
    public string Title { get; init; } = string.Empty;
    public string? Artist { get; init; }
    public string? AlbumTitle { get; init; }
    public string? ThumbnailPath { get; init; }
}

public enum AudioPlayerState
{
    Playing, Paused, Idle,
}

public enum AudioPlayeRepeatMode
{
    Off,
    RepeatOne,
    RepeatAll,
}

public interface IAudioPlayerService
{
    event EventHandler<TrackEndedEventArgs>? TrackEnded;
    event EventHandler<bool>? QueueStepRequested;
    event EventHandler? RepeatModeChanged;
    void SetQueueNavigation(bool previous, bool next);
    event EventHandler? TrackRestarted;
    event EventHandler<PositionUpdatedEventArgs>? PositionUpdated;
    event EventHandler<StateUpdatedEventArgs>? StateUpdated;

    Task InitializeAsync();
    Task PlayAsync(string path, TimeSpan? startPosition = null);
    Task PlayAsync(Uri uri, TimeSpan? startPosition = null);
    Task PlayStemMixAsync(string vocalsPath, string instrumentalPath, double balance, CancellationToken token = default,
        TimeSpan? startPosition = null);
    Task SwitchStemMixAsync(string vocalsPath, string instrumentalPath, double balance, CancellationToken token);
    Task SwitchToMainAsync(string path, CancellationToken token);
    Task PauseAsync();
    Task StopAsync();
    Task TogglePlayPauseAsync();
    Task UpdateNowPlayingAsync(NowPlayingMetadata metadata, CancellationToken token = default);
    AudioPlayerState AudioPlayerState { get; }
    Task ResumeAsync();

    void SeekTo(TimeSpan position);
    void AddReverbEffectDefinition(float wetDryMix = 80f, float decayTime = 4f, float roomSize = 100f);
    void RemoveReverbEffectDefinition();
    Task ChangeOutputDeviceAsync(DeviceInformation deviceInformation, bool isBluetooth = false);
    internal bool CanRenderHeadTrackedAudio(string outputId) => false;
    internal bool SetHeadTracking(string outputId, HeadTrackingPose? pose) => false;
    internal bool IsHeadTrackingEnabled => false;
    internal bool OwnsHeadTrackingTransport(string outputId) => false;
    internal HeadTrackingAccessorySample? ReadHeadTrackingAccessory(string outputId) => null;
    internal IDisposable? PauseHeadTrackingTransport(string outputId) => null;
    internal Task<bool> SetHeadTrackedPlaybackAsync(string outputId, Guid container, IPlaybackAccessoryDriver driver, bool enabled,
        CancellationToken token) => Task.FromResult(false);

    TimeSpan TrackDuration { get; }
    TimeSpan Position { get; }
    AudioPlayeRepeatMode AudioPlayeRepeatMode { get; set; }

    double Volume { get; set; }
    bool IsStemMixing { get; }
    double StemMixBalance { get; set; }
}

public class AudioPlayerService : IAudioPlayerService, IDisposable
{
    private static readonly TimeSpan PlaybackFadeDuration = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan PlaybackFadeInterval = TimeSpan.FromMilliseconds(12);
    private AudioGraph? _audioGraph;
    private AudioDeviceOutputNode? _deviceOutputNode;
    private AudioSubmixNode? _playbackBus;
    private IAudioNode? _volumeNode;
    private AudioTrackSources? _sources;
    private HeadTrackingPose? _headTracking;
    private string? _headTrackingOutputId;
    private HeadTrackedPlaybackSession? _headTrackingSession;
    private HeadTrackedAudioRenderer? _spatialRenderer;
    private HeadTrackingUpdates? _spatialUpdates;
    private SeekableStemFiles? _cachedStemFiles;
    private ReverbEffectDefinition? _reverbEffectDefinition;
    private SystemMediaTransportControls? _smtc;
    private NowPlayingMetadata? _nowPlayingMetadata;
    private bool _renderDeviceIsBluetooth;
    private string? _currentTrackPath;
    private string? _instrumentalSourcePath;
    private volatile AudioPlayerState _playState = AudioPlayerState.Idle;
    private TimeSpan _heldPosition;
    private long _lastTaskbarProgressUpdate;
    private long _lastSmtcTimelineUpdate;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _positionNotificationTimer;
    private Window? _lifetimeWindow;
    private readonly ITaskbarService _taskbarService;
    private readonly SemaphoreSlim _playbackTransitionLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task _releaseRetired = Task.CompletedTask;
    // Synchronous UI/transport commands and clock reads must never touch a released node.
    // No managed code takes this lock on the audio processing thread.
    private readonly Lock _graphLock = new();
    // The deadline worker must be able to restore the native decoder while a UI
    // or transport command holds _graphLock. Serialize only its renderer access.
    private readonly Lock _spatialControlLock = new();
    private int _positionNotificationFailureLogged;
    private int _disposed;
    private double _stemMixBalance;
    private double _volume = 1;
    private double _outputLevel;
    private int _outputFadeVersion;

    public AudioPlayerService(DispatcherQueue dispatcher, ITaskbarService taskbarService)
    {
        _dispatcher = dispatcher;
        _taskbarService = taskbarService;
        _positionNotificationTimer = dispatcher.CreateTimer();
        _positionNotificationTimer.Interval = TimeSpan.FromMilliseconds(33);
        _positionNotificationTimer.Tick += PositionNotificationTimer_Tick;
    }

    public AudioPlayerState AudioPlayerState => _playState;
    public TimeSpan TrackDuration { get; private set; }

    public TimeSpan Position
    {
        get
        {
            lock (_graphLock)
                return _playState == AudioPlayerState.Playing && _sources is { } sources
                    ? ClampPosition(sources.Position, TrackDuration) : _heldPosition;
        }
    }

    public bool IsStemMixing { get { lock (_graphLock) return _sources?.Instrumental is not null; } }

    public double StemMixBalance
    {
        get => _stemMixBalance;
        set
        {
            if (!double.IsFinite(value)) return;
            lock (_graphLock)
            {
                _stemMixBalance = Math.Clamp(value, -1d, 1d);
                _sources?.SetBalance(_stemMixBalance);
            }
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (!double.IsFinite(value)) return;
            lock (_graphLock)
            {
                _volume = Math.Clamp(value, 0d, 1d);
                ApplyOutputLevel(_outputLevel);
            }
        }
    }

    public event EventHandler<TrackEndedEventArgs>? TrackEnded;
    public event EventHandler<bool>? QueueStepRequested;
    private bool _canStepPrevious, _canStepNext;

    public void SetQueueNavigation(bool previous, bool next)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _canStepPrevious = previous;
        _canStepNext = next;
        if (_smtc is not { } controls) return;
        try
        {
            controls.IsPreviousEnabled = previous;
            controls.IsNextEnabled = next;
        }
        catch (Exception error) { AppLog.Error("Unable to publish Windows media queue availability.", error); }
    }
    public event EventHandler? TrackRestarted;
    public event EventHandler<PositionUpdatedEventArgs>? PositionUpdated;
    public event EventHandler<StateUpdatedEventArgs>? StateUpdated;
   
    public event EventHandler? RepeatModeChanged;
    private AudioPlayeRepeatMode _audioPlayeRepeatMode = AudioPlayeRepeatMode.Off;
    public AudioPlayeRepeatMode AudioPlayeRepeatMode
    {
        get => _audioPlayeRepeatMode;
        set
        {
            if (_audioPlayeRepeatMode == value) return;
            _audioPlayeRepeatMode = value;
            RepeatModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task InitializeSmtcAsync()
    {
        if (Mizon.Windows.Features.Music.Suggestions.SuggestionApplication.IsStandalone || _smtc is not null)
            return;

        var completionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!_dispatcher.TryEnqueue(() =>
        {
            try
            {
                // GetForCurrentView به CoreWindow متعلق به مدل UWP نیاز دارد و در
                // WinUI 3 با E_INVALID_WINDOW_HANDLE شکست می‌خورد. GetForWindow
                // SMTC را مستقیماً به HWND پنجرهٔ اصلی WinUI 3 متصل می‌کند.
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                var mainWindow = App.MainMizonWindow
                    ?? throw new InvalidOperationException("Main window is not available for System Media Transport Controls.");

                if (_lifetimeWindow is null)
                {
                    _lifetimeWindow = mainWindow;
                    _lifetimeWindow.Closed += LifetimeWindow_Closed;
                }

                var mainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                _smtc = SystemMediaTransportControlsInterop.GetForWindow(mainWindowHandle);
                _smtc.IsEnabled = true;
                _smtc.IsPlayEnabled = true;
                _smtc.IsPauseEnabled = true;
                _smtc.IsStopEnabled = true;
                _smtc.IsNextEnabled = _canStepNext;
                _smtc.IsPreviousEnabled = _canStepPrevious;
                _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                _smtc.ButtonPressed += Smtc_ButtonPressed;
                completionSource.SetResult();
            }
            catch (Exception exception)
            {
                completionSource.SetException(exception);
            }
        }))
        {
            completionSource.SetException(new InvalidOperationException("Unable to initialize System Media Transport Controls."));
        }

        await completionSource.Task;
        if (_nowPlayingMetadata is { } metadata)
            await ApplyMetadataAsync(metadata);
    }

    private void Smtc_ButtonPressed(
    SystemMediaTransportControls sender,
    SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        _dispatcher.TryEnqueue(async () =>
        {
            if (Volatile.Read(ref _disposed) != 0 || TryHandleQueueMediaButton(args.Button)) return;
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play:
                    if (_playState != AudioPlayerState.Idle)
                        await ResumeAsync();
                    else if (!string.IsNullOrWhiteSpace(_currentTrackPath))
                        await TogglePlayPauseAsync();
                    break;

                case SystemMediaTransportControlsButton.Pause:
                    await PauseAsync();
                    break;

                case SystemMediaTransportControlsButton.Stop:
                    await StopAsync();
                    break;

            }
        });
    }


    internal bool TryHandleQueueMediaButton(SystemMediaTransportControlsButton button)
    {
        switch (button)
        {
            case SystemMediaTransportControlsButton.Next:
                if (_canStepNext && Volatile.Read(ref _disposed) == 0) QueueStepRequested?.Invoke(this, true);
                return true;
            case SystemMediaTransportControlsButton.Previous:
                if (_canStepPrevious && Volatile.Read(ref _disposed) == 0) QueueStepRequested?.Invoke(this, false);
                return true;
            default:
                return false;
        }
    }

    public async Task ResumeAsync()
    {
        await _playbackTransitionLock.WaitAsync();
        try
        {
            lock (_graphLock) ResumeCore();
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private void ResumeCore()
    {
        if (Volatile.Read(ref _disposed) != 0 || _playState != AudioPlayerState.Paused ||
            _sources is null || _audioGraph is null)
            return;

        ApplyOutputLevel(0);
        _audioGraph.Start();
        SetPlayState(AudioPlayerState.Playing);
        _ = FadeOutputAsync(1);
        UpdateSmtcTimeline(_heldPosition, force: true);
    }

    public async Task InitializeAsync()
    {
        await _playbackTransitionLock.WaitAsync();
        try
        {
            await EnsureGraphAsync();
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private async Task EnsureGraphAsync()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_audioGraph is not null) return;

        await InitializeSmtcAsync();
        var defaultUsbIp = await AudioRenderEndpoint.GetDefaultUsbIpOutputAsync(_lifetime.Token);
        var (graph, output, bus, volumeNode) = await OpenGraphAsync(defaultUsbIp, _lifetime.Token);
        try
        {
            lock (_graphLock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                volumeNode.OutgoingGain = _volume * _outputLevel;
                _renderDeviceIsBluetooth = defaultUsbIp is not null;
                _volumeNode = volumeNode;
                _deviceOutputNode = output;
                _playbackBus = bus;
                _audioGraph = graph;
            }
        }
        catch
        {
            ReleaseNodes(null, output, graph, bus);
            throw;
        }
        if (defaultUsbIp is not null)
            _ = AirPodsPlaybackRoute.Follow(defaultUsbIp.Id, AudioRenderEndpoint.Read(defaultUsbIp));
    }

    private static async Task<(AudioGraph Graph, AudioDeviceOutputNode Output, AudioSubmixNode Bus, IAudioNode Volume)> OpenGraphAsync(
        DeviceInformation? device, CancellationToken token = default)
    {
        var raw = device is not null && AudioRenderEndpoint.RequiresRawAudioGraph(device);
        var settings = new AudioGraphSettings(AudioRenderCategory.Media)
        {
            DesiredRenderDeviceAudioProcessing = raw ? AudioProcessing.Raw : AudioProcessing.Default
        };
        if (device is not null) settings.PrimaryRenderDevice = device;
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var opened = await AudioGraph.CreateAsync(settings);
            if (opened.Status != AudioGraphCreationStatus.Success)
            {
                if (attempt == 0 && device is not null && IsChangingEndpoint(opened.ExtendedError))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(180), token);
                    continue;
                }
                throw new InvalidOperationException($"Unable to create the audio graph: {opened.Status}.", opened.ExtendedError);
            }

            var graph = opened.Graph;
            AudioDeviceOutputNode? output = null;
            AudioSubmixNode? bus = null;
            var adopted = false;
            try
            {
                var result = await graph.CreateDeviceOutputNodeAsync();
                if (result.Status != AudioDeviceNodeCreationStatus.Success)
                    throw new InvalidOperationException($"Unable to open the audio output: {result.Status}.", result.ExtendedError);
                output = result.DeviceOutputNode;
                bus = graph.CreateSubmixNode();
                bus.AddOutgoingConnection(output);
                if (raw)
                {
                    if (graph.RenderDeviceAudioProcessing != AudioProcessing.Raw || output.EncodingProperties.ChannelCount < 2 ||
                        !string.Equals(graph.PrimaryRenderDevice?.Id, device!.Id, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("The selected Bluetooth output does not provide raw stereo.");
                    // A2DP can expose an enabled endpoint during reconnect whose first
                    // graph opens successfully but never consumes audio, or stops after
                    // a few quanta. Verify its clock before advancing a real decoder.
                    graph.Start();
                    var ready = await IsRenderClockRunningAsync(graph, token);
                    graph.Stop();
                    if (!ready)
                    {
                        AppLog.Information($"Bluetooth raw stereo preroll stalled on attempt {attempt + 1} after {graph.CompletedQuantumCount} quanta.");
                        if (attempt < 2) continue;
                        throw new InvalidOperationException("The Bluetooth stereo output opened but its render clock did not start.");
                    }
                }
                adopted = true;
                // Both the dry mix and the spatial tap receive the bus gain.
                // Leave the raw hardware endpoint at unity for software fades.
                return (graph, output, bus, raw ? bus : output);
            }
            catch (Exception error) when (raw && attempt < 2 && IsChangingEndpoint(error.InnerException ?? error))
            {
                AppLog.Information($"Bluetooth raw stereo endpoint was invalidated on attempt {attempt + 1}.");
            }
            finally
            {
                if (!adopted) ReleaseNodes(null, output, graph, bus);
            }
        }
    }

    internal static async Task<bool> IsRenderClockRunningAsync(AudioGraph graph, CancellationToken token)
    {
        var quantumCount = graph.CompletedQuantumCount;
        var firstQuantum = quantumCount;
        var requiredQuanta = (ulong)Math.Ceiling(.75 * graph.EncodingProperties.SampleRate / graph.SamplesPerQuantum);
        var start = Stopwatch.GetTimestamp();
        long firstTick = 0;
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(2))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(125), token).ConfigureAwait(false);
            var current = graph.CompletedQuantumCount;
            if (current == quantumCount)
            {
                firstTick = 0;
                firstQuantum = current;
                continue;
            }
            quantumCount = current;
            if (firstTick == 0) firstTick = Stopwatch.GetTimestamp();
            else if (current - firstQuantum >= requiredQuanta &&
                     Stopwatch.GetElapsedTime(firstTick) >= TimeSpan.FromMilliseconds(750)) return true;
        }
        return false;
    }

    private static bool IsChangingEndpoint(Exception? error) => error?.HResult is
        unchecked((int)0x88890004) or // AUDCLNT_E_DEVICE_INVALIDATED
        unchecked((int)0x8889000F) or // AUDCLNT_E_ENDPOINT_CREATE_FAILED
        unchecked((int)0x88890026);   // AUDCLNT_E_RESOURCES_INVALIDATED

    public async Task TogglePlayPauseAsync()
    {
        switch (_playState)
        {
            case AudioPlayerState.Playing:
                await PauseAsync();
                break;
            case AudioPlayerState.Paused:
                await ResumeAsync();
                break;
            case AudioPlayerState.Idle when !string.IsNullOrWhiteSpace(_currentTrackPath):
                if (_instrumentalSourcePath is { } instrumentalPath)
                    await PlayStemMixAsync(_currentTrackPath, instrumentalPath, _stemMixBalance);
                else
                    await PlayAsync(_currentTrackPath);
                if (_playState == AudioPlayerState.Playing && Volatile.Read(ref _disposed) == 0)
                    TrackRestarted?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
    public Task UpdateNowPlayingAsync(NowPlayingMetadata metadata, CancellationToken token = default)
    {
        _nowPlayingMetadata = metadata;
        return _smtc is null ? Task.CompletedTask : ApplyMetadataAsync(metadata, token);
    }

    private async Task ApplyMetadataAsync(NowPlayingMetadata metadata, CancellationToken token = default)
    {
        StorageFile? thumbnail = null;

        if (!string.IsNullOrWhiteSpace(metadata.ThumbnailPath) && File.Exists(metadata.ThumbnailPath))
            thumbnail = await StorageFile.GetFileFromPathAsync(metadata.ThumbnailPath);

        var completionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(() =>
            {
                try
                {
                    if (_smtc is not null && ReferenceEquals(metadata, _nowPlayingMetadata) && !token.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
                    {
                        var updater = _smtc.DisplayUpdater;
                        updater.Type = MediaPlaybackType.Music;
                        updater.MusicProperties.Title = metadata.Title;
                        updater.MusicProperties.Artist = metadata.Artist ?? string.Empty;
                        updater.MusicProperties.AlbumTitle = metadata.AlbumTitle ?? string.Empty;
                        updater.Thumbnail = thumbnail is null
                            ? null
                            : RandomAccessStreamReference.CreateFromFile(thumbnail);
                        updater.Update();
                    }

                    completionSource.SetResult();
                }
                catch (Exception exception)
                {
                    completionSource.SetException(exception);
                }
            }))
        {
            completionSource.SetException(new InvalidOperationException("Unable to update System Media Transport Controls."));
        }

        await completionSource.Task;
    }

    public Task PlayAsync(string path, TimeSpan? startPosition = null) =>
        ReplaceSourcesAsync(path, null, startPosition, 0, false, CancellationToken.None);

    public Task PlayAsync(Uri uri, TimeSpan? startPosition = null) =>
        PlayAsync(uri.AbsoluteUri, startPosition);

    public Task PlayStemMixAsync(string vocalsPath, string instrumentalPath, double balance, CancellationToken token = default,
        TimeSpan? startPosition = null) =>
        ReplaceSourcesAsync(vocalsPath, instrumentalPath, startPosition ?? TimeSpan.Zero, balance, false, token);

    public Task SwitchStemMixAsync(string vocalsPath, string instrumentalPath, double balance, CancellationToken token) =>
        ReplaceSourcesAsync(vocalsPath, instrumentalPath, null, balance, true, token);

    public Task SwitchToMainAsync(string path, CancellationToken token) =>
        ReplaceSourcesAsync(path, null, null, 0, true, token);

    private async Task ReplaceSourcesAsync(string path, string? instrumentalPath, TimeSpan? startPosition,
        double balance, bool preservePlayback, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (instrumentalPath is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(instrumentalPath);

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        await _playbackTransitionLock.WaitAsync(token);
        AudioTrackSources? prepared = null;
        AudioTrackSources? retired = null;
        try
        {
            await EnsureGraphAsync();
            var graph = _audioGraph!;
            lock (_graphLock)
            {
                if (preservePlayback && _playState == AudioPlayerState.Idle)
                    return;
                if (!preservePlayback && instrumentalPath is null && _playState == AudioPlayerState.Paused && startPosition is null &&
                    !IsStemMixing && string.Equals(_currentTrackPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    ResumeCore();
                    return;
                }
            }

            // All potentially slow I/O runs while the existing source is still audible.
            // New inputs are stopped until we hand both of them the exact same start time.
            await _releaseRetired.WaitAsync(token);
            prepared = await AudioTrackSources.OpenAsync(graph, _playbackBus!, path, instrumentalPath, _cachedStemFiles, OnSourceCompleted, token);
            lock (_graphLock)
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                var wasPlaying = _playState == AudioPlayerState.Playing;
                if (wasPlaying) graph.Stop();
                var position = ClampPosition(preservePlayback ? Position : startPosition.GetValueOrDefault(), prepared.Duration);
                var previous = _sources;
                try
                {
                    balance = double.IsFinite(balance) ? Math.Clamp(balance, -1d, 1d) : 0;
                    prepared.Activate(position, balance);
                    ResetSpatialRenderer();
                    previous?.Stop();
                    if (!wasPlaying && !preservePlayback)
                        ApplyOutputLevel(0);
                    if (!preservePlayback || wasPlaying)
                        graph.Start();
                }
                catch
                {
                    prepared.Stop();
                    previous?.Start();
                    if (wasPlaying) graph.Start();
                    throw;
                }

                retired = previous;
                _reverbEffectDefinition = null;
                _sources = prepared;
                prepared = null;
                if (_sources.Files is { } files && !ReferenceEquals(files, _cachedStemFiles))
                {
                    _cachedStemFiles?.Release();
                    _cachedStemFiles = files.Retain();
                }
                else if (_sources.Files is null && !preservePlayback)
                {
                    // A newly requested master no longer owns the previous recording's stem cache.
                    _cachedStemFiles?.Release();
                    _cachedStemFiles = null;
                }
                _currentTrackPath = path;
                _instrumentalSourcePath = instrumentalPath;
                _stemMixBalance = balance;
                _heldPosition = position;
                TrackDuration = _sources.Duration;
                if (!preservePlayback || wasPlaying)
                    SetPlayState(AudioPlayerState.Playing);
                UpdateTaskbarProgress(position, force: true);
                UpdateSmtcTimeline(position, force: true);
                PositionUpdated?.Invoke(this, new(position));
                // Start the ramp after publishing the initial position. A slow
                // synchronous observer must not consume the fade while the graph is locked.
                if (!wasPlaying && !preservePlayback)
                    _ = FadeOutputAsync(1);
            }
        }
        finally
        {
            try
            {
                // Closing each Windows decoder can block for hundreds of milliseconds.
                // The new recording is already rendering. Keep teardown off the dispatcher.
                if ((retired ?? prepared) is { } unused)
                    _releaseRetired = Task.Run(() => ReleaseNodes(unused));
            }
            finally { _playbackTransitionLock.Release(); }
        }
    }

    public async Task PauseAsync()
    {
        await _playbackTransitionLock.WaitAsync();
        try
        {
            lock (_graphLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || _playState != AudioPlayerState.Playing || _audioGraph is null)
                    return;
            }

            await FadeOutputAsync(0);
            lock (_graphLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || _audioGraph is null)
                    return;

                // Let a naturally completed track finish. If repeat is on, honor the
                // pause and position the stopped decoder for the next manual resume.
                var reachedEnd = TrackDuration > TimeSpan.Zero && Position >= TrackDuration;
                if (reachedEnd && AudioPlayeRepeatMode != AudioPlayeRepeatMode.RepeatOne)
                    return;

                _audioGraph.Stop();
                if (reachedEnd)
                    _sources?.Seek(TimeSpan.Zero);
                _heldPosition = reachedEnd ? TimeSpan.Zero : Position;
                SetPlayState(AudioPlayerState.Paused);
                UpdateTaskbarProgress(_heldPosition, force: true);
                UpdateSmtcTimeline(_heldPosition, force: true);
            }
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private void ApplyOutputLevel(double level)
    {
        _outputLevel = level;
        if (_volumeNode is { } node)
            node.OutgoingGain = _volume * level;
    }

    private async ValueTask FadeOutputAsync(double targetLevel)
    {
        try
        {
            double initialLevel;
            int version;
            CancellationToken token;
            lock (_graphLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || _deviceOutputNode is null)
                    return;

                version = ++_outputFadeVersion;
                initialLevel = _outputLevel;
                if (initialLevel == targetLevel || _volume == 0)
                {
                    ApplyOutputLevel(targetLevel);
                    return;
                }
                token = _lifetime.Token;
            }

            // Advance wall-clock time outside AudioGraph's render callback. Only
            // active ramps have a timer, and a newer command uses the current level.
            var startedAt = Stopwatch.GetTimestamp();
            using var timer = new PeriodicTimer(PlaybackFadeInterval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var elapsed = Stopwatch.GetElapsedTime(startedAt);
                lock (_graphLock)
                {
                    if (version != _outputFadeVersion || Volatile.Read(ref _disposed) != 0)
                        return;

                    if (elapsed >= PlaybackFadeDuration)
                    {
                        ApplyOutputLevel(targetLevel);
                        return;
                    }

                    var progress = elapsed / PlaybackFadeDuration;
                    ApplyOutputLevel(initialLevel + (targetLevel - initialLevel) * progress);
                }
            }
        }
        catch (OperationCanceledException) when (Volatile.Read(ref _disposed) != 0) { }
        catch (Exception exception)
        {
            AppLog.Error("Unable to fade the playback output.", exception);
        }
    }

    private void SetPlayState(AudioPlayerState state)
    {
        if (_playState == state) return;
        _playState = state;
        _spatialUpdates?.SetPlaying(state == AudioPlayerState.Playing);
        if (_smtc is not null)
            _smtc.PlaybackStatus = state switch
            {
                AudioPlayerState.Playing => MediaPlaybackStatus.Playing,
                AudioPlayerState.Paused => MediaPlaybackStatus.Paused,
                _ => MediaPlaybackStatus.Stopped
            };

        void SetTimer()
        {
            if (_playState == AudioPlayerState.Playing && Volatile.Read(ref _disposed) == 0)
                _positionNotificationTimer.Start();
            else
                _positionNotificationTimer.Stop();
        }
        if (_dispatcher.HasThreadAccess) SetTimer();
        else _dispatcher.TryEnqueue(SetTimer);
        _taskbarService.SetPlaybackButtonState(state);
        StateUpdated?.Invoke(this, new(state));
    }

    private void UpdateSmtcTimeline(TimeSpan position, bool force = false)
    {
        if (_smtc is null || TrackDuration == TimeSpan.Zero) return;
        var now = Environment.TickCount64;
        if (!force && now - _lastSmtcTimelineUpdate < 500) return;
        _lastSmtcTimelineUpdate = now;
        _smtc.UpdateTimelineProperties(new()
        {
            StartTime = TimeSpan.Zero,
            EndTime = TrackDuration,
            Position = position
        });
    }

    private void UpdateTaskbarProgress(TimeSpan position, bool force = false)
    {
        if (TrackDuration == TimeSpan.Zero) return;
        var now = Environment.TickCount64;
        if (!force && now - _lastTaskbarProgressUpdate < 200) return;
        _lastTaskbarProgressUpdate = now;
        _taskbarService.SetProgress(Math.Clamp(position.Ticks / (double)TrackDuration.Ticks, 0d, 1d),
            _playState == AudioPlayerState.Paused ? TaskbarProgressState.Paused : TaskbarProgressState.Normal);
    }

    public async Task StopAsync()
    {
        await _playbackTransitionLock.WaitAsync();
        try
        {
            lock (_graphLock) StopCore();
            await _releaseRetired.ConfigureAwait(false);
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private void StopCore()
    {
        if (_sources is null) return;
        _audioGraph?.Stop();
        ResetSpatialRenderer();
        _outputFadeVersion++;
        _outputLevel = 0;
        var sources = _sources;
        sources.Stop();
        var previousRelease = _releaseRetired;
        _releaseRetired = Task.Run(async () =>
        {
            await previousRelease.ConfigureAwait(false);
            ReleaseNodes(sources);
        });
        _sources = null;
        _cachedStemFiles?.Release();
        _cachedStemFiles = null;
        _reverbEffectDefinition = null;
        _heldPosition = TimeSpan.Zero;
        SetPlayState(AudioPlayerState.Idle);
        _taskbarService.ClearProgress();
    }

    private static void ReleaseNodes(AudioTrackSources? sources, AudioDeviceOutputNode? output = null, AudioGraph? graph = null,
        AudioSubmixNode? bus = null)
    {
        try
        {
            try { sources?.Dispose(); }
            finally
            {
                try { bus?.Dispose(); }
                finally
                {
                    try { output?.Dispose(); }
                    finally { graph?.Dispose(); }
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Unable to release retired audio graph resources.", exception);
        }
    }

    public async Task ChangeOutputDeviceAsync(DeviceInformation newDevice, bool isBluetooth = false)
    {
        ArgumentNullException.ThrowIfNull(newDevice);
        await _playbackTransitionLock.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var currentDevice = _audioGraph?.PrimaryRenderDevice;
            var sameDevice = string.Equals(currentDevice?.Id, newDevice.Id, StringComparison.OrdinalIgnoreCase);
            if (sameDevice && (!AudioRenderEndpoint.RequiresRawAudioGraph(newDevice) ||
                               _audioGraph?.RenderDeviceAudioProcessing == AudioProcessing.Raw))
            {
                _renderDeviceIsBluetooth = isBluetooth;
                _ = AirPodsPlaybackRoute.Follow(newDevice.Id, AudioRenderEndpoint.Read(newDevice));
                return;
            }

            await InitializeSmtcAsync();
            await _releaseRetired;
            var reopenTrack = _sources is not null;
            if (isBluetooth && (_renderDeviceIsBluetooth || sameDevice) && currentDevice is not null)
                await SwitchBluetoothOutputAsync(currentDevice, newDevice, reopenTrack);
            else
                await InstallOutputGraphAsync(newDevice, reopenTrack);

            _renderDeviceIsBluetooth = isBluetooth;
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private async Task SwitchBluetoothOutputAsync(DeviceInformation currentDevice, DeviceInformation nextDevice, bool reopenTrack)
    {
        lock (_graphLock)
        {
            // Some Bluetooth drivers refuse a second render graph until the first is disposed.
            var graph = _audioGraph;
            var output = _deviceOutputNode;
            var bus = _playbackBus;
            var sources = _sources;
            graph?.Stop();
            ReleaseSpatialRenderer();
            _heldPosition = Position;
            _audioGraph = null;
            _deviceOutputNode = null;
            _playbackBus = null;
            _volumeNode = null;
            _sources = null;
            _reverbEffectDefinition = null;
            _releaseRetired = Task.Run(() => ReleaseNodes(sources, output, graph, bus));
        }
        await _releaseRetired;

        try
        {
            await InstallOutputGraphAsync(nextDevice, reopenTrack);
        }
        catch (Exception switchError) when (Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                await InstallOutputGraphAsync(currentDevice, reopenTrack);
            }
            catch (Exception restoreError)
            {
                _renderDeviceIsBluetooth = false;
                _ = AirPodsPlaybackRoute.Follow(null);
                lock (_graphLock)
                {
                    StopHeadTracking();
                    SetPlayState(AudioPlayerState.Idle);
                }
                throw new AggregateException("Unable to switch or restore the Bluetooth playback output.", switchError, restoreError);
            }
            throw;
        }
    }

    private async Task InstallOutputGraphAsync(DeviceInformation device, bool reopenTrack)
    {
        var (candidateGraph, candidateOutput, candidateBus, volumeNode) = await OpenGraphAsync(device, _lifetime.Token);
        AudioTrackSources? candidateSources = null;
        var transferred = false;
        try
        {
            if (reopenTrack && _currentTrackPath is { } path)
                candidateSources = await AudioTrackSources.OpenAsync(candidateGraph, candidateBus,
                    path, _instrumentalSourcePath, _cachedStemFiles, OnSourceCompleted, _lifetime.Token);

            lock (_graphLock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                var wasPlaying = _playState == AudioPlayerState.Playing;
                var oldGraph = _audioGraph;
                var oldOutput = _deviceOutputNode;
                var oldBus = _playbackBus;
                var oldSources = _sources;
                if (wasPlaying) oldGraph?.Stop();
                var position = ClampPosition(Position, candidateSources?.Duration ?? TrackDuration);
                try
                {
                    volumeNode.OutgoingGain = _volume * _outputLevel;
                    candidateSources?.Activate(position, _stemMixBalance);
                    if (wasPlaying) candidateGraph.Start();
                }
                catch
                {
                    if (wasPlaying) oldGraph?.Start();
                    throw;
                }

                var keepTracking = string.Equals(_headTrackingOutputId, device.Id, StringComparison.OrdinalIgnoreCase);
                if (!keepTracking) StopHeadTracking();
                _audioGraph = candidateGraph;
                _deviceOutputNode = candidateOutput;
                _volumeNode = volumeNode;
                _playbackBus = candidateBus;
                _sources = candidateSources;
                if (keepTracking && _headTracking is not null && !TryStartSpatialRendering()) StopHeadTracking();
                _reverbEffectDefinition = null;
                _heldPosition = position;
                transferred = true;
                if (oldGraph is not null)
                    _releaseRetired = Task.Run(() => ReleaseNodes(oldSources, oldOutput, oldGraph, oldBus));
                if (candidateSources is not null) TrackDuration = candidateSources.Duration;
                try
                {
                    UpdateSmtcTimeline(position, force: true);
                    if (candidateSources is not null) UpdateTaskbarProgress(position, force: true);
                }
                catch (Exception error)
                {
                    // The route is already committed. A shell update must not turn it into a failed switch.
                    AppLog.Error("Unable to refresh system playback status after switching audio output.", error);
                }
            }
        }
        finally
        {
            if (!transferred) ReleaseNodes(candidateSources, candidateOutput, candidateGraph, candidateBus);
        }
        _ = AirPodsPlaybackRoute.Follow(device.Id, AudioRenderEndpoint.Read(device));
    }

    private static TimeSpan ClampPosition(TimeSpan position, TimeSpan duration) =>
        position < TimeSpan.Zero ? TimeSpan.Zero : duration > TimeSpan.Zero && position > duration ? duration : position;

    public void AddReverbEffectDefinition(float wetDryMix = 80f, float decayTime = 4f, float roomSize = 100f)
    {
        lock (_graphLock)
        {
            if (_sources is not { Instrumental: null } sources || _audioGraph is null) return;
            RemoveReverbEffectDefinition();
            _reverbEffectDefinition = new(_audioGraph) { WetDryMix = wetDryMix, DecayTime = decayTime, RoomSize = roomSize };
            sources.Primary.Node.EffectDefinitions.Add(_reverbEffectDefinition);
        }
    }

    public void RemoveReverbEffectDefinition()
    {
        lock (_graphLock)
        {
            if (_sources is null || _reverbEffectDefinition is null) return;
            _sources.Primary.Node.EffectDefinitions.Remove(_reverbEffectDefinition);
            _reverbEffectDefinition = null;
        }
    }

    public bool IsReverbActive => _reverbEffectDefinition is not null;

    public void SeekTo(TimeSpan position)
    {
        lock (_graphLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            position = ClampPosition(position, TrackDuration);
            if (_sources is null || _audioGraph is null)
            {
                if (_playState != AudioPlayerState.Idle) _heldPosition = position;
                return;
            }
            SeekSources(position);
            UpdateSmtcTimeline(position, force: true);
            UpdateTaskbarProgress(position, force: true);
        }
        PositionUpdated?.Invoke(this, new(position));
    }

    private void SeekSources(TimeSpan position)
    {
        var graph = _audioGraph!;
        var playing = _playState == AudioPlayerState.Playing;
        if (playing) graph.Stop();
        try
        {
            ResetSpatialRenderer();
            _sources!.Seek(position);
            _heldPosition = position;
        }
        finally
        {
            if (playing) graph.Start();
        }
    }

    private void PositionNotificationTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_playState != AudioPlayerState.Playing || Volatile.Read(ref _disposed) != 0) return;
        try
        {
            // Observe the decoder's own position off the audio processing thread.
            var position = Position;
            UpdateTaskbarProgress(position);
            UpdateSmtcTimeline(position);
            PositionUpdated?.Invoke(this, new(position));
        }
        catch (Exception exception)
        {
            if (Interlocked.Exchange(ref _positionNotificationFailureLogged, 1) == 0)
                AppLog.Error("Audio playback position notification failed.", exception);
        }
    }

    bool IAudioPlayerService.CanRenderHeadTrackedAudio(string outputId)
    {
        lock (_graphLock) return CanRenderHeadTrackedAudio(outputId);
    }

    private bool CanRenderHeadTrackedAudio(string outputId) =>
        Volatile.Read(ref _disposed) == 0 && _audioGraph is { } graph && _deviceOutputNode is { } output &&
        string.Equals(graph.PrimaryRenderDevice?.Id, outputId, StringComparison.OrdinalIgnoreCase) &&
        HeadTrackedAudioRenderer.Supports(graph, output);

    bool IAudioPlayerService.IsHeadTrackingEnabled { get { lock (_graphLock) return _headTracking is not null; } }

    bool IAudioPlayerService.OwnsHeadTrackingTransport(string outputId)
    {
        lock (_graphLock) return GetHeadTrackingSession(outputId) is not null;
    }

    HeadTrackingAccessorySample? IAudioPlayerService.ReadHeadTrackingAccessory(string outputId)
    {
        lock (_graphLock) return GetHeadTrackingSession(outputId)?.GetSnapshot(30_000);
    }

    IDisposable? IAudioPlayerService.PauseHeadTrackingTransport(string outputId)
    {
        lock (_graphLock) return GetHeadTrackingSession(outputId)?.PauseTransport();
    }

    private HeadTrackedPlaybackSession? GetHeadTrackingSession(string outputId) =>
        _headTrackingSession is { } session && string.Equals(outputId, session.OutputId, StringComparison.OrdinalIgnoreCase)
            ? session : null;

    async Task<bool> IAudioPlayerService.SetHeadTrackedPlaybackAsync(string outputId, Guid container,
        IPlaybackAccessoryDriver driver, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        HeadTrackedPlaybackSession session;
        lock (_graphLock)
        {
            if (!CanRenderHeadTrackedAudio(outputId)) return false;
            if (!enabled)
            {
                StopHeadTracking();
                return true;
            }
            if (_headTrackingSession is not null) return _headTracking is not null && GetHeadTrackingSession(outputId) is not null;
            _headTrackingOutputId = outputId;
            _headTrackingSession = session = new(outputId, container, driver);
        }

        var applied = false;
        try
        {
            var first = session.Pose.FirstSample.Task;
            if (await Task.WhenAny(first, session.Completion).WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false) != first)
                return false;
            token.ThrowIfCancellationRequested();
            lock (_graphLock)
            {
                if (_headTrackingSession != session || !CanRenderHeadTrackedAudio(outputId)) return false;
                applied = TrySetHeadTracking(outputId, session.Pose);
                return applied;
            }
        }
        catch (TimeoutException) { return false; }
        finally
        {
            if (!applied)
            {
                lock (_graphLock)
                {
                    if (_headTrackingSession == session) StopHeadTracking();
                }
            }
        }
    }

    bool IAudioPlayerService.SetHeadTracking(string outputId, HeadTrackingPose? pose)
    {
        lock (_graphLock)
        {
            if (pose is null)
            {
                StopHeadTracking();
                return true;
            }
            return TrySetHeadTracking(outputId, pose);
        }
    }

    private bool TrySetHeadTracking(string outputId, HeadTrackingPose pose)
    {
        if (!CanRenderHeadTrackedAudio(outputId) || !TryStartSpatialRendering()) return false;
        if (!ReferenceEquals(_headTracking, pose))
        {
            _spatialUpdates?.Dispose();
            lock (_spatialControlLock) _headTracking = pose;
            _spatialUpdates = new(pose, UpdateHeadTracking, _playState == AudioPlayerState.Playing);
        }
        _headTrackingOutputId = outputId;
        return true;
    }

    private bool TryStartSpatialRendering()
    {
        if (_spatialRenderer is not null) return true;
        try
        {
            var input = _playbackBus!;
            var renderer = new HeadTrackedAudioRenderer(_audioGraph!, _deviceOutputNode!, input.OutgoingConnections[0]);
            try { input.AddOutgoingConnection(renderer.Tap); }
            catch { renderer.Dispose(); throw; }
            lock (_spatialControlLock) _spatialRenderer = renderer;
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Unable to start head-tracked stereo playback.", error);
            return false;
        }
    }

    private bool UpdateHeadTracking(HeadTrackingPose pose)
    {
        HeadTrackedAudioRenderer renderer;
        Exception? failure = null;
        lock (_spatialControlLock)
        {
            if (_playState != AudioPlayerState.Playing || Volatile.Read(ref _disposed) != 0 ||
                _spatialRenderer is not { } current || !ReferenceEquals(_headTracking, pose)) return false;
            renderer = current;
            try
            {
                if (!renderer.IsFailed) return renderer.Apply(pose);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                failure = error;
            }
        }
        // A replacement may have been installed while we were leaving the
        // control lock. Only the player that still owns this failure can retire it.
        lock (_graphLock)
        {
            if (ReferenceEquals(_spatialRenderer, renderer) && ReferenceEquals(_headTracking, pose))
                StopHeadTracking();
        }
        if (failure is not null) AppLog.Error("Unable to update head-tracked playback.", failure);
        return false;
    }

    private void ResetSpatialRenderer()
    {
        lock (_spatialControlLock) _spatialRenderer?.Reset();
    }

    private void StopHeadTracking()
    {
        var session = _headTrackingSession;
        _headTrackingSession = null;
        session?.Dispose();
        _headTrackingOutputId = null;
        lock (_spatialControlLock) _headTracking = null;
        _spatialUpdates?.Dispose();
        _spatialUpdates = null;
        ReleaseSpatialRenderer();
    }

    private void ReleaseSpatialRenderer()
    {
        HeadTrackedAudioRenderer renderer;
        lock (_spatialControlLock)
        {
            if (_spatialRenderer is not { } current) return;
            renderer = current;
            _spatialRenderer = null;
        }
        try
        {
            try { _playbackBus?.RemoveOutgoingConnection(renderer.Tap); }
            finally { renderer.Dispose(); }
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Unable to release the head-tracked stereo output.", error);
        }
    }

    private void OnSourceCompleted(AudioTrackSources sources, int epoch)
    {
        if (Volatile.Read(ref _disposed) == 0)
            _dispatcher.TryEnqueue(() => _ = CompleteTrackAsync(sources, epoch));
    }

    private async Task CompleteTrackAsync(AudioTrackSources sources, int epoch)
    {
        await _playbackTransitionLock.WaitAsync();
        try
        {
            lock (_graphLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || !ReferenceEquals(_sources, sources) ||
                    sources.Epoch != epoch || _playState != AudioPlayerState.Playing)
                    return;

                if (AudioPlayeRepeatMode == AudioPlayeRepeatMode.RepeatOne)
                {
                    SeekSources(TimeSpan.Zero);
                    UpdateTaskbarProgress(TimeSpan.Zero, force: true);
                    UpdateSmtcTimeline(TimeSpan.Zero, force: true);
                    TrackRestarted?.Invoke(this, EventArgs.Empty);
                    return;
                }
                StopCore();
                TrackEnded?.Invoke(this, new());
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Unable to process the end of the current track.", exception);
        }
        finally
        {
            _playbackTransitionLock.Release();
        }
    }

    private void LifetimeWindow_Closed(object? sender, WindowEventArgs args) => Dispose();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _lifetime.Cancel();
        if (_dispatcher.HasThreadAccess) DisposeOnDispatcher();
        else if (!_dispatcher.TryEnqueue(DisposeOnDispatcher)) _ = ReleaseGraphAsync();
        GC.SuppressFinalize(this);
    }

    private void DisposeOnDispatcher()
    {
        _positionNotificationTimer.Stop();
        _positionNotificationTimer.Tick -= PositionNotificationTimer_Tick;
        if (_lifetimeWindow is not null)
        {
            _lifetimeWindow.Closed -= LifetimeWindow_Closed;
            _lifetimeWindow = null;
        }
        if (_smtc is not null)
        {
            _smtc.ButtonPressed -= Smtc_ButtonPressed;
            _smtc = null;
        }
        _ = ReleaseGraphAsync();
    }

    private async Task ReleaseGraphAsync()
    {
        // A pending WinRT decoder/device-open operation owns this graph until it can
        // discard its candidate nodes. Never deadlock the window dispatcher on shutdown.
        await _playbackTransitionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await _releaseRetired.ConfigureAwait(false);
            lock (_graphLock)
            {
                try { _audioGraph?.Stop(); }
                finally
                {
                    StopHeadTracking();
                    ReleaseNodes(_sources, _deviceOutputNode, _audioGraph, _playbackBus);
                    _sources = null;
                    _cachedStemFiles?.Release();
                    _cachedStemFiles = null;
                    _deviceOutputNode = null;
                    _volumeNode = null;
                    _playbackBus = null;
                    _audioGraph = null;
                    _playState = AudioPlayerState.Idle;
                    _heldPosition = TimeSpan.Zero;
                    _reverbEffectDefinition = null;
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Unable to release the audio graph.", exception);
        }
        finally
        {
            await AirPodsPlaybackRoute.Follow(null).ConfigureAwait(false);
            _lifetime.Dispose();
            _playbackTransitionLock.Release();
        }
    }
}

