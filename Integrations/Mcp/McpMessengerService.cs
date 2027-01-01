using System;
using System.Linq;
using System.Threading;
using Mizon.Windows.Mcp.Contracts;
using Mizon.Windows.Messenger;

namespace Mizon.Windows.Integrations.Mcp;

internal interface IMcpMessengerService
{
    McpResponse Execute(McpRequest request, CancellationToken token);
}

/// <summary>
/// Runs on the existing MCP dispatcher. The signed-in host owns the only copy
/// of the chat session. Never follow a peer ID outside its current contact list.
/// </summary>
internal sealed class McpMessengerService(MessengerHost host) : IMcpMessengerService
{
    public McpResponse Execute(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Operation is not ("get_messenger_state" or "set_messenger_chat"))
            return new() { Code = "unsupported_operation", Message = "Unknown messenger operation." };

        bool openOrClose = request.Operation == "set_messenger_chat";
        var selection = request.Messenger;
        if (request != new McpRequest { Operation = request.Operation, Messenger = selection } ||
            (openOrClose ? selection?.Open is null || selection.PeerId == Guid.Empty : selection is not null))
            return new() { Code = "invalid_arguments", Message = "Use only the declared chat arguments." };

        try
        {
            if (host.State is not { } state || state.AccountId == Guid.Empty)
                return new() { Code = "requires_sign_in", Message = "Sign in to Mizon to use Messenger." };
            if (selection?.Open is bool open)
            {
                if (!state.Peers.Take(McpMessengerState.MaxPeers).Any(peer => peer.PeerId == selection.PeerId) ||
                    (!open && state.SelectedPeerId != selection.PeerId))
                    return Unavailable();

                token.ThrowIfCancellationRequested();
                if (!host.Select(selection.PeerId, open)) return Unavailable();
                token.ThrowIfCancellationRequested();
                if (host.State is not { } current || current.AccountId != state.AccountId)
                    return Unavailable();
                state = current;
            }

            var peers = state.Peers.Take(McpMessengerState.MaxPeers)
                .Select(peer => new McpMessengerPeer(peer.PeerId, peer.Pinned, peer.Online, peer.Unread))
                .ToArray();
            var call = state.Call is { State: "incoming" or "outgoing" or "accepted" } known ? known : null;
            Guid? selected = state.SelectedPeerId == Guid.Empty ? null : state.SelectedPeerId;
            var issue = state.Connected && state.Call is null && state.CallIssue is
                { State: "unavailable" or "failed" or "expired" or "busy" or "declined" or "missed" or "media" } notice
                && notice.PeerId == selected ? notice.State : null;
            token.ThrowIfCancellationRequested();
            return new()
            {
                Success = true, Code = "ok",
                Message = openOrClose ? "Chat selection applied." : "Messenger status available.",
                Messenger = new(state.Connected, state.Loading, peers, selected, selected.HasValue && state.Typing,
                    call?.State, call?.PeerId, call?.Video, issue, state.TotalUnread)
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return Unavailable(); }
    }

    private static McpResponse Unavailable() =>
        new() { Code = "unavailable", Message = "The requested chat is unavailable." };
}
