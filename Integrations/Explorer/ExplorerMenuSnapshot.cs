using System;
using System.Collections.Generic;
using Mizon.Windows.Shell.Navigation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mizon.Windows.Integrations.Explorer;

internal sealed record ExplorerMenuEntry(string Key, string Title, string Route, string Logo);

internal sealed record ExplorerMenuSnapshot(string Session, string Language, DateTimeOffset ExpiresAt, ExplorerMenuEntry[] Items)
{
    internal const int MaximumItems = 8;
    private const int MaximumLength = 3800;

    internal static ExplorerMenuSnapshot Create(string token, string language, DateTimeOffset now,
        IEnumerable<ExplorerMenuEntry> items) => new(SessionStamp(token), language, now.AddHours(24), Sanitize(items));

    internal string? Serialize()
    {
        var value = JsonSerializer.Serialize(this, ExplorerMenuJsonContext.Default.ExplorerMenuSnapshot);
        return value.Length <= MaximumLength ? value : null;
    }

    internal static ExplorerMenuSnapshot? Read(string? value, string? token, string language, DateTimeOffset now)
    {
        if (value is not { Length: > 0 and <= MaximumLength } || string.IsNullOrEmpty(token)) return null;
        try
        {
            var snapshot = JsonSerializer.Deserialize(value, ExplorerMenuJsonContext.Default.ExplorerMenuSnapshot);
            if (snapshot?.Items is null || snapshot.Items.Length > MaximumItems
                || snapshot.ExpiresAt <= now || snapshot.ExpiresAt > now.AddHours(24)
                || snapshot.Language != language || snapshot.Session != SessionStamp(token)) return null;
            return snapshot with { Items = Sanitize(snapshot.Items) };
        }
        catch (JsonException) { return null; }
    }

    internal ExplorerMenuEntry? Find(string? key)
    {
        if (!IsKey(key)) return null;
        return Array.Find(Items, item => item.Key == key);
    }

    internal static bool IsKey(string? key)
    {
        if (key is not { Length: > 0 and <= 32 }) return false;
        foreach (var character in key)
            if (character is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
        return true;
    }

    internal static bool TryGetDestination(string? uri, out AppActivationRequest request) =>
        AppActivationRequest.TryParse(uri, out request)
        && request.RouteKey is ("home" or "music" or "movies" or "apps" or "vpn" or "playlists"
            or "playlist" or "music-details" or "music-video" or "client" or "person" or "activities" or "settings")
        && request.ToUri() == uri;

    internal static string? LogoFile(string? logo) => logo switch
    {
        "music" => "Music.ico",
        "playlists" => "Playlists.ico",
        _ => null
    };

    private static ExplorerMenuEntry[] Sanitize(IEnumerable<ExplorerMenuEntry> items)
    {
        var result = new List<ExplorerMenuEntry>(MaximumItems);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in items)
        {
            if (entry is null || !IsKey(entry.Key) || !IsTitle(entry.Title)
                || !TryGetDestination(entry.Route, out _) || LogoFile(entry.Logo) is null || !keys.Add(entry.Key)) continue;
            result.Add(entry);
            if (result.Count == MaximumItems) break;
        }
        return [.. result];
    }

    private static bool IsTitle(string? title)
    {
        if (title is not { Length: > 0 and <= 64 } || string.IsNullOrWhiteSpace(title)) return false;
        foreach (var character in title)
            if (char.IsControl(character)) return false;
        return true;
    }

    private static string SessionStamp(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

[JsonSerializable(typeof(ExplorerMenuSnapshot))]
internal partial class ExplorerMenuJsonContext : JsonSerializerContext;
