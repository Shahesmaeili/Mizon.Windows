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
    }
}

namespace Mizon.Windows.Services
{
    internal sealed class TestPlayer
    {
        public Task ChangeOutputDeviceAsync(DeviceInformation device, bool isBluetooth) => Task.CompletedTask;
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
            IReadOnlyList<string> endpointIds, CancellationToken token)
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
