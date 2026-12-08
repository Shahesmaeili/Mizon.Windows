using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Shell.Navigation;
using Mizon.Windows.Mcp.Contracts;

internal static partial class Program
{
    private static McpRequest Navigate(string destination, Guid? id = null, Guid? comment = null,
        string? query = null, string? section = null) => new()
    {
        Operation = "open_destination", Navigation = new()
        { Destination = destination, PublicId = id, CommentPublicId = comment, SearchQuery = query, SettingsSection = section }
    };

    private static async Task NavigationScopesAndRoutes()
    {
        await using var host = await Host.StartAsync(Path.Combine(StorageRoot, "navigation-scopes", "grants.dat"));
        await using var peer = await host.ConnectAsync(Proof());
        var id = peer.Hello.Connection!.Id;
        Assert((await peer.Call("get_navigation")).Code == "approval_required", "Pending identity cannot read a current destination");
        Assert(!(await peer.Call(Navigate("music"))).Success && host.NavigationBackend.Opens == 0,
            "Pending navigation never reaches the app adapter");
        await host.Approve(id, true, true, true, appearanceRead: true, appearanceControl: true);
        var old = await peer.Call("get_navigation");
        Assert(!old.Success && old.Navigation is null && old.Connection is { AllowNavigationRead: false, AllowNavigationControl: false },
            "Existing authentication and appearance grants never authorize navigation");
        Assert(!(await peer.Call(Navigate("music"))).Success && host.NavigationBackend.Opens == 0,
            "Existing control permissions cannot open a content page");

        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, navigationRead: true);
        var read = await peer.Call("get_navigation");
        Assert(read is { Success: true, State: null, Appearance: null, Navigation: { Destination: "home", Uri: "mizon://home", HasSession: true } },
            "Navigation reader receives only typed location state through app pipe and dispatcher");
        Assert(!(await peer.Call(Navigate("music"))).Success && !(await peer.Call("get_state")).Success
            && !(await peer.Call("get_appearance")).Success, "Navigation read cannot navigate or access other domains");

        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, navigationControl: true);
        var write = await peer.Call(Navigate("music"));
        Assert(write is { Success: true, State: null, Appearance: null, Navigation: null, NavigationResult: null }
            && host.NavigationBackend.Last is { Destination: "music" }, "Control-only navigation opens declared page without disclosing state");
        Assert(!(await peer.Call("get_navigation")).Success && !(await peer.Call("set_appearance")).Success
            && !(await peer.Call("submit")).Success, "Navigation control cannot read location, edit appearance or submit credentials");

        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, navigationRead: true, navigationControl: true);
        var musicId = Guid.NewGuid(); var commentId = Guid.NewGuid();
        var comment = await peer.Call(Navigate("music-comment", musicId, commentId));
        Assert(comment.Success && comment.Navigation?.Uri == $"mizon://music/{musicId:D}/comments/{commentId:D}"
            && host.NavigationBackend.Last is { MusicAction: MusicActivationAction.Details, MusicCommentPublicId: var actualComment }
            && actualComment == commentId, "Comment navigation uses production route builder and never starts playback");
        Assert(comment.NavigationResult is { Version: 1, Success: true, Code: "opened", Data:
            { Destination: "music-comment", CompletionStage: "opened" } } receipt
            && receipt.RequestId != Guid.Empty && receipt.Data.PublicId == musicId && receipt.Data.CommentPublicId == commentId
            && receipt.Data.Uri == comment.Navigation?.Uri,
            "Navigation receipt preserves real outcome stage and typed public IDs through the production pipe");
        var video = await peer.Call(Navigate("music-video", musicId));
        Assert(video.Success && video.Navigation?.Uri == $"mizon://music/{musicId:D}?action=video" &&
            host.NavigationBackend.Last is { MusicAction: MusicActivationAction.Video, MusicPublicId: var videoTrackId } &&
            videoTrackId == musicId && video.NavigationResult?.Data?.Destination == "music-video",
            "Approved navigation opens the linked video page through the typed route");
        var query = "آهنگ & + #";
        var search = await peer.Call(Navigate("search", query: query));
        Assert(search.Success && AppActivationRequest.TryParse(search.Navigation?.Uri, out var parsed) && parsed.SearchQuery == query,
            "Unicode search uses the same encoded canonical deep link as protocol activation");
        var playlists = await peer.Call(Navigate("playlists"));
        Assert(playlists is { Success: true, Navigation.Uri: "mizon://playlists" }
            && host.NavigationBackend.Last is { Destination: "playlists", RequiresAuthentication: true },
            "The XAML taskbar playlists action shares the consent-gated signed-in destination");
        var downloads = await peer.Call(Navigate("settings", section: "storage"));
        Assert(downloads is { Success: true, Navigation.Uri: "mizon://settings/storage" }
            && host.NavigationBackend.Last is { Destination: "settings", SettingsSection: "storage", RequiresAuthentication: true },
            "The XAML taskbar download action opens the existing storage settings section");
        var settings = await peer.Call(Navigate("settings", section: "ai-connections"));
        Assert(settings.Success && settings.Navigation?.Uri == "mizon://settings/ai-connections",
            "Settings navigation selects a declared section without changing permissions");
        Assert(settings.NavigationResult?.Data?.SettingsSection == "ai-connections"
            && settings.NavigationResult.RequestId != comment.NavigationResult!.RequestId,
            "Receipts carry the selected section and a fresh correlation ID per invocation");
        Assert((await peer.Call("get_navigation")).NavigationResult is null,
            "Read-state does not replay a previous navigation invocation's receipt");

        var opens = host.NavigationBackend.Opens;
        foreach (var invalid in new[]
        {
            Navigate("music-play", musicId), Navigate("music-download", musicId),
            Navigate("MUSIC-PLAY", musicId), Navigate("MUSIC-DOWNLOAD", musicId),
            Navigate("https://example.com"), Navigate("music-details"), Navigate("client", Guid.Empty),
            Navigate("music", musicId), Navigate("settings", section: "execute-shell"),
            Navigate("search", query: "bad\nquery"), Navigate("search", query: new string('x', 121))
        })
            Assert((await peer.Call(invalid)).Code == "invalid_destination" && host.NavigationBackend.Opens == opens,
                "Production adapter rejects unsupported navigation before any UI operation");

        await host.Ui(() => host.NavigationBackend.State = new("login", "mizon://login", null, false, false));
        var signedOutVideo = await peer.Call(Navigate("music-video", musicId));
        Assert(signedOutVideo.Code == "requires_sign_in" && host.NavigationBackend.Opens == opens,
            "Signed-out navigation cannot open a music-video page");
        var signIn = await peer.Call(Navigate("story", Guid.NewGuid()));
        Assert(signIn.Code == "requires_sign_in" && host.NavigationBackend.Opens == opens
            && host.NavigationBackend.State.PendingUri is null, "Signed-out content request never queues future navigation under a later consent generation");
        Assert((await peer.Call(Navigate("register"))).Success && host.NavigationBackend.State.Uri == "mizon://register",
            "Allowed account navigation works while signed out without submitting the form");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        opens = host.NavigationBackend.Opens;
        try { await host.Navigation.ExecuteAsync(Navigate("login"), cancelled.Token); throw new InvalidOperationException("Canceled navigation executed."); }
        catch (OperationCanceledException) { }
        Assert(host.NavigationBackend.Opens == opens, "Canceled adapter call does not navigate");
        await host.Ui(() => host.NavigationBackend.Handler = (_, _) => throw new IOException("synthetic-private-failure"));
        var failed = await peer.Call(Navigate("login"));
        Assert(failed.Code == "operation_failed" && failed.Navigation is null && !failed.Message.Contains("synthetic-private", StringComparison.Ordinal),
            "Navigation failures are sanitized and not retried");
        await host.Ui(() => host.NavigationBackend.Handler = (_, _) => throw new TimeoutException());
        Assert((await peer.Call(Navigate("login"))).Code == "page_not_ready", "Page readiness timeout has an explicit outcome");
    }

    private static async Task ExternalLinkPendingState()
    {
        await using var host = await Host.StartAsync(Path.Combine(StorageRoot, "navigation-pending", "grants.dat"));
        await using var peer = await host.ConnectAsync(Proof());
        var backend = host.NavigationBackend;
        using var dispatcher = new AppDeepLinkResultDispatcher(backend);
        backend.ExternalPendingUri = () => dispatcher.PendingUri;
        var release = new TaskCompletionSource<AppNavigationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.Handler = (_, _) => release.Task;
        var request = new AppActivationRequest(Destination: "playlists");
        using var response = new AppDeepLinkResponseSession(Guid.NewGuid());
        var dispatch = dispatcher.DispatchAsync(request, response);
        try
        {
            Assert((await peer.Call("get_navigation")).Navigation is null,
                "Unapproved clients cannot read a pending ordinary deep link");
            await host.Approve(peer.Hello.Connection!.Id, false, false, false, navigationRead: true);
            Assert((await peer.Call("get_navigation")).Navigation is { HasPendingDestination: true, PendingUri: "mizon://playlists" }
                && !response.Completion.IsCompleted, "Approved read reports the same pending link that owns the in-app loading ring");
            dispatcher.CancelActive();
            Assert((await response.Completion).Code == "superseded" && !dispatch.IsCompleted
                && (await peer.Call("get_navigation")).Navigation is { HasPendingDestination: false, PendingUri: null },
                "The link stops being pending for UI and MCP as soon as the receipt is cancelled");
        }
        finally
        {
            release.TrySetResult(new(false, "unavailable", "Synthetic navigation settled."));
            await dispatch;
        }
    }

    private static async Task NavigationLifecycle()
    {
        var path = Path.Combine(StorageRoot, "navigation-lifecycle", "grants.dat");
        var proof = Proof(); McpCredentialIdentity.TryGetId(proof, out var id);
        SyntheticNavigation released;
        await using (var host = await Host.StartAsync(path))
        {
            released = host.NavigationBackend;
            await using var first = await host.ConnectAsync(proof);
            await using var second = await host.ConnectAsync(proof);
            await host.Approve(id, false, false, false, navigationRead: true, navigationControl: true);
            var entered = Signal(); var canceled = Signal();
            host.NavigationBackend.Handler = async (_, token) =>
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException) { canceled.TrySetResult(); throw; }
                return new(true, "opened", "Synthetic");
            };
            var active = first.Call(Navigate("music"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert((await active).Code == "cancelled" && host.NavigationBackend.Opens == 0,
                "Revocation cancels pending navigation before mutation");
            Assert(!(await second.Call("get_navigation")).Success, "Revocation blocks all same-identity navigation workers");
            host.NavigationBackend.Handler = null;
            await host.Approve(id, false, false, false, navigationRead: true);
            Assert((await second.Call("get_navigation")).Success && !(await first.Call(Navigate("music"))).Success,
                "Reapproval restores only selected navigation scopes");
            await host.Ui(() => host.Service.IsEnabled = false);
            Assert((await second.Call("get_navigation")).Code == "disabled", "Global disable suspends navigation");
            await host.Ui(() => host.Service.IsEnabled = true);
            Assert((await second.Call("get_navigation")).Success, "Re-enable preserves exact navigation approval");
        }
        Assert(released.Disposed, "Production permission service releases navigation adapter on shutdown");
        await using (var restarted = await Host.StartAsync(path))
        {
            await using var peer = await restarted.ConnectAsync(proof);
            Assert(peer.Hello.Connection is { Status: "approved", AllowNavigationRead: true, AllowNavigationControl: false,
                AllowRead: false, AllowControl: false, AllowAppearanceRead: false, AllowAppearanceControl: false },
                "App restart restores only the saved navigation read scope without another approval");
            Assert((await peer.Call("get_navigation")).Success && !(await peer.Call(Navigate("music"))).Success,
                "Restored navigation reader remains read-only");
            await peer.DisposeAsync();
            await restarted.WaitUntil(() => !restarted.Item(id).IsConnected);
            await restarted.Ui(() => restarted.Service.RevokeAsync(restarted.Item(id)));
        }
        await using var revoked = await Host.StartAsync(path);
        await using var reconnect = await revoked.ConnectAsync(proof);
        Assert((await reconnect.Call("get_navigation")).Code == "approval_required", "Offline navigation revocation survives restart");
        var backend = new SyntheticNavigation();
        var adapter = new McpNavigationService(backend);
        adapter.Dispose(); adapter.Dispose();
        Assert((await adapter.ExecuteAsync(Navigate("login"), default)).Code == "unavailable" && backend.Opens == 0 && backend.Disposed,
            "Disposed navigation adapter remains inert and releases its backend");
    }

    private sealed class SyntheticNavigation : IAppDeepLinkNavigation, IDisposable
    {
        public AppNavigationSnapshot State { get; set; } = new("home", "mizon://home", null, false, true);
        public Func<AppActivationRequest, CancellationToken, Task<AppNavigationOutcome>>? Handler { get; set; }
        public int Opens { get; private set; }
        public AppActivationRequest? Last { get; private set; }
        public bool Disposed { get; private set; }
        public Func<string?>? ExternalPendingUri { get; set; }
        public AppNavigationSnapshot GetState() => ExternalPendingUri is null ? State : State with { PendingUri = ExternalPendingUri() };
        public Task<AppNavigationOutcome> OpenAsync(AppActivationRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Handler is not null) return Handler(request, token);
            Opens++; Last = request;
            State = new(request.RouteKey!, request.ToUri(), null, true, State.HasSession);
            return Task.FromResult(new AppNavigationOutcome(true, "opened", "Synthetic destination opened.", new()
            {
                Destination = request.RouteKey!, Uri = request.ToUri()!, CompletionStage = "opened",
                PublicId = request.MusicPublicId ?? request.PlaylistPublicId ?? request.ClientPublicId ?? request.StoryPublicId,
                CommentPublicId = request.MusicCommentPublicId, SettingsSection = request.SettingsSection
            }));
        }
        public void Dispose() => Disposed = true;
    }
}
