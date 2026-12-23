using System;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Mcp.Contracts;

namespace Mizon.Windows.Integrations.Mcp;

internal interface IMcpMusicDetailsPage
{
    McpMusicDetailsState ReadState();
    bool SetCoverOpen(bool open);
    bool SeekPlaybackPosition(Guid musicPublicId, int positionInMilliseconds);
    Task<bool> SelectLyricTranslationAsync(Guid musicId, Guid? lyricId, CancellationToken token) => Task.FromResult(false);
    Task<bool> SelectVoiceVariantAsync(Guid musicId, Guid? variantId, CancellationToken token) => Task.FromResult(false);
    Task<bool> StepQueueAsync(bool forward) => Task.FromResult(false);
    void SetRepeatMode(string mode) => SetRepeatEnabled(mode == "one");
    void SetRepeatEnabled(bool enabled);
    bool SetAudience(string view);
    bool SetWaveformCommentPreview(Guid? commentPublicId);
    Task<bool> PlayLyricWordAsync(Guid musicPublicId, int lineOrder, int wordIndex, CancellationToken token);
    Task<bool> PlayLyricLetterAsync(Guid musicPublicId, int lineOrder, int letterIndex, CancellationToken token);
    Task<bool> PlayWaveformStructureAsync(Guid musicPublicId, int startTimeInMilliseconds, CancellationToken token);
    Task<bool> ApplyDownloadActionAsync(string action, CancellationToken token) => Task.FromResult(false);
    Task<bool> SetHeadsetNoiseCancellationAsync(bool enabled, CancellationToken token) => Task.FromResult(false);
    Task<bool> SetHeadsetSpatialAudioAsync(bool enabled, CancellationToken token) => Task.FromResult(false);
    bool OpenContributor(Guid id) => false;
    Task<bool> PlayLyricLineAsync(Guid track, int order, CancellationToken token) => Task.FromResult(false);
    bool OpenRecentPlaylist(Guid id) => false;
    Task<bool> ToggleReactionAsync(Guid id, CancellationToken token) => Task.FromResult(false);
    bool ApplyShareAction(string action) => false;
    bool SetInsightPanel(string panel) => false;
    bool SetInsightPeriod(string period) => false;
    Task<bool> ApplyTrackStoryAsync(string action, CancellationToken token) => Task.FromResult(false);
    Task<bool> ApplyTrackRelatedAsync(string action, CancellationToken token) => Task.FromResult(false);
    Task<bool> SetHeadsetListeningModeAsync(string mode, CancellationToken token) => Task.FromResult(false);
    McpMusicDiscussionState? ReadDiscussion() => null;
    Task<McpResponse> ExecuteDiscussionAsync(McpMusicDiscussionRequest request, CancellationToken token) =>
        Task.FromResult(new McpResponse { Code = "discussion_unavailable", Message = "The active track discussion is unavailable." });
}

internal interface IMcpAlbumDetailsPage
{
    McpAlbumState ReadAlbum();
    Task<bool> ApplyAlbumActionAsync(string action, CancellationToken token);
}

