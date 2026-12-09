using Mizon.Windows.Features.Vpn.Globe;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Shared.Accessibility;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Mizon.Windows.Mcp.Contracts;

namespace Mizon.Windows.Features.Vpn;

public sealed partial class VPNPage : Page, IMcpVpnPage
{
    private CancellationTokenSource? _pageLifetime;
    private Window? _window;
    private bool _active;
    private bool _released;

    public VPNPageViewModel ViewModel { get; private set; }
    public LocalizationService Localization => LocalizationService.Current;

    public VPNPage()
    {
        ViewModel = CreateViewModel();
        InitializeComponent();
    }

    private VPNPageViewModel CreateViewModel() => new(new WindowsVpnPageEnvironment(DispatcherQueue));

    public string Text(string key, int revision) => Localization.GetString("Vpn/" + key, revision);
    public Visibility PowerIconVisibility(bool isBusy) => isBusy ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PowerBusyVisibility(bool isBusy) => isBusy ? Visibility.Visible : Visibility.Collapsed;

    public string PowerHelp(string? code, int revision) => Text(code switch
    {
        "settings_timeout" => "SettingsTimeout",
        "settings_unavailable" or "settings_failed" => "SettingsError",
        _ => "OpenSettingsHelp"
    }, revision);

    private void Page_Loaded(object sender, RoutedEventArgs args)
    {
        if (_active) return;
        if (_released)
        {
            ViewModel = CreateViewModel();
            _released = false;
        }
        _active = true;
        _pageLifetime = new CancellationTokenSource();
        _window = App.MainMizonWindow;
        if (_window is not null) _window.Closed += Window_Closed;
        Bindings.Update();
        ViewModel.Activate();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs args)
    {
        // Close access before the outgoing visual has finished its transition.
        ReleasePage();
        base.OnNavigatedFrom(args);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!IsLoaded) ReleasePage();
    }

    private void Window_Closed(object sender, WindowEventArgs args) => ReleasePage();

    private void ReleasePage()
    {
        if (_released) return;
        _active = false;
        _released = true;
        var lifetime = _pageLifetime;
        _pageLifetime = null;
        try { lifetime?.Cancel(); }
        catch (AggregateException) { /* A canceled observer cannot prevent page cleanup. */ }
        lifetime?.Dispose();
        if (_window is not null) _window.Closed -= Window_Closed;
        _window = null;
        ViewModel.Dispose();
        // StopTracking releases the live localization source as well as the old view model.
        Bindings.StopTracking();
        EarthGlobe.IsAnimationEnabled = false;
    }

    private void EarthGlobe_CountryClicked(object? sender, ParticleGlobeCountryEventArgs args)
    {
        if (_active && !string.IsNullOrEmpty(args.Name))
            AccessibilityAnnouncements.Announce(EarthGlobe, args.Name, "VpnGlobeCountry");
    }

    private async void OpenWindowsSettings_Click(object sender, RoutedEventArgs args)
    {
        if (!_active || !ViewModel.CanOpenSystemSettings || _pageLifetime is not { } lifetime) return;
        try
        {
            if (!await ViewModel.OpenWindowsSettingsAsync(lifetime.Token) &&
                ReferenceEquals(_pageLifetime, lifetime) && XamlRoot?.IsHostVisible == true)
            {
                AccessibilityAnnouncements.Announce(VpnPowerButton,
                    PowerHelp(ViewModel.LastErrorCode, Localization.Revision), "VpnSettings");
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    bool IMcpVpnPage.IsActive => _active && !_released && ViewModel.IsActive;
    CancellationToken IMcpVpnPage.Lifetime => _pageLifetime?.Token ?? new CancellationToken(true);
    McpVpnState IMcpVpnPage.GetState() => new()
    {
        IsAvailable = _active && !_released && ViewModel.IsActive,
        IsConfigured = ViewModel.IsConfigured,
        IsConnected = ViewModel.IsConnected,
        IsBusy = ViewModel.IsBusy,
        IsLoading = ViewModel.IsLoading,
        IsPreferenceSaved = ViewModel.IsPreferenceSaved,
        LastErrorCode = ViewModel.LastErrorCode,
        NetworkStatus = ViewModel.NetworkStatus,
        ParticlesEnabled = ViewModel.ParticlesEnabled,
        GlobeAnimationEnabled = ViewModel.IsParticleAnimationEnabled,
        GlobeCountryCode = EarthGlobe.SelectedCountryCode,
        MotionAllowed = ViewModel.MotionAllowed
    };
    void IMcpVpnPage.SetParticlesEnabled(bool enabled) => ViewModel.SetParticlesEnabled(enabled);
    Task<bool> IMcpVpnPage.OpenWindowsSettingsAsync(CancellationToken cancellationToken) =>
        ViewModel.OpenWindowsSettingsAsync(cancellationToken);
}
