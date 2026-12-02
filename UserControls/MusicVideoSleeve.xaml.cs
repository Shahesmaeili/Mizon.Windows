using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Globalization;
using System.Numerics;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoSleeve : UserControl
{
    private readonly UISettings _motion = new();
    private Vector3Transition? _pushIn;
    private ScalarTransition? _dissolve;
    private Storyboard? _returnToPoster;
    private Image? _front, _incoming;
    private BitmapImage? _pending;
    private string _duration = string.Empty;
    private int _cut, _cutTime;

    public MusicVideoSleeve()
    {
        InitializeComponent();
    }

    internal void Configure(ImageSource? poster, Color accent, int seconds)
    {
        SetPoster(poster);
        ((SolidColorBrush)Resources["PrintAccent"]).Color = accent;
        DurationText.Text = _duration = FormatTime(seconds);
    }

    internal void SetPoster(ImageSource? poster)
    {
        if (ReferenceEquals(poster, Poster.Source)) return;
        EndFilm(animate: false);
        SetEmphasized(false, animate: false);
        Poster.Source = poster;
    }

    internal void ShowFrame(BitmapImage frame, int cut, int startSeconds)
    {
        CancelReturn();
        CancelPendingFrame();
        var incoming = _front == FrameA ? FrameB : FrameA;
        _incoming = incoming;
        _cut = cut;
        _cutTime = startSeconds;
        _pending = frame;
        frame.ImageOpened += FrameReady;
        frame.ImageFailed += FrameFailed;
        incoming.Source = frame;
        if (frame.PixelWidth > 0) PresentFrame(frame);
    }

    private static string FormatTime(int seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private void FrameReady(object sender, RoutedEventArgs args) => PresentFrame((BitmapImage)sender);

    private void FrameFailed(object sender, ExceptionRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, _pending)) CancelPendingFrame();
    }

    private void PresentFrame(BitmapImage frame)
    {
        if (!ReferenceEquals(frame, _pending) || _incoming is not { } next || !IsLoaded) return;
        CancelPendingFrame();
        _dissolve ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        next.OpacityTransition = _dissolve;
        next.Opacity = 1;
        if (_front is { } prior) prior.Opacity = 0;
        _front = next;
        FilmLayer.Opacity = 1;
        FrameMeter.Visibility = Visibility.Visible;
        for (var index = 0; index < FrameMeter.Children.Count; index++)
            FrameMeter.Children[index].Opacity = index == _cut ? 1 : .32;
        DurationText.Text = FormatTime(_cutTime);
    }

    private void CancelPendingFrame()
    {
        if (_pending is { } frame)
        {
            frame.ImageOpened -= FrameReady;
            frame.ImageFailed -= FrameFailed;
        }
        _pending = null;
        _incoming = null;
    }

    internal void EndFilm(bool animate)
    {
        CancelPendingFrame();
        DurationText.Text = _duration;
        FrameMeter.Visibility = Visibility.Collapsed;
        if (animate && _front is not null && IsLoaded && _motion.AnimationsEnabled)
        {
            if (_returnToPoster is not null) return;
            var fade = new DoubleAnimation { From = 1, To = 0, Duration = TimeSpan.FromMilliseconds(150) };
            Storyboard.SetTarget(fade, FilmLayer);
            Storyboard.SetTargetProperty(fade, "Opacity");
            _returnToPoster = new Storyboard();
            _returnToPoster.Children.Add(fade);
            _returnToPoster.Completed += ReturnCompleted;
            _returnToPoster.Begin();
            return;
        }
        ClearFilm();
    }

    private void ReturnCompleted(object? sender, object args)
    {
        if (ReferenceEquals(sender, _returnToPoster)) ClearFilm();
    }

    private void CancelReturn()
    {
        if (_returnToPoster is not { } fade) return;
        _returnToPoster = null;
        fade.Completed -= ReturnCompleted;
        fade.Stop();
    }

    private void ClearFilm()
    {
        CancelReturn();
        FilmLayer.Opacity = 0;
        FrameA.OpacityTransition = FrameB.OpacityTransition = null;
        FrameA.Opacity = FrameB.Opacity = 0;
        FrameA.Source = FrameB.Source = null;
        _front = null;
    }

    internal void SetEmphasized(bool emphasized, bool animate)
    {
        var motionEnabled = _motion.AnimationsEnabled && IsLoaded;
        var scale = emphasized && motionEnabled ? new Vector3(1.065f, 1.065f, 1) : Vector3.One;
        if (animate && motionEnabled && Poster.Scale == scale) return;

        Poster.ScaleTransition = animate && motionEnabled
            ? _pushIn ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(220) }
            : null;
        Poster.CenterPoint = new Vector3((float)(Poster.ActualWidth * .5), (float)(Poster.ActualHeight * .5), 0);
        Poster.Scale = scale;
    }

    private void Sleeve_Unloaded(object sender, RoutedEventArgs args)
    {
        if (IsLoaded) return;
        EndFilm(animate: false);
        _dissolve = null;
        SetEmphasized(false, animate: false);
        _pushIn = null;
    }

    internal void SetTitle(string title) => TitleText.Text = title;

    internal void SetSelected(bool selected) =>
        SelectedFrame.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;

    internal void SetWide(bool wide)
    {
        PaperEdge.Width = wide ? 13 : 7;
        TitleText.FontSize = wide ? 17 : 12;
        TitleText.Margin = wide ? new Thickness(23, 0, 10, 8) : new Thickness(12, 0, 5, 5);
        TimeTab.Margin = wide ? new Thickness(9) : new Thickness(5);
    }
}
