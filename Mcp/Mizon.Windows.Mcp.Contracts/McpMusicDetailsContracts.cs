using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mizon.Windows.Mcp.Contracts;

public sealed record McpMusicDetailsRequest
{
    public string? AlbumAction { get; init; }
    public string? QueueStep { get; init; }
    public string? RepeatMode { get; init; }
    public bool? RepeatEnabled { get; init; }
    public bool? CoverOpen { get; init; }
    public string? Audience { get; init; }
    public string? WaveformComment { get; init; }
    public McpTrackPlaybackSeek? SeekPlaybackPosition { get; init; }
    public McpLyricTranslationSelection? SelectLyricTranslation { get; init; }
    public McpTrackVoiceSelection? SelectVoiceVariant { get; init; }
    public McpWaveformStructurePlayback? PlayWaveformStructure { get; init; }
    public McpLyricLetterPlayback? PlayLyricLetter { get; init; }
    public McpLyricArchivePlayback? PlayLyricLine { get; init; }
    public McpLyricWordPlayback? PlayLyricWord { get; init; }
    public Guid? OpenPlaylistPublicId { get; init; }
    public Guid? ReactionTypePublicId { get; init; }
    public string? ShareAction { get; init; }
    public string? DownloadAction { get; init; }
    public bool? NoiseCancellation { get; init; }
    public bool? SpatialAudio { get; init; }
    public Guid? ContributorPublicId { get; init; }
    public string? ListeningMode { get; init; }
    public string? InsightPanel { get; init; }
    public string? InsightPeriod { get; init; }
    public string? TrackStory { get; init; }
    public string? TrackRelated { get; init; }

    public static bool IsTrackRelatedAction(string? action) => action is "album" or "artists" or "comments" or "retry" ||
        (Guid.TryParseExact(action, "D", out var id) && id != Guid.Empty);

    public static bool IsTrackStoryAction(string? action) => action is "closed" or "retry" or "add" ||
        (Guid.TryParseExact(action, "D", out var id) && id != Guid.Empty);
}

public sealed record McpMusicDetailsState
{
    public McpAlbumState? Album { get; init; }
    public bool CanPlayPrevious { get; init; }
    public bool CanPlayNext { get; init; }
    public Guid MusicPublicId { get; init; }
    public string? Title { get; init; }
    public int? RgbBrightnessPercent { get; init; }
    public bool RgbPauseColorActive { get; init; }
    public string? Duration { get; init; }
    public string? Language { get; init; }
    public bool MetadataLoading { get; init; }
    public bool MetadataLoadFailed { get; init; }
    public bool WaveformLoading { get; init; }
    public bool WaveformStructureLoading { get; init; }
    public McpMusicFileStructure[] WaveformStructures { get; init; } = [];
    public bool WaveformCommentsLoading { get; init; }
    public McpLyricArchiveRow[] LyricRows { get; init; } = [];
    public bool LyricArchiveExpanded { get; init; }
    public int LyricLineCount { get; init; }
    public int? ActiveLyricLineOrder { get; init; }
    public McpLyricHeader? LyricHeader { get; init; }
    public string? AudiencePopup { get; init; }
    public int ViewsCount { get; init; }
    public int OnlineViewersCount { get; init; }
    public int LiveListenerCount { get; init; }
    public McpTrackReaction[] Reactions { get; init; } = [];
    public bool CanShareTrack { get; init; }
    public bool MusicVideoAvailable { get; init; }
    public bool TrackDownloaded { get; init; }
    public bool TrackDownloading { get; init; }
    public int? PlaybackDeviceVolume { get; init; }
    public bool? PlaybackDeviceSilent { get; init; }
    public bool PlaybackDeviceVolumeUnavailable { get; init; }
    public bool PlaybackDeviceVolumeChangePending { get; init; }
    public bool PlaybackDeviceSwitchPending { get; init; }
    public byte? PlaybackDeviceBatteryPercent { get; init; }
    public bool? PlaybackDeviceIsCharging { get; init; }
    public byte? PlaybackDeviceLeftBatteryPercent { get; init; }
    public byte? PlaybackDeviceRightBatteryPercent { get; init; }
    public bool PlaybackDeviceHasSeparateEarbudBatteries { get; init; }
    public int? PlaybackDeviceSignalDbm { get; init; }
    public McpEarbudStatus? LeftEarbud { get; init; }
    public McpEarbudStatus? RightEarbud { get; init; }
    public byte? EarbudCaseCharge { get; init; }
    public bool? EarbudCaseIsCharging { get; init; }
    public bool EarbudCaseChargeLastKnown { get; init; }
    public bool? EarbudNoiseCancellation { get; init; }
    public bool EarbudNoiseCancellationPending { get; init; }
    public bool CanEnableEarbudNoiseCancellation { get; init; }
    public string? EarbudNoiseCancellationWearRequirement { get; init; }
    public bool EarbudSpatialAudioAvailable { get; init; }
    public bool EarbudSpatialAudioEnabled { get; init; }
    public bool EarbudSpatialAudioPending { get; init; }
    public string? AirPodsControlsConnection { get; init; }
    public string? PlaybackAccessoryModel { get; init; }
    public string? PlaybackAccessoryFinish { get; init; }
    public bool PlaybackDeviceListReady { get; init; }
    public int PlaybackDeviceCount { get; init; }
    public bool PlaybackDeviceSelected { get; init; }
    public bool IsPlaying { get; init; }
    public bool CanSeekPlayback { get; init; }
    public McpTrackVoiceVariant[] VoiceVariants { get; init; } = [];
    public McpLyricTranslation[] LyricTranslations { get; init; } = [];
    public Guid? SelectedLyricTranslationPublicId { get; init; }
    public Guid? SelectedVoiceVariantPublicId { get; init; }
    public bool VoiceVariantLoading { get; init; }
    public int PlaybackPositionInMilliseconds { get; init; }
    public string RepeatMode { get; init; } = "off";
    public bool RepeatEnabled { get; init; }
    public bool MixerAvailable { get; init; }
    public bool MixerEnabled { get; init; }
    public bool MixerLoading { get; init; }
    public bool MixerActive { get; init; }
    public double MixerBalance { get; init; }
    public int WaveformCommentCount { get; init; }
    public Guid[] WaveformCommentPublicIds { get; init; } = [];
    public Guid? WaveformCommentPreviewPublicId { get; init; }
    public bool CoverAvailable { get; init; }
    public bool CoverOpen { get; init; }
    public McpFloatingPlayerCorner? FloatingPlayerCorner { get; init; }
    public int ContributorCount { get; init; }
    public int ContributorsWithPortrait { get; init; }
    public Guid[] ContributorPublicIds { get; init; } = [];
    public McpMusicContributor[] Contributors { get; init; } = [];
    public string? HeadsetListeningMode { get; init; }
    public string[] HeadsetListeningModes { get; init; } = [];
    public McpMusicInsights? Insights { get; init; }
    public McpTrackStories? TrackStories { get; init; }
    public McpTrackRelated? Related { get; init; }
}

