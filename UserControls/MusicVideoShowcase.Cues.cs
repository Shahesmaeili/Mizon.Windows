using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Services;
using System;
using System.Globalization;
using Windows.Foundation;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoShowcase
{
    private Pointer? _jogPointer;
    private Point _jogStart;
    private int _jogScene = -1;
    private bool _showingStudioVideo;

    private static string FormatTime(double seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private void InitializeStudio()
    {
        SceneStrip.PreviewChanged += ShowScenePreview;
        SceneStrip.SceneRequested += PlaySelectedScene;
        foreach (var rate in new[] { .75, 1, 1.25, 1.5, 2 })
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = FormatSpeed(rate), Tag = rate, IsChecked = rate == 1,
                FlowDirection = FlowDirection.LeftToRight
            };
            item.Click += Speed_Click;
            SpeedMenu.Items.Add(item);
        }
    }

    private static string FormatSpeed(double rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private void Speed_Click(object sender, RoutedEventArgs args)
    {
        if (sender is RadioMenuFlyoutItem { Tag: double rate }) SetPreviewSpeed(rate);
    }

    private void Repeat_Click(object sender, RoutedEventArgs args)
    {
        if (!SetPreviewRepeat(RepeatButton.IsChecked == true)) RepeatButton.IsChecked = IsPreviewRepeating;
    }

    private async void PlaySelectedScene(int index) => await PlaySceneAsync(index);

    partial void StudioTransportChanged(bool showingVideo)
    {
        _showingStudioVideo = showingVideo;
        if (!CanPresent || showingVideo && _jogPointer is not null) CancelJog();
        if (!CanPresent || showingVideo && JogFrame.Source is not null)
        {
            SceneStrip.ClearPreview();
            ShowScenePreview(null, 0);
        }
        JogSurface.Visibility = showingVideo ? Visibility.Collapsed : Visibility.Visible;
        PosterGenreTag.Visibility = showingVideo ? Visibility.Collapsed : Visibility.Visible;
        OpticalLens.SetActive(CanPresent && !showingVideo);
        RepeatButton.IsChecked = IsPreviewRepeating;
        SpeedValue.Text = FormatSpeed(PreviewSpeed);
        foreach (var entry in SpeedMenu.Items)
        {
            if (entry is RadioMenuFlyoutItem { Tag: double rate } item && item.IsChecked != (rate == PreviewSpeed))
                item.IsChecked = rate == PreviewSpeed;
        }
        AutomationProperties.SetName(SpeedButton, Text("Speed") + " " + SpeedValue.Text);
        PlayLabel.Text = Text(WantsPreviewPlayback ? "PauseLabel" : "PlayLabel");
        UpdateRailPreview();
    }

    partial void StudioTimelineChanged(double position)
    {
        SceneStrip.SetPosition(position);
        var duration = Timeline.Maximum;
        var fraction = duration > 0 ? Math.Clamp(position / duration, 0, 1) : 0;
        if (SignalBed.Fill is LinearGradientBrush brush && brush.GradientStops[1].Offset != fraction)
        {
            brush.GradientStops[1].Offset = fraction;
            brush.GradientStops[2].Offset = fraction;
        }
    }

    private void ShowScenePreview(ImageSource? image, double seconds)
    {
        if (!_loaded || !_windowActive) image = null;
        var monitor = image is not null && _showingStudioVideo;
        var backdrop = image is not null && !_showingStudioVideo;
        MonitorFrame.Source = monitor ? image : null;
        SceneMonitor.Visibility = monitor ? Visibility.Visible : Visibility.Collapsed;
        JogFrame.Source = backdrop ? image : null;
        OpticalLens.SetExposure(backdrop ? image : _loaded ? HeroArt.ImageSource : null);
        JogFrame.Visibility = CueStamp.Visibility = backdrop ? Visibility.Visible : Visibility.Collapsed;
        OpticalLens.Visibility = backdrop && _jogPointer is null ? Visibility.Collapsed : Visibility.Visible;
        if (image is not null) MonitorTime.Text = CueTime.Text = FormatTime(seconds);
    }

    private void Jog_Pressed(object sender, PointerRoutedEventArgs args)
    {
        // Touch keeps the page's scroll gesture and has the four native scene buttons.
        if (!CanPresent || _jogPointer is not null || args.Pointer.PointerDeviceType == PointerDeviceType.Touch) return;
        var point = args.GetCurrentPoint(JogSurface);
        if (!point.Properties.IsLeftButtonPressed || !JogSurface.CapturePointer(args.Pointer)) return;
        _jogPointer = args.Pointer;
        _jogStart = point.Position;
        _jogScene = -1;
        OpticalLens.SetPressed(true);
        args.Handled = true;
    }

    private void Jog_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (!CanPresent || JogSurface.ActualWidth <= 0 || JogSurface.ActualHeight <= 0) return;
        var point = args.GetCurrentPoint(JogSurface).Position;
        var x = Math.Clamp(point.X / JogSurface.ActualWidth, 0, 1);
        OpticalLens.SetPointer(x, point.Y / JogSurface.ActualHeight);
        if (_jogPointer?.PointerId != args.Pointer.PointerId || _jogScene < 0 && Math.Abs(point.X - _jogStart.X) < 8) return;
        var index = MusicVideoScenes.SceneAt(Selected.Seconds, x * Selected.Seconds);
        if (_jogScene == index) return;
        _jogScene = index;
        ShowScenePreview(SceneStrip.GetFrame(index), MusicVideoScenes.StartSeconds(Selected.Seconds, index));
        args.Handled = true;
    }

    private async void Jog_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_jogPointer?.PointerId != args.Pointer.PointerId) return;
        var index = _jogScene;
        var point = args.GetCurrentPoint(JogSurface).Position;
        bool inside = point.X >= 0 && point.X <= JogSurface.ActualWidth && point.Y >= 0 && point.Y <= JogSurface.ActualHeight;
        var activate = CanPresent && (index >= 0 || inside);
        if (activate) OpticalLens.SetPressed(false);
        CancelJog();
        args.Handled = true;
        if (!activate) return;
        if (index >= 0) await PlaySceneAsync(index);
        else await PlayPreviewAsync();
    }

    private void Jog_Exited(object sender, PointerRoutedEventArgs args)
    {
        if (_jogPointer is null) OpticalLens.ResetPointer();
    }

    private void Jog_Canceled(object sender, PointerRoutedEventArgs args)
    {
        if (_jogPointer?.PointerId == args.Pointer.PointerId) CancelJog();
    }

    private void CancelJog()
    {
        if (_jogPointer is not { } pointer) return;
        _jogPointer = null;
        _jogScene = -1;
        JogSurface.ReleasePointerCapture(pointer);
        OpticalLens.ResetPointer();
        ShowScenePreview(null, 0);
    }
}
