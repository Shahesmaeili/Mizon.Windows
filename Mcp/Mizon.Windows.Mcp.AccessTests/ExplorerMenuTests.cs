using Mizon.Windows.Integrations.Explorer;
using Mizon.Windows.Shell.Navigation;
using Mizon.Windows.Mcp.Contracts;

internal static partial class Program
{
    private static async Task ExplorerMenuConsentAndLifecycle()
    {
        var music = new ExplorerMenuEntry("music", "موسیقی", "mizon://music", "music");
        var playlists = new ExplorerMenuEntry("playlists", "پلی‌لیست‌ها", "mizon://playlists", "playlists");
        var clock = DateTimeOffset.UtcNow;
        var snapshot = ExplorerMenuSnapshot.Create("fixture-a", "fa-IR", clock,
        [
            playlists, music, music with { Title = "duplicate" },
            music with { Key = "external", Route = "https://example.test" },
            music with { Key = "bad-logo", Logo = @"\example.testemote.ico" },
            music with { Key = "side-effect", Route = "mizon://music/00000000-0000-0000-0000-000000000001?action=play" }
        ]);
        Assert(snapshot.Items.SequenceEqual([playlists, music]), "Explorer menu ignores unsupported routes/logos and preserves distinct keys in server order");
        var wire = snapshot.Serialize();
        Assert(wire is not null && !wire.Contains("fixture-a", StringComparison.Ordinal)
            && ExplorerMenuSnapshot.Read(wire, "fixture-a", "fa-IR", clock)?.Items.SequenceEqual(snapshot.Items) == true
            && ExplorerMenuSnapshot.Read(wire, "fixture-b", "fa-IR", clock) is null
            && ExplorerMenuSnapshot.Read(wire, null, "fa-IR", clock) is null
            && ExplorerMenuSnapshot.Read(wire, "fixture-a", "en-US", clock) is null
            && ExplorerMenuSnapshot.Read(wire, "fixture-a", "fa-IR", clock.AddHours(24)) is null,
            "The local Explorer snapshot is bound to the session, language and lifetime without storing the token");

        var path = Path.Combine(StorageRoot, "explorer-menu", "grants.dat");
        var proof = Proof();
        await using (var host = await Host.StartAsync(path))
        await using (var peer = await host.ConnectAsync(proof))
        {
            string id = peer.Hello.Connection!.Id;
            var reads = 0;
            var opens = 0;
            host.ReadExplorerMenu = () => { reads++; return snapshot; };
            host.OpenExplorerMenu = (destination, _) =>
            {
                opens++;
                Assert(destination.ToUri() == "mizon://playlists", "MCP navigates through the parsed Explorer destination");
                return Task.FromResult(new AppNavigationOutcome(true, "opened", ""));
            };
            var read = new McpRequest { Operation = "get_explorer_menu" };
            var open = new McpRequest { Operation = "open_explorer_menu_item", ExplorerMenuItemKey = "playlists" };
            Assert((await peer.Call(read)).Code == "approval_required" && reads == 0, "Explorer menu blocks pending callers before reading");
            await host.Approve(id, true, true, false, navigationRead: true, navigationControl: true);
            Assert(!(await peer.Call(read)).Success && !(await peer.Call(open)).Success && reads == 0 && opens == 0,
                "Authentication and navigation grants do not authorize the Explorer menu");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, explorerMenu: true);
            var menu = await peer.Call(read);
            Assert(menu.ExplorerMenu is { Language: "fa-IR", Items: [{ Key: "playlists" }, { Key: "music" }] },
                "The approved MCP client receives the same ordered menu snapshot");
            Assert((await peer.Call(open with { ExplorerMenuItemKey = "missing" })).Code == "item_unavailable" && opens == 0,
                "Only listed keys can open their destination");
            Assert((await peer.Call(open)).Success && opens == 1, "The listed Explorer menu item opens through the app router");

            var started = Signal();
            host.OpenExplorerMenu = async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new(true, "opened", "");
            };
            var pending = peer.Call(open);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            var revoked = await pending;
            Assert(!revoked.Success && revoked.ExplorerMenu is null && !(await peer.Call(read)).Success,
                "Revocation cancels Explorer navigation and prevents private readback");
            await host.Approve(id, false, false, false, explorerMenu: true);
        }
        await using var restarted = await Host.StartAsync(path);
        await using var restored = await restarted.ConnectAsync(proof);
        Assert(restored.Hello.Connection is { IsRemembered: true, AllowExplorerMenu: true, AllowRead: false, AllowNavigationControl: false }
            && (await restored.Call("get_explorer_menu")).Code == "menu_unavailable",
            "Remembered Explorer permission restores independently of live menu data");
    }
}
