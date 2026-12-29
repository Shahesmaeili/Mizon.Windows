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
    private static SuggestionLaunch _request;

    internal static int Run()
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        if (activation.Data is not IProtocolActivatedEventArgs protocol ||
            !SuggestionLaunch.TryParse(protocol.Uri, out _request)) return 1;
        using var lifetime = new Mutex(true, @"Local\Mizon.DesktopSongSuggestion", out var owns);
        if (!owns) return 0;
        IsStandalone = true;
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
        return 0;
    }

    internal static void Open(App app)
    {
        global::Windows.System.DispatcherQueueController? backdropQueue = null;
        try
        {
            backdropQueue = CreateBackdropQueue();
            var storage = app.Services.GetRequiredService<LocalStorageService>();
            var session = storage.ReadSessionToken();
            var api = app.Services.GetRequiredService<MizonApi>();
            if (!string.IsNullOrWhiteSpace(session)) api.SetToken(session);
            // Show the card independently of the Windows device information lookups.
            var prepareRequest = Task.Run(() => api.SetDeviceInformation(DeviceInformations.GetOsVersion(),
                DeviceInformations.GetDeviceIdentifier(), DeviceInformations.GetDeviceModel(),
                DeviceInformations.GetDeviceName(), DeviceInformations.GetDeviceUsername(), MizonVersions.CurrentVersion));
            var window = new StartSuggestionWindow(_request, prepareRequest);
            var watch = window.DispatcherQueue.CreateTimer();
            watch.Interval = TimeSpan.FromMilliseconds(500);
            var deadline = Environment.TickCount64 + 4000;
            watch.Tick += (_, _) =>
            {
                if ((window.WaitingForLayout && Environment.TickCount64 > deadline) ||
                    storage.ReadSessionToken() != session) window.Close();
            };
            window.Closed += async (_, _) =>
            {
                watch.Stop();
                App.MainMizonWindow = null;
                await ExitAsync();
            };
            watch.Start();
            window.Invoke();
        }
        catch (Exception error)
        {
            AppLog.Error("Could not open the independent suggestion window.", error);
            _ = ExitAsync();
        }

        async Task ExitAsync()
        {
            var queue = backdropQueue;
            backdropQueue = null;
            try
            {
                if (queue is not null) await queue.ShutdownQueueAsync();
            }
            catch (Exception error)
            {
                AppLog.Error("Could not shut down the suggestion backdrop queue.", error);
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
