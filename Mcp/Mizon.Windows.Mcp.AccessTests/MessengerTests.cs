using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Mcp.Contracts;
using Mizon.Windows.Messenger;

namespace Mizon.Windows.Messenger
{
    // Only the final UI selection is doubled. The pipe, live access policy,
    // adapter, source-generated contracts and grant persistence are production.
    internal sealed class MessengerHost
    {
        internal ChatState? State { get; set; }
        internal int Changes { get; private set; }
        internal bool Fail { get; set; }

        internal bool Select(Guid peerId, bool open)
        {
            if (Fail) throw new InvalidOperationException("private sentinel");
            if (State is null) return false;
            State = State with { SelectedPeerId = open ? peerId : Guid.Empty };
            Changes++;
            return true;
        }
    }
}

internal static partial class Program
{
    private static async Task MessengerScopesAndState()
    {
        var account = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var path = Path.Combine(StorageRoot, "messenger", "grants.dat");
        var proof = Proof();
        var state = new ChatState(account, true,
            [new(contact, "private sentinel", "private sentinel", true, 3, true, 10, 7, 10)],
            Guid.Empty, [new(10, Guid.NewGuid(), contact, account, "private sentinel", DateTimeOffset.UtcNow)],
            true, false, new(contact, Guid.NewGuid(), "incoming", true), "private sentinel", false)
            { UnreadOutsideInbox = 7 };
        var open = new McpRequest { Operation = "set_messenger_chat", Messenger = new(contact, true) };
        var close = open with { Messenger = new(contact, false) };
        const string read = "get_messenger_state";

        await using (var host = await Host.StartAsync(path))
        {
            host.Messenger.State = state;
            await using var peer = await host.ConnectAsync(proof);
            string id = peer.Hello.Connection!.Id;
            Assert((await peer.Call(read)) is { Code: "approval_required", Messenger: null } &&
                !(await peer.Call(open)).Success, "Chat metadata and actions require authorization");
            await host.Ui(() => host.Service.Deny(host.Item(id)));
            Assert(!(await peer.Call(open)).Success && !(await peer.Call(read)).Success, "Denied chat access");
            await host.Approve(id, true, true, true, navigationRead: true, navigationControl: true,
                taskbarRead: true, taskbarControl: true, presenceRead: true);
            Assert(!(await peer.Call(read)).Success && !(await peer.Call(open)).Success &&
                host.Messenger.Changes == 0, "Taskbar and earlier permissions never grant chat access");

            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, messengerRead: true);
            var snapshot = await peer.Call(read);
            Assert(snapshot is { Success: true, Messenger: { Connected: true, Typing: false, SelectedPeerId: null,
                Peers: [{ Pinned: true, Unread: 3, Online: true }], TotalUnread: 10, CallStatus: "incoming", VideoCall: true } }
                && snapshot.Messenger.Peers[0].PeerId == contact && snapshot.Messenger.CallPeerId == contact &&
                !snapshot.ToString().Contains("private sentinel"), "Read returns only chat metadata");
            Assert(!(await peer.Call(open)).Success && host.Messenger.Changes == 0, "Read cannot change chat");
            var issue = new ChatCall(contact, Guid.NewGuid(), "unavailable", false);
            var unavailable = state with { SelectedPeerId = contact, Call = null, CallIssue = issue };
            host.Messenger.State = unavailable;
            Assert((await peer.Call(read)).Messenger is { Connected: true, CallStatus: null, CallIssue: "unavailable",
                CallPeerId: null, VideoCall: null }, "A failed invitation is not a disconnected or active call");
            foreach (var invalid in new[] { unavailable with { Connected = false },
                unavailable with { SelectedPeerId = Guid.NewGuid() },
                unavailable with { CallIssue = issue with { State = "private sentinel" } } })
            {
                host.Messenger.State = invalid;
                Assert((await peer.Call(read)).Messenger is { CallIssue: null }, "No stale or unrecognized call issue is exposed");
            }
            host.Messenger.State = state;

            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, messengerControl: true);
            Assert(!(await peer.Call(read)).Success && (await peer.Call(open)) is { Success: true, Messenger: null }
                && host.Messenger.State?.SelectedPeerId == contact, "Control selects through the host without reading");
            Assert((await peer.Call(open with { Messenger = new(Guid.NewGuid(), true) })) is { Success: false } &&
                (await peer.Call(open with { Messenger = new(contact, null) })).Code == "invalid_arguments" &&
                (await peer.Call(open with { Language = "fa-IR" })).Code == "invalid_arguments" &&
                host.Messenger.Changes == 1, "Unlisted, incomplete and mixed commands fail closed");
            Assert((await peer.Call(close)) is { Success: true, Messenger: null } && !(await peer.Call(close)).Success &&
                host.Messenger.Changes == 2, "Close is tied to the current conversation");
            host.Messenger.Fail = true;
            var failure = await peer.Call(open);
            Assert(failure is { Success: false, Code: "unavailable", Messenger: null } &&
                !failure.Message.Contains("private sentinel"), "Host error is sanitized");
            host.Messenger.Fail = false;

            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try
            {
                new McpMessengerService(host.Messenger).Execute(open, cancel.Token);
                Assert(false, "Cancelled call must throw");
            }
            catch (OperationCanceledException) { Assert(host.Messenger.Changes == 2, "Cancellation prevents action"); }
        }

        await using var restarted = await Host.StartAsync(path);
        await using var client = await restarted.ConnectAsync(proof);
        var clientId = client.Hello.Connection!.Id;
        Assert(client.Hello.Connection is { AllowMessengerControl: true, AllowMessengerRead: false } &&
            (await client.Call(open)).Code == "requires_sign_in", "Restoration cannot access a signed-out host");
        restarted.Messenger.State = state;
        await restarted.Ui(() => restarted.Service.RevokeAsync(restarted.Item(clientId)));
        await restarted.Approve(clientId, false, false, false, messengerRead: true, messengerControl: true);
        Assert((await client.Call(open)).Messenger is { Typing: true } selected && selected.SelectedPeerId == contact,
            "Combined scopes show the production selection result");
        await restarted.Ui(() => restarted.Service.RevokeAsync(restarted.Item(clientId)));
        Assert(!(await client.Call(close)).Success && (await client.Call(read)).Messenger is null &&
            restarted.Messenger.Changes == 1, "Revocation stops both chat operations");
    }
}
