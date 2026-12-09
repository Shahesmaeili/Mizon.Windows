using Mizon.Windows.Mcp.Contracts;

internal static partial class Program
{
    private static async Task MusicRecognitionConsentAndLifecycle()
    {
        await using var host = await Host.StartAsync(Path.Combine(StorageRoot, "recognition", "grants.dat"));
        await using var client = await host.ConnectAsync(Proof());
        var id = client.Hello.Connection!.Id;
        var owner = new object();
        var session = MusicRecognitionMcpSession.Current;
        var found = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var cancellations = 0;
        var read = new McpRequest { Operation = "get_music_recognition" };
        var cancel = new McpRequest { Operation = "cancel_music_recognition" };

        try
        {
            await host.Ui(() =>
            {
                session.Begin(owner, () => { cancellations++; session.Update(owner, "cancelled", false, found); });
                session.Update(owner, "searching", true, found);
            });
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success && cancellations == 0,
                "Pending MCP client cannot read or stop microphone recognition");
            await host.Approve(id, read: true, control: true, submit: false);
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success,
                "Authentication approval grants no microphone recognition permissions");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, musicRecognition: true);
            var active = await client.Call(read);
            Assert(active.MusicRecognition is { Status: "searching", IsActive: true } state && state.MusicPublicIds.SequenceEqual(found),
                "Separate recognition consent exposes the current ranked public IDs over the app pipe");
            Assert(!(await client.Call(read with { ExplorerMenuItemKey = "unexpected" })).Success,
                "Unexpected arguments are rejected before reaching the recognition session");
            using var interrupted = new CancellationTokenSource();
            interrupted.Cancel();
            await host.Ui(() =>
            {
                try { session.Execute("cancel_music_recognition", interrupted.Token); }
                catch (OperationCanceledException) { }
            });
            Assert(cancellations == 0, "Cancelled MCP requests cannot stop an active scan");
            Assert((await client.Call(cancel)).MusicRecognition is { Status: "cancelled", IsActive: false } && cancellations == 1,
                "Authorized MCP cancel stops the same local scan and returns current state");
            Assert((await client.Call(cancel)).Code == "not_listening" && cancellations == 1,
                "Repeating cancel cannot create a new microphone session");
            await host.Ui(() => session.End(owner));
            Assert((await client.Call(read)).MusicRecognition is { Status: "idle", MusicPublicIds.Length: 0 },
                "Closing the recognition panel discards the previous scan and matched IDs");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success,
                "Revocation blocks further recognition state and actions");
        }
        finally { await host.Ui(() => session.End(owner)); }
    }
}
