using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Mizon.Windows.Features.Music.Playback;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal sealed class AirPodsAapSession : IAsyncDisposable
{
    private readonly IAirPodsAapPackets _packets;
    private readonly SemaphoreSlim _command = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _lifetime;
    private readonly Lock _stateGate = new();
    private readonly AirPodsAapProtocol _protocol = new();
    private readonly Task _receive;
    private PlaybackAccessorySnapshot? _snapshot;
    private PendingMode? _pendingMode;
    private MotionFeed? _motion;
    private int _disposed;

    private AirPodsAapSession(IAirPodsAapPackets packets)
    {
        _packets = packets;
        _lifetime = _stop.Token;
        _receive = ReceiveAsync(_lifetime);
    }

    internal event Action<PlaybackAccessorySnapshot>? Changed;

    internal PlaybackAccessorySnapshot? Snapshot
    {
        get { lock (_stateGate) return _snapshot; }
    }

    internal Task Completion => _receive;

    internal static async Task<AirPodsAapSession> ConnectAsync(IAirPodsAapPackets packets, CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            foreach (var command in AirPodsAapCommands.Handshake)
                await packets.SendAsync(command, timeout.Token).ConfigureAwait(false);
            byte[] response = new byte[1024];
            var bytes = await packets.ReceiveAsync(response, timeout.Token).ConfigureAwait(false);
            if (bytes < 4 || !(response[0] == 4 && response[1] == 0))
                throw new IOException("AirPods did not acknowledge the accessory handshake.");

            await packets.SendAsync(AirPodsAapCommands.Capabilities, timeout.Token).ConfigureAwait(false);
            await packets.SendAsync(AirPodsAapCommands.Notifications, timeout.Token).ConfigureAwait(false);
            return new(packets);
        }
        catch
        {
            await packets.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal async ValueTask<bool> SetModeAsync(HeadsetListeningMode mode, CancellationToken token)
    {
        var request = new PendingMode(mode);
        var packet = AirPodsAapProtocol.SetMode(mode);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try { await _command.WaitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        try
        {
            lock (_stateGate)
            {
                if (_receive.IsCompleted) return false;
                if (_snapshot?.ListeningMode == mode) return true;
                _pendingMode = request;
            }
            await _packets.SendAsync(packet, limit.Token).ConfigureAwait(false);
            return await request.Confirmed.Task.WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        finally
        {
            lock (_stateGate) _pendingMode = null;
            _command.Release();
        }
    }

    internal async ValueTask SetHeadTrackingAsync(HeadTrackingPose? pose, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        await _command.WaitAsync(limit.Token).ConfigureAwait(false);
        try
        {
            if (_receive.IsCompleted) throw new IOException("The AirPods accessory session ended.");
            if (ReferenceEquals(Volatile.Read(ref _motion)?.Pose, pose)) return;
            var next = pose is null ? null : new MotionFeed(pose);
            var prior = Interlocked.Exchange(ref _motion, next);
            try
            {
                if (prior is null || next is null)
                    await _packets.SendAsync(next is null ? AirPodsAapCommands.StopTracking : AirPodsAapCommands.StartTracking, limit.Token).ConfigureAwait(false);
            }
            catch
            {
                Interlocked.CompareExchange(ref _motion, prior, next);
                throw;
            }
            prior?.Pose.Pause();
        }
        finally { _command.Release(); }
    }

    private async Task ReceiveAsync(CancellationToken token)
    {
        byte[] buffer = new byte[1024];
        try
        {
            while (true)
            {
                int count = await _packets.ReceiveAsync(buffer, token).ConfigureAwait(false);
                if (count == 0) return;
                if (count < 0 || count > buffer.Length) throw new IOException("Invalid AirPods message length.");

                ReadOnlySpan<byte> packet = buffer.AsSpan(0, count);
                if (Volatile.Read(ref _motion) is { } motion && motion.Decoder.TryRead(packet, out var orientation))
                {
                    if (ReferenceEquals(motion, Volatile.Read(ref _motion))) motion.Pose.Update(orientation);
                    continue;
                }

                PlaybackAccessorySnapshot snapshot;
                bool changed;
                lock (_stateGate)
                {
                    snapshot = _snapshot.GetValueOrDefault();
                    if (!_protocol.TryReadStatus(packet, ref snapshot, Environment.TickCount64)) continue;
                    changed = _snapshot != snapshot;
                    _snapshot = snapshot;
                    if (packet[4] == 9 && _pendingMode is { } pending && snapshot.ListeningMode == pending.Mode)
                        pending.Confirmed.TrySetResult(true);
                }
                if (changed) Changed?.Invoke(snapshot);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) when (token.IsCancellationRequested) { }
        finally
        {
            Interlocked.Exchange(ref _motion, null)?.Pose.Pause();
            lock (_stateGate)
            {
                _pendingMode?.Confirmed.TrySetResult(false);
                _snapshot = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            try { await SetHeadTrackingAsync(null, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or OperationCanceledException) { }
        }
        finally
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            try
            {
                try { await _packets.DisposeAsync().ConfigureAwait(false); }
                finally { await _receive.ConfigureAwait(false); }
            }
            finally { _stop.Dispose(); }
        }
    }

    private sealed record MotionFeed(HeadTrackingPose Pose)
    {
        internal AirPodsHeadMotion Decoder { get; } = new();
    }

    private sealed record PendingMode(HeadsetListeningMode Mode)
    {
        internal TaskCompletionSource<bool> Confirmed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
