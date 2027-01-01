using System;
using System.Linq;

namespace Mizon.Windows.Messenger;

// Readable even on clients without rich cards. Never launch a URI supplied by a sender.
internal sealed record MessengerMediaLink(string Title, string Caption, string Link)
{
    internal static readonly MessengerMediaLink[] Screen =
    [
        new("Silo", "Series · Science fiction · 2023", "mizon://series/silo"),
        new("Dune: Part Two", "Film · Adventure · 2024", "mizon://movie/dune-part-two"),
        new("Severance", "Series · Mystery · 2022", "mizon://series/severance"),
        new("Arrival", "Film · Science fiction · 2016", "mizon://movie/arrival")
    ];

    internal Guid? Playlist => Link.StartsWith("mizon://playlist/", StringComparison.Ordinal) &&
        Guid.TryParseExact(Link.AsSpan("mizon://playlist/".Length), "D", out var id) && id != Guid.Empty ? id : null;

    internal Guid? Track => TryMusic(Link, out var id, out var video) && !video ? id : null;
    internal bool IsPlaying(ChatState state) => Track == state.PlayingTrack || Playlist == state.PlayingPlaylist;
    internal bool IsTrack => Link.StartsWith("mizon://music/", StringComparison.Ordinal) && !Link.Contains('?');
    internal string Message => $"{Clean(Title)}\n{Clean(Caption)}\n{Link}";
    private static string Clean(string value) => new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();

    internal static MessengerMediaLink? Parse(string text)
    {
        if (text.Length > 4096 || !text.Contains("mizon://", StringComparison.Ordinal)) return null;
        var lines = text.Split('\n');
        if (lines.Length != 3 || string.IsNullOrWhiteSpace(lines[0])) return null;
        var link = lines[2];
        var screen = Screen.FirstOrDefault(item => item.Link == link);
        if (screen != null) return screen;
        var media = new MessengerMediaLink(Clean(lines[0]), Clean(lines[1]), link);
        return media.Playlist.HasValue || TryMusic(link, out _, out _) ? media : null;
    }

    internal static bool TryMusic(string link, out Guid id, out bool video)
    {
        id = default;
        const string prefix = "mizon://music/", suffix = "?action=video";
        video = link.EndsWith(suffix, StringComparison.Ordinal);
        return link.StartsWith(prefix, StringComparison.Ordinal) &&
            link.Length == prefix.Length + 36 + (video ? suffix.Length : 0) &&
            Guid.TryParseExact(link.AsSpan(prefix.Length, 36), "D", out id) && id != Guid.Empty;
    }
}
