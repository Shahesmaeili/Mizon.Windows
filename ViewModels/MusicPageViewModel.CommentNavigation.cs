using Mizon.API;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Common;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private int _commentDetailsRequestVersion;
    private Guid? _nextDiscussionComment;
    private bool _failedDiscussionAppend;
    private CancellationTokenSource? _discussionLoad;
    private CancellationToken TrackCommentToken => _musicLoadCancellationTokenSource?.Token ?? CancellationToken.None;
    internal Guid? DiscussionParentId { get; private set; }
    public MusicDetailsCommentItemViewModel? DiscussionParentComment { get => field; private set => SetField(ref field, value); }

    internal Task<bool> OpenDiscussionRepliesAsync(MusicDetailsCommentItemViewModel parent, CancellationToken token = default) =>
        LoadMusicDiscussionAsync(parent.PublicId, DiscussionSort, append: false, cancellationToken: token, openedParent: parent);

    internal Task<bool> OpenParentDiscussionAsync(CancellationToken token = default) =>
        DiscussionIsThread
            ? LoadMusicDiscussionAsync(DiscussionParentComment?.ParentPublicId, DiscussionSort, append: false, cancellationToken: token)
            : Task.FromResult(false);
    internal string DiscussionSort { get; private set; } = "newest";
    internal TimeSpan? DiscussionPlaybackPosition => HasCurrentTrackSource && _musicDuration > TimeSpan.Zero
        ? _audioPlayerService.Position : null;
    public bool DiscussionIsThread => DiscussionParentId.HasValue;
    public bool DiscussionHasSelection => DiscussionIsThread || HasFocusedMusicComment;
    public bool DiscussionHasMore { get => field; private set => SetField(ref field, value); }
    public bool DiscussionLoading { get => field; private set => SetField(ref field, value); }
    public bool DiscussionLoadFailed { get => field; private set => SetField(ref field, value); }
    public bool DiscussionEmpty { get => field; private set => SetField(ref field, value); }
    public bool HasFocusedMusicComment
    {
        get => field;
        private set { if (SetField(ref field, value)) OnPropertyChanged(nameof(DiscussionHasSelection)); }
    }

    internal async Task<bool> FocusMusicCommentAsync(Guid musicPublicId, Guid commentPublicId, CancellationToken token)
    {
        if (commentPublicId == Guid.Empty || !IsCurrentMusicLoad(musicPublicId, token)) return false;
        ClearFocusedMusicComment();
        SetDetailsSection(DetailsSection.Comments);
        return await LoadMusicDiscussionAsync(null, DiscussionSort, append: false, commentPublicId, token);
    }

    internal async Task<bool> LoadMusicDiscussionAsync(Guid? parent, string sort, bool append,
        Guid? focus = null, CancellationToken cancellationToken = default, MusicDetailsCommentItemViewModel? openedParent = null)
    {
        var musicId = _musicPublicId;
        if (musicId == Guid.Empty || (append && (_nextDiscussionComment is null || DiscussionLoading))) return false;
        cancellationToken.ThrowIfCancellationRequested();
        _discussionLoad?.Cancel();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, TrackCommentToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        _discussionLoad = linked;
        SetDetailsSection(DetailsSection.Comments);
        var version = ++_commentDetailsRequestVersion;
        DiscussionLoading = true;
        DiscussionLoadFailed = DiscussionEmpty = false;
        _failedDiscussionAppend = false;

        bool IsCurrent() => IsCurrentMusicLoad(musicId, token) && version == _commentDetailsRequestVersion && IsCommentsDetailsSelected;
        try
        {
            if (!append && focus is null) UpdateScope(parent);
            if (!await _dispatcherQueue.YieldForLayoutAsync(token) || !IsCurrent()) return false;
            MusicCommentItemResponse? selected = null;
            if (focus.HasValue)
            {
                var targeted = await MizonApi.SendRequestAsync(new MusicCommentsOperation(new()
                {
                    MusicPublicId = musicId, MusicCommentPublicId = focus
                }), token);
                if (!IsCurrent() || !targeted.IsSuccess || targeted.Content?.MusicComments.FirstOrDefault() is not { } match)
                    return false;
                selected = match;
                parent = match.ParentMusicCommentPublicId;
                UpdateScope(parent);
            }

            var response = await MizonApi.SendRequestAsync(new MusicCommentsOperation(new()
            {
                MusicPublicId = musicId, ParentMusicCommentPublicId = parent,
                PageSize = 24, After = append ? _nextDiscussionComment : null, Sort = sort
            }), token);
            if (!IsCurrent()) return false;
            if (!response.IsSuccess || response.Content is not { } page)
            {
                _failedDiscussionAppend = append;
                DiscussionLoadFailed = true;
                if (selected is null) return false;
                page = new();
            }

            if (!append)
            {
                ClearFocusedMusicComment();
                MusicDetailsComments.Clear();
                if (selected is not null)
                {
                    Add(selected, focused: true);
                    HasFocusedMusicComment = true;
                }
            }
            var loaded = MusicDetailsComments.Select(row => row.PublicId).ToHashSet();
            foreach (var comment in page.MusicComments)
                if (loaded.Add(comment.PublicId)) Add(comment, focused: false);
            _nextDiscussionComment = page.Next;
            DiscussionHasMore = page.Next.HasValue;
            DiscussionEmpty = !DiscussionLoadFailed && MusicDetailsComments.Count == 0;
            DiscussionLoading = false;
            if (parent is Guid parentId && DiscussionParentComment is null)
                await LoadDiscussionParentContextAsync(musicId, parentId, version, token);
            return IsCurrent();

            void UpdateScope(Guid? requestedParent)
            {
                var parentChanged = DiscussionParentId != requestedParent;
                var sortChanged = DiscussionSort != sort;
                if (parentChanged || sortChanged)
                {
                    _nextDiscussionComment = null;
                    DiscussionHasMore = false;
                    ClearFocusedMusicComment();
                    MusicDetailsComments.Clear();
                }
                if (parentChanged)
                {
                    DiscussionParentId = requestedParent;
                    DiscussionParentComment = openedParent;
                    OnPropertyChanged(nameof(DiscussionIsThread));
                    OnPropertyChanged(nameof(DiscussionHasSelection));
                }
                if (sortChanged)
                {
                    DiscussionSort = sort;
                    OnPropertyChanged(nameof(DiscussionSort));
                }
            }

            void Add(MusicCommentItemResponse comment, bool focused)
            {
                var item = CreateCommentItem(comment);
                item.IsActivityTarget = focused;
                MusicDetailsComments.Add(item);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException && IsCurrent())
        {
            Mizon.Windows.Services.AppLog.Error("Track discussion could not be loaded.", error);
            _failedDiscussionAppend = append;
            DiscussionLoadFailed = true;
            return false;
        }
        finally
        {
            if (ReferenceEquals(_discussionLoad, linked)) _discussionLoad = null;
            if (version == _commentDetailsRequestVersion) DiscussionLoading = false;
        }
    }

    private async Task LoadDiscussionParentContextAsync(Guid musicId, Guid parentId, int version, CancellationToken token)
    {
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicCommentsOperation(new()
            {
                MusicPublicId = musicId, MusicCommentPublicId = parentId
            }), token);
            if (IsCurrentMusicLoad(musicId, token) && version == _commentDetailsRequestVersion &&
                IsCommentsDetailsSelected && DiscussionParentId == parentId &&
                response is { IsSuccess: true, Content: { } content } &&
                content.MusicComments.FirstOrDefault() is { } parent)
                DiscussionParentComment = CreateCommentItem(parent);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { Mizon.Windows.Services.AppLog.Error("Track discussion context could not be loaded.", error); }
    }

    internal void CancelDiscussionLoad()
    {
        _commentDetailsRequestVersion++;
        _discussionLoad?.Cancel();
        _discussionLoad = null;
        DiscussionLoading = false;
    }

    internal async Task<bool> VoteOnMusicCommentAsync(MusicDetailsCommentItemViewModel comment, int vote, CancellationToken cancellationToken)
    {
        if (comment.IsVoting || !MusicDetailsComments.Contains(comment) || vote is < -1 or > 1) return false;
        var musicId = _musicPublicId;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, TrackCommentToken);
        comment.IsVoting = true;
        try
        {
            var result = await MizonApi.SendRequestAsync(new MusicCommentVoteOperation(new()
            {
                MusicPublicId = musicId, MusicCommentPublicId = comment.PublicId, Vote = vote
            }), linked.Token);
            if (!result.IsSuccess || result.Content is not { } counts || !IsCurrentMusicLoad(musicId, linked.Token)) return false;
            comment.ApplyVotes(counts.Likes, counts.Dislikes, counts.MyVote);
            return true;
        }
        finally { comment.IsVoting = false; }
    }

    private void ResetMusicDiscussion()
    {
        CancelDiscussionLoad();
        _nextDiscussionComment = null;
        _failedDiscussionAppend = false;
        DiscussionParentId = null;
        DiscussionParentComment = null;
        DiscussionHasMore = DiscussionLoading = DiscussionLoadFailed = DiscussionEmpty = false;
        OnPropertyChanged(nameof(DiscussionIsThread));
        OnPropertyChanged(nameof(DiscussionHasSelection));
    }

    private void ClearFocusedMusicComment()
    {
        HasFocusedMusicComment = false;
        foreach (var item in MusicDetailsComments) item.IsActivityTarget = false;
    }

    private static MusicDetailsCommentItemViewModel CreateCommentItem(MusicCommentItemResponse comment) => new()
    {
        PublicId = comment.PublicId,
        ClientPublicId = comment.ClientPublicId,
        FirstName = comment.FirstName,
        LastName = comment.LastName,
        Username = comment.Username,
        Text = comment.Text,
        Timestamp = comment.Timestamp,
        ProfileMediaPublicId = comment.ProfileMediaPublicId,
        Platform = comment.Platform,
        CreatedAt = comment.CreateDateTime,
        ParentPublicId = comment.ParentMusicCommentPublicId,
        ReplyCount = comment.Replies,
        Tags = comment.Tags,
        Likes = comment.Likes,
        Dislikes = comment.Dislikes,
        MyVote = comment.MyVote
    };
}
