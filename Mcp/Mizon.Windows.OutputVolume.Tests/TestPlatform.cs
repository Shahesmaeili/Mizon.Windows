global using DispatcherQueueTimer = Windows.System.DispatcherQueueTimer;
using Windows.Devices.Enumeration;
using Mizon.Windows.Services;

// Use the Windows system dispatcher/timer on a dedicated thread, without starting WinUI.
namespace Microsoft.UI.Dispatching { }

namespace Mizon.Windows.ViewModels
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
            _bluetoothExpiresAt = Environment.TickCount64 - 1;
        }

        internal TaskCompletionSource DelayNextDeviceSwitch() =>
            _audioPlayerService.NextSwitch = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool PlayerSpatialAudioIsEnabled => _audioPlayerService.IsHeadTrackingEnabled;
    }
}

namespace Mizon.Windows.Services
{
    internal sealed class TestPlayer
    {
        public TaskCompletionSource? NextSwitch { get; set; }
        public bool IsHeadTrackingEnabled { get; private set; }
        public bool CanRenderHeadTrackedAudio(string outputId) => outputId == "synthetic-buds3";
        public bool OwnsHeadTrackingTransport(string outputId) => IsHeadTrackingEnabled && outputId == "synthetic-buds3";
        public HeadTrackingAccessorySample? ReadHeadTrackingAccessory(string outputId) => null;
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

    internal static class SamsungBudsReader
    {
        internal static readonly TaskCompletionSource Diagnostics = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource LiveUpdate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource WatchClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static TaskCompletionSource<bool>? Confirmation { get; set; }
        internal static EarbudPlacement CommandPlacement { get; set; } = EarbudPlacement.Wearing;
        internal static int CommandCalls;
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
                WatchClosed.TrySetResult();
            }
        }
    }

    internal static class AppLog
    {
        internal static void Error(string message, Exception error) => Console.Error.WriteLine($"{message} {error.Message}");
    }

    internal static class BluetoothBatteryReader
    {
        internal static bool IsDeviceError(Exception error) => error is IOException or InvalidOperationException or
            UnauthorizedAccessException or System.Runtime.InteropServices.COMException;
        internal static readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource FinishFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static int Calls;

        internal static async Task<IReadOnlyDictionary<string, BluetoothAudioTelemetry>> ReadAsync(
            IReadOnlyList<string> endpointIds, CancellationToken token, IReadOnlySet<string>? chargingEndpoints = null)
        {
            var call = Interlocked.Increment(ref Calls);
            if (call == 2)
                return endpointIds.ToDictionary(id => id, _ => new BluetoothAudioTelemetry(null, 43, 74, -58, true));
            if (call == 1) Started.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally
            {
                if (call == 1)
                {
                    Cancelled.SetResult();
                    await FinishFirst.Task;
                }
            }
            throw new InvalidOperationException();
        }
    }
}
