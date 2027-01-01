using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Features.Music.Playback.PictureInPicture;
using Mizon.Windows.Integrations.Audio.AirPods;
using Mizon.Windows.Integrations.Audio.Xbox;
using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Mizon.API.Client.Requests.Musics;
using Mizon.Windows.Mcp.Contracts;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage : IMcpMusicDetailsPage
{
    internal bool IsMusicDetailsActive => _pageActive && MusicPublicId != Guid.Empty && ViewModel.CurrentMusicPublicId == MusicPublicId;

    Task<bool> IMcpMusicDetailsPage.StepQueueAsync(bool forward) =>
        IsMusicDetailsActive && !_isCoverPreviewOpen
            ? TrackTransport.StepAsync(MusicPublicId, forward)
            : Task.FromResult(false);

    McpMusicDetailsState IMcpMusicDetailsPage.ReadState() => new()
    {
        MusicPublicId = MusicPublicId,
        CanPlayPrevious = TrackTransport.CanStep(false),
        CanPlayNext = TrackTransport.CanStep(true),
        Title = ViewModel.Title,
        RgbBrightnessPercent = ViewModel.RgbBrightnessPercent,
        RgbPauseColorActive = ViewModel.RgbPauseColorActive,
        VoiceVariants = ViewModel.VoiceVariants.Select(item => new McpTrackVoiceVariant(item.PublicId, item.Name)).ToArray(),
        SelectedVoiceVariantPublicId = ViewModel.SelectedVoiceVariant?.PublicId,
        VoiceVariantLoading = ViewModel.IsVoiceVariantLoading,
        Duration = ViewModel.Duration,
        LyricArchiveExpanded = TrackLyricsExpander.IsExpanded,
        LyricRows = ViewModel.Lyrics.Take(256).Select(row => new McpLyricArchiveRow(row.LineOrder, row.StartTimeInMilliseconds)).ToArray(),
        LyricTranslations = ViewModel.LyricTranslations.Where(item => item.PublicId != Guid.Empty)
            .Take(64).Select(item => new McpLyricTranslation(item.PublicId, item.Title)).ToArray(),
        SelectedLyricTranslationPublicId = _lyricTranslationTrack == MusicPublicId ? _selectedLyricTranslation : null,
        LyricLineCount = ViewModel.Lyrics.Count,
        ActiveLyricLineOrder = ViewModel.ActiveLyricLineOrder,
        LyricHeader = ViewModel.LyricHeader is { Graphemes.Length: > 0 } lyric ? new(lyric.LineOrder,
            ViewModel.ActiveLyricHeaderGrapheme >= 0 ? ViewModel.ActiveLyricHeaderGrapheme : (int?)null,
            lyric.Graphemes.Take(128).Select((letter, index) =>
                new McpLyricLetter(index, lyric.Text.Substring(letter.Offset, letter.Length), letter.Start)).ToArray())
        {
            ActiveWordIndex = (uint)ViewModel.ActiveLyricHeaderGrapheme < (uint)lyric.Graphemes.Length
                ? lyric.Graphemes[ViewModel.ActiveLyricHeaderGrapheme].Word : null,
            Words = lyric.Words.Take(128).Select(word =>
                new McpLyricWord(word.Index, lyric.Text.Substring(word.Offset, word.Length), word.Start)).ToArray()
        } : null,
        Language = Localization.LanguageTag,
        MetadataLoading = ViewModel.IsTrackMetadataLoading,
        MetadataLoadFailed = ViewModel.TrackMetadataLoadFailed,
        WaveformLoading = ViewModel.IsTrackWaveformLoading,
        WaveformStructureLoading = ViewModel.IsWaveformStructureLoading,
        WaveformStructures = ViewModel.WaveformStructures.Take(64).Select(item => new McpMusicFileStructure(
            item.Segment.Title, item.Segment.PersianTitle, item.Segment.StartTimeInMilliseconds,
            item.Segment.EndTimeInMilliseconds)).ToArray(),
        WaveformCommentsLoading = ViewModel.IsTrackCommentsLoading,
        AudiencePopup = _openAudience,
        ViewsCount = ViewModel.ViewsCount,
        OnlineViewersCount = ViewModel.LiveViewsCount,
        LiveListenerCount = ViewModel.MusicListeners.Count,
        Reactions = ViewModel.Reactions.Take(32).Select(row => new McpTrackReaction(row.MusicReactionTypePublicId,
            row.Emoji, row.Count, row.ReactedByMe, row.IsSaving)).ToArray(),
        CanShareTrack = ViewModel.GetTrackLink() is not null,
        MusicVideoAvailable = ViewModel.HasMusicVideo,
        TrackDownloaded = ViewModel.GetCompletedMusicDownloadPath() is not null,
        TrackDownloading = ViewModel.IsMusicDownloading,
        PlaybackDeviceVolume = ViewModel.SelectedAudioDevice?.OutputVolume?.Percentage,
        PlaybackDeviceSilent = ViewModel.SelectedAudioDevice?.OutputVolume?.IsSilent,
        PlaybackDeviceVolumeUnavailable = ViewModel.SelectedAudioDevice?.IsVolumeUnavailable == true,
        PlaybackDeviceVolumeChangePending = ViewModel.PendingAudioOutputVolume.HasValue,
        PlaybackDeviceSwitchPending = ViewModel.IsAudioDeviceSwitchPending,
        PlaybackDeviceBatteryPercent = ViewModel.SelectedAudioDevice?.DisplayTelemetry.BatteryPercent,
        PlaybackDeviceIsCharging = ViewModel.SelectedAudioDevice is { } headsetDevice &&
            (headsetDevice.Endpoint.XboxModel is XboxHeadsetModel.Wireless1944 or XboxHeadsetModel.Wireless2065 || headsetDevice.Endpoint.AirPods.HasValue)
            ? headsetDevice.DisplayTelemetry.DeviceIsCharging : null,
        PlaybackDeviceLeftBatteryPercent = ViewModel.SelectedAudioDevice?.DisplayTelemetry.LeftBatteryPercent,
        PlaybackDeviceRightBatteryPercent = ViewModel.SelectedAudioDevice?.DisplayTelemetry.RightBatteryPercent,
        PlaybackDeviceHasSeparateEarbudBatteries = ViewModel.SelectedAudioDevice?.DisplayTelemetry.HasSeparateEarbudBatteries == true,
        PlaybackDeviceSignalDbm = ViewModel.SelectedAudioDevice?.DisplayTelemetry.SignalDbm,
        LeftEarbud = DescribeMcpEarbud(ViewModel.SelectedAudioDevice?.AccessoryDetails?.Left),
        RightEarbud = DescribeMcpEarbud(ViewModel.SelectedAudioDevice?.AccessoryDetails?.Right),
        EarbudCaseCharge = ViewModel.SelectedAudioDevice?.DisplayCaseCharge.Percent,
        EarbudCaseIsCharging = ViewModel.SelectedAudioDevice?.DisplayCaseIsCharging,
        EarbudCaseChargeLastKnown = ViewModel.SelectedAudioDevice?.DisplayCaseCharge.LastKnown == true,
        EarbudNoiseCancellation = ViewModel.SelectedAudioDevice?.AccessoryDetails?.NoiseCancellation,
        CanEnableEarbudNoiseCancellation = ViewModel.CanEnableSelectedEarbudNoiseCancellation,
        EarbudNoiseCancellationWearRequirement = ViewModel.SelectedEarbudNoiseWearRequirement switch
        {
            EarbudNoiseWearRequirement.WaitingForStatus => "waiting_for_status",
            EarbudNoiseWearRequirement.WearOne => "wear_one",
            EarbudNoiseWearRequirement.WearBoth => "wear_both",
            _ => null
        },
        EarbudNoiseCancellationPending = ViewModel.PendingHeadsetDevice is { } headset && headset == ViewModel.SelectedAudioDevice,
        EarbudSpatialAudioAvailable = ViewModel.IsEarbudSpatialAudioAvailable,
        EarbudSpatialAudioEnabled = ViewModel.IsEarbudSpatialAudioEnabled,
        EarbudSpatialAudioPending = ViewModel.IsEarbudSpatialAudioPending,
        AirPodsControlsConnection = Integrations.Audio.AirPods.AirPodsPlaybackRoute.ReadConnection(ViewModel.SelectedAudioDevice?.Id),
        PlaybackAccessoryModel = ViewModel.SelectedAudioDevice is { } accessory
            ? (accessory.ReportedEarbudFinish?.Model ?? accessory.AccessoryDetails?.Model)?.ToString() ??
                (accessory.Endpoint.AirPods is { } apple ? AirPodsModels.Name(apple) : accessory.Endpoint.XboxModel?.ToString()) : null,
        HeadsetListeningMode = ViewModel.SelectedAudioDevice?.AccessoryDetails?.ListeningMode is { } currentMode ? DescribeListeningMode(currentMode) : null,
        HeadsetListeningModes = ViewModel.SelectedAudioDevice?.ListeningModes.Select(DescribeListeningMode).ToArray() ?? [],
        PlaybackAccessoryFinish = ViewModel.SelectedAudioDevice is { Endpoint.AirPods: { } appleModel }
            ? AirPodsModels.KnownFinish(appleModel) : ViewModel.SelectedAudioDevice?.ReportedEarbudFinish?.ImageName,
        PlaybackDeviceListReady = ViewModel.IsAudioDeviceListReady,
        PlaybackDeviceCount = ViewModel.AudioDevices.Count,
        PlaybackDeviceSelected = ViewModel.SelectedAudioDevice is not null,
        IsPlaying = ViewModel.IsPlaying,
        CanSeekPlayback = !_isCoverPreviewOpen && ViewModel.CanSeekPlayback,
        PlaybackPositionInMilliseconds = ViewModel.PlaybackPositionInMilliseconds,
        RepeatEnabled = ViewModel.RepeatMode == AudioPlayeRepeatMode.RepeatOne,
        RepeatMode = ViewModel.RepeatMode switch
        {
            AudioPlayeRepeatMode.RepeatOne => "one",
            AudioPlayeRepeatMode.RepeatAll => "all",
            _ => "off"
        },
        MixerAvailable = ViewModel.IsStemMixAvailable,
        MixerEnabled = ViewModel.IsStemMixerEnabled,
        MixerLoading = ViewModel.IsStemMixerLoading,
        MixerActive = ViewModel.IsStemMixerActive,
        MixerBalance = ViewModel.StemMixBalance,
        WaveformCommentCount = ViewModel.EqualizerComments.Count,
        WaveformCommentPublicIds = ViewModel.EqualizerComments.Take(64).Select(comment => comment.PublicId).ToArray(),
        WaveformCommentPreviewPublicId = _previewComment?.PublicId,
        CoverAvailable = !string.IsNullOrWhiteSpace(ViewModel.CoverImagePath),
        CoverOpen = _isCoverPreviewOpen,
        FloatingPlayerCorner = ((App)App.Current).Services.GetRequiredService<PictureInPictureService>()
            .ReadTrackSnapCorner(MusicPublicId) switch
        {
            FloatingPlayerCorner.TopLeft => McpFloatingPlayerCorner.TopLeft,
            FloatingPlayerCorner.TopRight => McpFloatingPlayerCorner.TopRight,
            FloatingPlayerCorner.BottomLeft => McpFloatingPlayerCorner.BottomLeft,
            FloatingPlayerCorner.BottomRight => McpFloatingPlayerCorner.BottomRight,
            _ => null
        },
        ContributorCount = ViewModel.Contributors.Count,
        ContributorsWithPortrait = ViewModel.Contributors.Count(credit => credit.Portrait is not null),
        ContributorPublicIds = ViewModel.Contributors.Take(64).Select(credit => credit.PersonPublicId).ToArray(),
        Contributors = ViewModel.Contributors.Take(64).Select(credit => new McpMusicContributor(credit.PersonPublicId,
            credit.Roles.Take(32).Select(role => new McpMusicContributorRole(role.PublicId,
                role.DisplayName(Localization.Revision))).ToArray())).ToArray(),
        Insights = ReadMusicInsights(),
        TrackStories = new(ViewModel.IsTrackStoriesLoading, ViewModel.TrackStoriesLoadFailed,
            ViewModel.Stories.Take(64).Select(story => story.PublicId).ToArray(),
            _storyViewer?.CurrentStoryPublicId, _addStoryPreview is not null),
        Related = new(ViewModel.SelectedDetailsSection, ViewModel.HasMusicAlbum,
            ViewModel.IsCommentsDetailsSelected ? ViewModel.DiscussionLoading : ViewModel.RelatedLoading,
            ViewModel.IsCommentsDetailsSelected ? ViewModel.DiscussionLoadFailed : ViewModel.RelatedFailed,
            ViewModel.RelatedTracks?.Take(30).Select(music => music.PublicId).ToArray() ?? [])
    };

    Task<bool> IMcpMusicDetailsPage.SelectVoiceVariantAsync(Guid musicId, Guid? variantId, CancellationToken token) =>
        IsMusicDetailsActive && MusicPublicId == musicId
            ? ViewModel.SelectVoiceVariantAsync(musicId, variantId, token)
            : Task.FromResult(false);

    bool IMcpMusicDetailsPage.SeekPlaybackPosition(Guid musicPublicId, int positionInMilliseconds) =>
        IsMusicDetailsActive && MusicPublicId == musicPublicId && !_isCoverPreviewOpen &&
        ViewModel.TrySelectPlaybackPosition(TimeSpan.FromMilliseconds(positionInMilliseconds));

    bool IMcpMusicDetailsPage.SetCoverOpen(bool open) => SetCoverPreview(open, restoreFocus: true);
    bool IMcpMusicDetailsPage.OpenContributor(Guid id) => OpenTrackContributor(id);
    bool IMcpMusicDetailsPage.OpenRecentPlaylist(Guid id) =>
        IsMusicDetailsActive && TrackInsights.OpenRecentPlaylist(id);

    Task<bool> IMcpMusicDetailsPage.ToggleReactionAsync(Guid id, CancellationToken token) =>
        IsMusicDetailsActive && ViewModel.Reactions.FirstOrDefault(row => row.MusicReactionTypePublicId == id) is { } reaction
            ? ViewModel.ToggleTrackReactionAsync(reaction, token) : Task.FromResult(false);

    bool IMcpMusicDetailsPage.ApplyShareAction(string action) => action == "copy_link" ? TryCopyActiveTrack() : TryWindowsShare();
    bool IMcpMusicDetailsPage.SetInsightPanel(string panel) =>
        IsMusicDetailsActive && (panel switch
        {
            "open_music_video" => OpenMusicVideo(),
            "open_album" => OpenAlbum(),
            _ => TrackInsights.ShowPanel(panel)
        });
    bool IMcpMusicDetailsPage.SetInsightPeriod(string period) => IsMusicDetailsActive && TrackInsights.SetPeriod(period);

    Task<bool> IMcpMusicDetailsPage.ApplyTrackStoryAsync(string action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive) return Task.FromResult(false);
        switch (action)
        {
            case "retry": return ViewModel.RetryTrackStoriesAsync(MusicPublicId, token);
            case "add": return Task.FromResult(ShowTrackStoryPreview());
            case "closed":
                CloseTrackStorySurfaces(restoreFocus: true);
                return Task.FromResult(true);
            default: return Guid.TryParseExact(action, "D", out var id)
                ? OpenTrackStoryAsync(id, null, null, token) : Task.FromResult(false);
        }
    }

    Task<bool> IMcpMusicDetailsPage.ApplyTrackRelatedAsync(string action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return action switch
        {
            "album" or "artists" or "comments" => SelectTrackSectionAsync(action, token),
            "retry" when IsMusicDetailsActive => ViewModel.RetrySelectedDetailsSectionAsync(token),
            _ => Task.FromResult(Guid.TryParseExact(action, "D", out var id) && OpenRelatedTrack(id))
        };
    }

    private McpMusicInsights ReadMusicInsights()
    {
        var views = TrackInsights.Views;
        var comments = TrackInsights.Comments;
        var playlists = TrackInsights.Playlists;
        var pulse = TrackInsights.Pulse;
        return new(TrackInsights.Period, TrackInsights.OpenPanel, views.IsLoading, views.HasFailed,
            views.Result?.Total, null, comments.Result?.Total,
            views.Result?.Buckets.Select(bucket => new McpMusicViewBucket(bucket.StartUtc, bucket.Views)).ToArray() ?? [])
        {
            CommentsStatus = new(comments.IsLoading, comments.HasFailed),
            PlaylistStatus = new(playlists.IsLoading, playlists.HasFailed),
            PlaylistCount = playlists.Result?.Total,
            RecentPlaylists = TrackInsights.RecentInsightPlaylists.Select(row => new McpMusicPlaylistInsight(row.PublicId, row.Title, row.AddedAt)).ToArray(),
            LatestPlaylist = playlists.Result?.Latest is { } latest ? new(latest.PublicId, latest.Title, latest.AddedAt) : null,
            PulseStatus = new(pulse.IsLoading, pulse.HasFailed),
            Replies = comments.Result?.Replies,
            TimedComments = comments.Result?.Timed,
            PulseSampleCount = pulse.Result?.SampleCount
        };
    }

    private static McpEarbudStatus? DescribeMcpEarbud(EarbudStatus? side) =>
        side is { } value ? new(value.Charge, value.Placement?.ToString(), value.Voltage, value.Temperature)
        {
            IsCharging = value.IsCharging ?? (value.Placement == EarbudPlacement.Charging ? true : null)
        } : null;

    void IMcpMusicDetailsPage.SetRepeatEnabled(bool enabled) =>
        ViewModel.RepeatMode = enabled ? AudioPlayeRepeatMode.RepeatOne : AudioPlayeRepeatMode.Off;

    void IMcpMusicDetailsPage.SetRepeatMode(string mode) => ViewModel.RepeatMode = mode switch
    {
        "one" => AudioPlayeRepeatMode.RepeatOne,
        "all" => AudioPlayeRepeatMode.RepeatAll,
        _ => AudioPlayeRepeatMode.Off
    };

    Task<bool> IMcpMusicDetailsPage.SetHeadsetNoiseCancellationAsync(bool enabled, CancellationToken token) =>
        ViewModel.SetSelectedEarbudNoiseCancellationAsync(enabled, token);

    Task<bool> IMcpMusicDetailsPage.SetHeadsetListeningModeAsync(string mode, CancellationToken token) =>
        mode switch
        {
            "off" => ViewModel.SetSelectedListeningModeAsync(HeadsetListeningMode.Off, token),
            "noise_cancellation" => ViewModel.SetSelectedListeningModeAsync(HeadsetListeningMode.NoiseCancellation, token),
            "transparency" => ViewModel.SetSelectedListeningModeAsync(HeadsetListeningMode.Transparency, token),
            "adaptive" => ViewModel.SetSelectedListeningModeAsync(HeadsetListeningMode.Adaptive, token),
            _ => Task.FromResult(false)
        };

    private static string DescribeListeningMode(HeadsetListeningMode mode) => mode switch
    {
        HeadsetListeningMode.Off => "off",
        HeadsetListeningMode.NoiseCancellation => "noise_cancellation",
        HeadsetListeningMode.Transparency => "transparency",
        _ => "adaptive"
    };

    Task<bool> IMcpMusicDetailsPage.SetHeadsetSpatialAudioAsync(bool enabled, CancellationToken token) =>
        ViewModel.SetEarbudSpatialAudioAsync(enabled, token);

    Task<bool> IMcpMusicDetailsPage.ApplyDownloadActionAsync(string action, CancellationToken token) => action == "download"
        ? ViewModel.DownloadCurrentMusicAsync(token) : RevealDownloadedTrackAsync(token);

    bool IMcpMusicDetailsPage.SetAudience(string view) => SetTrackAudience(view);

    Task<bool> IMcpMusicDetailsPage.PlayLyricLineAsync(Guid track, int order, CancellationToken token) =>
        PlayArchiveLineAsync(track, order, token);

    Task<bool> IMcpMusicDetailsPage.PlayLyricWordAsync(Guid musicPublicId, int lineOrder, int wordIndex, CancellationToken token) =>
        PlayLyricHeaderWordAsync(musicPublicId, lineOrder, wordIndex, token);

    Task<bool> IMcpMusicDetailsPage.PlayLyricLetterAsync(Guid musicPublicId, int lineOrder, int letterIndex, CancellationToken token) =>
        PlayLyricHeaderGraphemeAsync(musicPublicId, lineOrder, letterIndex, token);

    Task<bool> IMcpMusicDetailsPage.PlayWaveformStructureAsync(Guid musicPublicId, int startTimeInMilliseconds, CancellationToken token) =>
        PlayWaveformStructureAsync(musicPublicId, startTimeInMilliseconds, token);

    bool IMcpMusicDetailsPage.SetWaveformCommentPreview(Guid? commentPublicId)
    {
        if (commentPublicId is Guid id) return ShowWaveformCommentPreview(id);
        CloseWaveformCommentPreview();
        return true;
    }

    McpMusicDiscussionState IMcpMusicDetailsPage.ReadDiscussion() => ReadDiscussion();

    private McpMusicDiscussionState ReadDiscussion(McpDiscussionTag[]? tags = null) => new(
        MusicPublicId, ViewModel.IsCommentsDetailsSelected, ViewModel.DiscussionSort,
        ViewModel.DiscussionParentId, ViewModel.DiscussionHasMore, ViewModel.DiscussionLoading,
        ViewModel.IsCommentsDetailsSelected ? ViewModel.MusicDetailsComments.TakeLast(25).Select(comment => new McpDiscussionComment(
            comment.PublicId, comment.Text.Length <= 2000 ? comment.Text : comment.Text[..2000], comment.FullName,
            comment.Platform, comment.Timestamp is TimeSpan timestamp ? (long)timestamp.TotalMilliseconds : null,
            comment.Likes, comment.Dislikes, comment.MyVote, comment.ReplyCount,
            new AppActivationRequest(MusicPublicId: MusicPublicId, MusicCommentPublicId: comment.PublicId).ToUri(),
            comment.Tags.Select(tag => new McpDiscussionTag(tag.Type, tag.PublicId, tag.Label)).ToArray())).ToArray() : [],
        tags);

    async Task<McpResponse> IMcpMusicDetailsPage.ExecuteDiscussionAsync(McpMusicDiscussionRequest request, CancellationToken token)
    {
        if (!IsMusicDetailsActive) return new() { Code = "page_unavailable", Message = "Open track details in Mizon first." };
        var track = MusicPublicId;
        var comment = ViewModel.IsCommentsDetailsSelected && request.CommentPublicId.HasValue
            ? ViewModel.MusicDetailsComments.FirstOrDefault(item => item.PublicId == request.CommentPublicId) : null;
        switch (request.Action)
        {
            case "tag_search":
                var matches = await SearchDiscussionTagsAsync(request.TagType!, request.Query!.Trim().TrimStart('@'), token);
                if (matches is not null && IsMusicDetailsActive && MusicPublicId == track)
                    return new()
                    {
                        Success = true, Code = "ok", Message = "Matching discussion tags.",
                        MusicDiscussion = ReadDiscussion(matches.Tags.Select(tag => new McpDiscussionTag(tag.Type, tag.PublicId, tag.Label)).ToArray())
                    };
                break;
            case "post" when request.CommentPublicId is null || comment is not null:
                var avatar = ((App)App.Current).Services.GetRequiredService<HomePageViewModel>().ProfileImage;
                var created = await ViewModel.PostMusicDiscussionCommentAsync(track, request.Text!,
                    request.TimestampMilliseconds is int milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null,
                    avatar, request.CommentPublicId,
                    request.Tags?.Select(tag => new MusicCommentTagRequest(tag.Type, tag.PublicId)).ToList(), token);
                if (created is Guid id)
                {
                    if (IsMusicDetailsActive && MusicPublicId == track) await OpenCommentAsync(id, token);
                    return new() { Success = true, Code = "ok", Message = "Comment posted." };
                }
                break;
            default:
                var applied = request.Action switch
                {
                    "load" => await ViewModel.LoadMusicDiscussionAsync(null, request.Sort ?? ViewModel.DiscussionSort, false, cancellationToken: token),
                    "next" when ViewModel.IsCommentsDetailsSelected => await ViewModel.LoadMusicDiscussionAsync(
                        ViewModel.DiscussionParentId, ViewModel.DiscussionSort, true, cancellationToken: token),
                    "replies" when comment is not null => await ChangeDiscussionThreadAsync(comment, token),
                    "up" when ViewModel.IsCommentsDetailsSelected => await ChangeDiscussionThreadAsync(null, token),
                    "focus" when request.CommentPublicId is Guid target => await OpenCommentAsync(target, token),
                    "vote" when comment is not null => await ViewModel.VoteOnMusicCommentAsync(comment, request.Vote!.Value, token),
                    "play_timestamp" when comment is not null => await PlayDiscussionTimestampAsync(comment, token),
                    _ => false
                };
                if (applied) return new() { Success = true, Code = "ok", Message = "Track discussion updated." };
                break;
        }
        return new() { Code = "discussion_action_unavailable", Message = "The action could not be completed on the active track." };
    }
}