// Called only by the authorized UI dispatcher for the displayed music details surface.
internal sealed class McpMusicDetailsService(Func<IMcpMusicDetailsPage?> getPage, Func<IMcpAlbumDetailsPage?>? getAlbum = null)
{
    internal async Task<McpResponse> ExecuteDiscussionAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Form is not null || request.Page is not null || request.Language is not null || request.Navigation is not null ||
            request.Appearance is not null || request.MusicHome is not null || request.Vpn is not null || request.FullScreen is not null ||
            request.GamepadAction is not null || request.PersonProfile is not null || request.MusicDetails is not null)
            return new() { Code = "invalid_arguments", Message = "Specify only one track discussion action." };
        if (request.Operation == "get_music_discussion" && request.MusicDiscussion is null)
        {
            return getPage()?.ReadDiscussion() is { } state
                ? new() { Success = true, Code = "ok", Message = "Active track discussion.", MusicDiscussion = state }
                : new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        }
        if (request.Operation != "manage_music_discussion" || request.MusicDiscussion is not { } command || !command.IsValid())
            return new() { Code = "invalid_arguments", Message = "Specify one supported track discussion action." };

        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };

        var result = await page.ExecuteDiscussionAsync(command, token);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(page, getPage()))
            return result with { MusicDiscussion = null };
        return result with { MusicDiscussion = result.MusicDiscussion ?? page.ReadDiscussion() };
    }

    internal async Task<McpResponse> ExecuteAsync(McpRequest request, CancellationToken token)
    {
        if (request.Operation == "get_music_details" && request.MusicDetails is null &&
            !HasUnrelatedArguments(request) && getAlbum?.Invoke() is { } album)
        {
            token.ThrowIfCancellationRequested();
            return new() { Success = true, Code = "ok", Message = "Active music album.",
                MusicDetails = new() { Album = album.ReadAlbum() } };
        }
        if (request.MusicDetails is { AlbumAction: { } albumSelection } albumAction)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
                albumAction != new McpMusicDetailsRequest { AlbumAction = albumSelection } ||
                (albumSelection is not ("next" or "previous" or "retry") && !Guid.TryParseExact(albumSelection, "D", out _)))
                return Invalid();
            if (getAlbum?.Invoke() is not { } target || !await target.ApplyAlbumActionAsync(albumSelection, token))
                return new() { Code = "album_action_unavailable", Message = "This action is unavailable on the active album." };
            token.ThrowIfCancellationRequested();
            return new() { Success = true, Code = "ok", Message = "Applied the album action." };
        }
        if (request.MusicDetails is { RepeatMode: { } mode } repeat)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
                mode is not ("off" or "one" or "all") || repeat != new McpMusicDetailsRequest { RepeatMode = mode })
                return Invalid();
            if (getPage() is not { } target)
                return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
            target.SetRepeatMode(mode);
            return new() { Success = true, Code = "ok", Message = "Updated track repeat mode.",
                MusicDetails = ReferenceEquals(target, getPage()) ? target.ReadState() : null };
        }
        if (request.MusicDetails is { QueueStep: { } step } queue)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
                step is not ("previous" or "next") || queue != new McpMusicDetailsRequest { QueueStep = step })
                return Invalid();
            if (getPage() is not { } target || !await target.StepQueueAsync(step == "next"))
                return new() { Code = "queue_step_unavailable", Message = "No playlist track is available in that direction." };
            token.ThrowIfCancellationRequested();
            return new() { Success = true, Code = "ok", Message = "Changed the active playlist track." };
        }
        if (request.MusicDetails is { PlayLyricLine: { } line } action)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || line.MusicPublicId == Guid.Empty ||
                line.LineOrder < 0 || action != new McpMusicDetailsRequest { PlayLyricLine = line })
                return Invalid();
            if (getPage() is not { } target || !await target.PlayLyricLineAsync(line.MusicPublicId, line.LineOrder, token))
                return new() { Code = "lyric_line_unavailable", Message = "This lyric line is unavailable on the active track." };
            token.ThrowIfCancellationRequested();
            return new() { Success = true, Code = "ok", Message = "Selected the lyric line for playback." };
        }
        if (request.MusicDetails is { SelectLyricTranslation: { } choice } translation)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
                choice.MusicPublicId == Guid.Empty || choice.LyricPublicId == Guid.Empty ||
                translation != new McpMusicDetailsRequest { SelectLyricTranslation = choice })
                return Invalid();
            if (getPage() is not { } target || target.ReadState().MusicPublicId != choice.MusicPublicId ||
                !await target.SelectLyricTranslationAsync(choice.MusicPublicId, choice.LyricPublicId, token))
                return new() { Code = "lyric_translation_unavailable", Message = "This translation is unavailable on the active track." };
            token.ThrowIfCancellationRequested();
            var state = ReferenceEquals(target, getPage()) ? target.ReadState() : null;
            return new() { Success = true, Code = "ok", Message = "Updated the lyric translation.",
                MusicDetails = state?.MusicPublicId == choice.MusicPublicId ? state : null };
        }

        if (request.MusicDetails is { SelectVoiceVariant: { } selection } voice)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
                selection.MusicPublicId == Guid.Empty || selection.VariantPublicId == Guid.Empty ||
                voice != new McpMusicDetailsRequest { SelectVoiceVariant = selection })
                return Invalid();
            if (getPage() is not { } target || target.ReadState().MusicPublicId != selection.MusicPublicId ||
                !await target.SelectVoiceVariantAsync(selection.MusicPublicId, selection.VariantPublicId, token))
                return new() { Code = "voice_unavailable", Message = "This voice is unavailable on the active track." };
            token.ThrowIfCancellationRequested();
            var state = ReferenceEquals(target, getPage()) ? target.ReadState() : null;
            return new() { Success = true, Code = "ok", Message = "Updated the track voice.",
                MusicDetails = state?.MusicPublicId == selection.MusicPublicId ? state : null };
        }
        if (request.MusicDetails?.SeekPlaybackPosition is not null)
            return Execute(request, token);
        if (request.MusicDetails is { PlayLyricLetter: not null } or { PlayLyricWord: not null })
            return await ExecuteLyricSelectionAsync(request, token);
        if (request.MusicDetails?.PlayWaveformStructure is not null)
            return await ExecuteWaveformStructureAsync(request, token);
        if (request.MusicDetails is { OpenPlaylistPublicId: Guid playlist } playlistAction)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || playlist == Guid.Empty ||
                playlistAction != new McpMusicDetailsRequest { OpenPlaylistPublicId = playlist })
                return Invalid();

            return getPage()?.OpenRecentPlaylist(playlist) == true
                ? new() { Success = true, Code = "ok", Message = "Opened the playlist from the active track." }
                : new() { Code = "playlist_unavailable", Message = "This playlist is unavailable on the active track." };
        }
        if (request.MusicDetails is { ReactionTypePublicId: Guid reaction } reactionAction)
        {
            token.ThrowIfCancellationRequested();
            if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || reaction == Guid.Empty ||
                reactionAction != new McpMusicDetailsRequest { ReactionTypePublicId = reaction })
                return Invalid();

            if (getPage() is not { } target ||
                !await target.ToggleReactionAsync(reaction, token))
                return new() { Code = "reaction_unavailable", Message = "This reaction is unavailable on the active track." };
            token.ThrowIfCancellationRequested();
            return new() { Success = true, Code = "ok", Message = "Updated the track reaction." };
        }
        if (request.MusicDetails is { TrackStory: not null } or { TrackRelated: not null })
            return await ExecuteTrackSectionAsync(request, token);
        if (request.Operation is "set_headset_noise_cancellation" or "set_headset_spatial_audio")
            return await SetHeadsetActionAsync(request, token);
        if (request.MusicDetails is { NoiseCancellation: not null } or { SpatialAudio: not null } or { ListeningMode: not null }) return Invalid();
        if (request.MusicDetails?.DownloadAction is null) return Execute(request, token);
        token.ThrowIfCancellationRequested();
        if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) ||
            request.MusicDetails is not { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, ContributorPublicId: null,
                InsightPeriod: null, InsightPanel: null,
                ShareAction: null, DownloadAction: "download" or "show_in_folder" } command)
            return Invalid();
        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };

        var track = page.ReadState().MusicPublicId;
        var completed = await page.ApplyDownloadActionAsync(command.DownloadAction, token);
        token.ThrowIfCancellationRequested();
        if (!completed) return new() { Code = "download_unavailable", Message = "The track file is unavailable." };
        var snapshot = ReferenceEquals(page, getPage()) ? page.ReadState() : null;
        return new()
        {
            Success = true, Code = "ok", Message = "Track download action completed.",
            MusicDetails = snapshot?.MusicPublicId == track ? snapshot : null
        };
    }

    private async Task<McpResponse> ExecuteLyricSelectionAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || request.MusicDetails is not
            { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, DownloadAction: null, ShareAction: null,
              ContributorPublicId: null, InsightPanel: null, InsightPeriod: null, NoiseCancellation: null,
              ListeningMode: null, SpatialAudio: null, TrackStory: null, TrackRelated: null,
              PlayWaveformStructure: null } selection)
            return Invalid();

        var (track, order, index) = selection switch
        {
            { PlayLyricWord: { } word, PlayLyricLetter: null } => (word.MusicPublicId, word.LineOrder, word.WordIndex),
            { PlayLyricLetter: { } letter, PlayLyricWord: null } => (letter.MusicPublicId, letter.LineOrder, letter.LetterIndex),
            _ => (Guid.Empty, (int?)null, (int?)null)
        };
        if (track == Guid.Empty || order is not int line || line < 0 || index is not int selectedIndex || selectedIndex < 0)
            return Invalid();

        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        var seekWord = selection.PlayLyricWord is not null;
        var played = seekWord
            ? await page.PlayLyricWordAsync(track, line, selectedIndex, token)
            : await page.PlayLyricLetterAsync(track, line, selectedIndex, token);
        token.ThrowIfCancellationRequested();
        if (!played)
            return seekWord
                ? new() { Code = "lyric_word_unavailable", Message = "This word is unavailable in the active lyric header." }
                : new() { Code = "lyric_letter_unavailable", Message = "This letter is unavailable in the active lyric header." };

        var state = ReferenceEquals(page, getPage()) ? page.ReadState() : null;
        return new()
        {
            Success = true, Code = "ok", Message = seekWord ? "Playing from the start of the selected word." : "Playing from the selected lyric letter.",
            MusicDetails = state?.MusicPublicId == track ? state : null
        };
    }

    private async Task<McpResponse> ExecuteWaveformStructureAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || request.MusicDetails is not
            { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, DownloadAction: null, ShareAction: null,
              ContributorPublicId: null, InsightPanel: null, InsightPeriod: null, NoiseCancellation: null,
              ListeningMode: null, SpatialAudio: null, TrackStory: null, TrackRelated: null,
              PlayWaveformStructure: { } selection } ||
            selection.MusicPublicId == Guid.Empty || selection.StartTimeInMilliseconds is not int start || start < 0)
            return Invalid();

        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        var track = selection.MusicPublicId;
        var played = await page.PlayWaveformStructureAsync(track, start, token);
        token.ThrowIfCancellationRequested();
        if (!played)
            return new() { Code = "waveform_structure_unavailable", Message = "This section is unavailable on the active track." };

        var state = ReferenceEquals(page, getPage()) ? page.ReadState() : null;
        return new()
        {
            Success = true, Code = "ok", Message = "Playing from the selected section.",
            MusicDetails = state?.MusicPublicId == track ? state : null
        };
    }

    private async Task<McpResponse> ExecuteTrackSectionAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Operation != "set_music_details" || HasUnrelatedArguments(request) || request.MusicDetails is not
            { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, DownloadAction: null, ShareAction: null,
              ContributorPublicId: null, InsightPeriod: null, InsightPanel: null, NoiseCancellation: null, ListeningMode: null, SpatialAudio: null } command)
            return Invalid();
        var story = command.TrackStory is not null;
        var action = story && command.TrackRelated is null ? command.TrackStory : !story ? command.TrackRelated : null;
        if (action is null || !(story ? McpMusicDetailsRequest.IsTrackStoryAction(action) : McpMusicDetailsRequest.IsTrackRelatedAction(action)))
            return Invalid();
        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        var track = page.ReadState().MusicPublicId;
        var applied = story ? await page.ApplyTrackStoryAsync(action, token) : await page.ApplyTrackRelatedAsync(action, token);
        token.ThrowIfCancellationRequested();
        if (!applied)
            return story
                ? new() { Code = "story_unavailable", Message = "The story action is unavailable on the active track." }
                : new() { Code = "related_unavailable", Message = "The section or track is unavailable on the active page." };

        var expectedTrack = !story && Guid.TryParseExact(action, "D", out var relatedTrack) ? relatedTrack : track;
        var state = ReferenceEquals(page, getPage()) ? page.ReadState() : null;
        return new() { Success = true, Code = "ok", Message = "Updated track details.", MusicDetails = state?.MusicPublicId == expectedTrack ? state : null };
    }

    private async Task<McpResponse> SetHeadsetActionAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (HasUnrelatedArguments(request) || request.MusicDetails is not
            { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, DownloadAction: null, ShareAction: null, ContributorPublicId: null,
                InsightPeriod: null, InsightPanel: null } action)
            return Invalid();
        var spatial = request.Operation == "set_headset_spatial_audio";
        if (!spatial && action is { NoiseCancellation: null, SpatialAudio: null, ListeningMode: "off" or "noise_cancellation" or "transparency" or "adaptive" })
        {
            if (getPage() is not { } listeningPage)
                return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
            var confirmed = await listeningPage.SetHeadsetListeningModeAsync(action.ListeningMode, token);
            token.ThrowIfCancellationRequested();
            return confirmed
                ? new() { Success = true, Code = "ok", Message = "The headset confirmed the requested listening mode." }
                : new() { Code = "headset_unavailable", Message = "The selected headset did not confirm the requested listening mode." };
        }
        if (action.ListeningMode is not null) return Invalid();
        var desired = spatial && action.NoiseCancellation is null ? action.SpatialAudio :
            !spatial && action.SpatialAudio is null ? action.NoiseCancellation : null;
        if (desired is not bool enabled) return Invalid();
        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        var applied = spatial ? await page.SetHeadsetSpatialAudioAsync(enabled, token) :
            await page.SetHeadsetNoiseCancellationAsync(enabled, token);
        token.ThrowIfCancellationRequested();
        if (spatial)
            return applied
                ? new() { Success = true, Code = "ok", Message = "Applied head-tracked playback state.", MusicDetails = ReferenceEquals(page, getPage()) ? page.ReadState() : null }
                : new() { Code = "spatial_audio_unavailable", Message = "Open the playback device picker with a supported headset and an available head-motion sensor." };
        return applied
            ? new() { Success = true, Code = "ok", Message = "The headset confirmed the requested noise cancellation state." }
            : new() { Code = "headset_unavailable", Message = "The selected headset did not confirm the requested state. Open the playback device picker with a supported headset selected." };
    }

    internal McpResponse Execute(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (getPage() is not { } page)
            return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };

        if (HasUnrelatedArguments(request) || request.MusicDetails is { PlayLyricLine: not null } or { OpenPlaylistPublicId: not null } or { ReactionTypePublicId: not null } or { DownloadAction: not null } or { PlayWaveformStructure: not null } or { PlayLyricLetter: not null } or { PlayLyricWord: not null } or
            { NoiseCancellation: not null } or { SpatialAudio: not null } or { ListeningMode: not null } or { TrackStory: not null } or { TrackRelated: not null })
            return Invalid();

        if (request.MusicDetails is { ShareAction: not null } share)
        {
            if (request.Operation != "set_music_details" ||
                share is not { ShareAction: "copy_link" or "open_windows_share", RepeatEnabled: null,
                    CoverOpen: null, Audience: null, WaveformComment: null, ContributorPublicId: null,
                    InsightPanel: null, InsightPeriod: null, SeekPlaybackPosition: null })
                return Invalid();

            return page.ApplyShareAction(share.ShareAction)
                ? new() { Success = true, Code = "ok", Message = "Applied the track link action." }
                : new() { Code = "track_share_unavailable", Message = "The track link action is unavailable." };
        }

        if (request.MusicDetails is { SeekPlaybackPosition: { } selection } seek)
        {
            if (request.Operation != "set_music_details" || selection.MusicPublicId == Guid.Empty ||
                selection.PositionInMilliseconds is not int position || position < 0 ||
                seek is not { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null,
                    ContributorPublicId: null, InsightPanel: null, InsightPeriod: null })
                return Invalid();

            if (!page.SeekPlaybackPosition(selection.MusicPublicId, position))
                return new() { Code = "playback_seek_unavailable", Message = "This position is unavailable on the active track." };

            var state = ReferenceEquals(page, getPage()) ? page.ReadState() : null;
            return new() { Success = true, Code = "ok", Message = "Selected the track position.",
                MusicDetails = state?.MusicPublicId == selection.MusicPublicId ? state : null };
        }

        if (request.MusicDetails is { ContributorPublicId: Guid contributor } contributorAction)
        {
            if (request.Operation != "set_music_details" || contributor == Guid.Empty ||
                contributorAction is not { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null, InsightPeriod: null, InsightPanel: null })
                return Invalid();
            return page.OpenContributor(contributor)
                ? new() { Success = true, Code = "ok", Message = "Opened the contributor's profile." }
                : new() { Code = "contributor_unavailable", Message = "This contributor is unavailable on the active track." };
        }

        if (request.MusicDetails is { InsightPanel: not null } or { InsightPeriod: not null })
        {
            if (request.Operation != "set_music_details" ||
                request.MusicDetails is not { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: null } insight)
                return Invalid();
            var applied = insight switch
            {
                { InsightPanel: "pulse" or "comments" or "views" or "playlists" or "open_latest_playlist" or "open_music_video" or "open_album" or "listening" or "closed", InsightPeriod: null } => page.SetInsightPanel(insight.InsightPanel),
                { InsightPeriod: "daily" or "monthly" or "yearly", InsightPanel: null } => page.SetInsightPeriod(insight.InsightPeriod),
                _ => (bool?)null
            };
            if (applied is null) return Invalid();
            return applied.Value
                ? new() { Success = true, Code = "ok", Message = "Updated track insights.", MusicDetails = ReferenceEquals(page, getPage()) ? page.ReadState() : null }
                : new() { Code = "insights_unavailable", Message = "The active track insights are unavailable." };
        }

        switch (request.Operation, request.MusicDetails)
        {
            case ("get_music_details", null):
                break;
            case ("set_music_details", { RepeatEnabled: bool repeat, CoverOpen: null, Audience: null, WaveformComment: null }):
                page.SetRepeatEnabled(repeat);
                break;
            case ("set_music_details", { RepeatEnabled: null, CoverOpen: bool open, Audience: null, WaveformComment: null }):
                if (!page.SetCoverOpen(open))
                    return new() { Code = "cover_unavailable", Message = "This track has no cover ready to preview." };
                break;
            case ("set_music_details", { RepeatEnabled: null, CoverOpen: null, Audience: "live" or "views" or "closed", WaveformComment: null } details):
                if (!page.SetAudience(details.Audience))
                    return new() { Code = "audience_unavailable", Message = "The current track’s audience panel is unavailable." };
                break;
            case ("set_music_details", { RepeatEnabled: null, CoverOpen: null, Audience: null, WaveformComment: { } marker }):
                Guid? comment = null;
                if (marker != "closed")
                {
                    if (!Guid.TryParseExact(marker, "D", out var id) || id == Guid.Empty) return Invalid();
                    comment = id;
                }
                if (!page.SetWaveformCommentPreview(comment))
                    return new() { Code = "waveform_comment_unavailable", Message = "This comment marker is unavailable on the active track." };
                break;
            default:
                return Invalid();
        }

        return new() { Success = true, Code = "ok", Message = "Active track details.", MusicDetails = page.ReadState() };
    }

    private static bool HasUnrelatedArguments(McpRequest request) =>
        request.Form is not null || request.Page is not null || request.Language is not null || request.Navigation is not null ||
        request.Appearance is not null || request.MusicHome is not null || request.Vpn is not null || request.FullScreen is not null ||
        request.GamepadAction is not null || request.PersonProfile is not null || request.MusicDiscussion is not null;

    private static McpResponse Invalid() =>
        new() { Code = "invalid_arguments", Message = "Specify exactly one desired detail setting when changing track details." };
}
