using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Discovery;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Features.Music.Playback.PictureInPicture;
using Mizon.Windows.Features.Profiles;
using Mizon.Windows.Features.Profiles.Presence;
using Mizon.Windows.Features.Settings;
using Mizon.Windows.Infrastructure.Device;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Infrastructure.Storage;
using Mizon.Windows.Integrations.AppActions;
using Mizon.Windows.Integrations.Discovery;
using Mizon.Windows.Integrations.Explorer;
using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Messenger;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Linq;
using System.Net.Http;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Mizon.API;
using Mizon.API.Client;
using RGB.NET.Core;
using WinRT.Interop;


namespace Mizon.Windows;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        Services = ConfigureServices();
        AddOtherProvider(new Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider());
        this.InitializeComponent();
        this.UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled WinUI exception.", e.Exception);
        e.Handled = true;
    }

    private static void CurrentDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            AppLog.Error("Unhandled AppDomain exception.", exception);
        else
            AppLog.Information("Unhandled AppDomain exception without Exception details.");
    }

    private static void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Error("Unobserved task exception.", e.Exception);
        e.SetObserved();
    }


    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Features.Music.Suggestions.SuggestionApplication.IsStandalone)
        {
            Features.Music.Suggestions.SuggestionApplication.Open(this);
            return;
        }
        AppLog.Information("Application launch started.");
        MainMizonWindow = new MainWindow();
        var taskbarService = Services.GetRequiredService<ITaskbarService>();
        var hwnd = WindowNative.GetWindowHandle(MainMizonWindow);
        taskbarService.Initialize(hwnd);

        MainMizonWindow.Activate();
        taskbarService.NotifyWindowActivated();

        Program.ConnectActivationHandler(MainMizonWindow.DispatcherQueue, ReceiveActivation);
        AppInitialize();

        WindowNativeInterop.RemoveNativeWindowMenu(MainMizonWindow);
    }

    public static Window? MainMizonWindow;
    // A single immutable request prevents IDs/actions from different activations
    // being combined while Welcome validates the account. The latest link wins.
    internal static AppActivationRequest PendingActivation { get; private set; } = new();
    internal static string? PendingDestination
    {
        get => PendingActivation.Destination;
        set => PendingActivation = value is null ? new() : new(Destination: value);
    }
    internal static AppActivationRequest TakePendingActivation()
    {
        var request = PendingActivation;
        PendingActivation = new();
        return request;
    }
    internal static void ClearPendingActivation() => PendingActivation = new();
    internal static void CancelPendingNavigation()
    {
        ClearPendingActivation();
        ((App)Current).CancelResultActivation("cancelled", "Navigation was cancelled by the app.");
        if (((App)Current).Services.GetRequiredService<NavigationService>().CurrentMainPage is HomePage home)
            home.CancelDestination();
    }
    internal static void ResumePendingActivation() => ((App)Current).OpenPendingActivation();
    private bool _initialized;
    private AppActionsService? _appActions;
    private JumpListService? _jumpList;
    private ExplorerMenuService? _explorerMenu;
    internal MessengerHost Messenger { get; private set; } = null!;
    private Action WatchChatPlayback(Action<Guid, Guid, ChatTimeline?> update)
    {
        var music = Services.GetRequiredService<MusicPageViewModel>();
        var playlist = Services.GetRequiredService<MusicPlaylistPlaybackService>();
        var audio = Services.GetRequiredService<IAudioPlayerService>();
        var dispatcher = MainMizonWindow!.DispatcherQueue;
        var disposed = false;
        int queued = 0;
        long lastPositionTick = 0;
        void Refresh(object? sender, EventArgs args)
        {
            // The UI extrapolates between samples. Never enqueue every decoder tick.
            if (args is PositionUpdatedEventArgs && audio.AudioPlayerState == AudioPlayerState.Playing)
            {
                long now = Environment.TickCount64;
                if (now - Interlocked.Read(ref lastPositionTick) < 100) return;
                Interlocked.Exchange(ref lastPositionTick, now);
            }
            if (Interlocked.Exchange(ref queued, 1) != 0) return;
            dispatcher.TryEnqueue(() =>
            {
                Interlocked.Exchange(ref queued, 0);
                if (disposed) return;
                bool playing = audio.AudioPlayerState == AudioPlayerState.Playing;
                var id = music.ActivePlaybackMusicId;
                var duration = (long)audio.TrackDuration.TotalMilliseconds;
                var sample = id != Guid.Empty && duration > 0 && audio.AudioPlayerState != AudioPlayerState.Idle
                    ? new ChatTimeline(id, (long)audio.Position.TotalMilliseconds, duration, Environment.TickCount64) : null;
                update(playing ? id : default, playing ? playlist.ActivePlaylistId : default, sample);
            });
        }
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(MusicPageViewModel.ActivePlaybackMusicId)) Refresh(sender, args);
        }
        audio.PositionUpdated += Refresh;
        audio.StateUpdated += Refresh;
        playlist.PlaybackNavigationChanged += Refresh;
        music.PropertyChanged += Changed;
        Refresh(null, EventArgs.Empty);
        return () =>
        {
            disposed = true;
            audio.PositionUpdated -= Refresh;
            audio.StateUpdated -= Refresh;
            playlist.PlaybackNavigationChanged -= Refresh;
            music.PropertyChanged -= Changed;
        };
    }

    private void UpdateMessengerBadge()
    {
        var state = Messenger.State;
        var count = state?.TotalUnread ?? 0;
        WelcomeTaskbarActivity.SetUnread(count);
        TaskbarProfileBridge.PublishUnread(state?.AccountId, count);
    }
    private NearbyDeviceDiscoveryService? _discoveryService;
    private AppDeepLinkResultDispatcher? _deepLinkResults;
    private AppActivationEnvelope? _pendingResultActivation;
    private AppDeepLinkResponseSession? _deferredForeground;
    private bool _closing;
    internal static string? PendingLinkUri => Current is App app
        ? app._pendingResultActivation is { Response.IsCompleted: false } pending
            ? pending.Request.ToUri() : app._deepLinkResults?.PendingUri
        : null;

    private void ReceiveActivation(AppActivationEnvelope envelope)
    {
        if (_closing) { envelope.Close("unavailable", "The app is closing."); return; }
        if (envelope.Response is not { } response)
        {
            ReceiveActivation(envelope.Request);
            return;
        }
        if (response.IsCompleted) { response.Dispose(); return; }
        if (!envelope.Request.HasDestination)
        {
            envelope.Close("invalid_uri", "The URI is not a supported Mizon destination.");
            return;
        }
        CancelResultActivation("superseded", "A newer deep-link request replaced this request.");
        ClearPendingActivation();
        if (_deepLinkResults is null) _pendingResultActivation = envelope;
        else StartActivation(envelope.Request, response, envelope.PresentAfterResponse);
        if (!envelope.PresentAfterResponse && MainMizonWindow is MainWindow window) window.ActivateExistingWindow();
    }

    private void StartActivation(AppActivationRequest request, AppDeepLinkResponseSession? response = null,
        bool presentAfterResponse = false)
    {
        var dispatcher = _deepLinkResults!;
        response ??= new AppDeepLinkResponseSession(Guid.NewGuid(), timeout: AppDeepLinkResponseSession.TimeoutFor(request));
        if (presentAfterResponse)
        {
            _deferredForeground = response;
            _ = PresentWhenReadyAsync(response);
        }
        _ = dispatcher.DispatchAsync(request, response);
    }

    private async Task PresentWhenReadyAsync(AppDeepLinkResponseSession response)
    {
        var result = await response.Completion;
        if (_closing || !ReferenceEquals(_deferredForeground, response)) return;
        _deferredForeground = null;
        if (result.Success && MainMizonWindow is MainWindow window) window.ActivateExistingWindow();
    }

    private void CancelResultActivation(string code, string message)
    {
        _deferredForeground = null;
        _pendingResultActivation?.Close(code, message);
        _pendingResultActivation = null;
        _deepLinkResults?.CancelActive(code, message);
    }

    private void ReceiveActivation(AppActivationRequest request)
    {
        if (_closing) return;
        if (request.HasDestination)
        {
            CancelResultActivation("superseded", "Another app activation replaced this request.");
            PendingActivation = request;
            if (_initialized) OpenPendingActivation();
        }
        if (MainMizonWindow is MainWindow window) window.ActivateExistingWindow();
    }

    private void OpenPendingActivation()
    {
        if (!PendingActivation.HasDestination) return;
        var navigation = Services.GetRequiredService<NavigationService>();
        // Never tear down a form while it is submitting. Its existing completion
        // path resumes the latest request, including content destinations.
        if (navigation.CurrentMainPage is LoginPage { ViewModel.ControlsIsEnabled: false }) return;
        // The outstanding logout owns the session until its cleanup completes;
        // opening an account page here would let that cleanup overwrite a new login.
        if (navigation.CurrentMainPage is HomePage { ViewModel.IsSigningOut: true })
        {
            ClearPendingActivation();
            return;
        }
        if (OpenPendingAccountDestination() || TryOpenPendingContent()) return;
        if (navigation.CurrentMainPage is HomePage) return; // Home will resume from Loaded.
        var hasSession = !string.IsNullOrWhiteSpace(Services.GetRequiredService<LocalStorageService>().GetJwtToken());
        if (hasSession)
        {
            // A form may be open while an existing session is still present.
            // Validate it through Welcome before exposing authenticated pages.
            if (navigation.CurrentMainPage is not WelcomePage) navigation.MainNavigate(typeof(WelcomePage));
        }
        else if (navigation.CurrentMainPage is not LoginPage)
            navigation.MainNavigate(typeof(LoginPage));
    }

    private bool OpenPendingAccountDestination()
    {
        if (PendingDestination is not ("login" or "register")) return false;
        StartActivation(TakePendingActivation());
        return true;
    }

    internal static bool TryOpenPendingContent()
    {
        var app = (App)Current;
        if (!PendingActivation.RequiresAuthentication
            || app.Services.GetRequiredService<NavigationService>().CurrentMainPage is not HomePage { CanOpenDestination: true })
            return false;
        app.StartActivation(TakePendingActivation());
        return true;
    }

    private void AppInitialize()
    {
        AppLog.Information("Application initialization started.");
        try { TaskbarProfileBridge.SetPackageFamilyName(global::Windows.ApplicationModel.Package.Current.Id.FamilyName); }
        catch (InvalidOperationException) { TaskbarProfileBridge.SetPackageFamilyName(null); }
        var localStorageService = Services.GetRequiredService<LocalStorageService>();
        var navigationService = Services.GetRequiredService<NavigationService>();
        // Subscribe before the first navigation; login/logout replace the shell tasks as one list.
        _jumpList = Services.GetRequiredService<JumpListService>();
        var mizonApi = Services.GetRequiredService<MizonApi>();

        mizonApi.SetDeviceInformation(DeviceInformations.GetOsVersion(),
            DeviceInformations.GetDeviceIdentifier(),
            DeviceInformations.GetDeviceModel(),
            DeviceInformations.GetDeviceName(),
            DeviceInformations.GetDeviceUsername(),
            MizonVersions.CurrentVersion);

        var userToken = localStorageService.GetJwtToken();
        _ = _jumpList.ConfigureAsync(!string.IsNullOrWhiteSpace(userToken));
        if (!string.IsNullOrWhiteSpace(userToken))
            mizonApi.SetToken(userToken);

        // The first activation is queued before initialization. Restore the session
        // before honoring its page, and do not briefly load a different page first.
        _explorerMenu = new ExplorerMenuService(mizonApi, navigationService, localStorageService, MainMizonWindow!.DispatcherQueue);
        Messenger = new(MainMizonWindow.DispatcherQueue, mizonApi,
            Services.GetRequiredService<Mizon.API.Client.Operations.Media.MediaDownloader>(),
            Services.GetRequiredService<ProfilePresenceService>().SetQuickChatOpen);
        Messenger.WatchPlayback = WatchChatPlayback;
        Messenger.SeekTrack = (id, milliseconds) =>
        {
            var music = Services.GetRequiredService<MusicPageViewModel>();
            var audio = Services.GetRequiredService<IAudioPlayerService>();
            if (music.ActivePlaybackMusicId != id || music.IsPictureInPicturePlaybackBusy ||
                audio.AudioPlayerState == AudioPlayerState.Idle || milliseconds < 0 ||
                milliseconds > audio.TrackDuration.TotalMilliseconds) return;
            audio.SeekTo(TimeSpan.FromMilliseconds(milliseconds));
        };
        Messenger.ControlCurrent = async (media, pause, token) =>
        {
            var music = Services.GetRequiredService<MusicPageViewModel>();
            var audio = Services.GetRequiredService<IAudioPlayerService>();
            var current = music.ActivePlaybackMusicId;
            if (!pause && media.Track is Guid song && (current != song || audio.AudioPlayerState == AudioPlayerState.Idle) &&
                navigationService.CurrentMainPage is HomePage { CanOpenDestination: true } &&
                navigationService.CurrentInternalPage is not MusicsPage)
            {
                if (music.IsPictureInPicturePlaybackBusy) return true;
                Services.GetRequiredService<MusicPlaylistPlaybackService>().Cancel();
                await music.PlayFromPlaylistAsync(song, token, null);
                return true;
            }
            if (current == Guid.Empty || audio.AudioPlayerState == AudioPlayerState.Idle ||
                (media.Track != current && media.Playlist != Services.GetRequiredService<MusicPlaylistPlaybackService>().ActivePlaylistId))
                return false;

            if ((audio.AudioPlayerState == AudioPlayerState.Playing) == pause)
                await music.TogglePictureInPictureAsync(current, token);
            return true;
        };
        Messenger.PlayPlaylist = async (id, token) =>
        {
            if (navigationService.CurrentMainPage is not HomePage { CanOpenDestination: true }) return false;
            return await Services.GetRequiredService<MusicPlaylistPlaybackService>().StartAsync(id, token);
        };
        Messenger.OpenMedia = (media, play) =>
        {
            if (media.Playlist is Guid playlist) ReceiveActivation(new AppActivationRequest(PlaylistPublicId: playlist));
            else if (MessengerMediaLink.TryMusic(media.Link, out var id, out var video))
                ReceiveActivation(new AppActivationRequest(MusicPublicId: id, MusicAction: video ? MusicActivationAction.Video :
                    play ? MusicActivationAction.Play : MusicActivationAction.Details));
            else if (navigationService.CurrentMainPage is HomePage { CanOpenDestination: true })
            {
                navigationService.InternalNavigate(typeof(SectionLandingPage), new() { ["Section"] = "movies", ["Media"] = media.Link });
                if (MainMizonWindow is MainWindow window) window.ActivateExistingWindow();
            }
        };
        Messenger.ContactsChanged += UpdateMessengerBadge;
        UpdateMessengerBadge();
        var authentication = new McpAuthenticationService(navigationService, localStorageService);
        var deepLinkNavigation = new AppDeepLinkNavigation(navigationService, localStorageService, authentication);
        _deepLinkResults = new AppDeepLinkResultDispatcher(deepLinkNavigation);
        _initialized = true;
        if (!OpenPendingAccountDestination())
            navigationService.MainNavigate(string.IsNullOrWhiteSpace(userToken) ? typeof(LoginPage) : typeof(WelcomePage));
        if (AppActionsService.IsSupported)
        {
            _appActions = new AppActionsService(localStorageService, !string.IsNullOrWhiteSpace(userToken), ReceiveAppAction);
            Program.ConnectAppActionHandler(_appActions.Invoke);
        }
        McpAccessService.Current.Start(MainMizonWindow!.DispatcherQueue,
            authentication, new McpAppearanceService(AppearanceSettingsService.Current),
            new McpNavigationService(deepLinkNavigation),
            new McpTaskbarPinService(TaskbarPinService.Current),
            new McpMusicHomeService(
                () => navigationService.CurrentMainPage is global::Mizon.Windows.Shell.HomePage { ViewModel.IsSigningOut: false }
                    ? navigationService.CurrentInternalPage as IMcpMusicHomePage : null,
                () => !string.IsNullOrWhiteSpace(localStorageService.GetJwtToken())),
            presence: new McpPresenceService(Services.GetRequiredService<ProfilePresenceService>(),
                () => (MainMizonWindow as MainWindow)?.ReadTaskbarOnlineStatus()),
            windowPresentation: new McpWindowPresentationService(() => MainMizonWindow as IWindowPresentationHost),
            messenger: new McpMessengerService(Messenger),
            vpn: new McpVpnService(
                () => navigationService.CurrentMainPage is global::Mizon.Windows.Shell.HomePage { ViewModel.IsSigningOut: false }
                    ? navigationService.CurrentInternalPage as IMcpVpnPage : null,
                () => !string.IsNullOrWhiteSpace(localStorageService.GetJwtToken())),
            personProfile: new McpPersonProfileService(
                () => navigationService.CurrentMainPage is global::Mizon.Windows.Shell.HomePage { ViewModel.IsSigningOut: false }
                    ? navigationService.CurrentInternalPage as IMcpPersonProfilePage : null),
            musicDetails: new McpMusicDetailsService(
                () => navigationService.CurrentMainPage is global::Mizon.Windows.Shell.HomePage { ViewModel.IsSigningOut: false }
                    && navigationService.CurrentInternalPage is global::Mizon.Windows.Features.Music.Details.MusicsPage { IsMusicDetailsActive: true } details
                        ? details : null,
                () => navigationService.CurrentMainPage is global::Mizon.Windows.Shell.HomePage { ViewModel.IsSigningOut: false }
                    ? navigationService.CurrentInternalPage as IMcpAlbumDetailsPage : null),
            nearbyDevices: new McpNearbyDevicesService(Services.GetRequiredService<NearbyDeviceDiscoveryService>().ReadState,
                () =>
                {
                    var (available, received, uploaded) = Services.GetRequiredService<WindowsPeerMediaExchange>().ReadTransferState();
                    return new(available, received, uploaded);
                }),
            readDeviceSessions: ReadMcpDeviceSessionsAsync,
            explorerMenu: new McpExplorerMenuService(ExplorerMenuStore.Read, deepLinkNavigation.OpenAsync));
        MainMizonWindow.Closed += MainWindow_Closed;
        if (_pendingResultActivation is { } pendingResult)
        {
            _pendingResultActivation = null;
            StartActivation(pendingResult.Request, pendingResult.Response!, pendingResult.PresentAfterResponse);
        }
        // The authenticated shell starts the socket after account validation. Login and
        // Welcome do not need SignalR's connection, transport buffers or reconnect loop.

    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _closing = true;
        CancelResultActivation("unavailable", "The app has closed.");
        _deepLinkResults?.Dispose();
        _deepLinkResults = null;
        MainMizonWindow!.Closed -= MainWindow_Closed;
        _appActions?.Dispose();
        _appActions = null;
        _jumpList?.Dispose();
        _jumpList = null;
        _explorerMenu?.Dispose();
        Messenger?.Stop();
        if (Messenger is not null) Messenger.ContactsChanged -= UpdateMessengerBadge;
        _explorerMenu = null;
        _discoveryService?.Dispose();
        _discoveryService = null;
        ClearPendingActivation();
        McpAccessService.Current.Dispose();
        TaskbarPinService.DisposeCurrent();
    }

    private async Task<Mizon.Windows.Mcp.Contracts.McpResponse> ReadMcpDeviceSessionsAsync(CancellationToken token)
    {
        var api = Services.GetRequiredService<Mizon.API.MizonApi>();
        if (string.IsNullOrWhiteSpace(api.GetToken()))
            return new() { Code = "unavailable", Message = "Sign in to inspect device sessions." };

        var response = await api.SendRequestAsync(
            new Mizon.API.Client.Operations.Clients.ClientSessionsOperation(new()), token);
        token.ThrowIfCancellationRequested();
        if (!response.IsSuccess || response.Content is not { } content)
            return new() { Code = "unavailable", Message = "Device session status is unavailable." };

        var online = 0;
        foreach (var session in content.Sessions)
            if (session.IsOnline) online++;
        return new()
        {
            Success = true,
            Code = "device_sessions",
            Message = "Current signed-in session counts.",
            DeviceSessions = new(content.Sessions.Count, online, content.InactivityDays),
        };
    }

    private void ReceiveAppAction(AppActivationRequest request)
    {
        ReceiveActivation(request);
    }


    private void Instance_DevicesChanged(object? sender, DevicesChangedEventArgs e)
    {

    }

    private void Instance_Exception(object? sender, ExceptionEventArgs e)
    {

    }


    /// <summary>
    /// Gets the <see cref="IServiceProvider"/> instance to resolve application services.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>
    /// Configures the services for the application.
    /// </summary>
    private IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        // services.AddTransient<IMizonApiResponseMiddleware, MizonMiddleware>();
        services.AddSingleton<DispatcherQueue>(
    DispatcherQueue.GetForCurrentThread()
);
        services.AddMizonApi(static () => LocalizationService.Current.LanguageTag);
        services.AddSingleton(sp => new Lazy<MizonSocket>(sp.GetRequiredService<MizonSocket>));
        services.AddSingleton(sp => new ProfilePresenceService(
            () => new MizonProfilePresenceTransport(sp.GetRequiredService<Lazy<MizonSocket>>().Value),
            static (session, state) => TaskbarProfileBridge.PublishPresence(session, state.IsOnline),
            static error => AppLog.Information($"Profile presence update failed ({error.GetType().Name}).")));
        services.AddSingleton<IProfilePresenceService>(sp => sp.GetRequiredService<ProfilePresenceService>());
        services.AddSingleton<WindowsPeerMediaExchange>();
        services.AddSingleton<NearbyDeviceDiscoveryService>(sp => _discoveryService = new(
            new WindowsNearbyDeviceTransport(sp.GetRequiredService<WindowsPeerMediaExchange>().Open),
            static error => AppLog.Information($"Nearby discovery stopped ({error.GetType().Name}, 0x{error.HResult:X8}).")));

        // Register a shared MediaDownloader
        services.AddSingleton(sp =>
        {
            var client = new HttpClient();
            var cacheRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "MizonCache");
            var peers = sp.GetRequiredService<WindowsPeerMediaExchange>();
            var downloader = new Mizon.API.Client.Operations.Media.MediaDownloader(client, cacheRoot, peers);
            peers.Attach(downloader);
            return downloader;
        });

        // Register ViewModels:
        services.AddTransient<LoginPageViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<WelcomePageViewModel>();
        services.AddTransient<PersonProfileViewModel>();
        services.AddSingleton<HomePageViewModel>();
        services.AddSingleton<MusicTopUserControlViewModel>();
        services.AddSingleton<MusicPageViewModel>();
        services.AddSingleton<MusicPlaylistPlaybackService>();
        services.AddSingleton<MusicPlaybackActivityService>();
        services.AddSingleton<PictureInPictureService>();
        services.AddSingleton<MusicsPageViewModel>();

        services.AddSingleton<IShortcutService, ShortcutService>();

        services.AddSingleton<ITaskbarService, TaskbarService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<JumpListService>();
        services.AddSingleton<TeachingTipService>();
        services.AddSingleton<LocalStorageService>();
        services.AddSingleton<IAudioPlayerService, AudioPlayerService>();
        services.AddSingleton<RgbMusicLightingService>();

        
        return services.BuildServiceProvider();
    }
}
