using System.Linq;

namespace Mizon.Windows.Messenger;

internal sealed partial class MessengerSession
{
    internal Action<MessengerMediaLink, bool>? OpenMedia { get; set; }

    internal async Task<ChatPeer[]> RecipientsAsync(int offset, CancellationToken token)
    {
        if (!Connected) throw new InvalidOperationException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_token, token);
        var rows = await _socket.MessengerShareTargetsAsync(offset, linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (!Connected) throw new OperationCanceledException();
        if (offset == 0) _recipientPhotos.Clear();
        foreach (var row in rows) if (row.ProfileMediaId is Guid id) _recipientPhotos[row.PeerId] = id;
        return rows.Select(p => new ChatPeer(p.PeerId, p.DisplayName,
            p.ProfileMediaId is { } id ? _avatars.GetValueOrDefault(id) : null, p.Online, 0,
            false, p.LastSequence, 0, 0, p.LastSeen)).ToArray();
    }

    internal async Task<string?> RecipientPhotoAsync(Guid peer, CancellationToken token)
    {
        if (!Active || token.IsCancellationRequested) return null;
        if (!_recipientPhotos.TryGetValue(peer, out var id)) return null;
        if (!_avatars.ContainsKey(id) && _fetching.Add(id)) await LoadAvatarAsync(id);
        return Active && !token.IsCancellationRequested ? _avatars.GetValueOrDefault(id) : null;
    }

    private readonly Dictionary<Guid, Guid> _recipientPhotos = new();

    internal async Task ShareAsync(Guid peer, Guid key, MessengerMediaLink item, CancellationToken token)
    {
        if (!Connected || MessengerMediaLink.Parse(item.Message) is null) throw new InvalidOperationException();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_token, token);
        var result = await _socket.MessengerSendAsync(peer, key, item.Message, linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (!Connected || result.SenderId != _owner || result.RecipientId != peer || result.MessageId != key ||
            result.Text != item.Message) throw new InvalidOperationException();
        Accept(result);
    }
}
