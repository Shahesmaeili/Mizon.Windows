using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Mcp.Contracts;
using Windows.Foundation;

internal static partial class Program
{
    private static async Task AlbumDetailsAreScopedToActivePage()
    {
        var album = new SyntheticAlbumDetails();
        bool active = true;
        var service = new McpMusicDetailsService(() => null, () => active ? album : null);
        var read = new McpRequest { Operation = "get_music_details" };
        var step = new McpRequest { Operation = "set_music_details", MusicDetails = new() { AlbumAction = "next" } };
        Assert((await service.ExecuteAsync(read, default)).MusicDetails?.Album is { Page: 0, CanNext: true },
            "Album read reports the active collection");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await service.ExecuteAsync(step, cancelled.Token); throw new InvalidOperationException("Cancelled album action ran."); }
        catch (OperationCanceledException) { }
        Assert(album.Page == 0 &&
            (await service.ExecuteAsync(step with { MusicDetails = new() { AlbumAction = "next", CoverOpen = true } }, default)).Code == "invalid_arguments",
            "Album actions reject cancellation and mixed requests");
        Assert((await service.ExecuteAsync(step, default)).Success && album.Page == 1 &&
            (await service.ExecuteAsync(step, default)).Code == "album_action_unavailable",
            "The album action respects page boundaries");
        active = false;
        Assert((await service.ExecuteAsync(step, default)).Code == "album_action_unavailable",
            "Leaving the album retires its controls");
    }

    private sealed class SyntheticAlbumDetails : IMcpAlbumDetailsPage
    {
        private readonly Guid _id = Guid.NewGuid();
        internal int Page { get; private set; }

        public McpAlbumState ReadAlbum() => new(_id, "Demo album", Page, false, false, 25, 0, Page == 0, [], []);

        public Task<bool> ApplyAlbumActionAsync(string action, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (action != "next" || Page != 0) return Task.FromResult(false);
            Page++;
            return Task.FromResult(true);
        }
    }

    private static void ViewChartBucketSelection()
    {
        foreach (var width in new[] { 34d, 92d, 231d })
        {
            var plot = new TrackViewPlot(width, 84);
            foreach (var count in new[] { 1, 12, 24, 30 })
            {
                Assert(Enumerable.Range(0, count).All(index =>
                    plot.BucketAt(plot.Position(index, count, index, count).X, count) == index),
                    "The chart cursor and marker select the same bucket at each width and period");
                Assert(plot.BucketAt(0, count) == 0 && plot.BucketAt(width, count) == count - 1,
                    "Chart edge padding selects the nearest valid bucket");
            }

            Assert(plot.Position(0, 12, 0, 0).Y == plot.Bottom && plot.Position(1, 12, 9, 9).Y == plot.Top,
                "Empty values stay on the baseline and the peak reaches the top of the plot");
        }

        Assert(new TrackViewPlot(0, 84).BucketAt(0, 24) == -1 && new TrackViewPlot(100, 84).BucketAt(20, 0) == -1,
            "The chart ignores input before layout or when no history is available");
        Assert(TrackViewPlot.StepBucket(11, 12, -1) == 10 && TrackViewPlot.StepBucket(10, 12, 1) == 11,
            "Directional input visits adjacent view buckets");
        Assert(TrackViewPlot.StepBucket(0, 12, -1) == -1 && TrackViewPlot.StepBucket(11, 12, 1) == -1,
            "Directional focus is free to leave the chart at either end");
    }

    private static void TrackTabsKeepLayoutUntilAlbumIsKnown()
    {
        var artistTab = new TrackDetailsTabState(DetailsSection.Artists, AlbumVisible: true, AlbumAvailable: true);
        var pending = artistTab.BeginTrack(retainRelatedTab: true);
        Assert(pending is { Selection: DetailsSection.Artists, AlbumVisible: true, AlbumAvailable: false },
            "Switching songs from the artist rail retains selection and album space during metadata loading");
        Assert(pending.BeginTrack(retainRelatedTab: true) == pending && pending.ResolveAlbum(available: true) == artistTab,
            "Rapid switches and another album track keep the selector geometry");
        Assert(pending.ResolveAlbum(available: false) is { Selection: DetailsSection.Artists, AlbumVisible: false, AlbumAvailable: false },
            "An absent album hides its tab only once the destination has resolved");
        Assert((pending with { Selection = DetailsSection.Comments }).ResolveAlbum(available: true).Selection == DetailsSection.Comments,
            "A later comments selection stays selected when the metadata completes");

        var albumTab = artistTab with { Selection = DetailsSection.Album };
        Assert(albumTab.BeginTrack(retainRelatedTab: true).ResolveAlbum(available: true) == albumTab &&
            albumTab.BeginTrack(retainRelatedTab: true).ResolveAlbum(available: false).Selection == DetailsSection.Artists,
            "An album selection falls back to artists only when it is unavailable on the destination");
        Assert(artistTab.BeginTrack(retainRelatedTab: false) == default &&
            default(TrackDetailsTabState).ResolveAlbum(available: true).Selection == DetailsSection.Album,
            "Entering a new details page still starts from that track's default selection");
    }

    private static void LyricHeaderTimingUsesTimedWords()
    {
        const string text = "مَن، cafe\u0301 👩‍🎤";
        var line = LyricHeaderTimeline.Create(7, text, 700, 5000,
            [new("مَن", 800, 1400), new("café", 2000, 3600), new("👩‍🎤", 4100, 4700)]);
        Assert(line is { LineOrder: 7, Graphemes.Length: 8 } && line.Text == text,
            "The lyric header retains punctuation and preserves Persian, combining marks, and emoji graphemes");
        Assert(line.Graphemes[0] is { Length: 2, Start: 800, End: 1000 } &&
            line.Graphemes[6] is { Length: 2, Start: 3200, End: 3600 } &&
            line.Graphemes[7] is { Length: 5, Start: 4100, End: 4700 },
            "Letter seek times divide each measured word without splitting text elements");
        Assert(line.FindActiveGrapheme(799) == -1 && line.FindActiveGrapheme(800) == 0 &&
            line.FindActiveGrapheme(1000) == 1 && line.FindActiveGrapheme(1400) == -1 &&
            line.FindActiveGrapheme(4150) == 7 && line.FindActiveGrapheme(4700) == -1,
            "Playback and seeks agree on letter boundaries and ignore the gaps between words");

        Assert(line.GetWordStart(0) == 800 && line.GetWordStart(1) == 2000 && line.GetWordStart(2) == 4100 &&
            line.GetWordStart(3) is null && line.GetWordStart(-1) is null &&
            line.Words[1] is { Length: 5, Start: 2000, End: 3600 },
            "Whole-word targets preserve each exact stored onset, including combining marks and mixed text");

        var plain = LyricHeaderTimeline.Create(2, "یک جمله", 0, 2500, []);
        Assert(plain.Text == "یک جمله" && plain.Graphemes.Length == 0 && plain.GetWordStart(0) is null && plain.FindActiveGrapheme(200) == -1,
            "A sentence with line timing only stays visible with no highlight or letter seek");
        var partial = LyricHeaderTimeline.Create(1, "تک کلمه جامانده", 100, 800,
            [new("تك", 0, 300), new("ناهماهنگ", 300, 450), new("کلمه", 450, 900)]);
        Assert(partial.Graphemes.Length == 6 && partial.Graphemes[0].Start == 100 &&
            partial.Graphemes[^1].End == 800 && partial.FindActiveGrapheme(375) == -1,
            "Alternate Arabic letters match Persian spelling, while invalid data is skipped and timing is clamped");
    }

    private static void TrackSeekSelectionAndContributorGrouping()
    {
        var duration = TimeSpan.FromSeconds(180);
        var target = MusicWaveformTimeline.GetTimestamp(413.25, duration);
        var selection = new MusicPlaybackSelection();
        Assert(target == TimeSpan.FromMilliseconds(49590) &&
            selection.TrySelect(target.Value, duration, sourceLoaded: false) && selection.GetStartPosition() == target,
            "The cold start keeps the exact click time within a waveform bar");
        Assert(!selection.TrySelect(duration.Add(TimeSpan.FromTicks(1)), duration, sourceLoaded: false) &&
            !selection.TrySelect(TimeSpan.Zero, TimeSpan.Zero, sourceLoaded: false) &&
            selection.GetStartPosition() == target, "Invalid and early selections keep the previous valid start");
        Assert(selection.GetStartPosition(TimeSpan.Zero) == TimeSpan.Zero && selection.GetStartPosition() == target,
            "An explicit timed playback request takes precedence without consuming the selection on failure");
        Assert(selection.TrySelect(target!.Value, duration, sourceLoaded: true) && selection.PendingStart is null,
            "An already loaded source seeks without queuing a later start");
        Assert(selection.TrySelect(duration, duration, sourceLoaded: false) && selection.GetStartPosition() == duration,
            "Selecting the end keeps the exact boundary");
        selection.Clear();
        Assert(selection.PendingStart is null && selection.GetStartPosition() == TimeSpan.Zero,
            "Successful startup or switching tracks resets the pending start");

        var person = Guid.NewGuid();
        var otherPerson = Guid.NewGuid();
        var portrait = Guid.NewGuid();
        var vocals = Guid.NewGuid();
        var composer = Guid.NewGuid();
        MusicContributorItemResponse Credit(Guid personId, Guid roleId, string title, Guid? photo = null) =>
            new() { PersonPublicId = personId, FirstName = "Same", LastName = "Name", ProfileMediaPublicId = photo,
                MusicContributorTypePublicId = roleId, MusicContributorTypeTitle = title };

        var grouped = MusicContributorCredits.Group([
            Credit(person, vocals, "LeadVocal"), Credit(otherPerson, composer, "Composer"),
            Credit(person, composer, "Composer", portrait), Credit(person, vocals, "LeadVocal"),
            Credit(person, Guid.Empty, "Arranger"), Credit(person, Guid.Empty, "arranger"),
            Credit(Guid.Empty, composer, "Composer")
        ]).ToArray();
        Assert(grouped.Select(credit => credit.Person.PersonPublicId).SequenceEqual([person, otherPerson]) &&
            grouped[0].PortraitPublicId == portrait &&
            grouped[0].Roles.Select(role => role.MusicContributorTypeTitle).SequenceEqual(["LeadVocal", "Composer", "Arranger"]) &&
            grouped[1].Roles is [{ MusicContributorTypeTitle: "Composer" }],
            "A single card keeps all distinct roles and the available portrait for the same person ID in API order");
    }

    private static async Task MusicDetailsScopesAndLifetime()
    {
        TrackSeekSelectionAndContributorGrouping();
        WaveformTimestampRoundTrip();
        LyricHeaderTimingUsesTimedWords();
        CoverPreviewEndpoints();
        await AlbumDetailsAreScopedToActivePage();
        ViewChartBucketSelection();
        TrackTabsKeepLayoutUntilAlbumIsKnown();
        await IndependentInsightReadsAsync();
        await TabReadsWaitForLayoutWithoutBlockingSelectionAsync();
        await TrackStoryActionHonorsCancellationAsync();
        await RelatedTrackStateFollowsSelectionAsync();
        var path = Path.Combine(StorageRoot, "music-details", "grants.dat");
        var proof = Proof();
        var open = new McpRequest { Operation = "set_music_details", MusicDetails = new() { CoverOpen = true } };
        var repeat = new McpRequest { Operation = "set_music_details", MusicDetails = new() { RepeatEnabled = true } };
        var live = new McpRequest { Operation = "set_music_details", MusicDetails = new() { Audience = "live" } };
        var marker = new McpRequest { Operation = "set_music_details", MusicDetails = new() { WaveformComment = SyntheticMusicDetails.CommentId.ToString("D") } };
        var download = new McpRequest { Operation = "set_music_details", MusicDetails = new() { DownloadAction = "download" } };
        var reveal = download with { MusicDetails = new() { DownloadAction = "show_in_folder" } };
        var noise = new McpRequest { Operation = "set_headset_noise_cancellation", MusicDetails = new() { NoiseCancellation = true } };
        var spatial = new McpRequest { Operation = "set_headset_spatial_audio", MusicDetails = new() { SpatialAudio = true } };
        var adaptive = noise with { MusicDetails = new() { ListeningMode = "adaptive" } };
        var contributor = open with { MusicDetails = new() { ContributorPublicId = SyntheticMusicDetails.ContributorId } };
        var insights = open with { MusicDetails = new() { InsightPanel = "views" } };
        var recentPlaylist = open with { MusicDetails = new() { OpenPlaylistPublicId = SyntheticMusicDetails.SecondPlaylistId } };
        var latestPlaylist = open with { MusicDetails = new() { InsightPanel = "open_latest_playlist" } };
        var copyLink = open with { MusicDetails = new() { ShareAction = "copy_link" } };
        var shareTrack = open with { MusicDetails = new() { ShareAction = "open_windows_share" } };
        var reaction = open with { MusicDetails = new() { ReactionTypePublicId = SyntheticMusicDetails.ReactionId } };
        var musicVideo = open with { MusicDetails = new() { InsightPanel = "open_music_video" } };
        var period = open with { MusicDetails = new() { InsightPeriod = "yearly" } };
        var story = open with { MusicDetails = new() { TrackStory = SyntheticMusicDetails.StoryId.ToString("D") } };
        var retryStories = story with { MusicDetails = new() { TrackStory = "retry" } };
        var closeStory = story with { MusicDetails = new() { TrackStory = "closed" } };
        var addStory = story with { MusicDetails = new() { TrackStory = "add" } };
        var showArtists = open with { MusicDetails = new() { TrackRelated = "artists" } };
        var openRelated = open with { MusicDetails = new() { TrackRelated = SyntheticMusicDetails.RelatedId.ToString("D") } };
        await using (var host = await Host.StartAsync(path))
        {
            await using var peer = await host.ConnectAsync(proof);
            var id = peer.Hello.Connection!.Id;
            Assert(!(await peer.Call(copyLink)).Success && !(await peer.Call(shareTrack)).Success,
                "Unapproved peers cannot access the clipboard or open Windows Share");
            Assert(!(await peer.Call(reaction)).Success, "Unapproved peers cannot change the active track's reactions");
            Assert(!(await peer.Call(recentPlaylist)).Success, "Unapproved peers cannot open recent playlists");
            Assert((await peer.Call("get_music_details")).Code == "approval_required", "Track details need in-app consent");
            await host.Approve(id, true, true, true, musicRead: true, musicControl: true, personRead: true);
            Assert((await peer.Call("get_music_details")) is { Success: false, MusicDetails: null } && !(await peer.Call(open)).Success,
                "Authentication, music home and artist grants do not authorize track details");

            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, detailsRead: true);
            Assert((await peer.Call("get_music_details")).MusicDetails is { ContributorCount: 1, ContributorsWithPortrait: 1, CoverOpen: false },
                "Read returns bounded metadata and loaded portrait count");
            await host.Ui(() => host.MusicDetailsPage.FloatingPlayerCorner = McpFloatingPlayerCorner.BottomLeft);
            Assert((await peer.Call("get_music_details")).MusicDetails?.FloatingPlayerCorner == McpFloatingPlayerCorner.BottomLeft,
                "The approved detail reader receives the active track's floating-player corner");
            await host.Ui(() => host.MusicDetailsPage.FloatingPlayerCorner = null);
            Assert((await peer.Call("get_music_details")).MusicDetails is { FloatingPlayerCorner: null },
                "The read snapshot clears corner state when the current player no longer occupies a corner");
            Assert((await peer.Call("get_music_details")).MusicDetails is { Duration: "3:00", LyricLineCount: 4, ActiveLyricLineOrder: 1 },
                "The approved detail reader receives whole-second duration and the active timed lyric line");
            Assert((await peer.Call("get_music_details")).MusicDetails is { MixerAvailable: true, MixerEnabled: true,
                MixerActive: true, MixerLoading: false, MixerBalance: 100, WaveformCommentCount: 1 },
                "The existing track read grant exposes the active mix and confirmed comment count");
            Assert((await peer.Call("get_music_details")).MusicDetails?.WaveformStructures is
                [{ Title: "chorus", PersianTitle: "ترجیع‌بند", StartTimeInMilliseconds: 68520, EndTimeInMilliseconds: 89250 }],
                "The approved detail reader receives exact, localized structure segments");
            foreach (var connection in new[] { "connecting", "connected", "available" })
            {
                await host.Ui(() => host.MusicDetailsPage.AirPodsConnection = connection);
                Assert((await peer.Call("get_music_details")).MusicDetails?.AirPodsControlsConnection == connection,
                    "The approved track reader can observe the automatic connection without opening the picker");
            }
            Assert(!(await peer.Call("start_airpods_radio")).Success, "An MCP read grant cannot request Windows driver takeover");
            await host.Ui(() => { host.MusicDetailsPage.AirPodsConnection = null; host.MusicDetailsPage.Loading = true; });
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { MetadataLoading: true, WaveformLoading: true, WaveformCommentsLoading: true, MetadataLoadFailed: false,
                    WaveformStructureLoading: true, WaveformStructures.Length: 0, LyricLineCount: 0, ActiveLyricLineOrder: null },
                "Approved readers can distinguish pending track, waveform and comment data");
            await host.Ui(() => { host.MusicDetailsPage.Loading = false; host.MusicDetailsPage.LoadFailed = true; });
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { MetadataLoading: false, WaveformLoading: false, WaveformCommentsLoading: false, MetadataLoadFailed: true },
                "A failed metadata read settles the loading stages with a bounded status");
            await host.Ui(() => host.MusicDetailsPage.Language = "en-US");
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { Language: "en-US", PlaybackDeviceListReady: true, PlaybackDeviceCount: 2, PlaybackDeviceSelected: true,
                    PlaybackDeviceVolume: 0, PlaybackDeviceSilent: true, MusicVideoAvailable: true },
                "Track readback reflects app language and bounded render-device availability without endpoint identifiers");
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { RgbBrightnessPercent: 100, RgbPauseColorActive: true },
                "The approved detail reader can observe the RGB pause target without another hardware action");
            await host.Ui(() => host.MusicDetailsPage.HeadphonesAttached = true);
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { PlaybackDeviceHasSeparateEarbudBatteries: true, PlaybackDeviceLeftBatteryPercent: 0, PlaybackDeviceRightBatteryPercent: 78,
                  PlaybackDeviceBatteryPercent: null, PlaybackDeviceSignalDbm: -68 },
                "Left, right and measured signal survive the authorized pipe, including a real zero percent");
            await host.Ui(() => host.MusicDetailsPage.RightBatteryUnavailable = true);
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { PlaybackDeviceHasSeparateEarbudBatteries: true, PlaybackDeviceLeftBatteryPercent: 0,
                  PlaybackDeviceRightBatteryPercent: null, PlaybackDeviceBatteryPercent: null },
                "A missing side preserves the known two-earbud layout through the pipe");
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { LeftEarbud: { Charge: 0, Placement: "InCase", Voltage: 4.3, TemperatureCelsius: 35.9, IsCharging: true },
                    RightEarbud: { Placement: "Wearing", Voltage: null, IsCharging: false }, EarbudCaseCharge: 98, EarbudCaseChargeLastKnown: true, EarbudNoiseCancellation: false,
                    PlaybackAccessoryModel: "Buds3", PlaybackAccessoryFinish: "Buds3White", EarbudCaseIsCharging: null, PlaybackDeviceIsCharging: null },
                "Accessory diagnostics and unknown measurements survive scoped readback");
            await host.Ui(() => host.MusicDetailsPage.CaseChargeLastKnown = false);
            foreach (var charging in new[] { true, false })
            {
                await host.Ui(() => host.MusicDetailsPage.CaseIsCharging = charging);
                var state = (await peer.Call("get_music_details")).MusicDetails;
                Assert(state is { EarbudCaseCharge: 98, EarbudCaseChargeLastKnown: false, PlaybackDeviceIsCharging: null }
                    && state.EarbudCaseIsCharging == charging, "A fresh case power reading is independent of the earbud and headset batteries");
            }
            await host.Ui(() => host.MusicDetailsPage.AudioCommandPending = true);
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { PlaybackDeviceSwitchPending: true, PlaybackDeviceVolumeChangePending: true,
                    EarbudNoiseCancellationPending: true, EarbudNoiseCancellation: false },
                "Track read consent observes in-flight commands and the last confirmed headset value");
            await host.Ui(() => host.MusicDetailsPage.AudioCommandPending = false);
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { PlaybackDeviceSwitchPending: false, PlaybackDeviceVolumeChangePending: false,
                    EarbudNoiseCancellationPending: false }, "Completed audio commands clear pending state");
            await host.Ui(() =>
            {
                host.MusicDetailsPage.HeadphonesAttached = false;
                host.MusicDetailsPage.XboxAttached = true;
            });
            foreach (var charging in new bool?[] { true, false, null })
            {
                await host.Ui(() => host.MusicDetailsPage.DeviceIsCharging = charging);
                var state = (await peer.Call("get_music_details")).MusicDetails;
                Assert(state is { PlaybackDeviceBatteryPercent: 82, EarbudCaseCharge: null, EarbudCaseIsCharging: null }
                    && state.PlaybackDeviceIsCharging == charging, "The selected headset reports charging, discharging or unknown independently of its percentage");
            }
            await host.Ui(() => host.MusicDetailsPage.DeviceIsCharging = true);
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call("get_music_details")) is { Success: false, Code: "page_unavailable", MusicDetails: null },
                "Closing track details stops access to charging telemetry");
            await host.Ui(() =>
            {
                host.MusicDetailsPage.Active = true;
                host.MusicDetailsPage.XboxAttached = false;
            });
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { PlaybackDeviceHasSeparateEarbudBatteries: false, PlaybackDeviceLeftBatteryPercent: null, PlaybackDeviceRightBatteryPercent: null,
                  PlaybackDeviceBatteryPercent: null, PlaybackDeviceSignalDbm: null, EarbudCaseIsCharging: null, PlaybackDeviceIsCharging: null },
                "Switching back to speakers exposes no previous headset measurements");
            Assert(!(await peer.Call(repeat)).Success && !host.MusicDetailsPage.RepeatEnabled, "Read cannot set repeat");
            Assert(!(await peer.Call(download)).Success && !host.MusicDetailsPage.Downloaded, "Track read consent cannot download or reveal local files");
            Assert((await peer.Call("get_music_details")).MusicDetails is { ContributorCount: 1, ContributorPublicIds: [var contributorId],
                Contributors: [{ Roles: [{ DisplayName: "Lead vocals" }, { DisplayName: "Composer" }] }] } &&
                contributorId == SyntheticMusicDetails.ContributorId && !(await peer.Call(contributor)).Success,
                "Track read discovers contributor IDs without authorizing navigation");
            Assert((await peer.Call("get_music_details")).MusicDetails?.Insights is
                       { Period: "monthly", TotalViews: 3, Replies: 1, Listeners: 5, PulseSampleCount: 0,
                         CommentsStatus: { Loading: false, Failed: false }, PulseStatus: { Loading: false, Failed: false } } &&
                !(await peer.Call(insights)).Success && !(await peer.Call(period)).Success,
                "Track read sees chart results without panel or period control");
            Assert((await peer.Call("get_music_details")).MusicDetails?.Insights is
                { PlaylistCount: 2, LatestPlaylist.PublicId: var playlistId } &&
                playlistId == SyntheticMusicDetails.LatestPlaylistId &&
                !(await peer.Call(latestPlaylist)).Success && !(await peer.Call(musicVideo)).Success,
                "Track read exposes the current playlist without granting playlist or video navigation");
            Assert((await peer.Call("get_music_details")).MusicDetails?.TrackStories is
                { StoryPublicIds: [var storyId], OpenStoryPublicId: null, Loading: false, Failed: true } &&
                storyId == SyntheticMusicDetails.StoryId && !(await peer.Call(story)).Success && !(await peer.Call(retryStories)).Success,
                "Track read discovers loaded story IDs and errors without granting story control");
            Assert((await peer.Call("get_music_details")).MusicDetails?.Related is
                { Section: "album", AlbumAvailable: true, TrackPublicIds: [var related] } &&
                related == SyntheticMusicDetails.RelatedId && !(await peer.Call(showArtists)).Success,
                "Track read discovers the selected rail without driver consent");
            var nextTrack = new McpRequest { Operation = "set_music_details", MusicDetails = new() { QueueStep = "next" } };
            Assert((await peer.Call("get_music_details")).MusicDetails is { CanPlayNext: true, CanPlayPrevious: false } &&
                !(await peer.Call(nextTrack)).Success && host.MusicDetailsPage.QueuePosition == 0,
                "Track read exposes queue availability without granting playback control");
            var translationTrack = host.MusicDetailsPage.ReadState().MusicPublicId;
            var translationId = SyntheticMusicDetails.VoiceId;
            var selectTranslation = new McpRequest
            {
                Operation = "set_music_details",
                MusicDetails = new() { SelectLyricTranslation = new(translationTrack, translationId) }
            };
            Assert((await peer.Call("get_music_details")).MusicDetails?.LyricTranslations is [{ Title: "English" }] &&
                !(await peer.Call(selectTranslation)).Success,
                "Track read exposes available translations without allowing selection.");

            var voiceTrack = host.MusicDetailsPage.ReadState().MusicPublicId;
            var voiceSelection = new McpRequest
            {
                Operation = "set_music_details",
                MusicDetails = new() { SelectVoiceVariant = new(voiceTrack, SyntheticMusicDetails.VoiceId) }
            };
            Assert((await peer.Call("get_music_details")).MusicDetails?.VoiceVariants is [{ Name: "Demo voice" }] &&
                !(await peer.Call(voiceSelection)).Success && host.MusicDetailsPage.SelectedVoiceId is null,
                "Voice discovery uses the approved track read, while selection requires control");
            var seek = new McpTrackPlaybackSeek(host.MusicDetailsPage.ReadState().MusicPublicId, 68527);
            McpRequest Seek(McpTrackPlaybackSeek selection) => new()
            {
                Operation = "set_music_details", MusicDetails = new() { SeekPlaybackPosition = selection }
            };
            Assert(!(await peer.Call(Seek(seek))).Success && host.MusicDetailsPage.ReadState().PlaybackPositionInMilliseconds == 0,
                "Track read consent cannot move the playhead");
            var playSection = new McpRequest
            {
                Operation = "set_music_details",
                MusicDetails = new() { PlayWaveformStructure = new(host.MusicDetailsPage.ReadState().MusicPublicId, 68520) }
            };
            var lyricLetter = new McpLyricLetterPlayback(host.MusicDetailsPage.ReadState().MusicPublicId, 1, 0);
            var playLetter = new McpRequest { Operation = "set_music_details", MusicDetails = new() { PlayLyricLetter = lyricLetter } };
            var lyricWord = new McpLyricWordPlayback(lyricLetter.MusicPublicId, 1, 0);
            var playWord = new McpRequest { Operation = "set_music_details", MusicDetails = new() { PlayLyricWord = lyricWord } };
            var lineRequest = new McpRequest { Operation = "set_music_details", MusicDetails = new()
                { PlayLyricLine = new(lyricLetter.MusicPublicId, 1) } };
            Assert(!(await peer.Call(lineRequest)).Success && host.MusicDetailsPage.LastPlayedArchiveLine is null,
                "Reading track details does not grant playback from a lyric row");
            Assert((await peer.Call("get_music_details")).MusicDetails?.LyricHeader is
                { ActiveWordIndex: 0, Words: [{ Index: 0, Text: "مَن", StartTimeInMilliseconds: 2000 }] } &&
                !(await peer.Call(playWord)).Success && host.MusicDetailsPage.LastPlayedLyricWord is null,
                "The approved detail reader can discover timed words but cannot seek");
            Assert((await peer.Call("get_music_details")).MusicDetails?.LyricHeader is
                { LineOrder: 1, ActiveLetterIndex: 0, Letters: [{ Index: 0, Text: "مَ", EstimatedStartInMilliseconds: 2010 }] } &&
                !(await peer.Call(playLetter)).Success && host.MusicDetailsPage.LastPlayedLyricLetter is null,
                "The approved detail reader can discover timed letters but cannot seek");
            Assert(!(await peer.Call(playSection)).Success && host.MusicDetailsPage.LastPlayedSectionStart is null,
                "Track read consent cannot play a waveform section.");
            Assert(!(await peer.Call(live)).Success, "Track read consent cannot open an audience panel");
            Assert((await peer.Call("get_music_details")).MusicDetails is { WaveformCommentPublicIds: [var loadedId], WaveformCommentPreviewPublicId: null } &&
                loadedId == SyntheticMusicDetails.CommentId && !(await peer.Call(marker)).Success,
                "Track read discovers loaded comment IDs but cannot open a comment bubble.");

            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, detailsControl: true);
            Assert((await peer.Call(nextTrack)).Success && host.MusicDetailsPage.QueuePosition == 1 &&
                (await peer.Call(nextTrack)).Code == "queue_step_unavailable" &&
                (await peer.Call(nextTrack with { MusicDetails = new() { QueueStep = "previous" } })).Success &&
                host.MusicDetailsPage.QueuePosition == 0 &&
                (await peer.Call(nextTrack with { MusicDetails = new() { QueueStep = "next", CoverOpen = true } })).Code == "invalid_arguments",
                "Queue control shares directional boundaries and rejects combined actions");
            Assert((await peer.Call(voiceSelection)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.SelectedVoiceId == SyntheticMusicDetails.VoiceId,
                "Track control selects a loaded voice and does not disclose state without read consent");
            Assert((await peer.Call(voiceSelection with { MusicDetails = new() { SelectVoiceVariant = new(Guid.NewGuid(), null) } }))
                    .Code == "voice_unavailable" &&
                (await peer.Call(voiceSelection with { MusicDetails = new() { SelectVoiceVariant = new(voiceTrack, Guid.NewGuid()) } }))
                    .Code == "voice_unavailable" &&
                (await peer.Call(voiceSelection with { MusicDetails = voiceSelection.MusicDetails! with { CoverOpen = true } }))
                    .Code == "invalid_arguments",
                "Voice selection rejects stale tracks, unknown voices and mixed actions");
            Assert((await peer.Call(selectTranslation)).Success &&
                host.MusicDetailsPage.ReadState().SelectedLyricTranslationPublicId == translationId,
                "The permitted translation should be selected.");
            Assert(!(await peer.Call(selectTranslation with { MusicDetails = new()
                { SelectLyricTranslation = new(translationTrack, Guid.NewGuid()) } })).Success,
                "An unavailable translation should be rejected.");
            Assert((await peer.Call(selectTranslation with { MusicDetails = new()
                { SelectLyricTranslation = new(translationTrack, null) } })).Success &&
                host.MusicDetailsPage.ReadState().SelectedLyricTranslationPublicId is null,
                "Clearing the translation should restore the original lyrics.");

            Assert((await peer.Call(voiceSelection with { MusicDetails = new() { SelectVoiceVariant = new(voiceTrack, null) } }))
                    .Success && host.MusicDetailsPage.SelectedVoiceId is null,
                "A null selection restores the original voice");
            Assert((await peer.Call(Seek(seek with { PositionInMilliseconds = null }))).Code == "invalid_arguments" &&
                (await peer.Call(Seek(seek with { PositionInMilliseconds = -1 }))).Code == "invalid_arguments" &&
                (await peer.Call(Seek(seek with { PositionInMilliseconds = 180001 }))).Code == "playback_seek_unavailable" &&
                (await peer.Call(Seek(seek with { MusicPublicId = Guid.NewGuid() }))).Code == "playback_seek_unavailable" &&
                (await peer.Call(Seek(seek) with { MusicDetails = new() { SeekPlaybackPosition = seek, PlayLyricWord = lyricWord } })).Code
                    == "invalid_arguments", "Playhead selection rejects malformed, mixed, out-of-range and stale actions");
            Assert((await peer.Call(Seek(seek))) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.ReadState() is { IsPlaying: false, PlaybackPositionInMilliseconds: 68527 },
                "Selecting a position is exact without starting playback or granting read access");
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call(Seek(seek))).Code == "page_unavailable", "A closed track page cannot move the playhead");
            await host.Ui(() => host.MusicDetailsPage.Active = true);

            McpRequest SelectLetter(McpLyricLetterPlayback selection) =>
                playLetter with { MusicDetails = new() { PlayLyricLetter = selection } };
            Assert((await peer.Call(SelectLetter(lyricLetter with { MusicPublicId = Guid.NewGuid() }))).Code == "lyric_letter_unavailable" &&
                (await peer.Call(SelectLetter(lyricLetter with { LineOrder = 2 }))).Code == "lyric_letter_unavailable" &&
                (await peer.Call(SelectLetter(lyricLetter with { LetterIndex = 99 }))).Code == "lyric_letter_unavailable" &&
                (await peer.Call(SelectLetter(lyricLetter with { LetterIndex = null }))).Code == "invalid_arguments" &&
                (await peer.Call(playLetter with { MusicDetails = playLetter.MusicDetails! with { CoverOpen = true } })).Code == "invalid_arguments" &&
                host.MusicDetailsPage.LastPlayedLyricLetter is null,
                "Playback rejects stale tracks, old lines, invalid index, and combined actions");
            Assert((await peer.Call(playLetter)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.LastPlayedLyricLetter == 2010, "Control uses the timed header offset without disclosing read state");
            McpRequest SelectWord(McpLyricWordPlayback selection) =>
                playWord with { MusicDetails = new() { PlayLyricWord = selection } };
            Assert((await peer.Call(SelectWord(lyricWord with { LineOrder = 2 }))).Code == "lyric_word_unavailable" &&
                (await peer.Call(SelectWord(lyricWord with { WordIndex = 99 }))).Code == "lyric_word_unavailable" &&
                (await peer.Call(SelectWord(lyricWord with { WordIndex = null }))).Code == "invalid_arguments" &&
                (await peer.Call(playWord with { MusicDetails = playWord.MusicDetails! with { PlayLyricLetter = lyricLetter } })).Code == "invalid_arguments" &&
                host.MusicDetailsPage.LastPlayedLyricWord is null,
                "The word action rejects stale, missing and combined selections");
            Assert((await peer.Call(playWord)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.LastPlayedLyricWord == 2000,
                "Track control seeks to the start of the selected word without leaking read state");
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call(playLetter)).Code == "page_unavailable" && (await peer.Call(playWord)).Code == "page_unavailable",
                "Leaving track details revokes both lyric actions");
            await host.Ui(() => host.MusicDetailsPage.Active = true);

            var section = playSection.MusicDetails!.PlayWaveformStructure!;
            Assert((await peer.Call(playSection with { MusicDetails = new() { PlayWaveformStructure = section with { MusicPublicId = Guid.NewGuid() } } })).Code
                    == "waveform_structure_unavailable" &&
                (await peer.Call(playSection with { MusicDetails = new() { PlayWaveformStructure = section with { StartTimeInMilliseconds = 68521 } } })).Code
                    == "waveform_structure_unavailable" &&
                (await peer.Call(playSection with { MusicDetails = new() { PlayWaveformStructure = section with { StartTimeInMilliseconds = null } } })).Code
                    == "invalid_arguments" &&
                (await peer.Call(playSection with { MusicDetails = playSection.MusicDetails! with { CoverOpen = true } })).Code
                    == "invalid_arguments" && host.MusicDetailsPage.LastPlayedSectionStart is null,
                "Section playback rejects stale tracks, unknown starts, missing offsets and combined actions.");
            Assert((await peer.Call(playSection)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.LastPlayedSectionStart == 68520,
                "Track control plays at the exact loaded section start without leaking track readback.");
            Assert(!(await peer.Call(noise)).Success, "An existing track control grant cannot change the hardware setting");
            Assert(!(await peer.Call(adaptive)).Success &&
                (await peer.Call(contributor with { MusicDetails = new() { ContributorPublicId = Guid.NewGuid() } })).Code == "contributor_unavailable" &&
                (await peer.Call(contributor with { MusicDetails = contributor.MusicDetails! with { CoverOpen = true } })).Code == "invalid_arguments",
                "Track control rejects headset modes, unknown contributors and combined commands");
            Assert((await peer.Call(contributor)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.OpenedContributor == SyntheticMusicDetails.ContributorId, "Track control opens the requested loaded contributor");
            Assert((await peer.Call(insights)) is { Success: true, MusicDetails: null } &&
                (await peer.Call(period)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.ReadState().Insights is { OpenPanel: "views", Period: "yearly" },
                "Track control opens chart details and selects a period without readback");
            Assert((await peer.Call(latestPlaylist)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.OpenedLatestPlaylist == SyntheticMusicDetails.LatestPlaylistId &&
                (await peer.Call(musicVideo)) is { Success: true, MusicDetails: null } && host.MusicDetailsPage.OpenedMusicVideo,
                "Track control opens the loaded playlist and music video without leaking readback");
            Assert((await peer.Call(copyLink)).Success && host.MusicDetailsPage.LastShareAction == "copy_link" &&
                (await peer.Call(shareTrack)).Success && host.MusicDetailsPage.LastShareAction == "open_windows_share",
                "Authorized clipboard and Windows Share requests dispatch their distinct track actions");
            Assert((await peer.Call(reaction)).Success && host.MusicDetailsPage.ReactionSelected,
                "Authorized reactions use the active track action");
            Assert((await peer.Call(recentPlaylist)).Success &&
                host.MusicDetailsPage.OpenedLatestPlaylist == SyntheticMusicDetails.SecondPlaylistId,
                "Authorized users can open another visible playlist by ID");
            host.MusicDetailsPage.DestinationsAvailable = false;
            Assert((await peer.Call(latestPlaylist)).Code == "insights_unavailable" && (await peer.Call(musicVideo)).Code == "insights_unavailable",
                "Unavailable destinations cannot be opened");
            Assert((await peer.Call(copyLink)).Code == "track_share_unavailable",
                "Inactive track link never reaches the clipboard action");
            Assert((await peer.Call(reaction)).Code == "reaction_unavailable" && host.MusicDetailsPage.ReactionSelected,
                "Unavailable reactions leave the current selection intact");
            Assert((await peer.Call(recentPlaylist)).Code == "playlist_unavailable",
                "A previously displayed playlist is unavailable after access changes");
            host.MusicDetailsPage.DestinationsAvailable = true;
            Assert((await peer.Call(period with { MusicDetails = new() { InsightPeriod = "all" } })).Code == "invalid_arguments" &&
                (await peer.Call(period with { MusicDetails = new() { InsightPeriod = "monthly", InsightPanel = "closed" } })).Code == "invalid_arguments",
                "Only one supported insight change is accepted");
            Assert((await peer.Call(story)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.ReadState().TrackStories?.OpenStoryPublicId == SyntheticMusicDetails.StoryId,
                "Track control opens the loaded story through the page and redacts readback");
            Assert((await peer.Call(story with { MusicDetails = new() { TrackStory = Guid.NewGuid().ToString("D") } })).Code == "story_unavailable" &&
                (await peer.Call(story with { MusicDetails = story.MusicDetails! with { CoverOpen = true } })).Code == "invalid_arguments",
                "Unknown stories and combined actions cannot mutate the active story");
            Assert((await peer.Call(closeStory)).Success && host.MusicDetailsPage.ReadState().TrackStories?.OpenStoryPublicId is null &&
                (await peer.Call(addStory)).Success && host.MusicDetailsPage.ReadState().TrackStories?.AddPreviewOpen == true,
                "Track control can close the viewer and open the add preview");
            Assert((await peer.Call(retryStories)).Success && host.MusicDetailsPage.ReadState().TrackStories?.Failed == false &&
                (await peer.Call(retryStories)).Code == "story_unavailable", "Only a failed rail can be retried");
            Assert((await peer.Call(showArtists)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.ReadState().Related?.Section == "artists" &&
                (await peer.Call(openRelated)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.ReadState().MusicPublicId == SyntheticMusicDetails.RelatedId,
                "Control switches the track on the existing page and redacts its new read snapshot");
            Assert((await peer.Call(openRelated with { MusicDetails = new() { TrackRelated = Guid.NewGuid().ToString("D") } })).Code == "related_unavailable" &&
                (await peer.Call(showArtists with { MusicDetails = new() { TrackRelated = "remixes" } })).Code == "invalid_arguments" &&
                (await peer.Call(showArtists with { MusicDetails = showArtists.MusicDetails! with { TrackStory = "closed" } })).Code == "invalid_arguments",
                "Unknown tracks, unavailable remixes and mixed commands are rejected");
            Assert((await peer.Call(reveal)).Code == "download_unavailable", "A missing download cannot open an unrelated folder");
            Assert((await peer.Call(download with { MusicDetails = new() { DownloadAction = "download", RepeatEnabled = true } })).Code
                == "invalid_arguments", "A download cannot be bundled with another state change");
            Assert((await peer.Call(download)) is { Success: true, MusicDetails: null } && host.MusicDetailsPage.Downloaded &&
                (await peer.Call(reveal)) is { Success: true, MusicDetails: null }, "Control downloads and reveals only the active track");
            Assert((await peer.Call(open)).Code == "cover_unavailable", "Missing cover yields an actionable failure");
            await host.Ui(() => host.MusicDetailsPage.HasCover = true);
            Assert((await peer.Call(open)) is { Success: true, MusicDetails: null } && host.MusicDetailsPage.CoverOpen,
                "Control opens the cover without leaking read state");
            Assert((await peer.Call(open with { MusicDetails = new() { CoverOpen = false } })).Success
                && !host.MusicDetailsPage.CoverOpen, "The desired false closes the preview");
            Assert((await peer.Call(repeat)).Success && host.MusicDetailsPage.RepeatEnabled, "Repeat uses the page's playback state");
            var repeatPlaylist = repeat with { MusicDetails = new() { RepeatMode = "all" } };
            Assert((await peer.Call(repeatPlaylist)).Success && host.MusicDetailsPage.RepeatMode == "all" &&
                (await peer.Call(repeatPlaylist with { MusicDetails = new() { RepeatMode = "loop" } })).Code == "invalid_arguments" &&
                (await peer.Call(repeatPlaylist with { MusicDetails = new() { RepeatMode = "all", RepeatEnabled = true } })).Code == "invalid_arguments",
                "Repeat mode supports playlist looping and rejects invalid or mixed changes");
            Assert((await peer.Call(repeat)).Success && host.MusicDetailsPage.RepeatMode == "one",
                "Legacy repeat control still selects single-track repeat");
            Assert((await peer.Call(live)) is { Success: true, MusicDetails: null } && host.MusicDetailsPage.Audience == "live",
                "Track control can open live listeners without revealing a read snapshot");
            Assert((await peer.Call(live with { MusicDetails = new() { Audience = "arbitrary" } })).Code == "invalid_arguments",
                "Audience control accepts only the declared views");
            Assert((await peer.Call(live with { MusicDetails = new() { Audience = "closed" } })).Success &&
                host.MusicDetailsPage.Audience is null, "Audience control closes the current popup");
            Assert((await peer.Call(marker)) is { Success: true, MusicDetails: null } &&
                host.MusicDetailsPage.Preview == SyntheticMusicDetails.CommentId,
                "Track control opens the loaded comment bubble without requiring read consent or changing playback.");
            Assert((await peer.Call(marker with { MusicDetails = new() { WaveformComment = Guid.NewGuid().ToString("D") } })).Code == "waveform_comment_unavailable",
                "An ID absent from the active track cannot select a comment.");
            Assert((await peer.Call(marker with { MusicDetails = new() { WaveformComment = "closed" } })).Success && host.MusicDetailsPage.Preview is null,
                "The waveform preview can be dismissed through the same action.");
            Assert((await peer.Call(repeat with { MusicDetails = new() { RepeatEnabled = false, CoverOpen = false } })).Code == "invalid_arguments"
                && host.MusicDetailsPage.RepeatEnabled, "An ambiguous command changes nothing");
            Assert((await peer.Call(open with { Page = "login" })).Code == "invalid_arguments", "Unrelated arguments are rejected");
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call(open)).Code == "page_unavailable", "Control stops when the track page leaves");
            Assert((await peer.Call(marker)).Code == "page_unavailable", "An inactive page cannot open a waveform comment.");
            Assert((await peer.Call(playSection)).Code == "page_unavailable", "An inactive page cannot play a waveform section.");
            Assert((await peer.Call(contributor)).Code == "page_unavailable", "An inactive track cannot open a contributor");
            Assert((await peer.Call(insights)).Code == "page_unavailable", "An inactive track cannot open a detail panel");
            Assert((await peer.Call(story)).Code == "page_unavailable", "Track story commands stop when the track leaves");
            Assert((await peer.Call(showArtists)).Code == "page_unavailable", "A departed track cannot select another rail");
            Assert((await peer.Call(reveal)).Code == "page_unavailable", "A closed track page cannot reveal a cached track");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            Assert(!(await peer.Call(repeat)).Success && !(await peer.Call(live)).Success && !(await peer.Call(marker)).Success,
                "Revocation blocks further track actions.");
            Assert(!(await peer.Call(playSection)).Success, "Revocation blocks waveform playback.");
            await host.Approve(id, false, false, false, detailsRead: true, headsetControl: true);
        }

        await using (var host = await Host.StartAsync(path))
        {
            await using var peer = await host.ConnectAsync(proof);
            var connection = peer.Hello.Connection ?? throw new InvalidOperationException("The restarted MCP host did not return a connection.");
            Assert(connection is { IsRemembered: true, AllowMusicDetailsRead: true, AllowMusicDetailsControl: false,
                    AllowHeadsetControl: true },
                "Track permissions survive restart independently");
            Assert((await peer.Call(noise)).Code == "headset_unavailable", "A disconnected headset cannot confirm ANC");
            Assert((await peer.Call(adaptive)).Code == "headset_unavailable", "A disconnected headset cannot confirm a listening mode");
            await host.Ui(() => host.MusicDetailsPage.HeadphonesAttached = true);
            Assert((await peer.Call(adaptive with { MusicDetails = new() { ListeningMode = "custom" } })).Code == "invalid_arguments" &&
                (await peer.Call(adaptive)) is { Success: true, MusicDetails: null } &&
                (await peer.Call("get_music_details")).MusicDetails is { HeadsetListeningMode: "adaptive" },
                "Headset consent changes a supported mode and track read returns the confirmed mode");
            await host.Ui(() => host.MusicDetailsPage.NoiseWearRequirement = "wear_one");
            Assert((await peer.Call("get_music_details")).MusicDetails is
                { CanEnableEarbudNoiseCancellation: false, EarbudNoiseCancellationWearRequirement: "wear_one" }
                && (await peer.Call(noise)).Code == "headset_unavailable" && !host.MusicDetailsPage.NoiseCancellation,
                "A consented read reports a wear blocker and the same page rejects activation");
            Assert((await peer.Call(noise with { MusicDetails = new() { NoiseCancellation = false } })).Success,
                "The headset control can request off while the wear requirement is unmet");
            await host.Ui(() => host.MusicDetailsPage.NoiseWearRequirement = null);
            Assert((await peer.Call(noise with { MusicDetails = new() { NoiseCancellation = true, RepeatEnabled = true } })).Code
                == "invalid_arguments", "A device write cannot carry permissions for a track mutation");
            Assert((await peer.Call(noise)) is { Success: true, MusicDetails: null } &&
                (await peer.Call("get_music_details")).MusicDetails?.EarbudNoiseCancellation == true,
                "The headset scope sets the requested state and independent read permission confirms it");
            Assert(!(await peer.Call(spatial)).Success && !host.MusicDetailsPage.SpatialAudio,
                "Existing ANC and track reads cannot start head tracking");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var observedCancellation = false;
            try { host.MusicDetails.Execute(repeat, cancelled.Token); }
            catch (OperationCanceledException) { observedCancellation = true; }
            Assert(observedCancellation && !host.MusicDetailsPage.RepeatEnabled, "Cancelled requests do not mutate playback");
            observedCancellation = false;
            try { await host.MusicDetails.ExecuteAsync(noise with { MusicDetails = new() { NoiseCancellation = false } }, cancelled.Token); }
            catch (OperationCanceledException) { observedCancellation = true; }
            Assert(observedCancellation && host.MusicDetailsPage.NoiseCancellation,
                "A cancelled headset command cannot change the confirmed state");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(connection.Id)));
            Assert(!(await peer.Call(noise)).Success && !(await peer.Call(adaptive)).Success, "Revocation blocks subsequent headset writes");
            await host.Approve(connection.Id, false, false, false, spatialAudioControl: true);
            Assert((await peer.Call(spatial with { MusicDetails = new() { SpatialAudio = true, NoiseCancellation = true } })).Code ==
                "invalid_arguments", "A spatial action cannot also change ANC");
            Assert((await peer.Call(spatial)) is { Success: true, MusicDetails: null } && host.MusicDetailsPage.SpatialAudio,
                "Independent consent enables spatial playback without returning protected state");
            Assert(!(await peer.Call(noise)).Success, "Spatial control grants no ANC permission");
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call(spatial)).Code == "page_unavailable" && host.MusicDetailsPage.SpatialAudio,
                "Leaving track details hides MCP controls while playback keeps spatial audio");
            await host.Ui(() => host.MusicDetailsPage.Active = true);
            using var interruptedSpatial = new CancellationTokenSource();
            interruptedSpatial.Cancel();
            try
            {
                await host.MusicDetails.ExecuteAsync(spatial with { MusicDetails = new() { SpatialAudio = false } }, interruptedSpatial.Token);
                throw new InvalidOperationException("Cancelled spatial action was accepted.");
            }
            catch (OperationCanceledException)
            {
                Assert(host.MusicDetailsPage.SpatialAudio, "A cancelled request cannot change the confirmed spatial state");
            }
            await host.Ui(() => host.Service.RevokeAsync(host.Item(connection.Id)));
            Assert(!(await peer.Call(spatial)).Success, "Revoked spatial control cannot operate the headset");
        }
    }

    private static async Task IndependentInsightReadsAsync()
    {
        var views = new TrackInsightLoad<string>();
        var comments = new TrackInsightLoad<string>();
        var staleViews = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingComments = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken originalToken = default;
        var commentUpdates = 0;
        var old = views.ReadAsync(token =>
        {
            originalToken = token;
            return new(staleViews.Task);
        }, static () => { }, static error => throw error);
        var comment = comments.ReadAsync(_ => new(pendingComments.Task), () => commentUpdates++, static error => throw error);

        await views.ReadAsync(static _ => ValueTask.FromResult<string?>("yearly"), static () => { }, static error => throw error);
        Assert(originalToken.IsCancellationRequested && views.Result == "yearly" &&
               comments.IsLoading && commentUpdates == 1, "Selecting a different view period only supersedes the views request");
        staleViews.SetResult("daily");
        await old;
        Assert(views.Result == "yearly" && !views.HasFailed, "A late response cannot overwrite the selected period");
        comments.Reset();
        pendingComments.SetResult("old page");
        await comment;
        Assert(comments.Result is null && !comments.IsLoading && commentUpdates == 1,
            "Detaching an insight suppresses late off-page UI updates");
    }

    private static async Task TabReadsWaitForLayoutWithoutBlockingSelectionAsync()
    {
        var load = new TrackInsightLoad<string>();
        var layout = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var obsoleteRead = false;
        var old = load.ReadAsync(_ =>
        {
            obsoleteRead = true;
            return ValueTask.FromResult<string?>("old");
        }, static () => { }, static error => throw error, beforeRead: token => layout.Task.WaitAsync(token));

        Assert(load.IsLoading && load.Result is null && !obsoleteRead, "Pending state is published before starting the tab request");
        var latest = load.ReadAsync(_ =>
        {
            reading.TrySetResult();
            return new(response.Task);
        }, static () => { }, static error => throw error, beforeRead: token => layout.Task.WaitAsync(token));

        await old;
        Assert(!obsoleteRead && !reading.Task.IsCompleted, "A superseded tab never starts a request while awaiting layout");
        layout.SetResult(true);
        await reading.Task;
        Assert(load.IsLoading && load.Result is null, "A slow tab response leaves the selected tab pending");
        response.SetResult("latest");
        await latest;
        Assert(load.Result == "latest" && !load.IsLoading, "Only the latest tab settles after the server returns");
    }

    private static void CoverPreviewEndpoints()
    {
        Verify(new(420, 108, 720, 600), new(48, 36, 280, 280), new(0, 0, 1440, 780),
            "The wide cover frame reaches the thumbnail with both edges aligned");
        Verify(new(51, 64, 238, 198), new(48, 32, 244, 244), new(0, 0, 340, 278),
            "The resized cover uses the compact window's new anchor and scale");
        Verify(new(51, 64, 238, 198), new(48, -74, 244, 244), new(0, 0, 340, 278),
            "A partly scrolled cover keeps its original origin and is clipped by the viewport");
        Assert(!CoverPreviewPose.TryMatch(new(51, 64, 238, 198), new(48, -244, 244, 244),
                   new(0, 0, 340, 278), out _)
               && !CoverPreviewPose.TryMatch(new(51, 64, 0, 198), new(48, 32, 244, 244),
                   new(0, 0, 340, 278), out _),
            "A completely hidden or unmeasured endpoint skips the cover flight");
        return;

        static void Verify(Rect frame, Rect thumbnail, Rect viewport, string message)
        {
            Assert(CoverPreviewPose.TryMatch(frame, thumbnail, viewport, out var pose)
                && Close(frame.X + pose.Translation.X, thumbnail.X)
                && Close(frame.Y + pose.Translation.Y, thumbnail.Y)
                && Close(frame.Width * pose.Scale.X, thumbnail.Width)
                && Close(frame.Height * pose.Scale.Y, thumbnail.Height), message);
        }

        static bool Close(double actual, double expected) => Math.Abs(actual - expected) < .001;
    }

    private static async Task MusicDiscussionScopesAndLifetime()
    {
        var path = Path.Combine(StorageRoot, "music-discussion", "grants.dat");
        var proof = Proof();
        var vote = new McpRequest
        {
            Operation = "manage_music_discussion",
            MusicDiscussion = new() { Action = "vote", CommentPublicId = SyntheticMusicDetails.CommentId, Vote = 1 }
        };
        var play = vote with { MusicDiscussion = new() { Action = "play_timestamp", CommentPublicId = SyntheticMusicDetails.CommentId } };
        await using (var host = await Host.StartAsync(path))
        {
            await using var peer = await host.ConnectAsync(proof);
            var id = peer.Hello.Connection!.Id;
            await host.Approve(id, true, true, true, detailsRead: true, detailsControl: true);
            Assert(!(await peer.Call("get_music_discussion")).Success && !(await peer.Call(vote)).Success && !(await peer.Call(play)).Success,
                "Existing grants never authorize the track discussion");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, discussionControl: true);
            Assert((await peer.Call(vote)) is { Success: true, MusicDiscussion: null },
                "Control performs a scoped action without disclosing comments");
            Assert((await peer.Call(play)) is { Success: true, MusicDiscussion: null } &&
                host.MusicDetailsPage.LastPlayedCommentTimestamp == 1234,
                "The approved action dispatches the loaded comment's exact timestamp without disclosing comments");
            Assert((await peer.Call(vote with { MusicDiscussion = vote.MusicDiscussion! with { Vote = 9 } })).Code == "invalid_arguments",
                "Invalid desired vote is rejected before dispatch");
            Assert((await peer.Call(vote with { MusicDiscussion = vote.MusicDiscussion! with { CommentPublicId = Guid.NewGuid() } })).Code == "comment_unavailable",
                "A comment from another track cannot receive a vote");
            var replies = vote with { MusicDiscussion = new() { Action = "replies", CommentPublicId = SyntheticMusicDetails.CommentId } };
            var up = vote with { MusicDiscussion = new() { Action = "up" } };
            Assert((await peer.Call(replies)) is { Success: true, MusicDiscussion: null }
                && (await peer.Call(replies with { MusicDiscussion = new() { Action = "replies", CommentPublicId = SyntheticMusicDetails.ReplyId } })).Success,
                "The discussion control can open nested replies without exposing a read snapshot");
            Assert((await peer.Call(up with { MusicDiscussion = new() { Action = "up", CommentPublicId = SyntheticMusicDetails.CommentId } })).Code
                == "invalid_arguments", "Moving up cannot be redirected by a supplied comment ID");
            Assert((await peer.Call(up)).Success &&
                host.MusicDetailsPage.ReadDiscussion().ParentCommentPublicId == SyntheticMusicDetails.CommentId,
                "Moving up within nested replies returns to the immediate parent thread");
            Assert((await peer.Call(up)).Success && !(await peer.Call(up)).Success, "Moving up stops at the root list");

            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, discussionRead: true);
            Assert((await peer.Call("get_music_discussion")).MusicDiscussion is { Comments: [{ MyVote: 1 }] },
                "Read consent returns the active track's actual synthetic vote");
            Assert(!(await peer.Call(vote)).Success && !(await peer.Call(up)).Success && !(await peer.Call(play)).Success,
                "Read cannot modify votes, navigate threads, or control playback");
            await host.Ui(() => host.MusicDetailsPage.Active = false);
            Assert((await peer.Call("get_music_discussion")).Code == "page_unavailable", "Leaving the track stops discussion access");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var observed = false;
            try { await host.MusicDetails.ExecuteDiscussionAsync(vote, cancelled.Token); }
            catch (OperationCanceledException) { observed = true; }
            Assert(observed, "Cancellation is observed before dispatch");
        }
        await using var restarted = await Host.StartAsync(path);
        await using var remembered = await restarted.ConnectAsync(proof);
        Assert(remembered.Hello.Connection is { IsRemembered: true, AllowMusicDiscussionRead: true, AllowMusicDiscussionControl: false },
            "Only the approved discussion grant persists after restart");
    }

    private static void WaveformTimestampRoundTrip()
    {
        var duration = TimeSpan.FromSeconds(241.37);
        // The local coordinate includes the scroller offset before submission.
        foreach (var contentX in new[] { 0d, 15.4d, 520.75d, 1210.32d, MusicWaveformTimeline.Width })
        {
            var timestamp = MusicWaveformTimeline.GetTimestamp(contentX, duration);
            var center = MusicWaveformTimeline.GetMarkerLeft(timestamp, duration, 0) + 14;
            Assert(timestamp.HasValue && Math.Abs(center - contentX) < 0.0001,
                "A confirmed timestamp draws the avatar centered on the original selection");
        }
        Assert(MusicWaveformTimeline.GetTimestamp(100d, TimeSpan.Zero) is null,
            "Posting is unavailable until the selected track's duration is known");
        foreach (var width in new[] { 117d, 240d })
        {
            Assert(MusicWaveformTimeline.GetTimestamp(width / 2, duration, width) == TimeSpan.FromTicks(duration.Ticks / 2)
                && MusicWaveformTimeline.GetTimestamp(-8, duration, width) == TimeSpan.Zero
                && MusicWaveformTimeline.GetTimestamp(width + 8, duration, width) == duration,
                "The compact waveform maps its measured midpoint and clamps captured dragging beyond either edge");
        }
        Assert(MusicWaveformTimeline.GetTimestamp(5, duration, 0) is null,
            "An unmeasured waveform cannot accept a pointer seek");
        Assert(new[] { 0d, 5.99d, 6d, 35.99d, 36d, 5.99d, 0d, 1500d, -0.01d }
                .Select(x => MusicWaveformTimeline.GetBarIndex(x, 250))
                .SequenceEqual(new[] { 0, 0, 1, 5, 6, 0, 0, 249, -1 }),
            "Fast forward and backward hover maps directly to its current bar across gaps and edges");
        Assert(MusicWaveformTimeline.GetBarIndex(42, 0) == -1,
            "Hover cannot target a waveform while it is being replaced");
        var playbackBars = new[] { 0d, 0.125d, 0.25d, .4375d, .0625d, 1d, 1.5d, -.3d, double.NaN }
            .Select(ratio => MusicWaveformTimeline.GetPlaybackBar(ratio, 4));
        Assert(playbackBars.SequenceEqual(new (int, double)[]
            { (0, 0), (0, .5), (1, 0), (1, .75), (0, .25), (3, 1), (3, 1), (0, 0), (-1, 0) }) &&
            MusicWaveformTimeline.GetPlaybackBar(.5, 0) == (-1, 0),
            "The decoder clock fills only the current bar between boundaries, including reverse seek, track end, and an empty waveform");
        Assert(new[] { -0.01d, 0d, 1.99d, 2d, 6d, 7.99d, 8d, 528.01d, 7.99d, 1495.99d, 1496d, 1500d, 1500.01d }
                .Select(x => MusicWaveformTimeline.GetHoverBarIndex(x, 250))
                .SequenceEqual(new[] { -1, -1, -1, 0, 0, 0, 1, 87, 0, 248, 249, 249, -1 }),
            "Highlight reaches each visible stroke only after the pointer crosses the leading gap");
        Assert(MusicWaveformTimeline.GetSegmentSpan(0, 10_000, TimeSpan.FromSeconds(20)) == (0d, 750d) &&
                MusicWaveformTimeline.GetSegmentSpan(10_000, 20_001, TimeSpan.FromSeconds(20)) == (750d, 750d) &&
                MusicWaveformTimeline.GetSegmentSpan(900, 800, duration) is null,
            "Structure markers share the seek timeline and clip precisely to the recording");
        Assert(new[] { -1.01, -1.0, 0, 3.0, 6.99, 7.0 }
                .Select(MusicWaveformTimeline.GetBarLane)
                .SequenceEqual(new[] { WaveformBarLane.Seek, WaveformBarLane.None, WaveformBarLane.None,
                    WaveformBarLane.None, WaveformBarLane.None, WaveformBarLane.Comment }),
            "The section lane excludes both bar actions right up to the exact seek and comment edges.");
        var markerTops = Enumerable.Range(0, 5).Select(MusicWaveformTimeline.GetCommentMarkerTop).ToArray();
        var seekLaneEnd = MusicWaveformTimeline.Height * 2 / 3;
        Assert(markerTops.Distinct().Count() == 5 && markerTops.All(top => top - seekLaneEnd >= 6
                && top + MusicWaveformTimeline.MarkerSize <= MusicWaveformTimeline.Height),
            "Five coincident comments keep distinct hit targets inside the comment lane with a six-unit top gap.");
        var author = Guid.NewGuid();
        Assert(MusicWaveformTimeline.IsOwnComment(author, author) &&
                !MusicWaveformTimeline.IsOwnComment(author, Guid.NewGuid()) &&
                !MusicWaveformTimeline.IsOwnComment(author, null) &&
                !MusicWaveformTimeline.IsOwnComment(Guid.Empty, Guid.Empty),
            "Only a signed-in account matching the stored author marks a comment as its own");
    }

    private static async Task TrackStoryActionHonorsCancellationAsync()
    {
        var page = new SyntheticMusicDetails();
        var service = new McpMusicDetailsService(() => page);
        var command = new McpRequest
        {
            Operation = "set_music_details",
            MusicDetails = new() { TrackStory = SyntheticMusicDetails.StoryId.ToString("D") }
        };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = false;
        try { await service.ExecuteAsync(command, cancellation.Token); }
        catch (OperationCanceledException) { canceled = true; }
        Assert(canceled && page.ReadState().TrackStories?.OpenStoryPublicId is null,
            "A canceled track story command cannot open a viewer or record a view");
    }

    private static async Task RelatedTrackStateFollowsSelectionAsync()
    {
        var page = new SyntheticMusicDetails();
        var original = page.ReadState().MusicPublicId;
        var service = new McpMusicDetailsService(() => page.Active ? page : null);
        var command = new McpRequest
        {
            Operation = "set_music_details",
            MusicDetails = new() { TrackRelated = SyntheticMusicDetails.RelatedId.ToString("D") }
        };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = false;
        try { await service.ExecuteAsync(command, cancellation.Token); }
        catch (OperationCanceledException) { canceled = true; }
        Assert(canceled && page.ReadState().MusicPublicId == original,
            "A canceled related-track action leaves the existing track selected");

        var applied = await service.ExecuteAsync(command, default);
        Assert(applied.Success && applied.MusicDetails?.MusicPublicId == SyntheticMusicDetails.RelatedId &&
            service.Execute(new() { Operation = "get_music_details" }, default).MusicDetails?.MusicPublicId == SyntheticMusicDetails.RelatedId,
            "Both related-track readback and subsequent reads identify the newly selected track on the same page");

        foreach (var section in new[] { "album", "artists", "comments" })
        {
            await service.ExecuteAsync(command with { MusicDetails = new() { TrackRelated = section } }, default);
            page.DetailsTabFailed = true;
            var retry = command with { MusicDetails = new() { TrackRelated = "retry" } };
            Assert((await service.ExecuteAsync(retry, default)).MusicDetails?.Related is { Failed: false, Section: var active } &&
                active == section && !(await service.ExecuteAsync(retry, default)).Success,
                "Retry refreshes only the selected failed tab and becomes unavailable after success");
        }

        page.Active = false;
        Assert((await service.ExecuteAsync(command, default)).Code == "page_unavailable",
            "A related-track action cannot reopen details after its surface has closed");
    }

    private sealed class SyntheticMusicDetails : IMcpMusicDetailsPage
    {
        public McpFloatingPlayerCorner? FloatingPlayerCorner { get; set; }
        internal static readonly Guid StoryId = Guid.NewGuid();
        internal static readonly Guid RelatedId = Guid.NewGuid();
        private string _related = "album";
        internal bool DetailsTabFailed { get; set; }
        private Guid? _openStory;
        private bool _storyRetryNeeded = true, _addStoryPreview;
        internal static readonly Guid ContributorId = Guid.Parse("da15f7a4-d68e-4e75-9432-89a40981338e");
        internal Guid? OpenedContributor { get; private set; }
        private string? _mode;
        private string _period = "monthly";
        private string? _insightPanel;
        public static readonly Guid CommentId = Guid.NewGuid();
        private Guid _id = Guid.NewGuid();
        public bool Active { get; set; } = true;
        public bool HasCover { get; set; }
        public string Language { get; set; } = "fa-IR";
        public bool CoverOpen { get; private set; }
        public string RepeatMode { get; private set; } = "off";
        public bool RepeatEnabled => RepeatMode == "one";
        public bool Loading { get; set; }
        public bool LoadFailed { get; set; }
        public bool HeadphonesAttached { get; set; }
        public string? AirPodsConnection { get; set; }
        public bool XboxAttached { get; set; }
        public bool? DeviceIsCharging { get; set; }
        public bool? CaseIsCharging { get; set; }
        public bool CaseChargeLastKnown { get; set; } = true;
        public bool NoiseCancellation { get; private set; }
        public string? NoiseWearRequirement { get; set; }
        public bool AudioCommandPending { get; set; }
        public bool RightBatteryUnavailable { get; set; }
        public bool Downloaded { get; private set; }
        public string? Audience { get; private set; }
        public Guid? Preview { get; private set; }
        internal long? LastPlayedCommentTimestamp { get; private set; }
        private int _discussionVote;
        private int _discussionDepth;
        internal static readonly Guid ReplyId = Guid.NewGuid();
        private static readonly Guid NestedReplyId = Guid.NewGuid();
        public bool SpatialAudio { get; private set; }

        public McpMusicDiscussionState ReadDiscussion()
        {
            var (parent, visible) = _discussionDepth switch
            {
                2 => ((Guid?)ReplyId, NestedReplyId),
                1 => ((Guid?)CommentId, ReplyId),
                _ => ((Guid?)null, CommentId)
            };
            return new(_id, true, "newest", parent, false, false,
                [new(visible, "Synthetic comment", "Synthetic author", "Windows", 1234, _discussionVote, 0, _discussionVote, 0, null, [])]);
        }

        public Task<McpResponse> ExecuteDiscussionAsync(McpMusicDiscussionRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            switch (request.Action)
            {
                case "replies" when _discussionDepth < 2 && request.CommentPublicId == (_discussionDepth == 0 ? CommentId : ReplyId):
                    _discussionDepth++;
                    break;
                case "up" when _discussionDepth > 0:
                    _discussionDepth--;
                    break;
                case "vote" when request.CommentPublicId == CommentId && _discussionDepth == 0:
                    _discussionVote = request.Vote!.Value;
                    break;
                case "play_timestamp" when ReadDiscussion().Comments is [var row] && row.PublicId == request.CommentPublicId:
                    LastPlayedCommentTimestamp = row.TimestampMilliseconds;
                    break;
                default:
                    return Task.FromResult(new McpResponse { Code = "comment_unavailable" });
            }
            return Task.FromResult(new McpResponse { Success = true, Code = "ok" });
        }

        public McpMusicDetailsState ReadState() => new()
        {
            MusicPublicId = _id,
            CanPlayPrevious = QueuePosition > 0, CanPlayNext = QueuePosition == 0,
            VoiceVariants = [new(VoiceId, "Demo voice")],
            LyricTranslations = [new(VoiceId, "English")],
            SelectedLyricTranslationPublicId = SelectedLyricId,
            SelectedVoiceVariantPublicId = SelectedVoiceId, Title = "Synthetic track", Duration = "3:00",
            LyricLineCount = Loading ? 0 : 4, ActiveLyricLineOrder = Loading ? null : 1,
            LyricHeader = Loading ? null : new(1, 0, [new(0, "مَ", 2010)])
            {
                ActiveWordIndex = 0, Words = [new(0, "مَن", 2000)]
            },
            MetadataLoading = Loading, WaveformLoading = Loading,
            WaveformStructureLoading = Loading,
            WaveformStructures = Loading ? [] : [new("chorus", "ترجیع‌بند", 68520, 89250)],
            WaveformCommentsLoading = Loading, MetadataLoadFailed = LoadFailed,
            AudiencePopup = Audience, ViewsCount = 15, OnlineViewersCount = 4, LiveListenerCount = 2,
            Language = Language, PlaybackDeviceListReady = true, PlaybackDeviceCount = 2, PlaybackDeviceSelected = true,
            PlaybackDeviceVolume = 0, PlaybackDeviceSilent = true, MusicVideoAvailable = true,
            RgbBrightnessPercent = 100, RgbPauseColorActive = true,
            PlaybackDeviceLeftBatteryPercent = HeadphonesAttached ? (byte)0 : null,
            PlaybackDeviceBatteryPercent = XboxAttached ? (byte)82 : null,
            PlaybackDeviceIsCharging = XboxAttached ? DeviceIsCharging : null,
            PlaybackDeviceRightBatteryPercent = HeadphonesAttached && !RightBatteryUnavailable ? (byte)78 : null,
            PlaybackDeviceHasSeparateEarbudBatteries = HeadphonesAttached,
            LeftEarbud = HeadphonesAttached ? new(0, "InCase", 4.3, 35.9) { IsCharging = true } : null,
            RightEarbud = HeadphonesAttached ? new(RightBatteryUnavailable ? null : (byte)78, "Wearing", null, null) { IsCharging = false } : null,
            EarbudCaseCharge = HeadphonesAttached ? (byte)98 : null,
            EarbudCaseChargeLastKnown = HeadphonesAttached && CaseChargeLastKnown,
            EarbudCaseIsCharging = HeadphonesAttached ? CaseIsCharging : null,
            EarbudNoiseCancellation = HeadphonesAttached ? NoiseCancellation : null,
            CanEnableEarbudNoiseCancellation = HeadphonesAttached && NoiseWearRequirement is null && !AudioCommandPending,
            EarbudNoiseCancellationWearRequirement = NoiseWearRequirement,
            EarbudNoiseCancellationPending = AudioCommandPending,
            EarbudSpatialAudioAvailable = HeadphonesAttached,
            AirPodsControlsConnection = AirPodsConnection,
            EarbudSpatialAudioEnabled = SpatialAudio,
            PlaybackAccessoryModel = HeadphonesAttached ? "Buds3" : null,
            PlaybackAccessoryFinish = HeadphonesAttached ? "Buds3White" : null,
            PlaybackDeviceSwitchPending = AudioCommandPending,
            PlaybackDeviceVolumeChangePending = AudioCommandPending,
            PlaybackDeviceSignalDbm = HeadphonesAttached ? -68 : null,
            TrackDownloaded = Downloaded,
            CoverAvailable = HasCover, CoverOpen = CoverOpen, RepeatEnabled = RepeatEnabled, RepeatMode = RepeatMode,
            FloatingPlayerCorner = FloatingPlayerCorner,
            ContributorCount = 1, ContributorsWithPortrait = 1, ContributorPublicIds = [ContributorId],
            Contributors = [new(ContributorId, [new(Guid.Empty, "Lead vocals"), new(Guid.Empty, "Composer")])],
            CanSeekPlayback = Active && !Loading && !CoverOpen, PlaybackPositionInMilliseconds = _playheadMilliseconds,
            HeadsetListeningMode = _mode,
            Insights = new(_period, _insightPanel, false, false, 3, 8, 2, [new(DateTimeOffset.UnixEpoch, 3)])
            {
                CommentsStatus = new(false, false), PulseStatus = new(false, false),
                Replies = 1, Listeners = 5, PulseSampleCount = 0,
                PlaylistCount = DestinationsAvailable ? 2 : 0,
                RecentPlaylists = DestinationsAvailable ? [new(LatestPlaylistId, "Latest fixture", DateTimeOffset.UnixEpoch),
                    new(SecondPlaylistId, "Earlier fixture", DateTimeOffset.UnixEpoch.AddDays(-1))] : [],
                LatestPlaylist = DestinationsAvailable ? new(LatestPlaylistId, "Latest fixture", DateTimeOffset.UnixEpoch) : null
            },
            MixerAvailable = true, MixerEnabled = true, MixerActive = true, MixerBalance = 100, WaveformCommentCount = 1,
            WaveformCommentPublicIds = [CommentId], WaveformCommentPreviewPublicId = Preview,
            TrackStories = new(false, _storyRetryNeeded, [StoryId], _openStory, _addStoryPreview),
            Related = new(_related, true, false, DetailsTabFailed, _related == "comments" ? [] : [RelatedId])
        };

        public Task<bool> ApplyTrackRelatedAsync(string action, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (action is "album" or "artists" or "comments")
            {
                _related = action;
                return Task.FromResult(true);
            }
            if (action == "retry")
            {
                if (!DetailsTabFailed) return Task.FromResult(false);
                DetailsTabFailed = false;
                return Task.FromResult(true);
            }
            if (action != RelatedId.ToString("D")) return Task.FromResult(false);
            _id = RelatedId;
            return Task.FromResult(true);
        }

        public Task<bool> ApplyTrackStoryAsync(string action, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            switch (action)
            {
                case "closed": _openStory = null; _addStoryPreview = false; break;
                case "add": _openStory = null; _addStoryPreview = true; break;
                case "retry" when _storyRetryNeeded: _storyRetryNeeded = false; break;
                default:
                    if (action != StoryId.ToString("D")) return Task.FromResult(false);
                    _openStory = StoryId;
                    _addStoryPreview = false;
                    break;
            }
            return Task.FromResult(true);
        }

        public bool SetCoverOpen(bool open)
        {
            if (open && !HasCover) return false;
            CoverOpen = open;
            return true;
        }

        public void SetRepeatEnabled(bool enabled) => SetRepeatMode(enabled ? "one" : "off");
        public void SetRepeatMode(string mode) => RepeatMode = mode;
        internal static readonly Guid SecondPlaylistId = Guid.NewGuid();

        public bool OpenRecentPlaylist(Guid id)
        {
            if (!DestinationsAvailable || (id != LatestPlaylistId && id != SecondPlaylistId)) return false;
            OpenedLatestPlaylist = id;
            return true;
        }

        internal static readonly Guid LatestPlaylistId = Guid.NewGuid();
        internal Guid? OpenedLatestPlaylist { get; private set; }
        internal bool OpenedMusicVideo { get; private set; }
        internal bool DestinationsAvailable { get; set; } = true;

        internal static readonly Guid ReactionId = new("dddb93a5-815d-4c36-aeb0-39f26050eaaa");
        internal bool ReactionSelected { get; private set; }

        public Task<bool> ToggleReactionAsync(Guid id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!DestinationsAvailable || id != ReactionId) return Task.FromResult(false);
            ReactionSelected = !ReactionSelected;
            return Task.FromResult(true);
        }

        internal string? LastShareAction { get; private set; }

        public bool ApplyShareAction(string action)
        {
            if (!DestinationsAvailable) return false;
            LastShareAction = action;
            return true;
        }

        public bool SetInsightPanel(string panel)
        {
            if (panel is "open_latest_playlist" or "open_music_video")
            {
                if (!DestinationsAvailable) return false;
                if (panel == "open_latest_playlist") OpenedLatestPlaylist = LatestPlaylistId;
                else OpenedMusicVideo = true;
                return true;
            }
            _insightPanel = panel == "closed" ? null : panel;
            return true;
        }

        public bool SetInsightPeriod(string period)
        {
            _period = period;
            return true;
        }
        public bool OpenContributor(Guid id)
        {
            if (id != ContributorId) return false;
            OpenedContributor = id;
            return true;
        }

        public Task<bool> SetHeadsetListeningModeAsync(string mode, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!HeadphonesAttached) return Task.FromResult(false);
            _mode = mode;
            return Task.FromResult(true);
        }
        public Task<bool> SetHeadsetNoiseCancellationAsync(bool enabled, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!HeadphonesAttached || (enabled && NoiseWearRequirement is not null)) return Task.FromResult(false);
            NoiseCancellation = enabled;
            return Task.FromResult(true);
        }

        public Task<bool> SetHeadsetSpatialAudioAsync(bool enabled, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!HeadphonesAttached) return Task.FromResult(false);
            SpatialAudio = enabled;
            return Task.FromResult(true);
        }

        public Task<bool> ApplyDownloadActionAsync(string action, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (action == "download") Downloaded = true;
            return Task.FromResult(Downloaded);
        }

        public bool SetAudience(string view)
        {
            Audience = view == "closed" ? null : view;
            return true;
        }

        private int _playheadMilliseconds;

        internal static readonly Guid VoiceId = Guid.NewGuid();
        internal Guid? SelectedVoiceId { get; private set; }

        internal int QueuePosition { get; private set; }

        public Task<bool> StepQueueAsync(bool forward)
        {
            if (!Active || (forward ? QueuePosition != 0 : QueuePosition != 1))
                return Task.FromResult(false);
            QueuePosition += forward ? 1 : -1;
            return Task.FromResult(true);
        }

        private Guid? SelectedLyricId { get; set; }

        public Task<bool> SelectLyricTranslationAsync(Guid musicId, Guid? lyricId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (musicId != ReadState().MusicPublicId || lyricId.HasValue && lyricId != VoiceId)
                return Task.FromResult(false);
            SelectedLyricId = lyricId;
            return Task.FromResult(true);
        }

        public Task<bool> SelectVoiceVariantAsync(Guid musicId, Guid? variantId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Active || _id != musicId || (variantId.HasValue && variantId != VoiceId)) return Task.FromResult(false);
            SelectedVoiceId = variantId;
            return Task.FromResult(true);
        }

        public bool SeekPlaybackPosition(Guid musicPublicId, int positionInMilliseconds)
        {
            if (!Active || Loading || CoverOpen || _id != musicPublicId || positionInMilliseconds is < 0 or > 180000)
                return false;
            _playheadMilliseconds = positionInMilliseconds;
            return true;
        }

        internal int? LastPlayedArchiveLine { get; private set; }

        public Task<bool> PlayLyricLineAsync(Guid track, int order, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Active || Loading || track != _id || order != 1) return Task.FromResult(false);
            LastPlayedArchiveLine = order;
            return Task.FromResult(true);
        }

        internal int? LastPlayedLyricWord { get; private set; }

        public Task<bool> PlayLyricWordAsync(Guid musicPublicId, int lineOrder, int wordIndex, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Active || Loading || musicPublicId != _id || lineOrder != 1 || wordIndex != 0)
                return Task.FromResult(false);
            LastPlayedLyricWord = 2000;
            return Task.FromResult(true);
        }

        internal int? LastPlayedLyricLetter { get; private set; }

        public Task<bool> PlayLyricLetterAsync(Guid musicPublicId, int lineOrder, int letterIndex, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Active || Loading || musicPublicId != _id || lineOrder != 1 || letterIndex != 0)
                return Task.FromResult(false);
            LastPlayedLyricLetter = 2010;
            return Task.FromResult(true);
        }

        internal int? LastPlayedSectionStart { get; private set; }

        public Task<bool> PlayWaveformStructureAsync(Guid musicPublicId, int startTimeInMilliseconds, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Active || Loading || musicPublicId != _id || startTimeInMilliseconds != 68520)
                return Task.FromResult(false);
            LastPlayedSectionStart = startTimeInMilliseconds;
            return Task.FromResult(true);
        }

        public bool SetWaveformCommentPreview(Guid? commentPublicId)
        {
            if (commentPublicId is not null && commentPublicId != CommentId) return false;
            Preview = commentPublicId;
            return true;
        }
    }
}
