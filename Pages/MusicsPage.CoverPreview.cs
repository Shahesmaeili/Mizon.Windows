using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Services;
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private bool _isCoverPreviewOpen;
    private ConnectedAnimation? _coverPreviewAnimation;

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
        CancelCoverPreviewAnimation();
        var useMotion = _waveformAnimations.AnimationsEnabled;
        CoverPreviewChrome.OpacityTransition = useMotion ? CoverPreviewFade : null;
        if (open)
        {
            OpenCoverPreview(useMotion, restoreFocus);
        }
        else
        {
            CloseCoverPreview(useMotion, restoreFocus);
        }
        return true;
    }

    private void OpenCoverPreview(bool animate, bool restoreFocus)
    {
        MainGrid.UpdateLayout();
        var thumbnail = PrepareReturnSource();
        var animation = animate && IsThumbnailVisible(thumbnail) ? PreparePreviewAnimation(thumbnail) : null;
        // WinUI has captured the opening source. Keep the return anchor still until the preview closes.
        if (_musicVisual is { } visual)
        {
            visual.StopAnimation("Scale");
            visual.Scale = Vector3.One;
        }
        ExpandedCoverImage.Source = TrackCoverImage.Source ?? thumbnail.Source;
        UpdateCoverPreviewRatio();
        CoverPreviewFrame.Opacity = 1;
        CoverPreviewOverlay.IsHitTestVisible = true;
        CoverPreviewOverlay.Visibility = Visibility.Visible;
        CoverPreviewChrome.Opacity = 1;

        // The expanded frame was collapsed. The first arrangement must finish before TryStart
        // captures its final bounds, including the ScrollViewer's fitted content.
        MainGrid.UpdateLayout();
        CoverPreviewScrollViewer.ChangeView(0, 0, 1f, disableAnimation: true);
        if (restoreFocus) CloseCoverButton.Focus(FocusState.Programmatic);
        DetailsScroller.IsEnabled = false;
        StartPreviewAnimation(animation, CoverPreviewFrame);
    }

    private void CloseCoverPreview(bool animate, bool restoreFocus)
    {
        MainGrid.UpdateLayout();
        var animation = animate ? PreparePreviewAnimation(CoverPreviewFrame) : null;
        DetailsScroller.IsEnabled = true;
        CoverPreviewOverlay.IsHitTestVisible = false;
        CoverPreviewChrome.Opacity = 0;
        if (restoreFocus) CoverButton.Focus(FocusState.Programmatic);

        MainGrid.UpdateLayout();
        var thumbnail = PrepareReturnSource();
        if (animation is not null)
        {
            if (!IsThumbnailVisible(thumbnail)) animation.Cancel();
            else if (StartPreviewAnimation(animation, thumbnail))
            {
                CoverPreviewFrame.Opacity = 0;
                return;
            }
        }
        HideCoverPreview();
    }

    private Image PrepareReturnSource() =>
        _navigationPreviewReady && NavigationCoverImage.Opacity > 0 ? NavigationCoverImage : TrackCoverImage;

    private bool IsThumbnailVisible(Image image)
    {
        if (!HasCoverBounds(image) || image.Opacity <= 0 ||
            image.Source is not BitmapSource { PixelWidth: > 0 }) return false;

        var bounds = image.TransformToVisual(DetailsScroller)
            .TransformBounds(new Rect(0, 0, image.ActualWidth, image.ActualHeight));
        bounds.Intersect(new Rect(0, 0, DetailsScroller.ViewportWidth, DetailsScroller.ViewportHeight));
        return bounds.Width > 0 && bounds.Height > 0;
    }

    private static bool HasCoverBounds(FrameworkElement element) =>
        element.IsLoaded && element.ActualWidth > 0 && element.ActualHeight > 0;

    private static ConnectedAnimation? PreparePreviewAnimation(FrameworkElement source)
    {
        if (!HasCoverBounds(source)) return null;
        try
        {
            var animation = ConnectedAnimationService.GetForCurrentView().PrepareToAnimate("MusicCoverPreview", source);
            animation.Configuration = new BasicConnectedAnimationConfiguration();
            return animation;
        }
        catch (COMException error)
        {
            AppLog.Error("The cover preview animation could not be prepared.", error);
            return null;
        }
    }

    private bool StartPreviewAnimation(ConnectedAnimation? animation, FrameworkElement destination)
    {
        if (animation is null) return false;
        _coverPreviewAnimation = animation;
        animation.Completed += CoverPreviewAnimation_Completed;
        try
        {
            if (HasCoverBounds(destination) && animation.TryStart(destination)) return true;
        }
        catch (COMException error)
        {
            AppLog.Error("The cover preview animation could not be started.", error);
        }
        CancelCoverPreviewAnimation();
        return false;
    }

    private void CoverPreviewAnimation_Completed(ConnectedAnimation sender, object args)
    {
        if (!ReferenceEquals(_coverPreviewAnimation, sender)) return;
        sender.Completed -= CoverPreviewAnimation_Completed;
        _coverPreviewAnimation = null;
        if (!_isCoverPreviewOpen) HideCoverPreview();
    }

    private void CancelCoverPreviewAnimation()
    {
        if (_coverPreviewAnimation is not { } animation) return;
        _coverPreviewAnimation = null;
        animation.Completed -= CoverPreviewAnimation_Completed;
        animation.Cancel();
    }

    private void CancelCoverPreviewForLayoutChange()
    {
        if (_coverPreviewAnimation is null) return;
        CancelCoverPreviewAnimation();
        if (!_isCoverPreviewOpen) HideCoverPreview();
    }

    private void CoverPreviewFrame_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        // At 100% the content and the viewport share the same bounds; zooming can then pan
        // without turning the unscaled bitmap size into the connected-animation endpoint.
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
        CancelCoverPreviewAnimation();
        DetailsScroller.IsEnabled = true;
        CoverPreviewChrome.Opacity = 0;
        HideCoverPreview();
    }

    private void HideCoverPreview()
    {
        CoverPreviewOverlay.IsHitTestVisible = false;
        CoverPreviewOverlay.Visibility = Visibility.Collapsed;
        ExpandedCoverImage.Source = null;
    }

    private void ResetCoverZoomButton_Click(object sender, RoutedEventArgs args) =>
        CoverPreviewScrollViewer.ChangeView(0, 0, 1f, disableAnimation: false);

    private void ZoomInCover_Click(object sender, RoutedEventArgs args) => AdjustCoverZoom(1.25f);

    private void ZoomOutCover_Click(object sender, RoutedEventArgs args) => AdjustCoverZoom(0.8f);

    private void AdjustCoverZoom(float factor) => CoverPreviewScrollViewer.ChangeView(null, null,
        Math.Clamp(CoverPreviewScrollViewer.ZoomFactor * factor, CoverPreviewScrollViewer.MinZoomFactor,
            CoverPreviewScrollViewer.MaxZoomFactor), disableAnimation: false);
}
