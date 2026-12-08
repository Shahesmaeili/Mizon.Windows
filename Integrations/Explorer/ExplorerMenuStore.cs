using System;
using Mizon.Windows.Infrastructure.Localization;
using Microsoft.Windows.Storage;

namespace Mizon.Windows.Integrations.Explorer;

// One LocalSettings value publishes the whole list atomically to the packaged COM surrogate.
internal static class ExplorerMenuStore
{
    private const string Key = "ExplorerMenu.Snapshot.v1";

    internal static ExplorerMenuSnapshot? Read()
    {
        try
        {
            var values = ApplicationData.GetDefault().LocalSettings.Values;
            if (!values.TryGetValue("JwtToken", out var jwt) || jwt is not string token
                || !values.TryGetValue(Key, out var saved)) return null;
            values.TryGetValue(AppLanguagePreference.SettingKey, out var language);
            return ExplorerMenuSnapshot.Read(saved as string, token,
                AppLanguagePreference.Normalize(language as string) ?? AppLanguagePreference.Persian, DateTimeOffset.UtcNow);
        }
        catch (Exception) { return null; } // The shell can be started without package identity, including in diagnostics.
    }

    internal static void Save(ExplorerMenuSnapshot snapshot)
    {
        if (snapshot.Serialize() is { } value)
            ApplicationData.GetDefault().LocalSettings.Values[Key] = value;
    }

    internal static void Clear() => ApplicationData.GetDefault().LocalSettings.Values.Remove(Key);
}
