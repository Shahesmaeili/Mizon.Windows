using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Mizon.API;
using Mizon.Windows.Infrastructure.Device;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Storage;
using Windows.ApplicationModel.Activation;

namespace Mizon.Windows.Features.Music.Suggestions;

internal static class SuggestionApplication
{
    internal static bool IsStandalone { get; private set; }
    private static readonly ConcurrentQueue<SuggestionLaunch?> Activations = new();
    private static volatile DispatcherQueue? _dispatcher;
    private static SuggestionHost? _host;

    internal static int Run()
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        if (!TryReadActivation(activation, out var request)) return 1;
        var instance = AppInstance.FindOrRegisterForKey("Mizon.DesktopSongSuggestion");
        if (!instance.IsCurrent)
        {
            if (request.HasValue) Program.AllowSetForegroundWindow(instance.ProcessId);
            Program.RedirectActivation(activation, instance);
            return 0;
        }

        Activations.Enqueue(request);
        instance.Activated += OnActivation;
        IsStandalone = true;
        try
        {
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App();
            });
            return 0;
        }
        finally
        {
            _dispatcher = null;
            instance.Activated -= OnActivation;
            instance.UnregisterKey();
        }
    }

    private static bool TryReadActivation(AppActivationArguments activation, out SuggestionLaunch? request)
    {
        request = null;
        if (activation.Data is not IProtocolActivatedEventArgs protocol) return false;
        if (protocol.Uri.OriginalString == SuggestionLaunch.WarmupUri) return HasLauncherLease();
        if (!SuggestionLaunch.TryParse(protocol.Uri, out var launch)) return false;
        request = launch;
        return true;
    }

    private static void OnActivation(object? sender, AppActivationArguments args)
    {
        if (!TryReadActivation(args, out var request)) return;
        Activations.Enqueue(request);
        _dispatcher?.TryEnqueue(DrainActivations);
    }

    internal static void Open(App app)
    {
        _host = new SuggestionHost(app);
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        DrainActivations();
    }

    private static void DrainActivations()
    {
        while (Activations.TryDequeue(out var request))
            _host?.Activate(request);
    }

    private static bool HasLauncherLease()
    {
        if (!EventWaitHandle.TryOpenExisting(SuggestionLaunch.LauncherLease, out var lease)) return false;
        lease.Dispose();
        return true;
    }

    private sealed class SuggestionHost(App app)
    {
        private global::Windows.System.DispatcherQueueController? _backdropQueue;
        private LocalStorageService? _storage;
        private MizonApi? _api;
        private Task? _prepareRequest;
        private DispatcherQueueTimer? _watch;
        private CancellationTokenSource? _pipeShutdown;
        private StartSuggestionWindow? _window;
        private string? _session;
        private long _layoutDeadline;
        private bool _visible;
        private bool _exiting;

        internal void Activate(SuggestionLaunch? request)
        {
            if (_exiting) return;
            try
            {
                EnsureWindow();
                if (request is not { } launch || _visible) return;

                _session = _storage!.ReadSessionToken();
                if (string.IsNullOrWhiteSpace(_session)) _api!.ClearToken();
                else _api!.SetToken(_session);
                _layoutDeadline = Environment.TickCount64 + 4000;
                _visible = true;
                _window!.Invoke(launch);
            }
            catch (Exception error)
            {
                AppLog.Error("Could not open the independent suggestion window.", error);
                _ = ExitAsync();
            }
        }

        private void EnsureWindow()
        {
            if (_watch is null)
            {
                _backdropQueue = CreateBackdropQueue();
                _storage = app.Services.GetRequiredService<LocalStorageService>();
                var api = _api = app.Services.GetRequiredService<MizonApi>();
                _prepareRequest = Task.Run(() => api.SetDeviceInformation(DeviceInformations.GetOsVersion(),
                    DeviceInformations.GetDeviceIdentifier(), DeviceInformations.GetDeviceModel(),
                    DeviceInformations.GetDeviceName(), DeviceInformations.GetDeviceUsername(), MizonVersions.CurrentVersion));
                _watch = DispatcherQueue.GetForCurrentThread().CreateTimer();
                _watch.Interval = TimeSpan.FromMilliseconds(500);
                _watch.Tick += (_, _) => CheckLifetime();
                _watch.Start();
                _pipeShutdown = new CancellationTokenSource();
                _ = ListenForSuggestionsAsync(_pipeShutdown.Token);
            }

            if (_window is not null) return;
            _window = new StartSuggestionWindow(_prepareRequest!);
            _window.Dismissed += () =>
            {
                _visible = false;
                App.MainMizonWindow = null;
                _api!.ClearToken();
                _session = null;
            };
        }

        private static async Task ListenForSuggestionsAsync(CancellationToken shutdown)
        {
            try
            {
                await SuggestionLaunchPipe.ListenAsync(request =>
                {
                    Activations.Enqueue(request);
                    _dispatcher?.TryEnqueue(DrainActivations);
                }, shutdown);
            }
            catch (Exception error)
            {
                AppLog.Error("Could not listen for Start song suggestions.", error);
            }
        }

        private void CheckLifetime()
        {
            if (_visible)
            {
                if ((_window!.WaitingForLayout && Environment.TickCount64 > _layoutDeadline) ||
                    _storage!.ReadSessionToken() != _session) _window.Dismiss();
                return;
            }

            if (HasLauncherLease()) Activate(null);
            else _ = ExitAsync();
        }

        private async Task ExitAsync()
        {
            if (_exiting) return;
            _exiting = true;
            _watch?.Stop();
            _pipeShutdown?.Cancel();
            _pipeShutdown?.Dispose();
            try
            {
                _window?.CloseHostWindow();
                if (_backdropQueue is { } queue) await queue.ShutdownQueueAsync();
            }
            catch (Exception error)
            {
                AppLog.Error("Could not shut down the suggestion host.", error);
            }
            finally
            {
                app.Exit();
            }
        }
    }

    private static global::Windows.System.DispatcherQueueController? CreateBackdropQueue()
    {
        // Windows.UI.Composition uses the system queue, distinct from WinUI's queue.
        if (global::Windows.System.DispatcherQueue.GetForCurrentThread() is not null) return null;

        var options = new DispatcherQueueOptions
        {
            Size = Marshal.SizeOf<DispatcherQueueOptions>(),
            ThreadType = 2, // DQTYPE_THREAD_CURRENT
            ApartmentType = 0 // DQTAT_COM_NONE: WinUI already initialized this STA.
        };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out var controller));
        try
        {
            return WinRT.MarshalInterface<global::Windows.System.DispatcherQueueController>.FromAbi(controller);
        }
        finally
        {
            Marshal.Release(controller);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        internal int Size;
        internal int ThreadType;
        internal int ApartmentType;
    }

    [DllImport("CoreMessaging.dll", ExactSpelling = true)]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
}
