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
        try
        {
            var storage = app.Services.GetRequiredService<LocalStorageService>();
            var session = storage.ReadSessionToken();
            var api = app.Services.GetRequiredService<MizonApi>();
            api.SetDeviceInformation(DeviceInformations.GetOsVersion(), DeviceInformations.GetDeviceIdentifier(),
                DeviceInformations.GetDeviceModel(), DeviceInformations.GetDeviceName(),
                DeviceInformations.GetDeviceUsername(), MizonVersions.CurrentVersion);
            if (!string.IsNullOrWhiteSpace(session)) api.SetToken(session);
            var window = new StartSuggestionWindow(_request);
            var watch = window.DispatcherQueue.CreateTimer();
            watch.Interval = TimeSpan.FromMilliseconds(500);
            var deadline = Environment.TickCount64 + 4000;
            watch.Tick += (_, _) =>
            {
                if ((window.WaitingForLayout && Environment.TickCount64 > deadline) ||
                    storage.ReadSessionToken() != session) window.Close();
            };
            window.Closed += (_, _) =>
            {
                watch.Stop();
                App.MainMizonWindow = null;
                app.Exit();
            };
            watch.Start();
            window.Invoke();
        }
        catch (Exception error)
        {
            AppLog.Error("Could not open the independent suggestion window.", error);
            app.Exit();
        }
    }
}
