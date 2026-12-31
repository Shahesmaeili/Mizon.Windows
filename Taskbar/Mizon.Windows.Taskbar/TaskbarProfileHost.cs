using Mizon.Windows.Messenger;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Graphics;

namespace Mizon.Windows.Taskbar;

internal sealed partial class TaskbarProfileHost : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly FileSystemWatcher _watcher;
    private readonly DispatcherQueueTimer _reloadTimer, _geometryTimer;
    private readonly CancellationTokenSource _lifetime = new();
    private DesktopWindowXamlSource? _source;
    private StackPanel? _content;
    private ScrollViewer? _scroller;
    private ProfileSnapshot _profile = new();
    private nint _window, _taskbar;
    private string? _lastError;
    private bool _disposed, _geometryQueued, _attaching, _hostVisible;
    private long _readGeneration;
    private int _regionWidth, _regionHeight;
    private RectInt32 _bounds;
    private DateTime _snapshotWriteTime;
    private bool _layoutPending;
    private long _layoutGeneration;
    private string? _lastPlacement;
    private nint _layoutHook;

    internal static TaskbarProfileHost? Current { get; private set; }

    internal TaskbarProfileHost(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        Current = this;
        Native.RegisterHostClass();
        Directory.CreateDirectory(TaskbarPaths.DirectoryPath);
        _reloadTimer = dispatcher.CreateTimer();
        _reloadTimer.Interval = TimeSpan.FromMilliseconds(150);
        _reloadTimer.IsRepeating = false;
        _reloadTimer.Tick += ReloadTimer_Tick;
        _geometryTimer = dispatcher.CreateTimer();
        _geometryTimer.Interval = TimeSpan.FromSeconds(2);
        _geometryTimer.Tick += GeometryTimer_Tick;
        _watcher = new(TaskbarPaths.DirectoryPath, "profile.json")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        _watcher.Changed += SnapshotChanged;
        _watcher.Created += SnapshotChanged;
        _watcher.Deleted += SnapshotChanged;
        _watcher.Renamed += SnapshotRenamed;
        _watcher.Error += WatcherError;
        _watcher.EnableRaisingEvents = true;
        _layoutHook = Native.WatchTaskbarLayout();
        QueueReload();
        _geometryTimer.Start();
    }

    private void SnapshotChanged(object sender, FileSystemEventArgs args) => QueueReload();
    private void SnapshotRenamed(object sender, RenamedEventArgs args) => QueueReload();
    private void WatcherError(object sender, ErrorEventArgs args) => QueueReload();
    private void QueueReload() => _dispatcher.TryEnqueue(() =>
    {
        if (_disposed) return;
        _reloadTimer.Stop();
        _reloadTimer.Start();
    });

    private async void ReloadTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var generation = ++_readGeneration;
        try
        {
            var snapshot = await ReadSnapshotAsync(_lifetime.Token);
            if (_disposed || generation != _readGeneration) return;
            _snapshotWriteTime = File.GetLastWriteTimeUtc(TaskbarPaths.SnapshotPath);
            if (snapshot.Version != 1) throw new InvalidDataException("Unsupported profile snapshot version.");
            ApplyOwner(snapshot);
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception error)
        {
            if (!_disposed && generation == _readGeneration)
            {
                ResetSession();
            }
            LogOnce("Profile snapshot", error);
        }
    }

    private static async Task<ProfileSnapshot> ReadSnapshotAsync(CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(TaskbarPaths.SnapshotPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (stream.Length > 65536) throw new InvalidDataException("Profile snapshot exceeds its size limit.");
                return await JsonSerializer.DeserializeAsync(stream, TaskbarJsonContext.Default.ProfileSnapshot, token)
                    ?? throw new InvalidDataException("Profile snapshot is empty.");
            }
            catch (FileNotFoundException) { return new(); }
            catch (IOException) when (attempt < 2) { await Task.Delay(100, token); }
        }
    }

    private void GeometryTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed) return;
        try
        {
            if (File.GetLastWriteTimeUtc(TaskbarPaths.SnapshotPath) != _snapshotWriteTime) QueueReload();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { LogOnce("Snapshot timestamp", error); }
        EnsureIsland();
    }

    internal void QueueGeometryUpdate()
    {
        if (_disposed || _geometryQueued || _attaching) return;
        _geometryQueued = true;
        _dispatcher.TryEnqueue(() => { _geometryQueued = false; if (!_disposed) EnsureIsland(); });
    }

    private void EnsureIsland()
    {
        if (_disposed || !_profile.IsAuthenticated || _contacts.Length == 0) return;
        _attaching = true;
        try
        {
            var taskbar = Native.FindWindow("Shell_TrayWnd", null);
            if (taskbar == 0 || !Native.IsWindow(taskbar)) { DestroyIsland(); return; }
            if (_taskbar != taskbar || !Native.IsWindow(_window))
            {
                DestroyIsland();
                _taskbar = taskbar;
                TaskbarPaths.Log("Attachment: initializing a hidden, process-owned XAML host.");
                _window = Native.CreateWindowEx(Native.ToolWindowStyle, Native.HostClass, "Mizon",
                    Native.PopupStyle, 0, 0, 1, 1, 0, 0, Native.GetModuleHandle(null), 0);
                if (_window == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not create the taskbar child.");
                TaskbarPaths.Log($"Attachment: hidden native host 0x{_window:X}; creating XAML source.");
                _source = new DesktopWindowXamlSource();
                _source.ShouldConstrainPopupsToWorkArea = false;
                TaskbarPaths.Log("Attachment: initializing XAML source.");
                _source.Initialize(Win32Interop.GetWindowIdFromWindow(_window));
                TaskbarPaths.Log("Attachment: converting initialized host into a real taskbar child.");
                if (Native.SetWindowLongPtr(_window, -16, (nint)Native.ChildStyle) == 0 && Marshal.GetLastPInvokeError() != 0)
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not change the host to WS_CHILD.");
                Native.SetParent(_window, taskbar);
                if (Native.GetParent(_window) != taskbar || ((long)Native.GetWindowLongPtr(_window, -16) & 0x40000000) == 0)
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "The profile host could not become a real taskbar child.");
                _content = new StackPanel
                {
                    Spacing = QuickChatPlacement.Spacing, Orientation = Orientation.Horizontal,
                    FlowDirection = FlowDirection.LeftToRight, XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Enabled
                };
                _scroller = new ScrollViewer
                {
                    IsTabStop = false, Content = _content, ZoomMode = ZoomMode.Disabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalSnapPointsType = SnapPointsType.MandatorySingle, VerticalSnapPointsType = SnapPointsType.MandatorySingle
                };
                _scroller.ViewChanged += StripScrolled;
                _source.Content = _scroller;
                PopulateStrip();
                _source.TakeFocusRequested += Source_TakeFocusRequested;
                _source.SiteBridge.Show();
                TaskbarPaths.Log($"Taskbar child created: HWND=0x{_window:X}, parent=0x{taskbar:X}, WS_CHILD=True.");
            }
            UpdateGeometry();
            _lastError = null;
        }
        catch (Exception error)
        {
            DestroyIsland();
            LogOnce("Taskbar attachment", error);
        }
        finally { _attaching = false; }
    }

    private void UpdateGeometry()
    {
        if (_window == 0 || _source is null) return;
        if (!Native.IsWindowVisible(_taskbar)) { HideHost(_window); return; }
        if (_layoutPending) return;
        _ = UpdateGeometryAsync(_window, _taskbar, _layoutGeneration);
    }

    private async Task UpdateGeometryAsync(nint window, nint taskbar, long generation)
    {
        _layoutPending = true;
        try
        {
            var layout = await Task.Run(() => TaskbarLayoutLocator.Read(taskbar), _lifetime.Token);
            if (_disposed || window != _window || taskbar != _taskbar || generation != _layoutGeneration || _source is null) return;
            // Shell visibility can change while its automation tree is queried.
            if (!Native.IsWindowVisible(taskbar)) { HideHost(window); return; }
            if (!Native.GetWindowRect(taskbar, out var currentTaskbarBounds)
                || !currentTaskbarBounds.Equals(layout.Bounds))
            {
                HideHost(window);
                QueueGeometryUpdate();
                return;
            }
            var scale = Math.Max(1d, Native.GetDpiForWindow(taskbar) / 96d);
            var vertical = currentTaskbarBounds.Right - currentTaskbarBounds.Left < currentTaskbarBounds.Bottom - currentTaskbarBounds.Top;
            var padding = (int)Math.Round(8 * scale);
            var slots = Math.Min(_contacts.Length, 8);
            var (hostWidth, hostHeight) = QuickChatPlacement.Strip(slots, vertical, scale);
            Native.Rect screenBounds;
            while (!TaskbarLayoutLocator.TryPlace(layout, Environment.ProcessId, hostWidth, hostHeight, padding, out screenBounds))
            {
                if (--slots == 0)
                {
                    HideHost(window);
                    LogPlacement("Taskbar layout: no verified space for a contact.");
                    return;
                }
                (hostWidth, hostHeight) = QuickChatPlacement.Strip(slots, vertical, scale);
            }
            // Autohide may move a WS_VISIBLE taskbar below the monitor instead
            // of hiding its HWND. Do not keep an offscreen animation running.
            if (!Native.TryGetMonitorBounds(taskbar, out var monitor)
                || screenBounds.Left < monitor.Left || screenBounds.Top < monitor.Top
                || screenBounds.Right > monitor.Right || screenBounds.Bottom > monitor.Bottom)
            {
                HideHost(window);
                LogPlacement("Taskbar layout: contacts are outside the visible monitor; child paused and hidden.");
                return;
            }
            var clientBounds = screenBounds;
            Native.MapWindowPoints(0, taskbar, ref clientBounds, 2);
            var bounds = new RectInt32(clientBounds.Left, clientBounds.Top, hostWidth, hostHeight);
            if (!_bounds.Equals(bounds))
            {
                if (!Native.SetWindowPos(window, 0, bounds.X, bounds.Y, hostWidth, hostHeight, Native.PositionFlags))
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not position the taskbar child.");
                _source.SiteBridge.MoveAndResize(new RectInt32(0, 0, hostWidth, hostHeight));
                _bounds = bounds;
                _content!.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
                _scroller!.HorizontalScrollMode = vertical ? ScrollMode.Disabled : ScrollMode.Enabled;
                _scroller.VerticalScrollMode = vertical ? ScrollMode.Enabled : ScrollMode.Disabled;
                _scrollToSelected = true;
            }
            else Native.ShowWindow(window, 4);
            if (_regionWidth != hostWidth || _regionHeight != hostHeight)
            {
                SetSlotRegions(window, scale, slots, vertical);
                _regionWidth = hostWidth;
                _regionHeight = hostHeight;
            }
            _hostVisible = true;
            UpdateChatPlacement();
            LogPlacement($"Taskbar layout: verified free placement={screenBounds.Left},{screenBounds.Top},{screenBounds.Right},{screenBounds.Bottom}; padding={padding}px; inspected={layout.Items.Count}.");
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception error)
        {
            if (!_disposed && window == _window)
            {
                HideHost(window);
                LogOnce("Taskbar layout query; child hidden", error);
            }
        }
        finally { _layoutPending = false; }
    }

    private void HideHost(nint window)
    {
        _hostVisible = false;
        _chat?.Hide(immediate: true);
        Native.ShowWindow(window, 0);
    }

    private void LogPlacement(string message)
    {
        if (_lastPlacement == message) return;
        _lastPlacement = message;
        TaskbarPaths.Log(message);
    }

    internal void NotifyShellLayoutChanged(nint window)
    {
        if (_disposed || _taskbar == 0 || _window == window) return;
        if (window == _taskbar || Native.IsChild(_taskbar, window)) QueueGeometryUpdate();
    }

    private void Source_TakeFocusRequested(DesktopWindowXamlSource sender, DesktopWindowXamlSourceTakeFocusRequestedEventArgs args)
    {
        var reason = args.Request.Reason == XamlSourceFocusNavigationReason.Last
            ? XamlSourceFocusNavigationReason.Last : XamlSourceFocusNavigationReason.First;
        sender.NavigateFocus(new XamlSourceFocusNavigationRequest(reason));
    }

    internal void HostDestroyed(nint window)
    {
        if (_window != window) return;
        _window = 0;
        _chat?.Hide(immediate: true);
        QueueGeometryUpdate(); // Explorer may have restarted; never destroy its replacement.
    }

    private void DestroyIsland()
    {
        _chat?.Hide(immediate: true);
        _hostVisible = false;
        ++_layoutGeneration;
        if (_scroller is not null)
        {
            _scroller.ViewChanged -= StripScrolled;
            _scroller.Content = null;
            _scroller = null;
        }
        _content?.Children.Clear();
        var source = _source;
        _source = null;
        if (source is not null)
        {
            try
            {
                source.TakeFocusRequested -= Source_TakeFocusRequested;
                source.Content = null;
                source.Dispose();
            }
            catch (Exception error) { TaskbarPaths.Log($"Island cleanup: {error.Message}"); }
        }

        _content = null;
        var window = _window;
        _window = _taskbar = 0;
        if (window != 0 && Native.IsWindow(window)) Native.DestroyWindow(window);
        _regionWidth = _regionHeight = 0;
        _bounds = default;
        _lastPlacement = null;
    }

    private void LogOnce(string stage, Exception error)
    {
        var message = $"{stage}: {error.GetType().Name}: {error.Message} (0x{error.HResult:X8})";
        if (_lastError != message) TaskbarPaths.Log(message);
        _lastError = message;
    }

    public void Dispose()
    {
        if (_disposed) return;
        TaskbarPaths.Log("Companion cleanup beginning.");
        _disposed = true;
        ResetSession();
        _chat?.Dispose();
        _chat = null;
        if (_layoutHook != 0) { Native.UnhookWinEvent(_layoutHook); _layoutHook = 0; }
        _lifetime.Cancel();
        _watcher.EnableRaisingEvents = false;
        _watcher.Changed -= SnapshotChanged;
        _watcher.Created -= SnapshotChanged;
        _watcher.Deleted -= SnapshotChanged;
        _watcher.Renamed -= SnapshotRenamed;
        _watcher.Error -= WatcherError;
        _watcher.Dispose();
        _reloadTimer.Stop(); _geometryTimer.Stop();
        _reloadTimer.Tick -= ReloadTimer_Tick;
        _geometryTimer.Tick -= GeometryTimer_Tick;
        _lifetime.Dispose();
        Current = null;
        TaskbarPaths.Log("Companion disposed; child HWND and XAML resources released.");
    }

}
