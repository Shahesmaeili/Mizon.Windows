using System;
using System.Collections.Generic;
using Mizon.Windows.Integrations.Audio.AirPods;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal sealed class AirPodsDriver(AirPodsModel model) : IPlaybackAccessoryDriver
{
    private const ushort AppleCompanyId = 0x004c;
    private const int ProximityPacketLength = 27;
    private const string ContainerProperty = "System.Devices.Aep.ContainerId";
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";
    private const string AddressTypeProperty = "System.Devices.Aep.Bluetooth.Le.AddressType";
    private static readonly List<string> IdentityProperties = [ContainerProperty, AddressProperty, AddressTypeProperty];
    private static readonly AirPodsDriver[] Drivers = Array.ConvertAll(Enum.GetValues<AirPodsModel>(), value => new AirPodsDriver(value));

    private static SessionBinding? _active;
    private static readonly IReadOnlyList<HeadsetListeningMode> NoiseModes = Array.AsReadOnly(
        new[] { HeadsetListeningMode.Off, HeadsetListeningMode.NoiseCancellation,
            HeadsetListeningMode.Transparency, HeadsetListeningMode.Adaptive });

    internal static IDisposable Bind(Guid container, AirPodsModel model, AirPodsAapSession session)
    {
        if (container == Guid.Empty || session.Completion.IsCompleted)
            throw new InvalidOperationException("The selected AirPods accessory session is unavailable.");
        var binding = new SessionBinding(container, model, session);
        if (Interlocked.CompareExchange(ref _active, binding, null) is not null)
            throw new InvalidOperationException("An AirPods accessory session is already bound.");
        return binding;
    }

    internal static bool HasLiveSession(Guid container) =>
        Volatile.Read(ref _active) is { } binding && binding.Container == container && !binding.Session.Completion.IsCompleted;

    private AirPodsAapSession? GetSession(Guid container) =>
        Volatile.Read(ref _active) is { } binding && binding.Container == container && binding.Model == model &&
        !binding.Session.Completion.IsCompleted ? binding.Session : null;

    public IReadOnlyList<HeadsetListeningMode> GetListeningModes(Guid container) =>
        GetSession(container)?.Snapshot?.ListeningMode is not null ? NoiseModes : Array.Empty<HeadsetListeningMode>();

    public bool CanTrackHeadMotion(PlaybackAccessorySnapshot? status, GalaxyBudsFinish? finish, string title) =>
        model == AirPodsModel.AirPodsPro2UsbC && status is { AirPodsMotionAvailable: true };

    public ValueTask<bool> SetListeningModeAsync(Guid container, HeadsetListeningMode mode, CancellationToken token) =>
        GetSession(container) is { } session && mode is >= HeadsetListeningMode.Off and <= HeadsetListeningMode.Adaptive
            ? session.SetModeAsync(mode, token)
            : ValueTask.FromResult(false);

    private PlaybackAccessorySnapshot? ConfirmedSnapshot(PlaybackAccessorySnapshot? reported) =>
        reported is { } snapshot && model == AirPodsModel.AirPodsPro2UsbC
            ? snapshot with { AirPodsMotionAvailable = true }
            : reported;

    internal static AirPodsDriver ForModel(AirPodsModel model) => Drivers[(int)model];
    public bool Matches(string? hardwareId) => AirPodsModels.Identify(hardwareId, null) == model;
    public bool HasSeparateEarbudBatteries => !AirPodsModels.IsHeadphone(model);
    public EarbudProductImages? GetProductImages(GalaxyBudsFinish? finish) => AirPodsModels.Images(model);

    public ValueTask<PlaybackAccessorySnapshot?> ReadAsync(Guid container, BluetoothAudioTelemetry standard, CancellationToken token,
        IProgress<PlaybackAccessorySnapshot>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        if (ConfirmedSnapshot(GetSession(container)?.Snapshot) is { } exact)
            return ValueTask.FromResult<PlaybackAccessorySnapshot?>(exact);
        return ValueTask.FromResult<PlaybackAccessorySnapshot?>(standard == default ? null : new(
            new(standard.LeftBatteryPercent, null), new(standard.RightBatteryPercent, null), null, null,
            DeviceCharge: HasSeparateEarbudBatteries ? null : standard.BatteryPercent, DeviceIsCharging: standard.DeviceIsCharging));
    }

    public async Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
        HeadTrackingPose? pose = null)
    {
        if (GetSession(container) is { } session)
        {
            await WatchSessionAsync(session, progress, pose, token).ConfigureAwait(false);
            return;
        }
        if (!HasSeparateEarbudBatteries || pose is not null) return;
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new Lock();
        var addresses = new Dictionary<BluetoothRadioAddress, Guid>();
        PlaybackAccessorySnapshot? last = null;
        long lastReport = 0;
        DateTimeOffset started = default;
        bool closed = false;
        bool startRequested = false;

        void Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            if (args.IsAnonymous || !BluetoothAudioSignalReader.IsFreshSample(args.RawSignalStrengthInDBm, args.Timestamp, started) ||
                !IsSelected(addresses, new(args.BluetoothAddress, args.BluetoothAddressType), container)) return;

            try
            {
                Span<byte> packet = stackalloc byte[ProximityPacketLength];
                foreach (var section in args.Advertisement.ManufacturerData)
                {
                    if (section.CompanyId != AppleCompanyId || section.Data is not { Length: ProximityPacketLength } data) continue;
                    using var reader = DataReader.FromBuffer(data);
                    for (var index = 0; index < packet.Length; index++) packet[index] = reader.ReadByte();
                    if (!TryReadProximityPacket(packet, model, out var snapshot)) continue;

                    lock (gate)
                    {
                        if (closed || token.IsCancellationRequested) return;
                        var now = Environment.TickCount64;
                        if (last == snapshot && now - lastReport < 5_000) return;
                        last = snapshot;
                        lastReport = now;
                        progress.Report(snapshot with { CaseObservedAt = snapshot.CaseCharge.HasValue ? now : null });
                    }
                    return;
                }
            }
            catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error)) { }
        }

        void Stopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args) => stopped.TrySetResult();

        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(token).ConfigureAwait(false);
            if (adapter is null || !adapter.IsLowEnergySupported) return;
            using var setup = CancellationTokenSource.CreateLinkedTokenSource(token);
            setup.CancelAfter(TimeSpan.FromSeconds(4));
            var classic = FindPairedAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), setup.Token);
            var lowEnergy = FindPairedAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), setup.Token);
            await Task.WhenAll(classic, lowEnergy).WaitAsync(setup.Token).ConfigureAwait(false);
            AddAddresses(addresses, classic.Result, lowEnergy: false);
            AddAddresses(addresses, lowEnergy.Result, lowEnergy: true);
            if (!addresses.ContainsValue(container)) return;

            var filter = new BluetoothLEAdvertisementFilter();
            filter.BytePatterns.Add(new BluetoothLEAdvertisementBytePattern(BluetoothLEAdvertisementDataTypes.ManufacturerSpecificData, 0,
                CryptographicBuffer.CreateFromByteArray([0x4c, 0x00, 0x07, 0x19, 0x01])));
            watcher.AdvertisementFilter = filter;
            watcher.AllowExtendedAdvertisements = adapter.IsExtendedAdvertisingSupported;
            watcher.Received += Received;
            watcher.Stopped += Stopped;
            token.ThrowIfCancellationRequested();
            started = DateTimeOffset.UtcNow;
            watcher.Start();
            startRequested = true;
            // Start may return before the system watcher leaves Created.
            if (watcher.Status is not (BluetoothLEAdvertisementWatcherStatus.Aborted or BluetoothLEAdvertisementWatcherStatus.Stopped))
                await stopped.Task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception error) when (BluetoothBatteryReader.IsDeviceError(error)) { token.ThrowIfCancellationRequested(); }
        finally
        {
            lock (gate) closed = true;
            watcher.Received -= Received;
            watcher.Stopped -= Stopped;
            if (startRequested && watcher.Status is BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Created)
                watcher.Stop();
        }
    }

    private async Task WatchSessionAsync(AirPodsAapSession session, IProgress<PlaybackAccessorySnapshot> progress,
        HeadTrackingPose? pose, CancellationToken token)
    {
        var watchGate = new Lock();
        void Changed(PlaybackAccessorySnapshot _)
        {
            lock (watchGate)
                if (!token.IsCancellationRequested && ConfirmedSnapshot(session.Snapshot) is { } report) progress.Report(report);
        }

        session.Changed += Changed;
        try
        {
            Changed(default);
            if (pose is not null) await session.SetHeadTrackingAsync(pose, token).ConfigureAwait(false);
            await session.Completion.WaitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            session.Changed -= Changed;
            if (pose is not null && !session.Completion.IsCompleted)
            {
                try { await session.SetHeadTrackingAsync(null, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception error) when (error is System.IO.IOException or OperationCanceledException) { }
            }
        }
    }

    private sealed record SessionBinding(Guid Container, AirPodsModel Model, AirPodsAapSession Session) : IDisposable
    {
        public void Dispose() => Interlocked.CompareExchange(ref _active, null, this);
    }

    private static async Task<DeviceInformationCollection> FindPairedAsync(string selector, CancellationToken token) =>
        await DeviceInformation.FindAllAsync(selector, IdentityProperties, DeviceInformationKind.AssociationEndpoint)
            .AsTask(token).ConfigureAwait(false);

    private static void AddAddresses(Dictionary<BluetoothRadioAddress, Guid> addresses, DeviceInformationCollection devices, bool lowEnergy)
    {
        foreach (var device in devices)
        {
            if (!device.Properties.TryGetValue(ContainerProperty, out var group) || group is not Guid id || id == Guid.Empty ||
                !device.Properties.TryGetValue(AddressProperty, out var address)) continue;
            device.Properties.TryGetValue(AddressTypeProperty, out var type);
            if (BluetoothRadioAddress.TryCreate(address, lowEnergy ? type : 0, out var key))
                AddIdentity(addresses, key, id);
        }
    }

    internal static void AddIdentity(Dictionary<BluetoothRadioAddress, Guid> addresses, BluetoothRadioAddress address, Guid id)
    {
        if (!addresses.TryAdd(address, id) && addresses[address] != id) addresses[address] = Guid.Empty;
    }

    internal static bool IsSelected(Dictionary<BluetoothRadioAddress, Guid> addresses, BluetoothRadioAddress address, Guid selected) =>
        selected != Guid.Empty && addresses.TryGetValue(address, out var id) && id == selected;

    // Clear-text proximity advertisements give coarse 10% readings. The encrypted suffix is not used.
    internal static bool TryReadProximityPacket(ReadOnlySpan<byte> packet, AirPodsModel model, out PlaybackAccessorySnapshot snapshot)
    {
        snapshot = default;
        if (AirPodsModels.IsHeadphone(model) || packet.Length != ProximityPacketLength ||
            packet[0] != 0x07 || packet[1] != 0x19 || packet[2] != 1 || AirPodsModels.FromProductId((ushort)(packet[3] | packet[4] << 8)) != model)
            return false;

        int status = packet[5], levels = packet[6], power = packet[7];
        bool primaryLeft = (status & 0x20) != 0;
        bool primaryInCase = (status & 0x40) != 0;
        var first = ReadEarbud(levels & 0xf, (power & 0x10) != 0, (status & (primaryInCase ? 0x02 : 0x08)) != 0);
        var second = ReadEarbud(levels >> 4, (power & 0x20) != 0, (status & (primaryInCase ? 0x08 : 0x02)) != 0);
        var caseLevel = DecodeCharge(power & 0xf);
        snapshot = new(primaryLeft ? first : second, primaryLeft ? second : first, caseLevel, NoiseCancellation: null,
            CaseIsCharging: caseLevel.HasValue ? (power & 0x40) != 0 : null);
        return snapshot != default;
    }

    private static EarbudStatus ReadEarbud(int level, bool charging, bool wearing) =>
        new(DecodeCharge(level), level > 10 ? null : wearing ? EarbudPlacement.Wearing : charging ? EarbudPlacement.Charging : EarbudPlacement.Idle);

    private static byte? DecodeCharge(int level) => level <= 10 ? (byte)(level * 10) : null;
}
