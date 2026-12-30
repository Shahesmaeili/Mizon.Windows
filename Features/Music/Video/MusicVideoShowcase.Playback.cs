using Mizon.Windows.Features.Music.Discovery;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mizon.API.Client.Operations.Media;
using System.Globalization;
using Symbol = FluentIcons.Common.Symbol;
using VirtualKey = Windows.System.VirtualKey;

namespace Mizon.Windows.Features.Music.Video;

public sealed partial class MusicVideoShowcase
{
    private MediaDownloader? _downloader;
    private IAudioPlayerService? _audio;
    private FeaturedMediaPlaybackSession? _playback;
    private DispatcherQueueTimer? _progressTimer;
    private bool _syncingSlider, _muted, _wasPlaying;

    internal bool IsPreviewPlaying => _playback?.IsPlaying == true;
    internal bool IsPreviewLoading => _playback is { IsLoading: true } or { IsBuffering: true };
    internal bool WantsPreviewPlayback => _playback?.WantsToPlay == true;
    internal bool CanSeekPreview => _playback?.CanSeek == true;
    internal bool IsPreviewMuted => _muted;
    internal bool HasPreviewError => !string.IsNullOrEmpty(_playback?.ErrorMessage);
    internal double PreviewPosition => _playback?.Position.TotalSeconds ?? 0;
    private bool CanPresent => _loaded && _windowActive && _viewportVisible && XamlRoot?.IsHostVisible == true;

    internal void Configure(MediaDownloader downloader, IAudioPlayerService audio, ScrollViewer viewport)
    {
        _downloader = downloader;
        _audio = audio;
        PresentationViewport = viewport;
    }

