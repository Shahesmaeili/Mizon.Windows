using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Microsoft.UI.Dispatching
{
    public sealed class DispatcherQueue : IDisposable
    {
        private readonly BlockingCollection<Action> _callbacks = new();
        private readonly Thread _thread;

        public DispatcherQueue()
        {
            _thread = new Thread(() =>
            {
                try
                {
                    foreach (var callback in _callbacks.GetConsumingEnumerable()) callback();
                }
                finally { global::Mizon.Windows.Features.Music.Playback.WinRT.Interop.WindowNative.CloseThreadWindow(); }
            }) { IsBackground = true, Name = "Track audio test dispatcher" };
            _thread.Start();
        }
        public bool HasThreadAccess => Thread.CurrentThread == _thread;
        public DispatcherQueueTimer CreateTimer() => new(this);
        public bool TryEnqueue(Action callback)
        {
            try { return _callbacks.TryAdd(callback); }
            catch (InvalidOperationException) { return false; }
        }
        public void Dispose()
        {
            _callbacks.CompleteAdding();
            _thread.Join();
            _callbacks.Dispose();
        }
    }

    public sealed class DispatcherQueueTimer(DispatcherQueue queue)
    {
        private Timer? _timer;
        public TimeSpan Interval { get; set; }
        public event Action<DispatcherQueueTimer, object>? Tick;
        public void Start() => _timer ??= new(_ => queue.TryEnqueue(() => Tick?.Invoke(this, EventArgs.Empty)), null, Interval, Interval);
        public void Stop() => Interlocked.Exchange(ref _timer, null)?.Dispose();
    }
}

namespace Microsoft.UI.Xaml
{
    public sealed class WindowEventArgs : EventArgs;
    public delegate void WindowClosed(object sender, WindowEventArgs args);
    public sealed class Window
    {
        public event WindowClosed? Closed;
        public void Close() => Closed?.Invoke(this, new());
    }
}

namespace Mizon.Windows.Features.Music.Playback.WinRT.Interop
{
    internal static partial class WindowNative
    {
        [ThreadStatic] private static nint _handle;

        internal static nint GetWindowHandle(object window)
        {
            if (!global::Mizon.Windows.SystemMediaTransportControlsInterop.UseDesktopInterop) return 0;
            if (_handle != 0) return _handle;
            _handle = CreateWindow(0, "STATIC", "Mizon audio fixture", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
            if (_handle == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            return _handle;
        }

        internal static void CloseThreadWindow()
        {
            if (_handle == 0) return;
            _ = DestroyWindow(_handle);
            _handle = 0;
        }

        [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        private static partial nint CreateWindow(uint exStyle, string windowClass, string title, uint style, int x, int y, int width, int height,
            nint parent, nint menu, nint instance, nint parameter);
        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyWindow(nint hwnd);
    }
}
namespace Mizon.Windows
{
    internal static class App { internal static Microsoft.UI.Xaml.Window MainMizonWindow { get; } = new(); }

    internal static class SystemMediaTransportControlsInterop
    {
        private static global::Windows.Media.Playback.MediaPlayer? _player;
        internal static bool UseDesktopInterop { get; set; }
        internal static global::Windows.Media.SystemMediaTransportControls GetForWindow(nint handle) => UseDesktopInterop
            ? global::Windows.Media.SystemMediaTransportControlsInterop.GetForWindow(handle)
            : (_player ??= new()).SystemMediaTransportControls;
        internal static void DisposePlayer() => Interlocked.Exchange(ref _player, null)?.Dispose();
    }
}

namespace Mizon.Windows.Infrastructure.Diagnostics
{
    internal static class AppLog
    {
        internal static void Information(string message) => Console.WriteLine(message);
        internal static void Error(string message, Exception error) => Console.Error.WriteLine($"{message} {error}");
    }
}

namespace Mizon.Windows.Integrations.Taskbar
{
    public enum TaskbarProgressState { Normal, Paused }

    public interface ITaskbarService
    {
        void SetProgress(double percentage, TaskbarProgressState state);
        void ClearProgress();
        void SetPlaybackButtonState(AudioPlayerState state);
    }

    public sealed class Taskbar : ITaskbarService
    {
        public void SetProgress(double percentage, TaskbarProgressState state) { }
        public void ClearProgress() { }
        public void SetPlaybackButtonState(AudioPlayerState state) { }
    }
}
