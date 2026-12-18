using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;
using System.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly TimeSpan WaveformRevealDuration = TimeSpan.FromMilliseconds(390);
    private static readonly TimeSpan CommentRevealDuration = TimeSpan.FromMilliseconds(320);
    private Storyboard? _trackMetadataTransition;
    private Storyboard? _contributorTransition;
    private (Visual Visual, InsetClip Clip)? _trackWaveformReveal;
    private (Visual Visual, InsetClip Clip)? _trackCommentReveal;
    private (Visual Visual, InsetClip Clip)? _trackStructureReveal;
    private long _trackWaveformRevealStart;
    private bool _trackMetadataPending = true;
    private bool _trackWaveformPending = true;
    private bool _trackCommentsPending = true;

    private bool CanAnimateTrackLoad =>
        _pageActive && XamlRoot?.IsHostVisible == true && _waveformAnimations.AnimationsEnabled;

    private void RefreshTrackLoadingPresentation()
    {
        if (!_pageActive) return;

        var trackIsCurrent = IsMusicDetailsActive;
        RefreshContributorLoading();
        var metadataPending = !trackIsCurrent || ViewModel.IsTrackMetadataLoading;
        var metadataFailed = trackIsCurrent && !metadataPending && ViewModel.TrackMetadataLoadFailed;
        if (metadataPending || metadataFailed)
        {
            StopTrackMetadataTransition();
            TrackMetadataSkeleton.Visibility = metadataPending ? Visibility.Visible : Visibility.Collapsed;
            TrackMetadataContent.Visibility = Visibility.Collapsed;
            TrackMetadataError.Visibility = metadataFailed ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            TrackMetadataError.Visibility = Visibility.Collapsed;
            TrackMetadataContent.Visibility = Visibility.Visible;
            if (_trackMetadataPending)
            {
                if (CanAnimateTrackLoad && TrackMetadataContent.IsLoaded)
                    StartTrackMetadataTransition();
                else
                    TrackMetadataSkeleton.Visibility = Visibility.Collapsed;
            }
        }
        _trackMetadataPending = metadataPending;

        var waveformPending = !trackIsCurrent || ViewModel.IsTrackWaveformLoading;
        var commentsPending = !trackIsCurrent || ViewModel.IsTrackCommentsLoading;
        TrackWaveformSkeleton.Visibility = waveformPending ? Visibility.Visible : Visibility.Collapsed;
        TrackCommentSkeleton.Visibility = commentsPending ? Visibility.Visible : Visibility.Collapsed;
        WaveformScroller.IsTabStop = !waveformPending && ViewModel.Bars.Count > 0;
        if (waveformPending && !_trackWaveformPending)
            StopTrackTimelineTransitions();
        var revealBars = _trackWaveformPending && !waveformPending && ViewModel.Bars.Count > 0;
        var revealComments = _trackCommentsPending && !commentsPending && ViewModel.EqualizerComments.Count > 0;
        _trackWaveformPending = waveformPending;
        _trackCommentsPending = commentsPending;
        if (CanAnimateTrackLoad && (revealBars || revealComments))
            QueueTrackTimelineReveal(revealBars, revealComments);
    }

    private void RefreshContributorLoading()
    {
        if (!_pageActive) return;
        if (ViewModel.IsTrackContributorsLoading)
        {
            StopContributorTransition();
            ContributorSkeleton.Visibility = Visibility.Visible;
            ContributorRail.Visibility = Visibility.Collapsed;
            return;
        }

        ContributorRail.Visibility = Visibility.Visible;
        if (_contributorTransition is not null || ContributorSkeleton.Visibility != Visibility.Visible) return;
        if (!CanAnimateTrackLoad)
        {
            StopContributorTransition();
            return;
        }

        var transition = new Storyboard();
        Fade(ContributorSkeleton, 1, 0);
        if (ViewModel.Contributors.Count > 0) Fade(ContributorRail, 0, 1);
        _contributorTransition = transition;
        transition.Completed += ContributorTransition_Completed;
        transition.Begin();

        void Fade(UIElement element, double from, double to)
        {
            var animation = new DoubleAnimation { From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(180)) };
            Storyboard.SetTarget(animation, element);
            Storyboard.SetTargetProperty(animation, nameof(Opacity));
            transition.Children.Add(animation);
        }
    }

    private void ContributorTransition_Completed(object? sender, object args)
    {
        if (ReferenceEquals(sender, _contributorTransition)) StopContributorTransition();
    }

    private void StopContributorTransition()
    {
        if (_contributorTransition is { } transition)
        {
            _contributorTransition = null;
            transition.Completed -= ContributorTransition_Completed;
            transition.Stop();
        }
        ContributorSkeleton.Visibility = Visibility.Collapsed;
    }

    private void StartTrackMetadataTransition()
    {
        StopTrackMetadataTransition();
        _trackMetadataTransition = new Storyboard();
        AddOpacityAnimation(TrackMetadataContent, 0, 1);
        AddOpacityAnimation(TrackMetadataSkeleton, 1, 0);
        _trackMetadataTransition.Completed += TrackMetadataTransition_Completed;
        _trackMetadataTransition.Begin();

        void AddOpacityAnimation(UIElement target, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(180))
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, nameof(Opacity));
            _trackMetadataTransition.Children.Add(animation);
        }
    }

    private void TrackMetadataTransition_Completed(object? sender, object args)
    {
        if (!ReferenceEquals(sender, _trackMetadataTransition)) return;
        TrackMetadataSkeleton.Visibility = Visibility.Collapsed;
        StopTrackMetadataTransition();
    }

    private void StopTrackMetadataTransition()
    {
        if (_trackMetadataTransition is not { } transition) return;
        _trackMetadataTransition = null;
        transition.Completed -= TrackMetadataTransition_Completed;
        transition.Stop();
    }

    private void QueueTrackTimelineReveal(bool bars, bool comments)
    {
        var trackId = MusicPublicId;
        if (bars) TrackWaveformLayer.Opacity = 0;
        if (comments) TrackCommentLayer.Opacity = 0;
        if (DispatcherQueue.TryEnqueue(() =>
        {
            if (MusicPublicId != trackId || !IsMusicDetailsActive) return;
            if (!CanAnimateTrackLoad)
            {
                StopTrackTimelineTransitions();
                return;
            }
            if (bars && !ViewModel.IsTrackWaveformLoading && TrackWaveformLayer.IsLoaded)
            {
                StartTrackTimelineSweep(TrackWaveformLayer, ref _trackWaveformReveal, WaveformRevealDuration, TimeSpan.Zero);
                _trackWaveformRevealStart = Stopwatch.GetTimestamp();
            }
            if (comments && !ViewModel.IsTrackCommentsLoading && TrackCommentLayer.IsLoaded)
            {
                var delay = _trackWaveformRevealStart == 0
                    ? TimeSpan.Zero
                    : WaveformRevealDuration - Stopwatch.GetElapsedTime(_trackWaveformRevealStart);
                StartTrackTimelineSweep(TrackCommentLayer, ref _trackCommentReveal, CommentRevealDuration, delay);
            }
            if (bars) TrackWaveformLayer.Opacity = 1;
            if (comments) TrackCommentLayer.Opacity = 1;
        })) return;

        StopTrackTimelineTransitions();
    }

    private void RevealTrackStructures()
    {
        ReleaseClip(ref _trackStructureReveal);
        TrackStructureLayer.Opacity = 1;
        var structures = ViewModel.WaveformStructures;
        if (!IsMusicDetailsActive || !CanAnimateTrackLoad || structures.Count == 0) return;

        TrackStructureLayer.Opacity = 0;
        var track = MusicPublicId;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(ViewModel.WaveformStructures, structures) || MusicPublicId != track || !_pageActive) return;
            if (CanAnimateTrackLoad && TrackStructureLayer.IsLoaded)
                StartTrackTimelineSweep(TrackStructureLayer, ref _trackStructureReveal, WaveformRevealDuration, TimeSpan.Zero);
            TrackStructureLayer.Opacity = 1;
        }))
            TrackStructureLayer.Opacity = 1;
    }

    private void StartTrackTimelineSweep(FrameworkElement target, ref (Visual Visual, InsetClip Clip)? reveal,
        TimeSpan duration, TimeSpan delay)
    {
        if (reveal is null)
        {
            var layer = ElementCompositionPreview.GetElementVisual(target);
            reveal = (layer, layer.Compositor.CreateInsetClip());
        }
        var (visual, clip) = reveal.Value;
        visual.Clip = clip;
        var width = MusicWaveformTimeline.Width;
        var start = (float)Math.Clamp(width - WaveformScroller.HorizontalOffset, 0, width);
        var visibleEnd = (float)Math.Max(0, start - WaveformScroller.ViewportWidth);
        using var sweep = visual.Compositor.CreateScalarKeyFrameAnimation();
        sweep.Duration = duration;
        sweep.DelayTime = delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        sweep.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        sweep.InsertKeyFrame(0, start);
        sweep.InsertKeyFrame(0.88f, visibleEnd);
        sweep.InsertKeyFrame(1, 0f);
        clip.StartAnimation(nameof(InsetClip.RightInset), sweep);
    }

    private void StopTrackTimelineTransitions()
    {
        ReleaseClip(ref _trackWaveformReveal);
        ReleaseClip(ref _trackCommentReveal);
        ReleaseClip(ref _trackStructureReveal);
        TrackStructureLayer.Opacity = 1;
        TrackWaveformLayer.Opacity = 1;
        TrackCommentLayer.Opacity = 1;
        _trackWaveformRevealStart = 0;

    }

    private static void ReleaseClip(ref (Visual Visual, InsetClip Clip)? reveal)
        {
            if (reveal is not { } resources) return;
            var (visual, clip) = resources;
            clip.StopAnimation(nameof(InsetClip.RightInset));
            visual.Clip = null;
            clip.Dispose();
            reveal = null;
        }

    private void StopTrackLoadMotion()
    {
        StopContributorTransition();
        StopTrackMetadataTransition();
        StopTrackTimelineTransitions();
        if (!_trackMetadataPending)
            TrackMetadataSkeleton.Visibility = Visibility.Collapsed;
    }
}
