using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private readonly Dictionary<UIElement, MusicDetailsCommentItemViewModel> _visibleDiscussionRows = [];
    private readonly Dictionary<MusicDetailsCommentItemViewModel, CancellationTokenSource> _discussionPortraitRequests = [];
    private readonly SemaphoreSlim _discussionPortraitSlots = new(4);

    private void DiscussionComment_Prepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if ((uint)args.Index >= (uint)ViewModel.MusicDetailsComments.Count) return;
        var comment = ViewModel.MusicDetailsComments[args.Index];
        _visibleDiscussionRows[args.Element] = comment;
        RequestDiscussionPortrait(comment);
    }

    private void DiscussionComment_Clearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (_visibleDiscussionRows.Remove(args.Element, out var comment) &&
            _discussionPortraitRequests.Remove(comment, out var request))
            request.Cancel();
    }

    private void RequestDiscussionPortrait(MusicDetailsCommentItemViewModel comment)
    {
        if (!IsMusicDetailsActive || !ViewModel.IsCommentsDetailsSelected || comment.ProfileImage is not null ||
            comment.ProfileMediaPublicId is not Guid mediaId || mediaId == Guid.Empty ||
            _discussionPortraitRequests.ContainsKey(comment)) return;

        var request = new CancellationTokenSource();
        _discussionPortraitRequests.Add(comment, request);
        _ = LoadDiscussionPortraitAsync(comment, mediaId, request);
    }

    private async Task LoadDiscussionPortraitAsync(MusicDetailsCommentItemViewModel comment, Guid mediaId, CancellationTokenSource request)
    {
        using (request)
        {
            try
            {
                await _discussionPortraitSlots.WaitAsync(request.Token);
                try { await ViewModel.LoadMusicDetailsCommentProfileAsync(comment, mediaId, request.Token); }
                finally { _discussionPortraitSlots.Release(); }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error) { AppLog.Error("Track discussion portrait could not be loaded.", error); }
            finally
            {
                if (_discussionPortraitRequests.TryGetValue(comment, out var active) && ReferenceEquals(active, request))
                    _discussionPortraitRequests.Remove(comment);
            }
        }
    }

    private void StopDiscussionPortraitLoads()
    {
        if (_discussionPortraitRequests.Count == 0) return;
        var pending = _discussionPortraitRequests.Values.ToArray();
        _discussionPortraitRequests.Clear();
        foreach (var request in pending) request.Cancel();
    }
}
