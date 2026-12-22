using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Infrastructure.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly TimeSpan CoverPreviewDuration = TimeSpan.FromMilliseconds(280);
    private bool _isCoverPreviewOpen;
    private bool _restoreCoverFocus;
    private Visual? _coverTravelVisual;
    private Visual? _coverFrameVisual;
    private CompositionScopedBatch? _coverPreviewMotion;
    private DispatcherQueueTimer? _coverPreviewDeadline;

    private void CoverButton_Click(object sender, RoutedEventArgs args) =>
        SetCoverPreview(true, restoreFocus: true);

    private void BackButton_Click(object sender, RoutedEventArgs args) =>
        SetCoverPreview(false, restoreFocus: true);

    private bool SetCoverPreview(bool open, bool restoreFocus = false)
    {
        if (!_pageActive) return false;
        if (open == _isCoverPreviewOpen) return true;
        if (open && (ViewModel.CurrentMusicPublicId != MusicPublicId ||
                     string.IsNullOrWhiteSpace(ViewModel.CoverImagePath))) return false;

        _isCoverPreviewOpen = open;
        _restoreCoverFocus = !open && restoreFocus;
        var animate = _waveformAnimations.AnimationsEnabled && XamlRoot?.IsHostVisible == true;
        CoverPreviewChrome.OpacityTransition = animate ? CoverPreviewFade : null;
        if (open) OpenCoverPreview(animate, restoreFocus);
        else CloseCoverPreview(animate);
        return true;
    }

    private void OpenCoverPreview(bool animate, bool restoreFocus)
    {
        var wasHidden = CoverPreviewOverlay.Visibility == Visibility.Collapsed;
        if (wasHidden)
        {
            ExpandedCoverImage.Source = HasCurrentDestinationCover() ? TrackCoverImage.Source : VisibleCoverSource;
            UpdateCoverPreviewRatio();
            // The thumbnail is the return anchor, so keep its playback pulse still
            // until the preview has settled back into the page.
            if (_musicVisual is { } visual)
            {
                visual.StopAnimation("Scale");
                visual.Scale = Vector3.One;
            }
        }

        CoverPreviewOverlay.IsHitTestVisible = true;
        CoverPreviewOverlay.Visibility = Visibility.Visible;
        CoverPreviewChrome.Opacity = 1;
        MainGrid.UpdateLayout();
        if (wasHidden) CoverPreviewScrollViewer.ChangeView(0, 0, 1f, disableAnimation: true);
        if (restoreFocus) CloseCoverButton.Focus(FocusState.Programmatic);

        if (!animate || !TryGetThumbnailPose(out var thumbnailPose) ||
            !StartCoverPreviewMotion(thumbnailPose, CoverPreviewPose.AtRest))
            FinishCoverPreviewMotion();
    }

    private void CloseCoverPreview(bool animate)
    {
        // Restore thumbnail focus after the flight so it cannot scroll the return anchor mid-animation.
        CoverPreviewOverlay.IsHitTestVisible = false;
        CoverPreviewChrome.Opacity = 0;
        MainGrid.UpdateLayout();
        if (!animate || !TryGetThumbnailPose(out var thumbnailPose) ||
            !StartCoverPreviewMotion(CoverPreviewPose.AtRest, thumbnailPose))
            FinishCoverPreviewMotion();
    }

    private bool IsNavigationCoverVisible => _navigationPreviewReady && NavigationCoverImage.Opacity > 0;
    private FrameworkElement VisibleCoverElement => IsNavigationCoverVisible ? NavigationCoverImage : TrackCoverImage;
    private Microsoft.UI.Xaml.Media.ImageSource? VisibleCoverSource =>
        IsNavigationCoverVisible ? NavigationCoverBrush.ImageSource : TrackCoverImage.Source;

    private bool TryGetThumbnailPose(out CoverPreviewPose pose)
    {
        pose = CoverPreviewPose.AtRest;
        return VisibleCoverElement is { IsLoaded: true, Opacity: > 0 } &&
            VisibleCoverSource is BitmapSource { PixelWidth: > 0 }
            && CoverPreviewAnchor.IsLoaded
            && CoverPreviewPose.TryMatch(BoundsInPage(CoverPreviewAnchor), BoundsInPage(CoverButton), DetailViewport(), out pose);
    }

    private Rect BoundsInPage(FrameworkElement element) => element.TransformToVisual(MainGrid)
        .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private Rect DetailViewport() => DetailsScroller.TransformToVisual(MainGrid)
        .TransformBounds(new Rect(0, 0, DetailsScroller.ViewportWidth, DetailsScroller.ViewportHeight));

    private bool StartCoverPreviewMotion(CoverPreviewPose start, CoverPreviewPose end)
    {
        try
        {
            var interrupted = _coverPreviewMotion is not null;
            StopCoverPreviewCompletion();
            if (_coverTravelVisual is null)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(CoverPreviewTravel, true);
                _coverTravelVisual = ElementCompositionPreview.GetElementVisual(CoverPreviewTravel);
            }
            if (_coverFrameVisual is null)
            {
                _coverFrameVisual = ElementCompositionPreview.GetElementVisual(CoverPreviewFrame);
                _coverFrameVisual.CenterPoint = Vector3.Zero;
            }
            if (!interrupted) ApplyCoverPose(start);

            var compositor = _coverFrameVisual.Compositor;
            using var easing = compositor.CreateCubicBezierEasingFunction(new(.22f, .8f), new(.25f, 1));
            using var translate = compositor.CreateVector3KeyFrameAnimation();
            using var scale = compositor.CreateVector3KeyFrameAnimation();
            translate.InsertExpressionKeyFrame(0, "this.StartingValue");
            scale.InsertExpressionKeyFrame(0, "this.StartingValue");
            translate.InsertKeyFrame(1, end.Translation, easing);
            scale.InsertKeyFrame(1, end.Scale, easing);
            translate.Duration = scale.Duration = CoverPreviewDuration;

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            _coverPreviewMotion = batch;
            batch.Completed += CoverPreviewMotion_Completed;
            try
            {
                _coverTravelVisual.Properties.StartAnimation("Translation", translate);
                _coverFrameVisual.StartAnimation("Scale", scale);
            }
            finally { batch.End(); }

            _coverPreviewDeadline ??= DispatcherQueue.CreateTimer();
            _coverPreviewDeadline.IsRepeating = false;
            _coverPreviewDeadline.Interval = TimeSpan.FromSeconds(1);
            _coverPreviewDeadline.Tick += CoverPreviewDeadline_Tick;
            _coverPreviewDeadline.Start();
            return true;
        }
        catch (COMException error)
        {
            AppLog.Error("Cover preview motion could not be started.", error);
            return false;
        }
    }

    private void ApplyCoverPose(CoverPreviewPose pose)
    {
        // Translation is applied by the parent, so scale cannot alter the travel distance.
        if (_coverTravelVisual is { } travel)
        {
            travel.Properties.StopAnimation("Translation");
            travel.Properties.InsertVector3("Translation", pose.Translation);
        }
        if (_coverFrameVisual is { } frame)
        {
            frame.StopAnimation("Scale");
            frame.Scale = pose.Scale;
        }
    }

    private void CoverPreviewMotion_Completed(object sender, CompositionBatchCompletedEventArgs args)
    {
        if (ReferenceEquals(sender, _coverPreviewMotion)) FinishCoverPreviewMotion();
    }

    private void CoverPreviewDeadline_Tick(DispatcherQueueTimer sender, object args) => FinishCoverPreviewMotion();

    private void StopCoverPreviewCompletion()
    {
        if (_coverPreviewDeadline is { } deadline)
        {
            deadline.Stop();
            deadline.Tick -= CoverPreviewDeadline_Tick;
        }

        if (_coverPreviewMotion is not { } batch) return;
        _coverPreviewMotion = null;
        batch.Completed -= CoverPreviewMotion_Completed;
        batch.Dispose();
    }

    private void FinishCoverPreviewMotion()
    {
        StopCoverPreviewCompletion();
        if (!_isCoverPreviewOpen)
        {
            CoverPreviewOverlay.IsHitTestVisible = false;
            CoverPreviewOverlay.Visibility = Visibility.Collapsed;
            ExpandedCoverImage.Source = null;
            if (_restoreCoverFocus && _pageActive) RestoreCoverFocus();
            _restoreCoverFocus = false;
        }
        ApplyCoverPose(CoverPreviewPose.AtRest);
    }

    private void DetailsScroller_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (_isCoverPreviewOpen)
            args.TryCancel();
        else if (CoverPreviewOverlay.Visibility == Visibility.Visible)
            _restoreCoverFocus = false; // Respect focus the user chose during dismissal.
    }

    private void RestoreCoverFocus(bool suppressScroll = false)
    {
        var restoreScroll = DetailsScroller.BringIntoViewOnFocusChange;
        if (suppressScroll || (CoverButton.IsLoaded && CoverPreviewPose.IsVisible(BoundsInPage(CoverButton), DetailViewport())))
            DetailsScroller.BringIntoViewOnFocusChange = false;
        try { CoverButton.Focus(FocusState.Programmatic); }
        finally { DetailsScroller.BringIntoViewOnFocusChange = restoreScroll; }
    }

    private void CancelCoverPreviewForLayoutChange()
    {
        if (_coverPreviewMotion is not null) FinishCoverPreviewMotion();
    }

    private void CoverPreviewOverlay_SizeChanged(object sender, SizeChangedEventArgs args) =>
        CoverPreviewClip.Rect = new Rect(0, 0, args.NewSize.Width, args.NewSize.Height);

    private void CoverPreviewAnchor_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        // Keep the unzoomed image exactly inside the fitted viewport. The entire
        // viewport moves as one visual, including any active pan or zoom.
        ExpandedCoverImage.Width = args.NewSize.Width;
        ExpandedCoverImage.Height = args.NewSize.Height;
        CancelCoverPreviewForLayoutChange();
    }

    private void ExpandedCoverImage_ImageOpened(object sender, RoutedEventArgs args)
    {
        if (_isCoverPreviewOpen) UpdateCoverPreviewRatio();
    }

    private void UpdateCoverPreviewRatio()
    {
        var ratio = ExpandedCoverImage.Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } source
            ? (double)source.PixelWidth / source.PixelHeight : 1;
        if (CoverPreviewLayout.Ratio != ratio) CoverPreviewLayout.Ratio = ratio;
    }

    private void ResetCoverPreview()
    {
        _isCoverPreviewOpen = false;
        _restoreCoverFocus = false;
        CoverPreviewChrome.Opacity = 0;
        FinishCoverPreviewMotion();
        _coverTravelVisual = null;
        _coverFrameVisual = null;
        _coverPreviewDeadline = null;
    }

    private void ResetCoverZoomButton_Click(object sender, RoutedEventArgs args) =>
        CoverPreviewScrollViewer.ChangeView(0, 0, 1f, disableAnimation: false);

    private void ZoomInCover_Click(object sender, RoutedEventArgs args) => AdjustCoverZoom(1.25f);

    private void ZoomOutCover_Click(object sender, RoutedEventArgs args) => AdjustCoverZoom(0.8f);

    private void AdjustCoverZoom(float factor) => CoverPreviewScrollViewer.ChangeView(null, null,
        Math.Clamp(CoverPreviewScrollViewer.ZoomFactor * factor, CoverPreviewScrollViewer.MinZoomFactor,
            CoverPreviewScrollViewer.MaxZoomFactor), disableAnimation: false);
}
