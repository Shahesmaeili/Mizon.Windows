using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.AppActions;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Mizon.Windows.Integrations.Audio.AirPods;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mizon.Windows;

// Redirect before constructing App, its services, sockets or any XAML window.
internal static partial class Program
{
    private static readonly ConcurrentQueue<AppActivationEnvelope> Activations = new();
    private static DispatcherQueue? _dispatcher;
    private static Action<AppActivationEnvelope>? _receiveActivation;
    private static AppInstance? _instance;
    private static readonly ConcurrentQueue<PendingAction> PendingActions = new();
    private static Func<string, bool>? _invokeAction;
    private static volatile bool _exiting;

    [STAThread]
    public static int Main(string[] args) => args.Length != 0 && args[0] is AirPodsRadioRecovery.Switch or AirPodsRadioRecovery.AcquireSwitch
        ? AirPodsRadioRecovery.Run(args)
        : RunShell(args);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunShell(string[] args)
    {
        InitializeWindowsAppSdk();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (string.Equals(System.IO.Path.GetFileName(Environment.ProcessPath), "Mizon.Suggestions.exe", StringComparison.OrdinalIgnoreCase))
            return Features.Music.Suggestions.SuggestionApplication.Run();
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        _instance = AppInstance.FindOrRegisterForKey("Mizon.MainWindow");
        using var actionProviderReady = new EventWaitHandle(false, EventResetMode.ManualReset,
            $"Local\\Mizon.AppActions.Ready.{_instance.ProcessId}");
        if (!_instance.IsCurrent)
        {
            AllowSetForegroundWindow(_instance.ProcessId);
            // A COM activation has no destination until InvokeAsync arrives.
            // Wait for its factory: owning the instance key does not imply that
            // CoRegisterClassObject has finished during a concurrent cold start.
            if (Array.Exists(args, argument => argument == "--app-actions"))
                WaitForActionProvider(actionProviderReady, _instance.ProcessId);
            else
                RedirectActivation(activation, _instance);
            return 0;
        }
        Activations.Enqueue(AppActivationEnvelope.FromActivation(activation));
        _instance.Activated += (_, forwarded) =>
        {
            var envelope = AppActivationEnvelope.FromActivation(forwarded);
            if (_exiting) { envelope.Close("unavailable", "The app is closing."); return; }
            Activations.Enqueue(envelope);
            _dispatcher?.TryEnqueue(DrainActivations);
        };
        try
        {
            if (AppActionsService.IsSupported)
            {
                try
                {
                    Microsoft.AI.Actions.Helpers.ActionProviderFactory.RegisterActionProvider<
                        MizonActionProvider, global::Windows.AI.Actions.Provider.IActionProvider>(new MizonActionProvider());
                    actionProviderReady.Set();
                    AppLog.Information("Microsoft.AI.Actions COM provider registered.");
                }
                catch (Exception error) { AppLog.Error("App Actions COM provider registration failed.", error); }
            }
            Application.Start(_ =>
            {
                var dispatcher = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(dispatcher));
                new App();
            });
        }
        finally
        {
            _exiting = true;
            _receiveActivation = null;
            while (Activations.TryDequeue(out var queued)) queued.Close("unavailable", "The app has closed.");
            _invokeAction = null;
            while (PendingActions.TryDequeue(out var pending)) pending.Completion.TrySetResult(false);
            // SDK 0.1.0 owns its COM factory for the process lifetime; it exposes
            // no revocation API. Windows releases that registration at process exit.
            _instance.UnregisterKey();
        }
        return 0;
    }

    // Keep the SDK-generated routines and their order. Only their invocation
    // moves from the module initializer to the normal graphical entry point.
    private static void InitializeWindowsAppSdk()
    {
#if MICROSOFT_WINDOWSAPPSDK_AUTOINITIALIZE_BOOTSTRAP
        Microsoft.Windows.ApplicationModel.DynamicDependency.BootstrapCS.AutoInitialize.AccessWindowsAppSDK();
#endif
#if MICROSOFT_WINDOWSAPPSDK_AUTOINITIALIZE_DEPLOYMENTMANAGER
        Microsoft.Windows.ApplicationModel.WindowsAppRuntime.DeploymentManagerCS.AutoInitialize.AccessWindowsAppSDK();
#endif
#if MICROSOFT_WINDOWSAPPSDK_AUTOINITIALIZE_UNDOCKEDREGFREEWINRT
        Microsoft.Windows.Foundation.UndockedRegFreeWinRTCS.AutoInitialize.AccessWindowsAppSDK();
#endif
#if MICROSOFT_WINDOWSAPPSDK_AUTOINITIALIZE_COMPATIBILITY
        Microsoft.Windows.ApplicationModel.WindowsAppRuntime.Compatibility.AutoInitialize.ConfigureRuntimeCompatibility();
#endif
    }

    internal static void ConnectActivationHandler(DispatcherQueue dispatcher, Action<AppActivationEnvelope> handler)
    {
        _receiveActivation = handler;
        _dispatcher = dispatcher;
        DrainActivations();
    }

    private static void DrainActivations()
    {
        while (_receiveActivation is { } handler && Activations.TryDequeue(out var request)) handler(request);
    }

    internal static void ConnectAppActionHandler(Func<string, bool> handler)
    {
        _invokeAction = handler;
        DrainAppActions();
    }

    internal static Task<bool> InvokeAppActionAsync(string id, CancellationToken cancellationToken)
    {
        if (_exiting || !AppActionCatalog.TryResolve(id, out _)) return Task.FromResult(false);
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingActions.Enqueue(new(id, completion, cancellationToken));
        _dispatcher?.TryEnqueue(DrainAppActions);
        return completion.Task.WaitAsync(cancellationToken);
    }

    private static void DrainAppActions()
    {
        while (_invokeAction is { } handler && PendingActions.TryDequeue(out var pending))
        {
            if (pending.CancellationToken.IsCancellationRequested)
                pending.Completion.TrySetCanceled(pending.CancellationToken);
            else
            {
                try { pending.Completion.TrySetResult(handler(pending.Id)); }
                catch (Exception error) { pending.Completion.TrySetException(error); }
            }
        }
    }

    private sealed record PendingAction(string Id, TaskCompletionSource<bool> Completion, CancellationToken CancellationToken);

    private static unsafe void WaitForActionProvider(EventWaitHandle ready, uint processId)
    {
        try
        {
            using var primary = Process.GetProcessById(checked((int)processId));
            nint* handles = stackalloc nint[2]
            {
                ready.SafeWaitHandle.DangerousGetHandle(), primary.SafeHandle.DangerousGetHandle()
            };
            var result = CoWaitForMultipleHandles(0, 15000, 2, handles, out var signaled);
            GC.KeepAlive(ready);
            GC.KeepAlive(primary);
            if (result < 0 || signaled != 0)
                AppLog.Information($"App Actions primary factory not ready (HRESULT=0x{result:X8}).");
        }
        catch (ArgumentException) { /* Primary exited during activation. */ }
    }

    internal static void RedirectActivation(AppActivationArguments activation, AppInstance instance)
    {
        // Official WinUI STA pattern: redirect on MTA and pump COM while waiting.
        // Blocking the STA with .Wait() can deadlock activation redirection.
        using var completed = new EventWaitHandle(false, EventResetMode.ManualReset);
        var redirect = Task.Run(async () =>
        {
            try { await instance.RedirectActivationToAsync(activation); }
            finally { completed.Set(); }
        });
        var handle = completed.SafeWaitHandle.DangerousGetHandle();
        int result;
        unsafe { result = CoWaitForMultipleHandles(0, uint.MaxValue, 1, &handle, out _); }
        GC.KeepAlive(completed);
        Marshal.ThrowExceptionForHR(result);
        redirect.GetAwaiter().GetResult();
    }

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoWaitForMultipleHandles(uint flags, uint timeout, uint count, nint* handles, out uint index);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint processId);
}
