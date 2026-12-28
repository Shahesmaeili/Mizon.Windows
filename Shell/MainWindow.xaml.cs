using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Following;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Features.Music.Suggestions;
using Mizon.Windows.Features.Music.Video;
using Mizon.Windows.Features.Profiles;
using Mizon.Windows.Features.Profiles.Presence;
using Mizon.Windows.Features.Settings;
using Mizon.Windows.Features.Vpn;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Infrastructure.Storage;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Navigation;
using Mizon.API;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using System.IO;
using System.Runtime.InteropServices;
using WinRT.Interop;
using System.ComponentModel;
using Windows.UI.WindowManagement;

namespace Mizon.Windows.Shell;

public sealed partial class MainWindow : Window
{
    private readonly IDisposable _appearanceAttachment;
    private readonly ProfilePresenceService _profilePresence;
    private readonly LocalStorageService _presenceStorage;
    private TaskbarPreviewXamlService? _taskbarPreviewXaml;
    private readonly StartSuggestionHost _startSuggestions;
    internal MusicSuggestionWidget? OpenStartSuggestion => _startSuggestions.Active;

    internal void ShowWindowOverlay(UIElement overlay)
    {
        WindowOverlayHost.Children.Clear();
        WindowOverlayHost.Children.Add(overlay);
        WindowOverlayHost.Visibility = Visibility.Visible;
    }

    internal void HideWindowOverlay(UIElement overlay)
    {
        if (!WindowOverlayHost.Children.Contains(overlay))
            return;

        WindowOverlayHost.Children.Clear();
        WindowOverlayHost.Visibility = Visibility.Collapsed;
    }

    private void MainFrame_GettingFocus(UIElement sender, Microsoft.UI.Xaml.Input.GettingFocusEventArgs args)
    {
        // The overlay handles pointer input. Keep keyboard and gamepad focus in it
        // without pushing every control beneath it into the Disabled visual state.
        if (WindowOverlayHost.Children.Count > 0 && WindowOverlayHost.Children[0].IsHitTestVisible)
            args.TryCancel();
    }

