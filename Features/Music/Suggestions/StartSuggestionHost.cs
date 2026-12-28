using Microsoft.UI.Dispatching;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mizon.Windows.Features.Music.Suggestions;

// The panel owns its XAML surface. Mizon renders the shared cloud and owns playback.
internal sealed partial class StartSuggestionHost : IDisposable
{
    private readonly MainWindow _owner;
    private readonly NavigationService _navigation;
    private readonly DispatcherQueue _queue;
    private readonly DispatcherQueueTimer _expiry;
    private readonly StartSuggestionChannel? _channel;
    private readonly RegisteredWaitHandle? _wait;
    private StartSuggestionWindow? _window;
    internal MusicSuggestionWidget? Active => _window is { Widget.IsSuggestionOpen: true } w ? w.Widget : null;
    private int _queued;
    private bool _disposed;
    private long _lastInvoke;
    private long _received;
    private nint _startWindow;

    internal StartSuggestionHost(MainWindow owner, NavigationService navigation)
    {
        _owner = owner;
        _navigation = navigation;
        _queue = owner.DispatcherQueue;
        _expiry = _queue.CreateTimer();
        _expiry.Interval = TimeSpan.FromMilliseconds(100);
        _expiry.Tick += CheckVisibility;
        try
        {
            _channel = new(true);
            _wait = ThreadPool.RegisterWaitForSingleObject(_channel.Changed, static (state, _) =>
                ((StartSuggestionHost)state!).QueueUpdate(), this, Timeout.Infinite, false);
        }
        catch (Exception error)
        {
            AppLog.Error("Start suggestion anchor unavailable.", error);
        }
    }

    private void QueueUpdate()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_queue.TryEnqueue(Update))
            Interlocked.Exchange(ref _queued, 0);
    }

    private bool StartInForeground()
    {
        var handle = GetForegroundWindow();
        if (handle == 0) return false;
        if (handle == _startWindow) return true;
        GetWindowThreadProcessId(handle, out var pid);
        if (pid == 0) return false;
        using var process = Process.GetProcessById((int)pid);
        if (!string.Equals(process.ProcessName, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)) return false;
        _startWindow = handle;
        return true;
    }

    private void Update()
    {
        Interlocked.Exchange(ref _queued, 0);
        if (_disposed || _channel is null || _window?.IsBusy == true) return;
        try
        {
            var now = Environment.TickCount64;
            if (!_channel.TryRead(out var anchor)) return;
            if (_navigation.CurrentMainPage is not HomePage || !anchor.IsVisible(now) || !StartInForeground())
            {
                if (_window is { HasInput: false }) Reset();
                return;
            }
            _received = anchor.Timestamp;
            if (_window is null)
            {
                var window = new StartSuggestionWindow(_owner);
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_window, window))
                    {
                        _expiry.Stop();
                        _window = null;
                    }
                };
                _window = window;
                _expiry.Start();
            }
            if (_window.Place(anchor, _channel)) _window.Invoke();
            if (anchor.IsInvocation(now) && anchor.Invoke > _lastInvoke)
            {
                _lastInvoke = anchor.Invoke;
                _window.Invoke();
            }
        }
        catch (Exception error)
        {
            Reset();
            AppLog.Error("Unable to display the Start suggestion.", error);
        }
    }

    private void CheckVisibility(DispatcherQueueTimer sender, object args)
    {
        if (_window is not { } window || _navigation.CurrentMainPage is not HomePage)
        {
            Reset();
            return;
        }
        var age = Environment.TickCount64 - _received;
        if (window.WaitingForLayout ? age > 2500 : !window.IsBusy && age > StartSuggestionAnchor.MaximumAge) Reset();
    }

    internal void Reset()
    {
        if (!_queue.HasThreadAccess)
        {
            _queue.TryEnqueue(Reset);
            return;
        }
        _expiry.Stop();
        var window = _window;
        _window = null;
        _startWindow = 0;
        window?.Close();
    }

    public void Dispose()
    {
        _disposed = true;
        _wait?.Unregister(null);
        _channel?.Dispose();
        _expiry.Tick -= CheckVisibility;
        Reset();
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
}
