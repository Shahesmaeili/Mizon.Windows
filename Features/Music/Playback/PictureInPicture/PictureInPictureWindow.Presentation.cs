using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell;
using Symbol = FluentIcons.Common.Symbol;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

public sealed partial class PictureInPictureWindow
{
    private void Root_Loaded(object sender, RoutedEventArgs args)
    {
        EnsureArtworkGlow();
        AttachDragRegions();
        UpdateCaptionInset();
        UpdateSeekRailState(initialize: true);
        if (_presented) return;
        if (Root.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is null)
            PlayButton.Focus(FocusState.Programmatic);
        _presented = true;
        if (!_settings.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(LayoutRoot);
        using var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0, 0); animation.InsertKeyFrame(1, 1);
        animation.Duration = TimeSpan.FromMilliseconds(220);
        visual.StartAnimation("Opacity", animation);
    }
    private void Root_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var (width, height) = (args.NewSize.Width, args.NewSize.Height);
        // Restore the visible inset that the old frame and its inner padding provided.
        var inset = width < 330 || height < 190 ? 12 : 16;
        const double columnGap = 10;
        const double minimumTransportWidth = 106;
        var coverHeight = Math.Max(0, height - 2 * inset);
        var coverWidth = Math.Clamp(width - 2 * inset - columnGap - minimumTransportWidth, 0, coverHeight);
        PlayerBody.Margin = new Thickness(inset);
        ArtworkHost.Width = coverWidth;
        ArtworkHost.Height = coverHeight;
        UpdateCaptionInset();
        if (_artworkGlow is not null) _artworkGlow.Size = new Vector2((float)coverWidth, (float)coverHeight);
    }
    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!_closed && (args.DidSizeChange || args.DidPresenterChange)) UpdateCaptionInset();
    }
    private void UpdateCaptionInset()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1;
        var caption = AppWindow.TitleBar;
        var left = Math.Max(0, caption.LeftInset / scale);
        var right = Math.Max(0, caption.RightInset / scale);
        var onLeft = left > right;
        var width = onLeft ? left : right;
        var height = caption.Height > 0 ? caption.Height / scale : 30;
        var top = 0d;

        if (GetNativeCloseBounds() is { } close && AppWindow.ClientSize.Width > 0)
        {
            onLeft = close.X + close.Width / 2d < AppWindow.ClientSize.Width / 2d;
            width = close.Width / scale;
            height = close.Height / scale;
            top = Math.Max(0, close.Y / scale);
            if (onLeft) left = Math.Max(left, (close.X + close.Width) / scale);
            else right = Math.Max(right, (AppWindow.ClientSize.Width - close.X) / scale);
        }

        Grid.SetColumn(ReturnButton, onLeft ? 1 : 3);
        ReturnButton.Width = width > 0 ? width : 46;
        ReturnButton.Height = height;
        ReturnButton.Margin = new Thickness(0, top, 0, 0);
        LeftCaptionInset.Width = new GridLength(left);
        RightCaptionInset.Width = new GridLength(right);
        Header.Height = Math.Max(caption.Height / scale, top + height);

        var controlTop = Math.Max(0, Math.Max(30, Header.Height) - PlayerBody.Margin.Top);
        if (ControlColumn.Margin.Top != controlTop)
            ControlColumn.Margin = new Thickness(0, controlTop, 0, 0);
        QueueDragRegionsUpdate();
    }
    private void EnsureArtworkGlow()
    {
        if (_artworkGlow is not null) return;
        var compositor = ElementCompositionPreview.GetElementVisual(ArtworkHost).Compositor;
        _artworkShadow = compositor.CreateDropShadow();
        _artworkShadow.BlurRadius = 28;
        _artworkShadow.Opacity = .32f;
        _artworkShadow.Offset = new Vector3(0, 4, 0);
        _artworkShadow.Color = _accent;
        _artworkGlow = compositor.CreateSpriteVisual();
        _artworkGlow.Size = new Vector2((float)ArtworkHost.Width, (float)ArtworkHost.Height);
        _artworkGlow.Shadow = _artworkShadow;
        ElementCompositionPreview.SetElementChildVisual(ArtworkGlowHost, _artworkGlow);
    }
    private void ApplyAccent(string? value)
    {
        if (_accentInitialized && string.Equals(value, _accentText, StringComparison.Ordinal)) return;
        _accentInitialized = true;
        _accentText = value;
        _accent = global::Windows.UI.Color.FromArgb(255, 145, 222, 197);
        var hex = value.AsSpan().Trim().TrimStart('#');
        if ((hex.Length == 6 || hex.Length == 8) && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            _accent = global::Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        // Keep dark artwork accents legible on the slate surface; preserve its hue.
        var readable = MixWithWhite(_accent, .35);
        ((SolidColorBrush)Root.Resources["PipAccent"]).Color = readable;
        ((SolidColorBrush)Root.Resources["PipPlaySurface"]).Color = MixWithWhite(_accent, .60);
        ((SolidColorBrush)Root.Resources["PipPlayHover"]).Color = MixWithWhite(_accent, .75);
        ((SolidColorBrush)Root.Resources["PipPlayPressed"]).Color = MixWithWhite(_accent, .49);
        AmbientTint.Color = WithAlpha(_accent, 56);
        WindowNativeInterop.SetWindowBorderColor(this, _accent);
        if (_artworkShadow is not null) _artworkShadow.Color = _accent;
        _wasPlaying = null;
    }
    private static global::Windows.UI.Color WithAlpha(global::Windows.UI.Color color, byte alpha) => global::Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);
    private static global::Windows.UI.Color MixWithWhite(global::Windows.UI.Color color, double amount) => global::Windows.UI.Color.FromArgb(255,
        (byte)(color.R + (255 - color.R) * amount), (byte)(color.G + (255 - color.G) * amount), (byte)(color.B + (255 - color.B) * amount));
    private void Refresh_Tick(DispatcherQueueTimer sender, object args)
    {
        try { Refresh(); }
        catch (Exception error) { ShowError(error); _refresh.Stop(); }
    }
    private void Refresh()
    {
        if (_closed || _session is not { } session) return;
        _updating = true;
        try
        {
            var title = string.IsNullOrWhiteSpace(session.Title) ? Text(session.IsVideo ? "Video" : "Music") : session.Title;
            if (TrackTitle.Text != title)
            {
                TrackTitle.Text = title;
                Title = title;
            }
            var subtitle = session.Subtitle;
            if (TrackSubtitle.Text != subtitle) TrackSubtitle.Text = subtitle;
            TrackSubtitle.Visibility = session.IsVideo && !string.IsNullOrWhiteSpace(subtitle) ? Visibility.Visible : Visibility.Collapsed;
            var singers = (session as MusicPictureInPictureSession)?.Singers;
            if (!ReferenceEquals(Singers.ItemsSource, singers)) Singers.ItemsSource = singers;
            var singerVisibility = singers is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
            if (SingerScroll.Visibility != singerVisibility)
            {
                SingerScroll.Visibility = singerVisibility;
                QueueDragRegionsUpdate();
            }
            ApplyAccent(session.AccentColor);
            var busy = _commandBusy || session.IsBusy;
            if (PlayBusy.IsActive != busy)
            {
                PlayBusy.IsActive = busy;
                PlayBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
                PlayIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            }
            PlayButton.IsEnabled = !busy;
            NextButton.IsEnabled = !busy && session.CanNext;
            PreviousButton.IsEnabled = !busy && session.CanPrevious;
            SeekSlider.IsEnabled = !busy && session.CanSeek;
            var playing = session.IsPlaying;
            if (_wasPlaying != playing || _wasBusy != busy)
            {
                _wasBusy = busy;
                AutomationProperties.SetName(PlayButton, Text(busy ? "Loading" : playing ? "Pause" : "Play"));
            }
            var interval = playing ? ActiveRefresh : IdleRefresh;
            if (_refresh.Interval != interval) _refresh.Interval = interval;
            if (_wasPlaying != playing)
            {
                _wasPlaying = playing;
                PlayIcon.AnimationDuration = _settings.AnimationsEnabled ? MusicTransportMotion.TransitionDuration : TimeSpan.Zero;
                PlayIcon.IsSecondary = playing;
            }
            var duration = Math.Max(0, session.Duration.TotalSeconds);
            var position = session.Position.TotalSeconds;
            if (_displayedDuration != duration)
            {
                _displayedDuration = duration;
                SeekSlider.Maximum = duration > 0 ? duration : 1;
                DurationText.Text = Format(session.Duration);
            }
            if (!_seekPointer.HasValue && !_seekDebounce.IsRunning)
            {
                var bounded = Math.Clamp(position, 0, SeekSlider.Maximum);
                if (Math.Abs(SeekSlider.Value - bounded) > .01) SeekSlider.Value = bounded;
            }
            SyncSeekRail();
            SetPositionText(SeekSlider.Value);
            var volume = Math.Clamp(session.Volume * 100, 0, 100);
            if (Math.Abs(VolumeSlider.Value - volume) > .01) VolumeSlider.Value = volume;
            UpdateVolumePresentation(volume);
            if (!string.Equals(_artworkPath, session.ArtworkPath, StringComparison.Ordinal))
            {
                _artworkPath = session.ArtworkPath;
                Artwork.Source = ImageSourceFactory.Create(_artworkPath, 480);
            }
            UpdateCoverPulse(!session.IsVideo && playing && _settings.AnimationsEnabled);

            var keyboardFocus = session.IsVideo && Root.XamlRoot is { } root
                && FocusManager.GetFocusedElement(root) is Control { FocusState: FocusState.Keyboard };
            SetControlsHidden(session.IsVideo && session.IsPlaying && !busy && !_seekPointer.HasValue
                && _openFlyouts == 0 && !keyboardFocus && Environment.TickCount64 - _lastInteraction > 2800);
        }
        finally { _updating = false; }
    }
    private static string Format(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
    private static string Text(string key) => LocalizationService.Current.GetString("FloatingPlayer/" + key);

    private void UpdateVolumePresentation(double volume)
    {
        var percent = (int)Math.Round(volume);
        if (_volumePercent == percent) return;
        _volumePercent = percent;
        VolumeIcon.Symbol = percent == 0 ? Symbol.SpeakerMute : Symbol.Speaker2;
        var culture = CultureInfo.GetCultureInfo(LocalizationService.Current.LanguageTag);
        VolumePercent.Text = (percent / 100d).ToString("P0", culture);
    }

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision) && !_closed) ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        var localization = LocalizationService.Current;
        TrackTitle.FontFamily = TrackSubtitle.FontFamily = localization.TextFontFamily;
        ErrorText.FontFamily = VolumeTitle.FontFamily = localization.TextFontFamily;
        ErrorText.FlowDirection = localization.FlowDirection;
        VolumeTitle.Text = Text("Volume");
        _volumePercent = -1;
        UpdateVolumePresentation(VolumeSlider.Value);
        VolumeTitle.TextAlignment = localization.IsPersian ? TextAlignment.Right : TextAlignment.Left;
        ErrorText.Text = Text("Error");
        AutomationProperties.SetName(Artwork, Text("Artwork"));
        AutomationProperties.SetName(SeekSlider, Text("Position"));
        AutomationProperties.SetName(VolumeSlider, Text("Volume"));
        SetButtonLabel(VolumeButton, "Volume");
        SetButtonLabel(PreviousButton, "Previous");
        SetButtonLabel(NextButton, "Next");
        SetButtonLabel(ReturnButton, "Return");
        AutomationProperties.SetName(PlayButton, Text(PlayBusy.IsActive ? "Loading" : _wasPlaying == true ? "Pause" : "Play"));
    }

    private static void SetButtonLabel(FrameworkElement element, string key)
    {
        var label = Text(key);
        AutomationProperties.SetName(element, label);
        ToolTipService.SetToolTip(element, label);
    }

    private void SeekZone_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
        _seekPointerOver = true;
        UpdateSeekRailState();
    }

    private void SeekZone_PointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
        _seekPointerOver = false;
        UpdateSeekRailState();
    }

    private void Seek_FocusChanged(object sender, RoutedEventArgs args) => UpdateSeekRailState();

    private void UpdateSeekRailState(bool initialize = false)
    {
        if (_closed || SeekRail is not { IsLoaded: true }) return;
        var expanded = _seekPointerOver || _seekPointer.HasValue ||
            SeekSlider.FocusState is FocusState.Keyboard or FocusState.Programmatic;
        if (!initialize && expanded == _seekRailExpanded) return;
        _seekRailExpanded = expanded;
        SeekReadout.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        var visual = ElementCompositionPreview.GetElementVisual(SeekRail);
        visual.CenterPoint = new Vector3(0, 6, 0);
        const float collapsedScale = 1f / 3;
        var scale = expanded ? 1f : collapsedScale;
        if (initialize || !_settings.AnimationsEnabled)
        {
            visual.StopAnimation("Scale.Y");
            visual.Scale = new Vector3(1, scale, 1);
            return;
        }

        using var easing = visual.Compositor.CreateCubicBezierEasingFunction(new(.2f, .8f), Vector2.One);
        using var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, scale, easing);
        animation.Duration = TimeSpan.FromMilliseconds(150);
        visual.StartAnimation("Scale.Y", animation);
    }

    private void SyncSeekRail()
    {
        if (SeekSlider is null || SeekElapsed is null || SeekRemaining is null) return;
        var fraction = Math.Clamp(SeekSlider.Value / SeekSlider.Maximum, 0, 1);
        if (fraction == _seekFraction) return;
        _seekFraction = fraction;
        SeekElapsed.Width = new GridLength(fraction, GridUnitType.Star);
        SeekRemaining.Width = new GridLength(1 - fraction, GridUnitType.Star);
    }

    private void ShowControls()
    {
        _lastInteraction = Environment.TickCount64;
        SetControlsHidden(false);
    }
    private void SetControlsHidden(bool hidden)
    {
        if (_controlsHidden == hidden || _closed) return;
        _controlsHidden = hidden;
        LayoutRoot.IsHitTestVisible = !hidden;
        FadeControls(LayoutRoot, hidden ? 0 : 1);
        FadeControls(VideoScrim, hidden ? 0 : 1);
    }
    private void FadeControls(UIElement element, float opacity)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!_settings.AnimationsEnabled) { visual.StopAnimation("Opacity"); visual.Opacity = opacity; return; }
        using var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, opacity);
        animation.Duration = TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("Opacity", animation);
    }
    private void ControlsFlyout_Opened(object sender, object args) { ++_openFlyouts; ShowControls(); }
    private void ControlsFlyout_Closed(object sender, object args) { _openFlyouts = Math.Max(0, _openFlyouts - 1); ShowControls(); }
    private void UpdateCoverPulse(bool playing)
    {
        if (playing)
        {
            if (!_coverRefresh.IsRunning) _coverRefresh.Start();
            return;
        }

        _coverRefresh.Stop();
        Pulse(0);
    }

    private void CoverRefresh_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_session is { IsVideo: false, IsPlaying: true } session && _settings.AnimationsEnabled)
            Pulse(session.Intensity);
        else
            UpdateCoverPulse(false);
    }

    private void Pulse(float intensity)
    {
        if (_lastPulse == intensity || !ArtworkHost.IsLoaded) return;
        _lastPulse = intensity;
        var visual = ElementCompositionPreview.GetElementVisual(ArtworkHost);
        if (!_settings.AnimationsEnabled)
        {
            visual.StopAnimation("Scale");
            visual.Scale = Vector3.One;
            return;
        }

        visual.CenterPoint = new Vector3((float)ArtworkHost.ActualWidth / 2, (float)ArtworkHost.ActualHeight / 2, 0);
        CoverWaveformSpring.Apply(visual, ref _coverSpring, intensity);
    }
    private void Singer_ProfileInvoked(object sender, RoutedEventArgs args)
    {
        if (sender is Details.Controls.MusicContributorChip { Contributor: { } singer } &&
            _session is MusicPictureInPictureSession music)
            music.OpenSinger(singer.PersonPublicId);
    }
}