    public MainWindow()
    {
        InitializeComponent();
        _profilePresence = ((App)Application.Current).Services.GetRequiredService<ProfilePresenceService>();
        _presenceStorage = ((App)Application.Current).Services.GetRequiredService<LocalStorageService>();
        Activated += PresenceWindowActivated;
        _presenceStorage.AuthenticationChanged += PresenceAuthenticationChanged;
        UpdatePresenceLanguage();
        InitializeMcpAccess();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "Mizon.ico"));

        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        // Let WinUI own and refresh the native caption across resize/maximize/DPI changes.
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.IconShowOptions = Microsoft.UI.Windowing.IconShowOptions.ShowIconAndSystemMenu;
        AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        _appearanceAttachment = AppearanceSettingsService.Current.Attach(this);
        InitializeWindowPresentation();
        var navigationService = ((App)App.Current).Services.GetRequiredService<NavigationService>();
        navigationService.MainInitialize(MainFrame);
        _startSuggestions = new(this, navigationService);
        navigationService.MainNavigationChanged += NavigationChanged;
        navigationService.InternalNavigationChanged += NavigationChanged;
        LocalizationService.Current.PropertyChanged += LocalizationChanged;
        Closed += MainWindow_Closed;

        var mainViewModel = ((App)App.Current).Services.GetRequiredService<MainViewModel>();
        //DataContext = mainViewModel;

        mainViewModel.InitializeMainWindow(this);

        var teachingTipService = ((App)App.Current).Services.GetRequiredService<TeachingTipService>();
        teachingTipService.Initialize(MainTeachingTip);

        var taskbarService = ((App)App.Current).Services.GetRequiredService<ITaskbarService>();
        taskbarService.PlaybackToggleRequested += TaskbarService_PlaybackToggleRequested;
        taskbarService.FullScreenRequested += TaskbarService_FullScreenRequested;
        _taskbarPreviewXaml = new TaskbarPreviewXamlService(WindowNative.GetWindowHandle(this), DispatcherQueue,
            () => ((App)App.Current).Services.GetRequiredService<Lazy<MizonSocket>>().Value);

        // DragMoveAndResizeHelper.SetDragMove(App.MainMizonWindow, DragAreaOverlayGrid);

        CenterWindow();
    }

    internal void RefreshTitle()
    {
        var navigation = ((App)Application.Current).Services.GetRequiredService<NavigationService>();
        var section = navigation.CurrentMainPage switch
        {
            LoginPage login => LocalizationService.Current.GetString(login.ViewModel.IsRegistrationMode ? "WindowTitleRegister" : "WindowTitleLogin"),
            WelcomePage => LocalizationService.Current.GetString("WindowTitleWelcome"),
            HomePage => navigation.CurrentInternalPage switch
            {
                MusicsPage track => track.CaptionTitle ?? LocalizationService.Current.GetString("MusicDetails/WindowTitle"),
                MusicVideoPage => LocalizationService.Current.GetString("MusicDetails/MusicVideo"),
                MusicPlaylistsPage => "پلی‌لیست‌های تو",
                FollowingActivitiesPage => "فعالیت دنبال‌شده‌ها",
                MusicAlbumPage => LocalizationService.Current.GetString("MusicDetails/AlbumPage"),
                MusicPlaylistPage => "جزئیات پلی‌لیست",
                ClientProfilePage => "پروفایل کاربر",
                VPNPage => "VPN",
                SettingsPage => LocalizationService.Current.IsPersian ? "تنظیمات" : "Settings",
                SectionLandingPage page => page.Destination == "apps" ? "برنامه‌ها" : "فیلم و سریال",
                _ => "موسیقی"
            },
            _ => null
        };
        var title = section is null ? "Mizon" : $"Mizon - {section}";
        if (Title != title)
            Title = title;
    }

    internal TaskbarOnlineSnapshot? ReadTaskbarOnlineStatus() => _taskbarPreviewXaml?.OnlineSnapshot;

    private void NavigationChanged(object? sender, NavigationChangedEventArgs args)
    {
        if (!args.IsEnteringPage) return;
        RefreshTitle();
        RefreshTaskbarPreviewXaml();
    }

    private void LocalizationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision))
        {
            RefreshTitle();
            UpdatePresenceLanguage();
            UpdateWindowPresentationLabels();
            RefreshTaskbarPreviewXaml();
        }
    }

    private void RefreshTaskbarPreviewXaml()
    {
        var navigation = ((App)Application.Current).Services.GetRequiredService<NavigationService>();
        _taskbarPreviewXaml?.Update(navigation.CurrentMainPage is HomePage);
    }

    private void PresenceWindowActivated(object sender, WindowActivatedEventArgs args) =>
        _profilePresence.SetWindowActive(args.WindowActivationState != WindowActivationState.Deactivated);

    private void PresenceAuthenticationChanged(object? sender, bool hasSession)
    {
        if (!hasSession) _startSuggestions.Reset();
        if (!hasSession) _profilePresence.SetSession(false, TaskbarProfileBridge.CurrentSession);
        // Becoming authenticated is owned by the validated HomePage lifecycle.
    }

    private static void UpdatePresenceLanguage()
    {
        var localization = LocalizationService.Current;
        TaskbarProfileBridge.SetPresenceLocalization(localization.LanguageTag,
            localization.GetString("ProfileMenu/PresenceOnline"), localization.GetString("ProfileMenu/PresenceOffline"));
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _startSuggestions.Dispose();
        _taskbarPreviewXaml?.Dispose();
        _taskbarPreviewXaml = null;
        DisposeWindowPresentation();
        Activated -= PresenceWindowActivated;
        _presenceStorage.AuthenticationChanged -= PresenceAuthenticationChanged;
        if (((App)Application.Current).Services.GetRequiredService<NavigationService>().CurrentMainPage is HomePage home)
            home.ViewModel.StopProfilePresence();
        _profilePresence.Dispose();
        DisposeMcpAccess();
        _appearanceAttachment.Dispose();
        LocalizationService.Current.PropertyChanged -= LocalizationChanged;
        var services = ((App)Application.Current).Services;
        var navigation = services.GetRequiredService<NavigationService>();
        navigation.MainNavigationChanged -= NavigationChanged;
        navigation.InternalNavigationChanged -= NavigationChanged;
        var taskbar = services.GetRequiredService<ITaskbarService>();
        taskbar.PlaybackToggleRequested -= TaskbarService_PlaybackToggleRequested;
        taskbar.FullScreenRequested -= TaskbarService_FullScreenRequested;
        Closed -= MainWindow_Closed;
    }

    internal void ActivateExistingWindow()
    {
        if (IsIconic(WindowNative.GetWindowHandle(this)))
            ShowWindow(WindowNative.GetWindowHandle(this), 9); // SW_RESTORE, including a minimized fullscreen presenter.
        else if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
            presenter.Restore();
        AppWindow.Show();
        Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    private async void TaskbarService_PlaybackToggleRequested(object? sender, EventArgs eventArgs)
    {
        var audioPlayerService = ((App)App.Current).Services.GetRequiredService<IAudioPlayerService>();
        if (audioPlayerService.AudioPlayerState == AudioPlayerState.Idle &&
            ((App)App.Current).Services.GetRequiredService<NavigationService>().CurrentInternalPage is MusicsPage)
            ((App)App.Current).Services.GetRequiredService<MusicPageViewModel>().PlayCommand.Execute(null);
        else
            await audioPlayerService.TogglePlayPauseAsync();
    }

    private void TaskbarService_FullScreenRequested(object? sender, EventArgs eventArgs)
    {
        RequestFullScreen();
    }


    async Task BuzzWindowAsync()
    {



        int originalX = AppWindow.Position.X;
        int originalY = AppWindow.Position.Y;

        int shakeDistance = 15; // شدت لرزش
        int shakeCount = 10;    // تعداد تکان‌ها
        int delay = 20;         // سرعت

        for (int i = 0; i < shakeCount; i++)
        {
            int offset = (i % 2 == 0) ? shakeDistance : -shakeDistance;


            AppWindow.Move(new(
           originalX + offset,
           originalY));


            await Task.Delay(delay);
        }

        AppWindow.Move(new(
         originalX,
         originalY));
    }

    private void CenterWindow()
    {
        var appWindowPlacementDetails = AppWindow.GetCurrentPlacement();

        var centerX = appWindowPlacementDetails.WorkArea.Width / 2 - appWindowPlacementDetails.NormalRect.Width / 2;
        var centerY = appWindowPlacementDetails.WorkArea.Height / 2 - appWindowPlacementDetails.NormalRect.Height / 2;

        AppWindow.Move(new(
            appWindowPlacementDetails.WorkArea.X + centerX,
            appWindowPlacementDetails.WorkArea.Y + centerY));
    }

    private async void Button_Click(object sender, RoutedEventArgs e)
    {


    }

    private async void Button_Click_1(object sender, RoutedEventArgs e)
    {
        await BuzzWindowAsync();
    }
}
