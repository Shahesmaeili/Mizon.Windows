using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Search;
using Microsoft.Windows.Storage;


using Mizon.API.Client;

namespace Mizon.Windows.Infrastructure.Storage;

public class LocalStorageService
{
    private const string JwtTokenKey = "JwtToken";
    private const string NearbyDiscoveryKey = "NearbyDevices.Enabled";

    private ApplicationDataContainer LocalSettings => ApplicationData.GetDefault().LocalSettings;

    internal event EventHandler<bool>? AuthenticationChanged;


    public void SetJwtToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            LocalSettings.Values.Remove(JwtTokenKey);
        else
            LocalSettings.Values[JwtTokenKey] = token;
        PublishExternalAuthentication(token);
        AuthenticationChanged?.Invoke(this, !string.IsNullOrWhiteSpace(token));
    }

    internal string? ReadSessionToken() =>
        LocalSettings.Values.TryGetValue(JwtTokenKey, out object? value) ? value as string : null;

    public string? GetJwtToken()
    {
        var token = ReadSessionToken();
        PublishExternalAuthentication(token);
        return token;
    }

    internal bool GetNearbyDiscoveryEnabled() =>
        !LocalSettings.Values.TryGetValue(NearbyDiscoveryKey, out var stored) || stored is not false;

    internal void SetNearbyDiscoveryEnabled(bool enabled) => LocalSettings.Values[NearbyDiscoveryKey] = enabled;

    private static void PublishExternalAuthentication(string? token)
    {
        try { TaskbarProfileBridge.SynchronizeAuthentication(token); }
        catch (Exception error)
        {
            AppLog.Information($"Taskbar authentication synchronization failed ({error.GetType().Name}).");
        }
        try
        {
            var apiAddress = new Uri(Endpoints.Search.Global).GetLeftPart(UriPartial.Authority) + "/";
            PaletteAuthenticationStore.Write(token, apiAddress);
        }
        catch (Exception error)
        {
            AppLog.Information($"Search authentication synchronization failed ({error.GetType().Name}).");
        }
    }

}
