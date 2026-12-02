using Mizon.Windows.Mcp.Contracts;
using Mizon.Windows.Common;
using Mizon.Windows.Services;

internal static partial class Program
{
    private static McpRequest HomeAction(string action, string section = "featured", bool? enabled = null, double? value = null) => new()
    {
        Operation = action is "like" or "follow" ? "music_home_submit" : "music_home_action",
        MusicHome = new() { Section = section, Action = action, Enabled = enabled, Value = value }
    };

    private static async Task MusicHomeScopesAndBehavior()
    {
        var compactStage = MusicVideoStageLayout.ForWidth(280, 3);
        var wideStage = MusicVideoStageLayout.ForWidth(1120, 3);
        Assert(!compactStage.HasSideRail && compactStage.RailWidth == 0 && !compactStage.ShowTime &&
            compactStage.StageHeight >= 225 && compactStage.TileHeight >= 62, "The compact player keeps the thumbnails below and reserves room for seeking");
        Assert(wideStage.HasSideRail && wideStage.RailWidth is >= 200 and <= 272 && wideStage.ShowTime &&
            Math.Abs(wideStage.TileHeight * 3 + 16 - wideStage.StageHeight) < 0.001,
            "The wide thumbnail rail matches the player's height without extending the layout");
        await using var host = await Host.StartAsync(Path.Combine(StorageRoot, "music-home-scopes", "grants.dat"));
        await using var peer = await host.ConnectAsync(Proof());
        var id = peer.Hello.Connection!.Id;
        Assert((await peer.Call("get_music_home")).Code == "approval_required" && host.MusicPage.Reads == 0,
            "Pending music home access does not read the active page");
        await host.Approve(id, true, true, true, true, true, true, true, true, true);
        Assert(!(await peer.Call("get_music_home")).Success && !(await peer.Call(HomeAction("pause"))).Success
            && host.MusicPage.Actions == 0, "All older grants still authorize no music home data or control");
        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, musicRead: true);
        var state = await peer.Call("get_music_home");
        var seededArtist = state.MusicHome?.Sections.Single(x => x.Id == "spotlight").Items.Single();
        Assert(seededArtist is { Artist: { HasModel: true, Tracks.Length: 1 }, TargetKind: "person" }
            && Guid.TryParse(seededArtist.Id, out _), "Music home read exposes actual typed artist/track shape without media paths");
        Assert(state is { Success: true, State: null, MusicHome: { HasSession: true, IsAvailable: true } }
            && state.MusicHome.Sections[0] is { Source: "api", Items.Length: 1 }, "Actual pipe reads typed home card/source state through production adapter");
        Assert(!(await peer.Call(HomeAction("pause"))).Success, "Music read cannot control playback");
        var selectVideo = HomeAction("select", "music_videos") with
        {
            MusicHome = new() { Section = "music_videos", Action = "select", Index = 1 }
        };
        var playVideo = HomeAction("play", "music_videos");
        var resumeVideo = HomeAction("resume", "music_videos");
        var scene = HomeAction("play_scene", "music_videos") with
        {
            MusicHome = new() { Section = "music_videos", Action = "play_scene", Index = 2 }
        };
        var speed = HomeAction("speed", "music_videos", value: 1.25);
        var repeat = HomeAction("repeat", "music_videos", enabled: true);
        Assert(state.MusicHome?.Sections.Single(x => x.Id == "music_videos") is
            { Source: "demo", Items: [{ Id: "video:neon-run", IsSelected: true }, { Id: "video:afterglow" }, { Id: "video:blue-hour" }] },
            "Music home read returns only the bounded local music-video cards");
        Assert(!(await peer.Call(selectVideo)).Success && !(await peer.Call(playVideo)).Success && host.MusicPage.VideoIndex == 0,
            "Music home readers cannot select or play a music video");
        Assert(!(await peer.Call(resumeVideo)).Success && !host.MusicPage.PreviewPlaying,
            "Read-only access cannot start inline playback");
        Assert(!(await peer.Call(scene)).Success && !(await peer.Call(speed)).Success && !(await peer.Call(repeat)).Success &&
            !host.MusicPage.PreviewPlaying && !host.MusicPage.Repeating && host.MusicPage.Speed == 1,
            "Read-only consent cannot start a scene or change video transport options");
        Assert(!(await peer.Call(HomeAction("suggest", "suggestion"))).Success && !host.MusicPage.SuggestionOpen,
            "Read-only consent cannot open the song suggestion widget");
        Assert(!(await peer.Call(HomeAction("next", "suggestion"))).Success && host.MusicPage.SuggestionIndex == 0,
            "Read-only consent cannot advance the song suggestion");
        Assert(!(await peer.Call(HomeAction("play", "suggestion"))).Success && !host.MusicPage.SuggestionPlaying,
            "Read-only consent cannot play a suggested song");
        var seekSuggestion = HomeAction("seek", "suggestion", value: 31.5);
        Assert(!(await peer.Call(seekSuggestion)).Success && host.MusicPage.SuggestionPosition == 0,
            "Read-only consent cannot move the suggestion waveform");
        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, musicControl: true);
        Assert(await peer.Call(selectVideo) is { Success: true, MusicHome: null } && host.MusicPage.VideoIndex == 1,
            "Music home control selects a video without exposing the snapshot");
        var unknownVideo = playVideo with { MusicHome = playVideo.MusicHome! with { Id = "https://example.test/unlisted.mp4" } };
        Assert(!(await peer.Call(unknownVideo)).Success && host.MusicPage.PlayedVideo is null,
            "The video action cannot play an arbitrary URL");
        Assert(await peer.Call(playVideo) is { Success: true, MusicHome: null } && host.MusicPage.PlayedVideo == "video:afterglow",
            "An explicit playback action uses the selected local video");
        Assert(await peer.Call(scene) is { Success: true, MusicHome: null } && host.MusicPage.PreviewPlaying && host.MusicPage.PreviewPosition == 7,
            "Control can start a stopped inline clip at its third scene without returning private state");
        Assert(await peer.Call(speed) is { Success: true, MusicHome: null } && await peer.Call(repeat) is { Success: true, MusicHome: null },
            "Explicit speed and repeat operations redact their snapshots under control-only access");
        Assert(await peer.Call(resumeVideo) is { Success: true, MusicHome: null } && host.MusicPage.PreviewPlaying,
            "Control opens the inline preview without revealing its snapshot");
        Assert((await peer.Call(HomeAction("mute", "music_videos", enabled: true))).Success &&
            host.MusicPage.PreviewMuted, "Explicit mute addresses the current inline video");
        var suggested = await peer.Call(HomeAction("suggest", "suggestion"));
        Assert(suggested is { Success: true, MusicHome: null } && host.MusicPage.SuggestionOpen,
            "Control opens a suggestion without disclosing the state under control-only consent");
        var advanced = await peer.Call(HomeAction("next", "suggestion"));
        Assert(advanced is { Success: true, MusicHome: null } && host.MusicPage.SuggestionIndex == 1,
            "Control-only consent advances the current card without returning its song");
        Assert(await peer.Call(seekSuggestion) is { Success: true, MusicHome: null } &&
            host.MusicPage.SuggestionPosition == 31.5 && !host.MusicPage.SuggestionPlaying,
            "Control-only waveform seek cues the current suggestion without starting playback or returning its state");
        var playedSuggestion = await peer.Call(HomeAction("play", "suggestion"));
        Assert(playedSuggestion is { Success: true, MusicHome: null } && host.MusicPage.SuggestionPlaying,
            "Control-only playback starts the current result while still withholding the snapshot");
        var pause = await peer.Call(HomeAction("pause"));
        Assert(pause is { Success: true, MusicHome: null } && !host.MusicPage.Playing,
            "Control uses the live page and returns no snapshot without read consent");
        Assert(!(await peer.Call(HomeAction("like", enabled: true))).Success && !host.MusicPage.Liked,
            "Playback control never implies permission to submit a like");
        var follow = HomeAction("follow", "spotlight", enabled: true);
        Assert(!(await peer.Call(follow)).Success && !host.MusicPage.ArtistFollowed,
            "Music home control does not authorize an artist follow");
        await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
        await host.Approve(id, false, false, false, musicRead: true, musicControl: true, musicSubmit: true);
        var studioState = await peer.Call(new McpRequest { Operation = "get_music_home" });
        Assert(studioState.MusicHome?.Sections.Single(s => s.Id == "music_videos").Items[1] is
            { PlaybackSpeed: 1.25, IsRepeating: true, SceneStartSeconds: [0, 3, 7, 10] },
            "Generated pipe state reports the selected clip's cue points, speed and loop setting");
        var videoSeek = HomeAction("seek", "music_videos", value: 9);
        var previewSeek = await peer.Call(videoSeek);
        Assert(previewSeek.Success && previewSeek.MusicHome?.Sections.Single(section => section.Id == "music_videos")
            .Items.Single(item => item.IsSelected == true) is { IsPlaying: true, IsMuted: true, PositionSeconds: 9 },
            "The current video snapshot reports position and mute through the authorized pipe");
        Assert(!(await peer.Call(HomeAction("seek", "music_videos", value: 35))).Success && host.MusicPage.PreviewPosition == 9,
            "Seek respects the active bundled clip's length");
        Assert((await peer.Call(HomeAction("pause", "music_videos"))).Success && !host.MusicPage.PreviewPlaying &&
            host.MusicPage.PreviewPosition == 9, "Pause preserves the current inline frame");
        var suggestionState = await peer.Call("get_music_home");
        Assert(suggestionState.MusicHome?.Sections.Single(x => x.Id == "suggestion") is { Source: "api", Items: [
                { IsDemo: false, IsPlaying: true, WaveformAvailable: true, PositionSeconds: 31.5 }] }
            && suggestionState.MusicHome.ActiveDialog == "suggestion", "Read consent returns the bounded playing song and waveform availability");
        Assert(Guid.TryParse(suggestionState.MusicHome?.Sections.Single(x => x.Id == "suggestion").Items.Single().Id, out _),
            "Read consent sees the public ID selected by the shared next action");
        Assert((await peer.Call(HomeAction("pause", "suggestion"))).Success && !host.MusicPage.SuggestionPlaying,
            "Suggestion pause addresses only its current song");
        Assert(await peer.Call(HomeAction("seek", "suggestion", value: 90)) is { Success: true, MusicHome: { } stateAfterSeek }
            && stateAfterSeek.Sections.Single(x => x.Id == "suggestion").Items.Single().PositionSeconds == 90
            && !host.MusicPage.SuggestionPlaying, "Seeking a paused suggestion updates its position and preserves pause");
        Assert(!(await peer.Call(HomeAction("seek", "suggestion", value: 181))).Success && host.MusicPage.SuggestionPosition == 90,
            "A position beyond the selected song's duration does not seek");
        Assert(!(await peer.Call(HomeAction("dismiss", "all"))).Success && host.MusicPage.SuggestionOpen,
            "Generic dismissal leaves the suggestion open for its explicit close action");
        Assert((await peer.Call(HomeAction("open", "suggestion"))).Success && !host.MusicPage.SuggestionOpen,
            "Opening the suggested details closes the card");
        await peer.Call(HomeAction("suggest", "suggestion"));
        var dismissed = await peer.Call(HomeAction("dismiss", "suggestion"));
        Assert(dismissed.Success && dismissed.MusicHome?.ActiveDialog is null && !host.MusicPage.SuggestionOpen,
            "Suggestion dismissal releases the shared active result");
        Assert(!(await peer.Call(HomeAction("next", "suggestion"))).Success &&
            !host.MusicPage.SuggestionOpen && host.MusicPage.SuggestionIndex == 1,
            "Next is unavailable after dismissing the card and cannot quietly reopen it");
        Assert(!(await peer.Call(seekSuggestion)).Success && host.MusicPage.SuggestionPosition == 0,
            "Closing the card clears its seek position and disallows later seeks");
        var followed = await peer.Call(follow);
        Assert(followed.Success && host.MusicPage.ArtistFollowed
            && followed.MusicHome?.Sections.Single(x => x.Id == "spotlight").Items.Single().Artist?.IsFollowing == true,
            "Explicit submit updates the shared artist state and exposes it to a reader");
        Assert(!(await peer.Call(follow with { Operation = "music_home_action" })).Success,
            "Artist follow is rejected under the control operation");
        var like = await peer.Call(HomeAction("like", enabled: true));
        Assert(like.Success && like.MusicHome?.Hero?.IsLiked == true && host.MusicPage.Liked,
            "Explicit submit grant writes the synthetic desired state through production adapter");
        var language = await peer.Call(new McpRequest
        {
            Operation = "music_home_action", MusicHome = new() { Section = "all", Action = "set_language", Language = "en-US" }
        });
        Assert(language.MusicHome?.Language == "en-US" && host.MusicPage.Liked,
            "Language control updates the same page while preserving its existing state");
        var before = host.MusicPage.Actions;
        var invalid = await peer.Call(HomeAction("seek") with { MusicHome = new() { Section = "featured", Action = "seek", Value = -1 } });
        Assert(!invalid.Success && host.MusicPage.Actions == before, "Invalid positions never reach the page");
        Assert(!(await peer.Call(HomeAction("like", enabled: false) with { Operation = "music_home_action" })).Success
            && host.MusicPage.Liked, "Forging a write under the control operation cannot bypass submit validation");
        host.MusicPage.RefreshHandler = _ => throw new IOException("private-path-and-secret");
        var failure = await peer.Call(new McpRequest { Operation = "refresh_music_home", MusicHome = new() { Section = "library" } });
        Assert(failure.Code == "operation_failed" && !failure.Message.Contains("private-path"), "Backend refresh failure is sanitized with no sensitive paths");
        host.MusicPage.RefreshHandler = null;
        Assert((await peer.Call(new McpRequest { Operation = "refresh_music_home", MusicHome = new() { Section = "library" } })).Success,
            "Failed action releases the adapter gate for the next refresh");
        host.MusicSession = false;
        Assert((await peer.Call("get_music_home")).Code == "requires_sign_in", "Signed-out account cannot read retained home data");
        host.MusicSession = true; host.MusicPage.IsActive = false;
        Assert((await peer.Call("get_music_home")).Code == "page_mismatch", "Offscreen cached page is not an MCP data source");
    }

    private static async Task MusicHomeLifetimeAndRestoration()
    {
        var path = Path.Combine(StorageRoot, "music-home-lifetime", "grants.dat");
        var proof = Proof(); McpCredentialIdentity.TryGetId(proof, out var id);
        McpMusicHomeService released;
        await using (var host = await Host.StartAsync(path))
        {
            released = host.MusicHome;
            await using var peer = await host.ConnectAsync(proof);
            await host.Approve(id, false, false, false, musicRead: true, musicControl: true);
            var started = Signal(); var canceled = Signal();
            host.MusicPage.RefreshHandler = async token =>
            {
                started.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException) { canceled.TrySetResult(); throw; }
            };
            var loading = peer.Call(new McpRequest { Operation = "refresh_music_home", MusicHome = new() { Section = "all" } });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            Assert((await loading) is { Code: "cancelled", MusicHome: null }, "Revoking home consent cancels active refresh and suppresses stale response");
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert(!(await peer.Call("get_music_home")).Success, "Revoked connection cannot read cached music state");
            await host.Approve(id, false, false, false, musicRead: true);
        }
        Assert((await released.ExecuteAsync(new() { Operation = "get_music_home" }, default)).Code == "unavailable",
            "App host shutdown disposes the home adapter");
        await using (var restarted = await Host.StartAsync(path))
        {
            await using var peer = await restarted.ConnectAsync(proof);
            Assert(peer.Hello.Connection is { IsRemembered: true, AllowMusicHomeRead: true, AllowMusicHomeControl: false, AllowMusicHomeSubmit: false },
                "Restart restores exact independent music home scopes");
            Assert((await peer.Call("get_music_home")).Success && !(await peer.Call(HomeAction("pause"))).Success,
                "Remembered read-only music consent stays read-only after restart");
        }
        var page = new SyntheticMusicHomePage();
        using var adapter = new McpMusicHomeService(() => page, () => true);
        using var preCancelled = new CancellationTokenSource(); preCancelled.Cancel();
        try { await adapter.ExecuteAsync(HomeAction("pause"), preCancelled.Token); Assert(false, "Pre-cancel must throw"); }
        catch (OperationCanceledException) { Assert(page.Actions == 0, "Pre-cancelled action cannot touch playback"); }
        var signal = Signal();
        page.RefreshHandler = async token => { signal.TrySetResult(); await Task.Delay(Timeout.Infinite, token); };
        var request = adapter.ExecuteAsync(new() { Operation = "refresh_music_home", MusicHome = new() { Section = "all" } }, default);
        await signal.Task; page.Close();
        Assert((await request).Code == "page_changed", "Leaving the page cancels requests using the real page lifetime contract");
        adapter.Dispose(); adapter.Dispose();

        var playbackPage = new SyntheticMusicHomePage();
        using var playbackAdapter = new McpMusicHomeService(() => playbackPage, () => true);
        playbackPage.ActionHandler = (_, token) =>
        {
            playbackPage.IsPlaybackHandoff = true;
            playbackPage.Close();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new McpResponse { Success = true, Code = "playing" });
        };
        Assert((await playbackAdapter.ExecuteAsync(HomeAction("play", "music_videos"), default)) is { Success: true, MusicHome: null },
            "The explicit music-video playback hand-off survives source-page unload and drops obsolete state");
        var scenePage = new SyntheticMusicHomePage();
        using var sceneAdapter = new McpMusicHomeService(() => scenePage, () => true);
        var cueStarted = Signal();
        scenePage.ActionHandler = async (_, token) =>
        {
            cueStarted.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new McpResponse { Success = true };
        };
        var cue = sceneAdapter.ExecuteAsync(new McpRequest { Operation = "music_home_action",
            MusicHome = new() { Section = "music_videos", Action = "play_scene", Index = 1 } }, default);
        await cueStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        scenePage.Close();
        Assert((await cue) is { Code: "page_changed", MusicHome: null }, "Leaving during a scene cue cancels inline playback without an external player handoff");
        var departedPage = new SyntheticMusicHomePage();
        using var departedAdapter = new McpMusicHomeService(() => departedPage, () => true);
        departedPage.ActionHandler = (_, token) =>
        {
            departedPage.Close();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new McpResponse { Success = true });
        };
        Assert((await departedAdapter.ExecuteAsync(HomeAction("play"), default)).Code == "page_changed",
            "Leaving before an explicit playback hand-off cancels the pending play request");
        var failedPage = new SyntheticMusicHomePage();
        using var failedAdapter = new McpMusicHomeService(() => failedPage, () => true);
        failedPage.ActionHandler = (_, _) => Task.FromResult(new McpResponse { Code = "action_unavailable" });
        Assert(!(await failedAdapter.ExecuteAsync(HomeAction("play"), default)).Success,
            "Playback failure never becomes a successful action response");
    }

    private sealed class SyntheticMusicHomePage : IMcpMusicHomePage
    {
        private readonly CancellationTokenSource _lifetime = new();
        public bool IsActive { get; set; } = true;
        public CancellationToken Lifetime => _lifetime.Token;
        public bool IsPlaybackHandoff { get; set; }
        public Func<McpMusicHomeRequest, CancellationToken, Task<McpResponse>>? ActionHandler { get; set; }
        public bool Playing { get; set; } = true;
        public bool Liked { get; set; }
        public bool ArtistFollowed { get; private set; }
        public bool SuggestionOpen { get; private set; }
        public bool SuggestionPlaying { get; private set; }
        public double SuggestionPosition { get; private set; }
        private readonly Guid[] _suggestionIds = [Guid.NewGuid(), Guid.NewGuid()];
        public int SuggestionIndex { get; private set; }
        public int VideoIndex { get; private set; }
        public string? PlayedVideo { get; private set; }
        public bool PreviewPlaying { get; private set; }
        public bool PreviewMuted { get; private set; }
        public double Speed { get; private set; } = 1;
        public bool Repeating { get; private set; }
        public double PreviewPosition { get; private set; }
        public string Language { get; set; } = "fa-IR";
        public int Reads { get; private set; }
        public int Actions { get; private set; }
        public Func<CancellationToken, Task>? RefreshHandler { get; set; }
        public McpMusicHomeState GetState()
        {
            Reads++;
            var clips = MusicVideoDemoCatalog.Items;
            var videoItems = new McpMusicHomeItemState[clips.Length];
            for (var index = 0; index < clips.Length; index++)
            {
                var duration = clips[index].Seconds;
                videoItems[index] = new()
                {
                    Id = clips[index].McpId, Kind = "music_video", IsDemo = true, IsSelected = VideoIndex == index,
                    IsPlaying = VideoIndex == index && PreviewPlaying, IsMuted = VideoIndex == index ? PreviewMuted : null,
                    PlaybackSpeed = VideoIndex == index ? Speed : null, IsRepeating = VideoIndex == index ? Repeating : null,
                    SceneStartSeconds = VideoIndex == index ? Enumerable.Range(0, MusicVideoScenes.Count)
                        .Select(i => MusicVideoScenes.StartSeconds(duration, i)).ToArray() : null,
                    PositionSeconds = VideoIndex == index ? PreviewPosition : null
                };
            }
            return new()
            {
                IsAvailable = true, HasSession = true, Language = Language,
                Hero = new() { IsPlaying = Playing, IsLiked = Liked },
                ActiveDialog = SuggestionOpen ? "suggestion" : null,
                Sections =
                [
                    new() { Id = "featured", Source = "api", Items = [new() { Id = "synthetic-track", Kind = "music", Title = "Synthetic track" }] },
                    new() { Id = "music_videos", Source = "demo", Items = videoItems },
                    new() { Id = "suggestion", Source = "api", Items = SuggestionOpen
                        ? [new() { Id = _suggestionIds[SuggestionIndex].ToString("D"), Title = "Synthetic suggestion",
                            IsPlaying = SuggestionPlaying, WaveformAvailable = true, PositionSeconds = SuggestionPosition,
                            DurationSeconds = 180, Actions = ["seek"] }] : [] },
                    new()
                    {
                        Id = "spotlight",
                        Items = [new()
                        {
                            Id = "0195dd3c-9a3e-7c4a-8c6f-2e9c0f6b1a72", Kind = "artist", TargetKind = "person",
                            Artist = new()
                            {
                                CanFollow = true, IsFollowing = ArtistFollowed, HasModel = true,
                                Tracks = [new("0195dd3c-9a3e-7c4a-8c6f-2e9c0f6b1a73", "Synthetic track", null)]
                            }
                        }]
                    }
                ]
            };
        }
        public Task RefreshAsync(string section, CancellationToken token) => RefreshHandler?.Invoke(token) ?? Task.CompletedTask;
        public Task<McpResponse> ExecuteActionAsync(McpMusicHomeRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Actions++;
            if (ActionHandler is { } handler) return handler(request, token);
            if (request.Action == "pause" && request.Section == "featured") Playing = false;
            if (request.Action == "like") Liked = request.Enabled!.Value;
            if (request.Action == "follow") ArtistFollowed = request.Enabled!.Value;
            if (request.Action == "set_language") Language = request.Language!;
            if (request.Section == "music_videos")
            {
                var index = request.Action == "select" ? request.Index!.Value
                    : request.Id is { } id ? MusicVideoDemoCatalog.FindMcpIndex(id) : VideoIndex;
                if ((uint)index >= (uint)MusicVideoDemoCatalog.Items.Length)
                    return Task.FromResult(new McpResponse { Code = "item_not_found" });
                VideoIndex = index;
                if (request.Action == "play") PlayedVideo = MusicVideoDemoCatalog.Items[index].McpId;
                if (request.Action == "resume") PreviewPlaying = true;
                if (request.Action == "pause") PreviewPlaying = false;
                if (request.Action == "mute") PreviewMuted = request.Enabled!.Value;
                if (request.Action == "repeat") Repeating = request.Enabled!.Value;
                if (request.Action == "speed") Speed = request.Value!.Value;
                if (request.Action == "play_scene")
                {
                    PreviewPosition = MusicVideoScenes.StartSeconds(MusicVideoDemoCatalog.Items[index].Seconds, request.Index!.Value);
                    PreviewPlaying = true;
                }
                if (request.Action == "seek")
                {
                    if (request.Value is not { } target || target > MusicVideoDemoCatalog.Items[index].Seconds)
                        return Task.FromResult(new McpResponse { Code = "action_unavailable" });
                    PreviewPosition = target;
                }
            }
            if (request is { Section: "all", Action: "dismiss" } && SuggestionOpen)
                return Task.FromResult(new McpResponse { Code = "action_unavailable" });
            if (request.Section == "suggestion")
            {
                if (request.Action == "suggest") SuggestionOpen = true;
                if (request.Action is "open" or "dismiss")
                {
                    SuggestionOpen = false;
                    SuggestionPosition = 0;
                }
                if (request.Action is "play" or "resume") SuggestionPlaying = SuggestionOpen;
                if (request.Action == "pause") SuggestionPlaying = false;
                if (request.Action == "next")
                {
                    if (!SuggestionOpen) return Task.FromResult(new McpResponse { Code = "action_unavailable" });
                    SuggestionIndex = (SuggestionIndex + 1) % 2;
                    SuggestionPosition = 0;
                }
                if (request.Action == "seek")
                {
                    if (!SuggestionOpen || request.Value is not (>= 0 and <= 180))
                        return Task.FromResult(new McpResponse { Code = "action_unavailable" });
                    SuggestionPosition = request.Value.Value;
                }
            }
            return Task.FromResult(new McpResponse { Success = true, Code = "updated" });
        }
        public void Close() { IsActive = false; _lifetime.Cancel(); }
    }
}
