using Mizon.Windows.Messenger;

namespace Mizon.Windows.Taskbar;

// One instance per authenticated owner. Drafts and retry IDs never leave this process
// unless the user submits a message. A late echo can acknowledge only its own draft.
internal sealed class QuickChatSession(Guid owner)
{
    private readonly Dictionary<Guid, Draft> _drafts = [];
    private readonly record struct Draft(string Text, Guid Id = default, long? Sent = null);

    internal Guid Selected { get; private set; }
    internal string Text => Current.Text ?? string.Empty;
    internal bool Pending => Current.Sent.HasValue;
    internal bool Failed => !Pending && Current.Id != Guid.Empty;
    internal bool AwaitingInteraction { get; private set; }
    private Draft Current => _drafts.GetValueOrDefault(Selected);
    private long _readSequence, _readAt;
    private long? _typingAt;
    private long _editedAt;

    internal static ChatPeer[] Contacts(ChatState state) => state.Peers
        .Where(p => p.PeerId != Guid.Empty && p.PeerId != state.AccountId
            && (p.Pinned || p.PeerId == state.SelectedPeerId || p.PeerId == state.Call?.PeerId))
        .DistinctBy(p => p.PeerId).OrderByDescending(p => p.Pinned).ToArray();

    internal static bool BehindLatest(ChatPeer peer, ChatLine[] lines) =>
        lines.Length > 0 && lines[^1].Sequence < peer.LastSequence;

    internal void Apply(ChatState state)
    {
        if (state.AccountId != owner) return;
        foreach (var key in _drafts.Keys)
            if (!state.Peers.Any(peer => peer.PeerId == key)) _drafts.Remove(key);

        var selected = state.SelectedPeerId;
        if (selected == owner || !state.Peers.Any(p => p.PeerId == selected)) selected = Guid.Empty;
        if (selected != Selected)
        {
            Selected = selected;
            AwaitingInteraction = state.Call is { State: "incoming" } call && call.PeerId == selected;
            _typingAt = null;
            _readSequence = 0;
        }
        if (Selected == Guid.Empty || Current.Id == Guid.Empty) return;
        var draft = Current;
        if (state.Messages.Any(m => m.MessageId == draft.Id && m.SenderId == owner && m.RecipientId == Selected))
            _drafts.Remove(Selected);
        else if (Pending && (!state.Connected || state.Error == "send"))
            _drafts[Selected] = draft with { Sent = null };
    }

    internal void Interact(Guid peer)
    {
        if (Selected == peer) AwaitingInteraction = false;
    }

    internal ChatCommand? CallAction(ChatState state, string action)
    {
        if (state.AccountId != owner || state.SelectedPeerId != Selected || Selected == Guid.Empty ||
            state.Call is not { } call || call.PeerId != Selected || call.CallId == Guid.Empty) return null;
        return (call.State, action) switch
        {
            ("incoming", "accept" or "decline") or ("outgoing" or "accepted", "end") =>
                new(action, Selected, MessageId: call.CallId),
            _ => null
        };
    }

    internal ChatCommand? Edit(string text, bool active, long now)
    {
        if (Selected == Guid.Empty || Pending || text.Length > 4096 || Text == text) return null;
        if (text.Length == 0) _drafts.Remove(Selected);
        else _drafts[Selected] = new(text);
        _editedAt = now;
        if (!active || string.IsNullOrWhiteSpace(text)) return StopTyping();
        if (_typingAt.HasValue && now - _typingAt < 1800) return null;
        _typingAt = now;
        return new("typing", Selected, Enabled: true);
    }

    internal ChatCommand? Tick(long now)
    {
        if (Current.Sent is long sent && now - sent >= 30000)
            _drafts[Selected] = Current with { Sent = null };
        return now - _editedAt >= 3000 ? StopTyping() : null;
    }

    internal ChatCommand? StopTyping()
    {
        if (_typingAt is null) return null;
        _typingAt = null;
        return new("typing", Selected, Enabled: false);
    }

    internal bool CanSend(bool connected) => connected && Selected != Guid.Empty && !Pending &&
        Text.Length <= 4096 && !string.IsNullOrWhiteSpace(Text);

    internal ChatCommand? Send(bool connected, long now)
    {
        if (!CanSend(connected)) return null;
        var id = Current.Id == Guid.Empty ? Guid.NewGuid() : Current.Id;
        _drafts[Selected] = Current with { Id = id, Sent = now };
        return new("send", Selected, Text.Trim(), id);
    }

    internal ChatCommand? Read(ChatState state, bool active, bool atBottom, long now)
    {
        if (!active || AwaitingInteraction || !atBottom || !state.Connected || state.Loading || state.AccountId != owner ||
            Selected == Guid.Empty || Selected != state.SelectedPeerId) return null;
        var peer = state.Peers.FirstOrDefault(p => p.PeerId == Selected);
        var latest = state.Messages.LastOrDefault(m => m.SenderId == Selected && m.RecipientId == owner);
        if (peer is null || latest is null || BehindLatest(peer, state.Messages) || latest.Sequence <= peer.ReadThrough ||
            (_readSequence == latest.Sequence && now - _readAt < 5000)) return null;
        _readAt = now;
        _readSequence = latest.Sequence;
        return new("read", Selected, Sequence: latest.Sequence);
    }
}
