using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Mizon.Windows.Services;

internal sealed class AirPodsDriver : IPlaybackAccessoryDriver
{
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private static readonly List<string> Properties = [ContainerProperty];
    private static readonly HeadsetListeningMode[] StandardModes = [HeadsetListeningMode.Off, HeadsetListeningMode.NoiseCancellation, HeadsetListeningMode.Transparency];
    private static readonly HeadsetListeningMode[] AdaptiveModes = [.. StandardModes, HeadsetListeningMode.Adaptive];
    private static readonly AirPodsDriver[] Drivers = Array.ConvertAll(Enum.GetValues<AirPodsModel>(), model => new AirPodsDriver(model));
    private static readonly SemaphoreSlim Transport = new(1, 1);
    private static readonly byte[] Handshake = [0, 0, 4, 0, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] Features = [4, 0, 4, 0, 0x4d, 0, 0xff, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] Notifications = [4, 0, 4, 0, 0x0f, 0, 0xff, 0xff, 0xff, 0xff];
    private readonly AirPodsModel _model;
    private readonly ConcurrentDictionary<Guid, Session> _sessions = new();

    private AirPodsDriver(AirPodsModel model) => _model = model;
    internal static AirPodsDriver ForModel(AirPodsModel model) => Drivers[(int)model];
    public bool Matches(string? hardwareId) => AirPodsModels.Identify(hardwareId, null) == _model;
    public bool HasSeparateEarbudBatteries => !AirPodsModels.IsHeadphone(_model);
    public bool UsesLiveAccessoryStatus => true;
    public bool CanTrackHeadMotion(PlaybackAccessorySnapshot? status, GalaxyBudsFinish? finish, string title) =>
        status.HasValue && _model is AirPodsModel.AirPodsPro2Lightning or AirPodsModel.AirPodsPro2UsbC;
    public IReadOnlyList<HeadsetListeningMode> ListeningModes => !AirPodsModels.SupportsListeningModes(_model)
        ? Array.Empty<HeadsetListeningMode>() : AirPodsModels.SupportsAdaptive(_model) ? AdaptiveModes : StandardModes;
    public EarbudProductImages? GetProductImages(GalaxyBudsFinish? finish) => AirPodsModels.Images(_model);

    public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token,
        IProgress<PlaybackAccessorySnapshot>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult<PlaybackAccessorySnapshot?>(_sessions.TryGetValue(container, out var session)
            ? session.Latest : null);
    }

    public async Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
        HeadTrackingPose? pose = null)
    {
        if (!WPodsAapConnection.IsAvailable) return;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(token);
        setup.CancelAfter(TimeSpan.FromSeconds(7));
        var acquired = false;
        try
        {
            await Transport.WaitAsync(setup.Token).ConfigureAwait(false);
            acquired = true;
            var selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var items = await DeviceInformation.FindAllAsync(selector, Properties, DeviceInformationKind.AssociationEndpoint)
                .AsTask(setup.Token).ConfigureAwait(false);
            var match = items.FirstOrDefault(device =>
                device.Properties.TryGetValue(ContainerProperty, out var value) && value is Guid id && id == container);
            if (match is null) return;
            using var device = await BluetoothDevice.FromIdAsync(match.Id).AsTask(setup.Token).ConfigureAwait(false);
            if (device is null) return;
            await using var pipe = await WPodsAapConnection.ConnectAsync(device.BluetoothAddress, setup.Token).ConfigureAwait(false);
            if (pipe is null) return;
            var buffer = new byte[2048];
            var session = new Session(pipe);
            await pipe.WriteAsync(Handshake, setup.Token).ConfigureAwait(false);
            if (await WPodsAapConnection.ReadMessageAsync(pipe, buffer, setup.Token).ConfigureAwait(false) <= 1 || buffer[0] != 0)
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(100), setup.Token).ConfigureAwait(false);
            await pipe.WriteAsync(Features, setup.Token).ConfigureAwait(false);
            await pipe.WriteAsync(Notifications, setup.Token).ConfigureAwait(false);
            if (!_sessions.TryAdd(container, session)) return;
            try
            {
                if (pose is not null) await pipe.WriteAsync(AirPodsHeadMotion.Start, token).ConfigureAwait(false);
                await session.ReadAsync(buffer, progress, pose, token).ConfigureAwait(false);
            }
            finally { _sessions.TryRemove(container, out _); }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { token.ThrowIfCancellationRequested(); }
        finally { if (acquired) Transport.Release(); }
    }

    public ValueTask<bool> SetListeningModeAsync(Guid container, HeadsetListeningMode mode, CancellationToken token) =>
        ListeningModes.Contains(mode) && _sessions.TryGetValue(container, out var session)
            ? new(session.ChangeModeAsync(mode, token)) : ValueTask.FromResult(false);

    private sealed class Session(NamedPipeClientStream pipe)
    {
        private readonly AirPodsStatus _status = new();
        private readonly Lock _gate = new();
        private PlaybackAccessorySnapshot? _latest;
        private (HeadsetListeningMode Mode, TaskCompletionSource Acknowledged)? _pending;
        internal PlaybackAccessorySnapshot? Latest { get { lock (_gate) return _latest; } }

        internal async Task ReadAsync(byte[] buffer, IProgress<PlaybackAccessorySnapshot> progress, HeadTrackingPose? pose, CancellationToken token)
        {
            var motion = pose is null ? null : new AirPodsHeadMotion();
            try
            {
                while (true)
                {
                    var size = await WPodsAapConnection.ReadMessageAsync(pipe, buffer, token).ConfigureAwait(false);
                    if (size == 0 || buffer[0] == 1) return;
                    if (buffer[0] != 0) continue;
                    if (motion is not null && motion.TryRead(buffer.AsSpan(1, size - 1), out var orientation))
                    {
                        pose!.Update(orientation);
                        continue;
                    }
                    if (!_status.Apply(buffer.AsSpan(1, size - 1))) continue;
                    var snapshot = _status.Snapshot;
                    progress.Report(snapshot);
                    lock (_gate)
                    {
                        _latest = snapshot;
                        if (_pending is { } pending && buffer[5] == 9 && snapshot.ListeningMode == pending.Mode)
                            pending.Acknowledged.TrySetResult();
                    }
                }
            }
            finally
            {
                lock (_gate) _pending?.Acknowledged.TrySetCanceled();
                if (motion is not null && pipe.IsConnected)
                {
                    using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                    try { await pipe.WriteAsync(AirPodsHeadMotion.Stop, stop.Token).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
                }
            }
        }

        internal async Task<bool> ChangeModeAsync(HeadsetListeningMode desired, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                if (_pending.HasValue || _latest?.ListeningMode is null) return false;
                if (_latest.Value.ListeningMode == desired) return true;
                _pending = (desired, acknowledged);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                byte[] command = [4, 0, 4, 0, 9, 0, 0x0d, (byte)desired, 0, 0, 0];
                await pipe.WriteAsync(command, timeout.Token).ConfigureAwait(false);
                await acknowledged.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
            {
                token.ThrowIfCancellationRequested();
                return false;
            }
            finally { lock (_gate) _pending = null; }
        }
    }
}