    internal async Task<bool> PlayPreviewAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!_loaded || !_windowActive || _downloader is null) return false;
        EnsurePosters();
        if (!_viewportVisible)
        {
            Stage.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            QueueViewportRefresh();
        }

        if (_playback is null)
        {
            if (PreviewVideo is null) FindName(nameof(PreviewVideo));
            if (_progressTimer is null)
            {
                _progressTimer = DispatcherQueue.CreateTimer();
                _progressTimer.Interval = TimeSpan.FromMilliseconds(200);
                _progressTimer.Tick += (_, _) => UpdateTimeline();
            }
            _playback = new(PreviewVideo, _downloader) { IsMuted = _muted };
            _playback.Changed += Playback_Changed;
            _playback.SetActive(CanPresent);
        }

        if (_playback.IsReady || _playback.IsLoading)
        {
            _playback.Play();
            UpdateTransport();
            return true;
        }

        return await _playback.OpenPackagedVideoAsync(Selected, token);
    }

    internal bool PausePreview()
    {
        if (_playback is not { } playback || !playback.IsReady && !playback.IsLoading) return false;
        playback.Pause();
        UpdateTransport();
        return true;
    }

    internal bool SeekPreview(double seconds)
    {
        if (_playback is not { CanSeek: true } playback || !double.IsFinite(seconds) ||
            seconds < 0 || seconds > playback.Duration.TotalSeconds) return false;
        playback.Seek(TimeSpan.FromSeconds(seconds));
        return !HasPreviewError;
    }

    internal void SetPreviewMuted(bool muted)
    {
        _muted = muted;
        if (_playback is { } playback) playback.IsMuted = muted;
        UpdateTransport();
    }

    internal async Task<bool> MoveAsync(int direction, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var keepPlaying = WantsPreviewPlayback;
        var count = MusicVideoDemoCatalog.Items.Length;
        if (!Select((SelectedIndex + direction + count) % count)) return false;
        return !keepPlaying || await PlayPreviewAsync(token);
    }

    private void UpdatePlaybackSurface()
    {
        if (!CanPresent) StopTransition();
        foreach (var button in _buttons) UpdateSleeveEmphasis(button);
        _playback?.SetActive(CanPresent);
        UpdateTransport();
    }

    private async void Playback_Changed(object? sender, EventArgs args)
    {
        UpdateTransport();
        var playing = IsPreviewPlaying;
        var wasPlaying = _wasPlaying;
        _wasPlaying = playing;
        if (!playing || wasPlaying || _audio is not { AudioPlayerState: AudioPlayerState.Playing } audio) return;
        try { await audio.PauseAsync(); }
        catch (Exception error) { AppLog.Error("Could not pause music when previewing a music video.", error); }
    }

    private void UpdateTransport()
    {
        var ready = _playback?.IsReady == true;
        var showingVideo = ready && CanPresent;
        if (PreviewVideo is { } video) video.Visibility = showingVideo ? Visibility.Visible : Visibility.Collapsed;
        ScreenTitleTag.Visibility = showingVideo ? Visibility.Visible : Visibility.Collapsed;
        PosterCaption.Visibility = showingVideo || HasPreviewError ? Visibility.Collapsed : Visibility.Visible;
        if (showingVideo && _transition is not null) StopTransition();
        FreshPrint.Visibility = showingVideo ? Visibility.Collapsed : Visibility.Visible;
        LoadingRing.IsActive = CanPresent && IsPreviewLoading;
        LoadingRing.Visibility = LoadingRing.IsActive ? Visibility.Visible : Visibility.Collapsed;
        PlayIcon.Symbol = WantsPreviewPlayback ? Symbol.Pause : Symbol.Play;
        MuteIcon.Symbol = _muted ? Symbol.SpeakerMute : Symbol.Speaker2;
        var action = WantsPreviewPlayback ? Text("PausePreview") : Text("Watch");
        AutomationProperties.SetName(PreviewPlayButton, action + " " + GetTitle(Selected));
        ToolTipService.SetToolTip(PreviewPlayButton, action);
        AutomationProperties.SetName(MuteButton, _muted ? Text("Unmute") : Text("Mute"));
        ToolTipService.SetToolTip(MuteButton, AutomationProperties.GetName(MuteButton));
        StatusText.Text = HasPreviewError ? Text("PreviewFailed") : string.Empty;
        FailureTag.Visibility = HasPreviewError ? Visibility.Visible : Visibility.Collapsed;
        Timeline.IsEnabled = CanSeekPreview;
        if (_progressTimer is { } timer)
        {
            if (showingVideo && IsPreviewPlaying)
            {
                if (!timer.IsRunning) timer.Start();
            }
            else timer.Stop();
        }
        UpdateTimeline();
    }

    private void UpdateTimeline()
    {
        var duration = _playback?.Duration.TotalSeconds ?? 0;
        if (duration <= 0) duration = Selected.Seconds;
        var position = Math.Clamp(PreviewPosition, 0, duration);
        _syncingSlider = true;
        try
        {
            if (Timeline.Maximum != duration) Timeline.Maximum = duration;
            if (Math.Abs(Timeline.Value - position) >= .1 || position == 0) Timeline.Value = position;
        }
        finally { _syncingSlider = false; }

        var label = TimeSpan.FromSeconds(position).ToString(@"m\:ss", CultureInfo.InvariantCulture) + " / " +
            TimeSpan.FromSeconds(duration).ToString(@"m\:ss", CultureInfo.InvariantCulture);
        if (TimeLabel.Text != label) TimeLabel.Text = label;
    }

    private void RetirePlayback()
    {
        _progressTimer?.Stop();
        if (_playback is { } playback)
        {
            _playback = null;
            playback.Changed -= Playback_Changed;
            playback.Dispose();
        }
        _wasPlaying = false;
        UpdateTransport();
    }

    private void Timeline_ValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (!_syncingSlider) SeekPreview(args.NewValue);
    }

    private async void Play_Click(object sender, RoutedEventArgs args)
    {
        if (WantsPreviewPlayback) PausePreview();
        else await PlayPreviewAsync();
    }

    private void Mute_Click(object sender, RoutedEventArgs args) => SetPreviewMuted(!_muted);

    private async void Previous_Click(object sender, RoutedEventArgs args) => await MoveAsync(-1);

    private async void Next_Click(object sender, RoutedEventArgs args) => await MoveAsync(1);

    private async void Showcase_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalKey == VirtualKey.GamepadB && _playback is { } playback && (playback.IsReady || playback.IsLoading))
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                playback.Stop();
                PreviewPlayButton.Focus(FocusState.Keyboard);
            }
            return;
        }

        var direction = args.OriginalKey switch
        {
            VirtualKey.GamepadLeftShoulder => -1,
            VirtualKey.GamepadRightShoulder => 1,
            _ => 0
        };
        if (direction == 0) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) await MoveAsync(direction);
    }
}
