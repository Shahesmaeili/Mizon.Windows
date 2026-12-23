using Microsoft.Graphics.Canvas;
using Mizon.Windows.Shared.Controls;
using Mizon.Windows.Infrastructure.Diagnostics;
using Microsoft.UI.Xaml;
using Mizon.Windows.Shell;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly TimeSpan TrackAccentDuration = TimeSpan.FromMilliseconds(240);
    private Window? _trackAccentWindow;
    private Color? _trackAccent;

    private void RefreshTrackAccent()
    {
        if (!IsMusicDetailsActive || !ReferenceEquals(ViewModel.NavigationService.CurrentInternalPage, this))
            return;

        var accent = WindowNativeInterop.ParseMediaAccent(ViewModel.PrimaryAccentColor);

        // Keep the previous color while the next track is still loading.
        if (accent is null && ViewModel.IsTrackMetadataLoading) return;
        if (_trackAccent == accent) return;

        _trackAccent = accent;
        if (accent is { } color && App.MainMizonWindow is { } window)
        {
            _trackAccentWindow = window;
            WindowNativeInterop.ApplyMediaBorder(window, this, color);
        }
        else RestoreTrackWindowBorder();

    }

    private CancellationTokenSource? _coverShadowSample;

    private async Task RefreshCoverShadowColorAsync()
    {
        _coverShadowSample?.Cancel();
        if (!_pageActive || _coverShadow is not { } shadow || ViewModel.CoverImagePath is not { Length: > 0 } path)
            return;

        using var sample = new CancellationTokenSource();
        _coverShadowSample = sample;
        var token = sample.Token;
        try
        {
            var color = await Task.Run(async () =>
            {
                var device = CanvasDevice.GetSharedDevice();
                using var bitmap = await CanvasBitmap.LoadAsync(device, path).AsTask(token).ConfigureAwait(false);
                return FeatureArtwork.SampleShadowColor(bitmap);
            }, token);
            if (!token.IsCancellationRequested && ReferenceEquals(shadow, _coverShadow) &&
                path == ViewModel.CoverImagePath && color is { } target)
                ApplyCoverShadowColor(shadow, target);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Track artwork perimeter could not be sampled.", error); }
        finally
        {
            if (ReferenceEquals(_coverShadowSample, sample)) _coverShadowSample = null;
        }
    }

    private void ApplyCoverShadowColor(Microsoft.UI.Composition.DropShadow shadow, Color target)
    {
        if (!CanAnimateTrackLoad)
        {
            shadow.StopAnimation(nameof(shadow.Color));
            shadow.Color = target;
            return;
        }

        using var easing = _compositor.CreateCubicBezierEasingFunction(new(.42f, 0), new(.58f, 1));
        using var tint = _compositor.CreateColorKeyFrameAnimation();
        tint.Duration = TrackAccentDuration;
        tint.InsertKeyFrame(1, target, easing);
        shadow.StartAnimation(nameof(shadow.Color), tint);
    }

    private void RestoreTrackWindowBorder()
    {
        if (_trackAccentWindow is not { } window) return;
        _trackAccentWindow = null;
        WindowNativeInterop.ReleaseMediaBorder(window, this);
    }
}
