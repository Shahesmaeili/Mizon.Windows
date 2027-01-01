using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;

namespace Mizon.Windows.Messenger;

internal sealed record ChatPeer(Guid PeerId, string DisplayName, string? AvatarPath, bool Online, int Unread, bool Pinned,
    long LastSequence, long ReadThrough, long PeerReadThrough, DateTimeOffset? LastSeen = null)
{
    internal string Presence(bool english)
    {
        if (Online) return english ? "Online" : "آنلاین";
        if (LastSeen is not { } date) return english ? "Offline" : "آفلاین";
        var local = date.ToLocalTime();
        var culture = System.Globalization.CultureInfo.GetCultureInfo(english ? "en-US" : "fa-IR");
        var day = local.Date == DateTime.Today ? (english ? "today" : "امروز")
            : local.Date == DateTime.Today.AddDays(-1) ? (english ? "yesterday" : "دیروز")
            : local.ToString(english ? "MMM d, yyyy" : "yyyy/MM/dd", culture);
        return (english ? "Last seen " : "آخرین بازدید ") + day + " · " + local.ToString("HH:mm", culture);
    }
}
internal sealed record ChatLine(long Sequence, Guid MessageId, Guid SenderId, Guid RecipientId, string Text, DateTimeOffset SentAt);
internal sealed record ChatCall(Guid PeerId, Guid CallId, string State, bool Video);
internal sealed record ChatTimeline(Guid Track, long PositionMs, long DurationMs, long SampleTick)
{
    internal long At(long now, bool running) => Math.Clamp(PositionMs +
        (running ? Math.Max(0, now - SampleTick) : 0), 0, Math.Max(0, DurationMs));
}
internal sealed record ChatState(Guid AccountId, bool Connected, ChatPeer[] Peers, Guid SelectedPeerId, ChatLine[] Messages,
    bool Typing, bool HasOlder, ChatCall? Call, string? Error, bool Loading, ChatCall? CallIssue = null)
{
    public System.Collections.Generic.Dictionary<string, string>? MediaCovers { get; init; }
    public ChatTimeline? Timeline { get; init; }
    public Guid PlayingTrack { get; init; }
    public Guid PlayingPlaylist { get; init; }
    public bool PlaylistFailed { get; init; }
    internal long UnreadOutsideInbox { get; init; }
    internal uint TotalUnread
    {
        get
        {
            long total = Math.Clamp(UnreadOutsideInbox, 0L, (long)uint.MaxValue);
            foreach (var peer in Peers) total += Math.Max(0, peer.Unread);
            return (uint)Math.Min(total, uint.MaxValue);
        }
    }
}
internal sealed record ChatCommand(string Action, Guid PeerId, string? Text = null, Guid MessageId = default,
    long Sequence = 0, bool Enabled = false, long PositionMs = -1);

[JsonSerializable(typeof(ChatState))]
[JsonSerializable(typeof(ChatCommand))]
internal sealed partial class MessengerJson : JsonSerializerContext;

// A single reader and writer per direction. Only bounded snapshots cross the local pipe.
// No session tokens, media packets or conversation history are written to disk.
internal static class MessengerWire
{
    internal const int StateLimit = 8 * 1024 * 1024, CommandLimit = 32768;
    internal static string Name(Guid accountId, int owner) => $"Mizon.Messenger.v1.{owner}.{accountId:N}";

    internal static async Task WriteAsync(PipeStream pipe, byte[] value, int limit, CancellationToken token)
    {
        if (value.Length > limit) throw new InvalidDataException();
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, value.Length);
        await pipe.WriteAsync(header, token).ConfigureAwait(false);
        await pipe.WriteAsync(value, token).ConfigureAwait(false);
    }

    internal static async Task<byte[]> ReadAsync(PipeStream pipe, int limit, CancellationToken token)
    {
        byte[] header = new byte[4];
        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > limit) throw new InvalidDataException();
        byte[] value = GC.AllocateUninitializedArray<byte>(length);
        await pipe.ReadExactlyAsync(value, token).ConfigureAwait(false);
        return value;
    }
}
