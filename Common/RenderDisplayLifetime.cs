using Microsoft.UI.Content;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.System.Power;
using System;

namespace Mizon.Windows.Common;

/// <summary>Scopes custom GPU resources to the display hosting a loaded XAML element.</summary>
internal sealed class RenderDisplayLifetime : IDisposable
{
    private readonly ContentIslandEnvironment? _environment;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _restore;
    private readonly Action _invalidate;
    private readonly Action _ready;
    private bool _started;
    private bool _rendering;
    private SystemSuspendStatus _suspendStatus;

    internal RenderDisplayLifetime(FrameworkElement owner, Action invalidate, Action ready)
    {
        _environment = owner.XamlRoot?.ContentIslandEnvironment;
        _dispatcher = owner.DispatcherQueue;
        _invalidate = invalidate;
        _ready = ready;
        _restore = _dispatcher.CreateTimer();
        _restore.IsRepeating = false;
        // A monitor handoff can report the new output, device loss and power-on in succession.
        _restore.Interval = TimeSpan.FromMilliseconds(150);
    }

    internal void Start()
    {
        if (_started) return;
        // The PowerManager display cache is populated by the getter when there
        // are no subscribers. A newly registered listener may not have fired yet.
        _ = PowerManager.DisplayStatus;
        _started = true;
        _restore.Tick += RestoreElapsed;
        if (_environment is not null) _environment.StateChanged += EnvironmentChanged;
        CompositionTarget.SurfaceContentsLost += SurfaceLost;
        PowerManager.SystemSuspendStatusChanged += SuspendChanged;
        PowerManager.DisplayStatusChanged += DisplayChanged;
        RestoreIfAvailable();
    }

    private void EnvironmentChanged(ContentIslandEnvironment sender, ContentEnvironmentStateChangedEventArgs args)
    {
        if (args.DidDisplayIdChange) Notify(invalidate: true);
    }

    private void SurfaceLost(object? sender, object args) => Notify(invalidate: true);

    // Power notifications can run on a worker thread. Capture the edge even if the
    // UI thread does not process it until after the system has already resumed.
    private void SuspendChanged(object? sender, object args)
    {
        // This getter is valid only after the SDK has delivered a suspend event.
        var edge = PowerManager.SystemSuspendStatus;
        _dispatcher.TryEnqueue(() =>
        {
            if (!_started) return;
            var wasAutoResume = _suspendStatus == SystemSuspendStatus.AutoResume;
            _suspendStatus = PowerManager.SystemSuspendStatus;
            Refresh(edge != SystemSuspendStatus.ManualResume || !wasAutoResume);
        });
    }

    private void DisplayChanged(object? sender, object args) =>
        Notify(PowerManager.DisplayStatus == DisplayStatus.Off);

    private void Notify(bool invalidate)
    {
        if (_dispatcher.HasThreadAccess) Refresh(invalidate);
        else _dispatcher.TryEnqueue(() => Refresh(invalidate));
    }

    private void Refresh(bool invalidate)
    {
        if (!_started) return;
        if (invalidate && _rendering)
        {
            _rendering = false;
            _invalidate();
        }
        if (!_rendering)
        {
            _restore.Stop();
            if (CanRender()) _restore.Start();
        }
    }

    private bool CanRender() => _suspendStatus != SystemSuspendStatus.Entering
        && PowerManager.DisplayStatus != DisplayStatus.Off;

    private void RestoreElapsed(DispatcherQueueTimer sender, object args) => RestoreIfAvailable();

    private void RestoreIfAvailable()
    {
        if (!_started || _rendering || !CanRender()) return;
        _rendering = true;
        _ready();
    }

    public void Dispose()
    {
        if (!_started) return;
        _started = false;
        _restore.Stop();
        _restore.Tick -= RestoreElapsed;
        PowerManager.DisplayStatusChanged -= DisplayChanged;
        PowerManager.SystemSuspendStatusChanged -= SuspendChanged;
        CompositionTarget.SurfaceContentsLost -= SurfaceLost;
        if (_environment is not null) _environment.StateChanged -= EnvironmentChanged;
    }
}
