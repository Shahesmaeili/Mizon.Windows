using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Infrastructure.Storage;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using System.ComponentModel;
using System.Linq;
using Microsoft.UI.Dispatching;
using Mizon.API;
using Mizon.API.Client.Operations.Clients;

namespace Mizon.Windows.Integrations.Explorer;

// The WinUI app owns network requests. Explorer reads only the local snapshot.
internal sealed class ExplorerMenuService : IDisposable
{
    private readonly MizonApi _api;
    private readonly NavigationService _navigation;
    private readonly LocalStorageService _storage;
    private readonly LocalizationService _language = LocalizationService.Current;
    private readonly DispatcherQueueTimer _timer;
    private CancellationTokenSource? _refresh;
    private bool _signedIn;
    private bool _disposed;

    internal ExplorerMenuService(MizonApi api, NavigationService navigation, LocalStorageService storage, DispatcherQueue dispatcher)
    {
        _api = api;
        _navigation = navigation;
        _storage = storage;
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(2);
        _timer.IsRepeating = true;
        _timer.Tick += OnRefreshTick;
        _navigation.MainNavigationChanged += OnNavigation;
        _storage.AuthenticationChanged += OnAuthenticationChanged;
        _language.PropertyChanged += OnLanguageChanged;
    }

    private void OnNavigation(object? sender, NavigationChangedEventArgs args)
    {
        if (!args.IsEnteringPage) return;
        _signedIn = args.ToPageType == typeof(HomePage);
        if (_signedIn)
        {
            _timer.Start();
            _ = RefreshAsync();
        }
        else
        {
            _timer.Stop();
            _refresh?.Cancel();
        }
    }

    private void OnAuthenticationChanged(object? sender, bool signedIn)
    {
        if (signedIn) return; // Home starts refreshing after its session is validated.
        _signedIn = false;
        _timer.Stop();
        _refresh?.Cancel();
        try { ExplorerMenuStore.Clear(); }
        catch (Exception error) { AppLog.Information($"Explorer menu cleanup failed ({error.GetType().Name})."); }
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.LanguageTag)) _ = RefreshAsync();
    }

    private void OnRefreshTick(DispatcherQueueTimer sender, object args)
    {
        if (_refresh is null) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_disposed || !_signedIn || _api.GetToken() is not { Length: > 0 } token) return;
        _refresh?.Cancel();
        using var request = new CancellationTokenSource();
        _refresh = request;
        var language = _language.LanguageTag;
        try
        {
            var response = await _api.SendRequestAsync(new WindowsExplorerMenuOperation(), request.Token);
            if (_disposed || !_signedIn || request.IsCancellationRequested || !ReferenceEquals(_refresh, request)
                || token != _api.GetToken() || language != _language.LanguageTag
                || !response.IsSuccess || response.Content?.Items is not { } items) return;
            ExplorerMenuStore.Save(ExplorerMenuSnapshot.Create(token, language, DateTimeOffset.UtcNow,
                items.Where(item => item is not null).Select(item => new ExplorerMenuEntry(item.Key, item.Title, item.Route, item.Logo))));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Information($"Explorer menu refresh failed ({error.GetType().Name})."); }
        finally
        {
            if (ReferenceEquals(_refresh, request)) _refresh = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnRefreshTick;
        _navigation.MainNavigationChanged -= OnNavigation;
        _storage.AuthenticationChanged -= OnAuthenticationChanged;
        _language.PropertyChanged -= OnLanguageChanged;
        _refresh?.Cancel();
    }
}
