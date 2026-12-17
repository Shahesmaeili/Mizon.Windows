using FluentIcons.Common;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Imaging;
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
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

public sealed partial class PictureInPictureWindow
{
    private void Root_Loaded(object sender, RoutedEventArgs args)
    {
        UpdateCaptionInset();
        EnsureArtworkGlow();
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
        var height = args.NewSize.Height;
        var width = args.NewSize.Width;
        var size = Math.Clamp(Math.Min(height - 128, width * .38), 34, 128);
        ArtworkHost.Width = ArtworkHost.Height = size;
        TrackTitle.FontSize = width < 330 ? 12 : 14;
        StateBadge.Visibility = height >= 210 && width >= 330 ? Visibility.Visible : Visibility.Collapsed;
        LayoutRoot.Padding = width < 330 ? new Thickness(8, 0, 8, 7) : new Thickness(12, 0, 12, 10);
        UpdateCaptionInset();
        if (_artworkGlow is not null) _artworkGlow.Size = new Vector2((float)size, (float)size);
    }
    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!_closed && (args.DidSizeChange || args.DidPresenterChange)) UpdateCaptionInset();
    }
    private void UpdateCaptionInset()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1;
        var caption = AppWindow.TitleBar;
        LeftCaptionInset.Width = new GridLength(Math.Max(0, caption.LeftInset / scale - LayoutRoot.Padding.Left));
        RightCaptionInset.Width = new GridLength(Math.Max(0, caption.RightInset / scale - LayoutRoot.Padding.Right));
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
        ArtworkEdgeTint.Color = WithAlpha(readable, 90);
        AmbientTint.Color = WithAlpha(_accent, 56);
        PlayTint.Color = MixWithWhite(_accent, .82);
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
            TrackSubtitle.Visibility = string.IsNullOrWhiteSpace(subtitle) ? Visibility.Collapsed : Visibility.Visible;
            ApplyAccent(session.AccentColor);
            var busy = _commandBusy || session.IsBusy;
            PlayButton.IsEnabled = !busy;
            NextButton.IsEnabled = !busy && session.CanNext;
            PreviousButton.IsEnabled = !busy && session.CanPrevious;
            SeekSlider.IsEnabled = !busy && session.CanSeek;
            var playing = session.IsPlaying;
            var interval = playing ? ActiveRefresh : IdleRefresh;
            if (_refresh.Interval != interval) _refresh.Interval = interval;
            var statusKey = busy ? "Loading" : playing ? "Playing" : "Ready";
            if (_statusKey != statusKey)
            {
                _statusKey = statusKey;
                StateText.Text = Text(statusKey);
            }
            if (_wasPlaying != playing)
            {
                _wasPlaying = playing;
                PlayIcon.Symbol = playing ? Symbol.Pause : Symbol.Play;
                AutomationProperties.SetName(PlayButton, Text(playing ? "Pause" : "Play"));
                var stateColor = playing ? _accent : global::Windows.UI.Color.FromArgb(255, 230, 255, 13);
                StateFill.Color = WithAlpha(stateColor, 18);
                StateStroke.Color = WithAlpha(stateColor, 32);
            }
            var duration = Math.Max(0, session.Duration.TotalSeconds);
            var position = session.Position.TotalSeconds;
            if (_displayedDuration != duration)
            {
                _displayedDuration = duration;
                SeekSlider.Maximum = Math.Max(1, duration);
                DurationText.Text = Format(session.Duration);
            }
            if (!_seekPointer.HasValue && !_seekDebounce.IsRunning)
            {
                var bounded = Math.Clamp(position, 0, SeekSlider.Maximum);
                if (Math.Abs(SeekSlider.Value - bounded) > .01) SeekSlider.Value = bounded;
            }
            SetPositionText(SeekSlider.Value);
            var volume = Math.Clamp(session.Volume * 100, 0, 100);
            if (Math.Abs(VolumeSlider.Value - volume) > .01) VolumeSlider.Value = volume;
            if (!string.Equals(_artworkPath, session.ArtworkPath, StringComparison.Ordinal))
            {
                _artworkPath = session.ArtworkPath;
                Artwork.Source = ImageSourceFactory.Create(_artworkPath, 480);
            }
            if (!session.IsVideo)
            {
                var intensity = playing && _settings.AnimationsEnabled ? session.Intensity : 0;
                Pulse(intensity);
                if (StateBadge.Visibility == Visibility.Visible) AnimateLevel(intensity);
            }
            var keyboardFocus = session.IsVideo && Root.XamlRoot is { } root
                && FocusManager.GetFocusedElement(root) is Control { FocusState: FocusState.Keyboard };
            SetControlsHidden(session.IsVideo && session.IsPlaying && !busy && !_seekPointer.HasValue
                && _openFlyouts == 0 && !keyboardFocus && Environment.TickCount64 - _lastInteraction > 2800);
        }
        finally { _updating = false; }
    }
    private static string Format(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
    private static string Text(string key) => LocalizationService.Current.GetString("FloatingPlayer/" + key);

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision) && !_closed) ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        var localization = LocalizationService.Current;
        TrackMetadata.FlowDirection = localization.FlowDirection;
        TrackTitle.FontFamily = TrackSubtitle.FontFamily = localization.TextFontFamily;
        StateText.FontFamily = ErrorText.FontFamily = VolumeTitle.FontFamily = localization.TextFontFamily;
        ErrorText.FlowDirection = localization.FlowDirection;
        VolumeTitle.Text = Text("Volume");
        VolumeTitle.TextAlignment = localization.IsPersian ? TextAlignment.Right : TextAlignment.Left;
        ErrorText.Text = Text("Error");
        SmallSize.Text = Text("Small");
        MediumSize.Text = Text("Medium");
        LargeSize.Text = Text("Large");
        AutomationProperties.SetName(Artwork, Text("Artwork"));
        AutomationProperties.SetName(SeekSlider, Text("Position"));
        AutomationProperties.SetName(VolumeSlider, Text("Volume"));
        SetButtonLabel(VolumeButton, "Volume");
        SetButtonLabel(PreviousButton, "Previous");
        SetButtonLabel(NextButton, "Next");
        SetButtonLabel(ReturnButton, "Return");
        SetButtonLabel(SizeButton, "Size");
        AutomationProperties.SetName(PlayButton, Text(_wasPlaying == true ? "Pause" : "Play"));
        if (_statusKey is { } status) StateText.Text = Text(status);
    }

    private static void SetButtonLabel(FrameworkElement element, string key)
    {
        var label = Text(key);
        AutomationProperties.SetName(element, label);
        ToolTipService.SetToolTip(element, label);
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
    private void Pulse(float value)
    {
        var target = _settings.AnimationsEnabled ? 1 + Math.Clamp(value, 0, 1) * .018 : 1;
        if (Math.Abs(target - _lastPulse) < .001) return;
        _lastPulse = target;
        var visual = ElementCompositionPreview.GetElementVisual(ArtworkHost);
        visual.CenterPoint = new Vector3((float)ArtworkHost.ActualWidth / 2, (float)ArtworkHost.ActualHeight / 2, 0);
        using var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, new Vector3((float)target, (float)target, 1));
        animation.Duration = TimeSpan.FromMilliseconds(200);
        if (_settings.AnimationsEnabled) visual.StartAnimation("Scale", animation);
        else { visual.StopAnimation("Scale"); visual.Scale = Vector3.One; }
    }
    private void AnimateLevel(float intensity)
    {
        var level = float.IsFinite(intensity) ? Math.Clamp(intensity, 0, 1) : 0;
        if (Math.Abs(level - _lastLevel) < .015f) return;
        _lastLevel = level;
        AnimateLevelBar(LevelOne, .35f + MathF.Sqrt(level) * .65f);
        AnimateLevelBar(LevelTwo, .25f + MathF.Sqrt(level) * .75f);
        AnimateLevelBar(LevelThree, .3f + MathF.Sqrt(level) * .7f);
    }
    private void AnimateLevelBar(FrameworkElement element, float scale)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        if (!_settings.AnimationsEnabled) { visual.StopAnimation("Scale"); visual.Scale = Vector3.One; return; }
        using var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, new Vector3(1, scale, 1));
        animation.Duration = TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("Scale", animation);
    }
}