[JsonConverter(typeof(McpFloatingPlayerCornerConverter))]
public enum McpFloatingPlayerCorner { TopLeft, TopRight, BottomLeft, BottomRight }

public sealed class McpFloatingPlayerCornerConverter()
    : JsonStringEnumConverter<McpFloatingPlayerCorner>(JsonNamingPolicy.CamelCase, allowIntegerValues: false);

public sealed record McpAlbumState(Guid PublicId, string? Title, int Page, bool Loading, bool Failed,
    int MusicCount, int VideoCount, bool CanNext, Guid[] TrackPublicIds, Guid[] VideoPublicIds);

public sealed record McpTrackPlaybackSeek(Guid MusicPublicId, int? PositionInMilliseconds);
public sealed record McpTrackVoiceSelection(Guid MusicPublicId, Guid? VariantPublicId);
public sealed record McpTrackVoiceVariant(Guid PublicId, string Name);
public sealed record McpMusicContributor(Guid PersonPublicId, McpMusicContributorRole[] Roles);
public sealed record McpMusicContributorRole(Guid PublicId, string DisplayName);

public sealed record McpLyricLetterPlayback(Guid MusicPublicId, int? LineOrder, int? LetterIndex);

public sealed record McpLyricWordPlayback(Guid MusicPublicId, int? LineOrder, int? WordIndex);

public sealed record McpLyricHeader(int LineOrder, int? ActiveLetterIndex, McpLyricLetter[] Letters)
{
    public int? ActiveWordIndex { get; init; }
    public McpLyricWord[] Words { get; init; } = [];
}

public sealed record McpLyricWord(int Index, string Text, int StartTimeInMilliseconds);

public sealed record McpLyricLetter(int Index, string Text, int EstimatedStartInMilliseconds);

public sealed record McpWaveformStructurePlayback(Guid MusicPublicId, int? StartTimeInMilliseconds);

public sealed record McpMusicFileStructure(string Title, string? PersianTitle, int StartTimeInMilliseconds, int EndTimeInMilliseconds);

public sealed record McpEarbudStatus(byte? Charge, string? Placement, double? Voltage, double? TemperatureCelsius)
{
    public bool? IsCharging { get; init; }
}
public sealed record McpMusicInsights(string Period, string? OpenPanel, bool Loading, bool Failed, long? TotalViews,
    long? Plays, long? Comments, McpMusicViewBucket[] Buckets)
{
    public McpInsightStatus? CommentsStatus { get; init; }
    public McpInsightStatus? ListeningStatus { get; init; }
    public McpInsightStatus? PlaylistStatus { get; init; }
    public int? PlaylistCount { get; init; }
    public McpMusicPlaylistInsight[] RecentPlaylists { get; init; } = [];
    public McpMusicPlaylistInsight? LatestPlaylist { get; init; }
    public McpInsightStatus? PulseStatus { get; init; }
    public long? Replies { get; init; }
    public long? TimedComments { get; init; }
    public long? Listeners { get; init; }
    public long? PulseSampleCount { get; init; }
}
public sealed record McpMusicPlaylistInsight(Guid PublicId, string Title, DateTimeOffset AddedAt);
public sealed record McpInsightStatus(bool Loading, bool Failed);
public sealed record McpMusicViewBucket(DateTimeOffset StartUtc, long Views);

public sealed record McpTrackStories(bool Loading, bool Failed, Guid[] StoryPublicIds, Guid? OpenStoryPublicId, bool AddPreviewOpen);

public sealed record McpTrackRelated(string? Section, bool AlbumAvailable, bool Loading, bool Failed, Guid[] TrackPublicIds);

public sealed record McpTrackReaction(Guid TypePublicId, string Emoji, int Count, bool ReactedByMe, bool IsSaving);

public sealed record McpLyricArchivePlayback(Guid MusicPublicId, int LineOrder);
public sealed record McpLyricArchiveRow(int LineOrder, int StartTimeInMilliseconds);

public sealed record McpLyricTranslationSelection(Guid MusicPublicId, Guid? LyricPublicId);
public sealed record McpLyricTranslation(Guid PublicId, string Title);
