using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Common;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private readonly TrackInsightLoad<DiscoveryMusicItemViewModel[]> _albumTracks = new();
    private readonly TrackInsightLoad<DiscoveryMusicItemViewModel[]> _artistTracks = new();
    private TrackDetailsTabState _detailsTabs;

    public bool HasMusicAlbum => _detailsTabs.AlbumAvailable;
    public bool AlbumDetailsTabVisible => _detailsTabs.AlbumVisible;
    public bool IsAlbumDetailsSelected => _detailsTabs.Selection == DetailsSection.Album;
    public bool IsContributorDetailsSelected => _detailsTabs.Selection == DetailsSection.Artists;
    public bool IsCommentsDetailsSelected => _detailsTabs.Selection == DetailsSection.Comments;
    public bool IsRelatedSectionSelected => RelatedLoad is not null;
    public IReadOnlyList<DiscoveryMusicItemViewModel>? RelatedTracks => RelatedLoad?.Result;
    public bool RelatedLoading => RelatedLoad is { } load &&
        (load.IsLoading || (IsTrackMetadataLoading && load.Result is null && !load.HasFailed));
    public bool RelatedFailed => RelatedLoad?.HasFailed == true;
    public bool ShowRelatedStatus => !RelatedLoading && RelatedLoad is { Result: null or { Length: 0 } };

    internal string? SelectedDetailsSection => _detailsTabs.Selection switch
    {
        DetailsSection.Album => "album",
        DetailsSection.Artists => "artists",
        DetailsSection.Comments => "comments",
        _ => null
    };

    private TrackInsightLoad<DiscoveryMusicItemViewModel[]>? RelatedLoad => _detailsTabs.Selection switch
    {
        DetailsSection.Album => _albumTracks,
        DetailsSection.Artists => _artistTracks,
        _ => null
    };

    private void SetDetailsSection(DetailsSection section) => ApplyDetailsTabs(_detailsTabs with { Selection = section });

    private void ApplyDetailsTabs(TrackDetailsTabState next)
    {
        var previous = _detailsTabs;
        if (previous == next) return;
        var selectionChanged = previous.Selection != next.Selection;
        var previousLoad = RelatedLoad;
        _detailsTabs = next;

        if (previous.AlbumAvailable != next.AlbumAvailable) OnPropertyChanged(nameof(HasMusicAlbum));
        if (previous.AlbumVisible != next.AlbumVisible) OnPropertyChanged(nameof(AlbumDetailsTabVisible));
        if (!selectionChanged) return;
        OnPropertyChanged(nameof(SelectedDetailsSection));
        // Keep a finished rail for this track while canceling an abandoned read.
        if (previousLoad is { IsLoading: true }) previousLoad.Reset();
        OnPropertyChanged(nameof(IsAlbumDetailsSelected));
        OnPropertyChanged(nameof(IsContributorDetailsSelected));
        OnPropertyChanged(nameof(IsCommentsDetailsSelected));
        OnPropertyChanged(nameof(IsRelatedSectionSelected));
        NotifyRelatedState();
    }

    private void ResetRelatedSections(bool retainRelatedTab)
    {
        _albumTracks.Reset();
        _artistTracks.Reset();
        var next = _detailsTabs.BeginTrack(retainRelatedTab);
        if (_detailsTabs.Selection == next.Selection) NotifyRelatedState();
        ApplyDetailsTabs(next);
    }

    public Task<bool> SelectCommentsDetailsAsync()
    {
        ClearFocusedMusicComment();
        return LoadMusicDiscussionAsync(null, DiscussionSort, append: false);
    }

    internal async Task<bool> SelectTrackDetailsSectionAsync(string section, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var trackToken = TrackCommentToken;
        var track = _musicPublicId;
        if (track == Guid.Empty || !IsCurrentMusicLoad(track, trackToken)) return false;
        if (section == "comments")
        {
            if (IsCommentsDetailsSelected) return true;
            ClearFocusedMusicComment();
            return await LoadMusicDiscussionAsync(null, DiscussionSort, append: false, cancellationToken: token);
        }

        var requested = section switch
        {
            "album" when HasMusicAlbum => DetailsSection.Album,
            "artists" => DetailsSection.Artists,
            _ => DetailsSection.None
        };
        if (requested == DetailsSection.None) return false;
        SetDetailsSection(requested);
        CancelDiscussionLoad();
        ClearFocusedMusicComment();
        return await LoadSelectedRelatedTracksAsync(token);
    }

    internal Task<bool> RetrySelectedDetailsSectionAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (IsCommentsDetailsSelected)
            return DiscussionLoadFailed && !DiscussionLoading
                ? LoadMusicDiscussionAsync(DiscussionParentId, DiscussionSort, _failedDiscussionAppend, cancellationToken: token)
                : Task.FromResult(false);

        return RelatedLoad is { HasFailed: true } ? LoadSelectedRelatedTracksAsync(token) : Task.FromResult(false);
    }

    private async Task<bool> LoadSelectedRelatedTracksAsync(CancellationToken token)
    {
        if (RelatedLoad is not { } load) return false;
        if (load.IsLoading || load.Result is not null) return true;
        var track = _musicPublicId;
        var trackToken = TrackCommentToken;
        var album = IsAlbumDetailsSelected;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(trackToken, token);
        await load.ReadAsync(LoadAsync, NotifyRelatedState, error => AppLog.Error("Related tracks could not be loaded.", error),
            lifetime.Token, _dispatcherQueue.YieldForLayoutAsync);
        token.ThrowIfCancellationRequested();
        return IsCurrentMusicLoad(track, trackToken) && ReferenceEquals(RelatedLoad, load) && load.Result is not null;

        async ValueTask<DiscoveryMusicItemViewModel[]?> LoadAsync(CancellationToken requestToken)
        {
            var response = album
                ? await MizonApi.SendRequestAsync(new MusicAlbumMusicsOperation(new() { MusicPublicId = track }), requestToken)
                : await MizonApi.SendRequestAsync(new MusicContributorMusicsOperation(new() { MusicPublicId = track }), requestToken);
            if (!response.IsSuccess || response.Content is null || !IsCurrentMusicLoad(track, requestToken)) return null;
            var artists = new Dictionary<Guid, DiscoveryContributorItemViewModel>();
            return response.Content.Musics.Select(row => CreateDiscoveryTrack(row, artists)).ToArray();
        }
    }

    private void NotifyRelatedState()
    {
        OnPropertyChanged(nameof(RelatedTracks));
        OnPropertyChanged(nameof(RelatedLoading));
        OnPropertyChanged(nameof(RelatedFailed));
        OnPropertyChanged(nameof(ShowRelatedStatus));
    }

    private static DiscoveryMusicItemViewModel CreateDiscoveryTrack(MusicTabMusicItemResponse row,
        Dictionary<Guid, DiscoveryContributorItemViewModel> artists)
    {
        var vocalCredits = row.Contributors.Where(credit => credit.IsVocal == true).ToArray();
        var credits = (vocalCredits.Length > 0 ? vocalCredits.AsEnumerable() : row.Contributors)
            .DistinctBy(credit => (credit.PersonPublicId, credit.FirstName, credit.LastName))
            .Select(Credit).ToArray();
        var seconds = row.DurationSeconds;
        var hasDuration = seconds is > 0 and < 86400;
        return new()
        {
            PublicId = row.PublicId, Title = row.Title, PersianTitle = row.PersianTitle,
            LikesCount = row.LikesCount, CoverMediaPublicId = row.CoverMediaPublicId,
            GenreTitle = row.GenreTitle ?? string.Empty, PersianGenreTitle = row.PersianGenreTitle ?? string.Empty,
            Duration = hasDuration ? TimeSpan.FromSeconds(seconds!.Value) : TimeSpan.Zero,
            HasKnownDuration = hasDuration, Contributors = credits
        };

        DiscoveryContributorItemViewModel Credit(MusicTabContributorItemResponse credit)
        {
            var id = credit.PersonPublicId.GetValueOrDefault();
            if (id != Guid.Empty && artists.TryGetValue(id, out var item)) return item;
            item = new()
            {
                PersonPublicId = id, FirstName = credit.FirstName, LastName = credit.LastName,
                ProfileMediaPublicId = credit.ProfileMediaPublicId
            };
            if (id != Guid.Empty) artists.Add(id, item);
            return item;
        }
    }

    internal async Task LoadRelatedArtworkAsync(DiscoveryMusicItemViewModel item, CancellationToken token)
    {
        if (item.CoverImage is null && item.CoverMediaPublicId is Guid cover)
            await LoadAsync(cover, item.CoverDecodeWidth, image => item.SetCoverImage(image.Image, image.Path));
        // The rail renders only two individual avatars. The model still keeps the complete credit list.
        for (var index = 0; index < Math.Min(item.Contributors.Count, 2); index++)
        {
            var person = item.Contributors[index];
            if (person.ProfileImage is null && person.ProfileMediaPublicId is Guid avatar)
                await LoadAsync(avatar, 72, image => person.SetProfileImage(image.Image));
        }

        async Task LoadAsync(Guid media, int pixels, Action<ProfileImageLoader.Result> apply)
        {
            try
            {
                var image = await ProfileImageLoader.LoadAsync(MizonApi, _mediaDownloader, media, token, pixels,
                    retryTransientMetadata: true);
                token.ThrowIfCancellationRequested();
                apply(image);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) { AppLog.Error("Related track artwork is unavailable.", error); }
        }
    }
}
