global using DispatcherQueueTimer = Windows.System.DispatcherQueueTimer;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Shared.Mvvm;
using Windows.Devices.Enumeration;

// Use the Windows system dispatcher/timer on a dedicated thread, without starting WinUI.
namespace Microsoft.UI.Dispatching { }

namespace Mizon.Windows.Features.Music.Details
{
    public partial class MusicPageViewModel : ViewModelBase
    {
        private readonly global::Windows.System.DispatcherQueue _dispatcherQueue;
        private readonly TestPlayer _audioPlayerService = new();

        internal MusicPageViewModel(global::Windows.System.DispatcherQueue queue)
        {
            _dispatcherQueue = queue;
            _audioDeviceDetailsTimer = queue.CreateTimer();
            _audioDeviceDetailsTimer.Interval = TimeSpan.FromSeconds(1);
            _audioDeviceDetailsTimer.Tick += AudioDeviceDetailsTimer_Tick;
        }

        internal void ExpireBluetoothSample()
        {
            _nextBluetoothRead = Environment.TickCount64 - 1;
            foreach (var item in AudioDevices)
                item.ExpireBluetoothTelemetry(Environment.TickCount64 + BluetoothFreshnessMilliseconds, BluetoothFreshnessMilliseconds);
        }

        internal void StartSyntheticOutputLifetime()
        {
            _audioRenderLifetime = new();
            IsAudioDeviceListReady = true;
        }
        internal void RefreshSyntheticOutputs() => RefreshVisibleAudioOutputs();
        internal void SetSpatialSample(PlaybackAccessorySnapshot snapshot) =>
            _audioPlayerService.SpatialSample = new(snapshot, Environment.TickCount64);

        internal TaskCompletionSource DelayNextDeviceSwitch() =>
            _audioPlayerService.NextSwitch = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool PlayerSpatialAudioIsEnabled => _audioPlayerService.IsHeadTrackingEnabled;
    }
}

namespace Mizon.Windows.Features.Music.Details
{
    internal sealed class TestPlayer
    {
        public TaskCompletionSource? NextSwitch { get; set; }
        public bool IsHeadTrackingEnabled { get; private set; }
        public bool CanRenderHeadTrackedAudio(string outputId) => outputId == "synthetic-buds3";
        public bool OwnsHeadTrackingTransport(string outputId) => IsHeadTrackingEnabled && outputId == "synthetic-buds3";
        public HeadTrackingAccessorySample? SpatialSample { get; set; }
        public HeadTrackingAccessorySample? ReadHeadTrackingAccessory(string outputId) =>
            OwnsHeadTrackingTransport(outputId) ? SpatialSample : null;
        public IDisposable? PauseHeadTrackingTransport(string outputId) => null;
        public Task<bool> SetHeadTrackedPlaybackAsync(string outputId, Guid container, IPlaybackAccessoryDriver driver, bool enabled,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!CanRenderHeadTrackedAudio(outputId)) return Task.FromResult(false);
            IsHeadTrackingEnabled = enabled;
            return Task.FromResult(true);
        }
        public Task ChangeOutputDeviceAsync(DeviceInformation device, bool isBluetooth)
        {
            var pending = NextSwitch;
            NextSwitch = null;
            IsHeadTrackingEnabled = false;
            return pending?.Task ?? Task.CompletedTask;
        }
    }
}

namespace Mizon.Windows.Integrations.Audio.GalaxyBuds
{
    internal static class SamsungBudsReader
    {
        internal static readonly TaskCompletionSource Diagnostics = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource LiveUpdate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource WatchClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static TaskCompletionSource<bool>? Confirmation { get; set; }
        internal static EarbudPlacement CommandPlacement { get; set; } = EarbudPlacement.Wearing;
        internal static int CommandCalls;
        internal static int WatchStarts, WatchStops;
        private static bool _enabled;

        internal static async Task<PlaybackAccessorySnapshot?> ReadAsync(Guid container, bool? wanted, CancellationToken token,
            IProgress<PlaybackAccessorySnapshot>? progress = null)
        {
            if (wanted is bool enabled)
            {
                Interlocked.Increment(ref CommandCalls);
                if (Confirmation is not { } response || !await response.Task.WaitAsync(token)) return null;
                _enabled = enabled;
                return new(new(81, CommandPlacement), new(80, EarbudPlacement.InCase), 60, enabled, Model: GalaxyBudsModel.Buds3);
            }

            var status = new PlaybackAccessorySnapshot(new(81, EarbudPlacement.Wearing), new(80, EarbudPlacement.InCase), 60, _enabled, Model: GalaxyBudsModel.Buds3);
            SamsungCaseChargeCache.RecordStatus(container, status, Environment.TickCount64);
            progress?.Report(status);
            await Diagnostics.Task.WaitAsync(token);
            return status with { Left = status.Left with { Temperature = 35 } };
        }

        internal static async Task WatchAsync(Guid container, IProgress<PlaybackAccessorySnapshot> progress, CancellationToken token,
            HeadTrackingPose? pose = null)
        {
            Interlocked.Increment(ref WatchStarts);
            try
            {
                var snapshot = await ReadAsync(container, null, token, progress);
                if (snapshot is not { } status) return;
                progress.Report(status);
                pose?.Update(System.Numerics.Quaternion.Identity);
                await LiveUpdate.Task.WaitAsync(token);
                var missingCase = status with { Left = new(80, EarbudPlacement.Idle), CaseCharge = null };
                SamsungCaseChargeCache.RecordStatus(container, missingCase, Environment.TickCount64);
                progress.Report(missingCase);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally
            {
                // This notification models a callback already queued during cancellation.
                progress.Report(new(new(17, EarbudPlacement.Disconnected), default, null, false));
                Interlocked.Increment(ref WatchStops);
                WatchClosed.TrySetResult();
            }
        }
    }
}

namespace Mizon.Windows.Infrastructure.Diagnostics
{
    internal static class AppLog
    {
        internal static void Information(string message) => Console.WriteLine(message);
        internal static void Error(string message, Exception error) => Console.Error.WriteLine($"{message} {error.Message}");
    }
}

namespace Mizon.Windows.Integrations.Audio
{
    internal static class BluetoothBatteryReader
    {
        internal static bool IsDeviceError(Exception error) => error is IOException or InvalidOperationException or
            UnauthorizedAccessException or System.Runtime.InteropServices.COMException;
        internal static readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource FinishFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static int Calls;
        internal static string[] LastEndpointIds = [];
        internal static bool LastIncludeSignal;

        internal static async Task<IReadOnlyDictionary<string, BluetoothAudioTelemetry>> ReadAsync(
            IReadOnlyList<string> endpointIds, CancellationToken token, IReadOnlySet<string>? chargingEndpoints = null,
            bool includeSignal = true)
        {
            LastEndpointIds = endpointIds.ToArray();
            LastIncludeSignal = includeSignal;
            var call = Interlocked.Increment(ref Calls);
            if (call == 1)
            {
                Started.SetResult();
                using var registration = token.Register(() => Cancelled.TrySetResult());
                await FinishFirst.Task.WaitAsync(token);
            }
            else await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return endpointIds.ToDictionary(id => id, _ => new BluetoothAudioTelemetry(null, 43, 74, -58, true));
        }
    }
}
