
using System;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Audio;
namespace Mizon.Windows.Features.Music.Playback;

// Owns the Samsung serial connection for the selected playback output. The device
// picker can read its latest status without starting another Bluetooth session.
internal sealed class HeadTrackedPlaybackSession : IProgress<PlaybackAccessorySnapshot>, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _watch;
    private TaskCompletionSource? _resume;
    private int _pauses;
    private bool _disposed;
    private HeadTrackingAccessorySample? _latest;

    internal string OutputId { get; }
    internal HeadTrackingPose Pose { get; } = new(calibrateHeadingBias: true);
    internal Task Completion { get; }

    internal HeadTrackedPlaybackSession(string outputId, Guid container, IPlaybackAccessoryDriver driver)
    {
        OutputId = outputId;
        var token = _stop.Token;
        Completion = Task.Run(() => WatchAsync(container, driver, token));
    }

    internal HeadTrackingAccessorySample? GetSnapshot(long maxAge)
    {
        var sample = Volatile.Read(ref _latest);
        return sample is not null && Environment.TickCount64 - sample.Timestamp < maxAge ? sample : null;
    }

    void IProgress<PlaybackAccessorySnapshot>.Report(PlaybackAccessorySnapshot snapshot)
    {
        lock (_gate)
        {
            if (!_disposed && _pauses == 0) Volatile.Write(ref _latest, new(snapshot, Environment.TickCount64));
        }
    }

    internal IDisposable? PauseTransport()
    {
        lock (_gate)
        {
            if (_disposed) return null;
            _pauses++;
            _resume ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _latest, null);
            _watch?.Cancel();
            return new PauseLease(this);
        }
    }

    private void ResumeTransport()
    {
        lock (_gate)
        {
            if (--_pauses != 0) return;
            _resume?.TrySetResult();
            _resume = null;
        }
    }

    private async Task WatchAsync(Guid container, IPlaybackAccessoryDriver driver, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                CancellationTokenSource? watch;
                Task? resume;
                lock (_gate)
                {
                    if (_disposed) return;
                    resume = _resume?.Task;
                    watch = resume is null ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
                    _watch = watch;
                }
                if (watch is null)
                {
                    await resume!.WaitAsync(token).ConfigureAwait(false);
                    continue;
                }

                try { await driver.WatchAsync(container, this, watch.Token, Pose).ConfigureAwait(false); }
                catch (OperationCanceledException) when (watch.IsCancellationRequested) { }
                catch (Exception error) { AppLog.Error("Head-tracking Bluetooth connection ended.", error); }
                finally
                {
                    Pose.Pause();
                    lock (_gate)
                    {
                        _watch = null;
                        watch.Dispose();
                    }
                }
                lock (_gate) resume = _resume?.Task;
                if (resume is null && !watch.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { _stop.Dispose(); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _stop.Cancel();
        }
    }

    private sealed class PauseLease(HeadTrackedPlaybackSession owner) : IDisposable
    {
        private HeadTrackedPlaybackSession? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.ResumeTransport();
    }
}

internal sealed record HeadTrackingAccessorySample(PlaybackAccessorySnapshot Snapshot, long Timestamp);

// Listener changes belong off AudioGraph's real-time callback. One worker follows
// the newest report, coalescing packets without queuing a work item per sensor event.
internal sealed class HeadTrackingUpdates : IDisposable
{
    private readonly object _gate = new();
    private readonly HeadTrackingPose _pose;
    private readonly Func<HeadTrackingPose, bool> _apply;
    private bool _playing;
    private bool _pending;
    private bool _stopped;

    internal HeadTrackingUpdates(HeadTrackingPose pose, Func<HeadTrackingPose, bool> apply, bool playing)
    {
        _pose = pose;
        _apply = apply;
        _playing = _pending = playing;
        var thread = new Thread(Run) { IsBackground = true, Name = "Mizon spatial listener" };
        pose.SampleChanged += OnSample;
        try { thread.Start(); }
        catch { pose.SampleChanged -= OnSample; throw; }
    }

    private void OnSample()
    {
        lock (_gate)
        {
            if (!_playing || _pending || _stopped) return;
            _pending = true;
            Monitor.Pulse(_gate);
        }
    }

    internal void SetPlaying(bool playing)
    {
        lock (_gate)
        {
            _playing = _pending = playing;
            Monitor.Pulse(_gate);
        }
    }

    private void Run()
    {
        var moving = false;
        while (true)
        {
            lock (_gate)
            {
                while (!_stopped && !_pending)
                {
                    // Recheck audio readiness and pose expiry even when the radio falls silent.
                    if (!Monitor.Wait(_gate, _playing ? (moving ? 6 : 25) : Timeout.Infinite)) break;
                }
                if (_stopped) return;
                _pending = false;
            }
            moving = _apply(_pose);
        }
    }

    public void Dispose()
    {
        _pose.SampleChanged -= OnSample;
        lock (_gate)
        {
            _stopped = true;
            Monitor.Pulse(_gate);
        }
    }
}
