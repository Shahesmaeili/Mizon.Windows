using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shared.Accessibility;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell.Navigation;
using Symbol = FluentIcons.Common.Symbol;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Animation;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using System.Globalization;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicSuggestionWidget
{
    private MizonApi? _suggestionApi;
    private Task? _prepareSuggestionRequest;
    private MediaDownloader? _suggestionDownloader;
    private MusicPageViewModel? _suggestionPlayer;
    private MusicPlaylistPlaybackService? _suggestionPlaylist;
    private CancellationTokenSource? _resultLifetime, _coverLoad;
    private Task<bool>? _suggestionRequest;
    private DispatcherQueueTimer? _playbackTimer;
    private CanvasControl? _compactWaveform;
    private Storyboard? _songTransition, _coverTransition;
    private Guid? _lastSuggestion;
    private string? _coverPath, _suggestionMessage;
    private bool _changingPlayback;
    private int _playedBars = -1;
    private int _shownPosition = -1;

    internal MusicSuggestionResponse? ActiveSuggestion { get; private set; }
    internal bool IsSuggestionOpen => _resultLifetime is not null;
    internal bool IsSuggestionLoading { get; private set; }
    internal bool HasSuggestionError { get; private set; }
    internal bool IsSuggestionPlaying => ActiveSuggestion is { } song &&
        _suggestionPlayer?.SuggestionPlaybackState(song.MusicPublicId) == AudioPlayerState.Playing;
    internal bool HasSuggestionCover => TrackCover.Source is not null;
    internal bool HasSuggestionWaveform => ActiveSuggestion?.Waveform is { Length: > 0 and <= 48 };
    internal double SuggestionPosition => ActiveSuggestion is { } song && _suggestionPlayer is { } player
        ? player.SuggestionPlaybackState(song.MusicPublicId) == AudioPlayerState.Idle
            ? _cuedPosition ?? 0 : player.SuggestionPlaybackPosition(song.MusicPublicId).TotalSeconds
        : 0;
    internal string? SuggestionMessage => _suggestionMessage is { } key ? Localization.GetString(key) : null;
    internal string SuggestionDisplayTitle => ActiveSuggestion is { } song
        ? Localized(song.Title, song.PersianTitle) ?? string.Empty : string.Empty;

    internal void Configure(MizonApi api, MediaDownloader downloader, MusicPageViewModel player,
        MusicPlaylistPlaybackService playlist, Task? prepareRequest = null)
    {
        _suggestionApi = api;
        _prepareSuggestionRequest = prepareRequest;
        _suggestionDownloader = downloader;
        _suggestionPlayer = player;
        _suggestionPlaylist = playlist;
        _playbackTimer = DispatcherQueue.CreateTimer();
        _playbackTimer.Interval = TimeSpan.FromMilliseconds(250);
        _playbackTimer.Tick += (_, _) => UpdatePlaybackPresentation();
    }

    private string? Localized(string? primary, string? persian) =>
        Localization.IsPersian && !string.IsNullOrWhiteSpace(persian) ? persian : primary;

    internal Task<bool> NextSuggestionAsync(CancellationToken token = default)
    {
        if (_resultLifetime is not { } lifetime || IsSuggestionLoading || _suggestionApi is null ||
            (_changingPlayback && ActiveSuggestion is not null))
            return Task.FromResult(false);
        return _suggestionRequest = LoadSuggestionAsync(lifetime, token);
    }

    private async Task<bool> LoadSuggestionAsync(CancellationTokenSource lifetime, CancellationToken caller)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, caller);
        var token = request.Token;
        IsSuggestionLoading = true;
        HasSuggestionError = false;
        _suggestionMessage = null;
        UpdateResultText();
        try
        {
            if (_prepareSuggestionRequest is { } preparation) await preparation.WaitAsync(token);
            var response = await _suggestionApi!.SendRequestAsync(new MusicSuggestionOperation(new()
            {
                ExcludeMusicPublicId = _lastSuggestion
            }), token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(lifetime, _resultLifetime)) return false;
            if (!response.IsSuccess || response.Content is not { } track || track.MusicPublicId == Guid.Empty ||
                track.AudioMediaPublicId == Guid.Empty || track.Duration <= TimeSpan.Zero)
            {
                HasSuggestionError = true;
                _suggestionMessage = response.Error?.Code == 10000
                    ? "MusicHome/ShellSuggestionEmpty" : "MusicHome/ShellSuggestionUnavailable";
                return false;
            }

            PresentSuggestion(track, lifetime.Token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            caller.ThrowIfCancellationRequested();
            return false;
        }
        catch (Exception error)
        {
            if (ReferenceEquals(lifetime, _resultLifetime))
            {
                HasSuggestionError = true;
                _suggestionMessage = "MusicHome/ShellSuggestionUnavailable";
            }
            AppLog.Error("Unable to load the random song suggestion.", error);
            return false;
        }
        finally
        {
            if (ReferenceEquals(lifetime, _resultLifetime))
            {
                IsSuggestionLoading = false;
                UpdateResultText();
            }
        }
    }

    private void PresentSuggestion(MusicSuggestionResponse track, CancellationToken token)
    {
        CancelWaveformPreview();
        _cuedPosition = null;
        ClearArtwork();
        ActiveSuggestion = track;
        _lastSuggestion = track.MusicPublicId;
        _playedBars = _shownPosition = -1;
        if (HasSuggestionWaveform && _compactWaveform is null)
        {
            _compactWaveform = new() { IsHitTestVisible = false };
            _compactWaveform.Draw += DrawCompactWaveform;
            WaveformHost.Children.Add(_compactWaveform);
        }
        _compactWaveform?.Invalidate();
        if (track.CoverMediaPublicId is Guid cover && cover != Guid.Empty)
        {
            var load = _coverLoad = CancellationTokenSource.CreateLinkedTokenSource(token);
            _ = LoadCoverAsync(track, cover, load);
        }
        FadeIn(ref _songTransition, SongContent, 0.35);
        AccessibilityAnnouncements.Announce(TrackTitle, SuggestionDisplayTitle, "music.home.suggestion");
    }

    private void FadeIn(ref Storyboard? running, UIElement target, double from)
    {
        running?.Stop();
        running = null;
        if (_reduced || !CanInteract) return;
        var animation = new DoubleAnimation
        {
            From = from,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(190),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, "Opacity");
        running = new Storyboard();
        running.Children.Add(animation);
        running.Begin();
    }

    private void StopSongTransitions()
    {
        _songTransition?.Stop();
        _songTransition = null;
        _coverTransition?.Stop();
        _coverTransition = null;
    }

    private async Task LoadCoverAsync(MusicSuggestionResponse track, Guid cover, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            if (_prepareSuggestionRequest is { } preparation) await preparation.WaitAsync(token);
            var response = await _suggestionApi!.SendRequestAsync(new MediaOperation(new() { MediaPublicId = cover }), token);
            if (!response.IsSuccess || response.Content is not { } media ||
                !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri)) return;

            var path = await _suggestionDownloader!.DownloadToCacheAsync(media, uri, cancellationToken: token);
            var image = await ImageSourceFactory.LoadNavigationCoverAsync(path, 128, token);
            if (!token.IsCancellationRequested && ReferenceEquals(track, ActiveSuggestion))
            {
                _coverPath = path;
                TrackCover.Source = image;
                FadeIn(ref _coverTransition, TrackCover, 0);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to load the suggested song's artwork.", error); }
        finally
        {
            if (ReferenceEquals(_coverLoad, request)) _coverLoad = null;
            request.Dispose();
        }
    }

    private void ClearSuggestion()
    {
        CancelWaveformPreview();
        _cuedPosition = null;
        StopSongTransitions();
        ClearArtwork();
        ActiveSuggestion = null;
        UpdateLoadingIndicator();
        UpdateSeekControl(0, 0);
        _playedBars = _shownPosition = -1;
        if (_compactWaveform is not { } canvas) return;
        _compactWaveform = null;
        canvas.Draw -= DrawCompactWaveform;
        WaveformHost.Children.Remove(canvas);
        canvas.RemoveFromVisualTree();
    }

    private void ClearArtwork()
    {
        _coverTransition?.Stop();
        _coverTransition = null;
        _coverLoad?.Cancel();
        _coverLoad = null;
        TrackCover.Source = null;
        _coverPath = null;
    }

    private void DrawCompactWaveform(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (ActiveSuggestion?.Waveform is not { Length: > 0 and <= 48 } bars ||
            sender.ActualWidth <= 0 || sender.ActualHeight <= 0) return;
        var step = (float)sender.ActualWidth / bars.Length;
        var height = (float)sender.ActualHeight;
        var width = Math.Clamp(step * 0.54f, 0.5f, 3f);
        var baseColor = IsDark ? Color.FromArgb(150, 236, 243, 255) : Color.FromArgb(155, 32, 54, 80);
        var playedColor = IsDark ? Color.FromArgb(255, 88, 207, 255) : Color.FromArgb(255, 0, 100, 158);
        for (var index = 0; index < bars.Length; index++)
        {
            var value = float.IsFinite(bars[index]) ? Math.Clamp(bars[index], 0, 1) : 0;
            var barHeight = 2 + value * (height - 2);
            args.DrawingSession.FillRoundedRectangle(index * step + (step - width) / 2,
                (height - barHeight) / 2, width, barHeight, width / 2, width / 2,
                index < _playedBars ? playedColor : baseColor);
        }

        if (WaveformSeek.FocusState == FocusState.Keyboard && _seekPointer is null)
        {
            // Keyboard and gamepad focus follows the current time without outlining the waveform.
            var x = Math.Clamp(_playedBars * step, 2, Math.Max(2, (float)sender.ActualWidth - 2));
            var focusColor = IsDark ? Color.FromArgb(255, 246, 248, 255) : Color.FromArgb(255, 30, 40, 54);
            args.DrawingSession.DrawLine(x, 0, x, height, focusColor, 1.5f);
        }
    }

    private void UpdateResultText()
    {
        if (!IsSuggestionOpen) return;
        var song = ActiveSuggestion;
        TrackTitle.Text = song is not null ? SuggestionDisplayTitle : IsSuggestionLoading
            ? string.Empty : Localization.GetString("MusicHome/ShellSuggestionTitle");
        var genre = song is null ? null : Localized(song.GenreTitle, song.PersianGenreTitle);
        TrackDetails.Text = song?.Artist is { Length: > 0 } artist
            ? string.IsNullOrWhiteSpace(genre) ? artist : artist + " · " + genre : genre ?? string.Empty;
        if (song is null) TrackDuration.Text = string.Empty;
        SongContent.Opacity = IsSuggestionLoading && song is null ? 0 : 1;
        UpdateLoadingIndicator();
        ShowSuggestionStatus();
        UpdatePlaybackPresentation();
    }

    private static string FormatDuration(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    private void ShowSuggestionStatus()
    {
        SuggestionStatus.Text = SuggestionMessage ?? string.Empty;
        SuggestionStatus.Visibility = SuggestionStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateLoadingIndicator()
    {
        var visible = IsSuggestionOpen && IsSuggestionLoading;
        SuggestionLoadingRing.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SuggestionLoadingRing.IsActive = visible && CanInteract;
    }

    private void UpdatePlaybackTimer()
    {
        UpdateLoadingIndicator();
        if (_playbackTimer is not { } timer) return;
        if (!IsSuggestionOpen || !CanInteract)
        {
            timer.Stop();
            return;
        }

        UpdatePlaybackPresentation();
        if (!timer.IsRunning) timer.Start();
    }

    private void UpdatePlaybackPresentation()
    {
        if (!IsSuggestionOpen) return;
        var playing = IsSuggestionPlaying;
        SuggestionPlayIcon.Symbol = playing ? Symbol.Pause : Symbol.Play;
        var label = Localization.GetString(playing ? "MusicHome/ShellSuggestionPause" : "MusicHome/ShellSuggestionPlay");
        if (SuggestionPlayLabel.Text != label)
        {
            SuggestionPlayLabel.Text = label;
            AutomationProperties.SetName(PlayButton, label);
        }
        PlayButton.IsEnabled = DetailsButton.IsEnabled = ActiveSuggestion is not null;
        if (ActiveSuggestion is not { } song) return;
        var position = Math.Clamp(_seekPreview ?? SuggestionPosition, 0, song.Duration.TotalSeconds);
        UpdateSeekControl(position, song.Duration.TotalSeconds);
        if (_shownPosition != (int)position)
        {
            _shownPosition = (int)position;
            TrackDuration.Text = FormatDuration(position) + " / " + FormatDuration(song.Duration.TotalSeconds);
        }
        var played = song.Duration > TimeSpan.Zero ? (int)(position / song.Duration.TotalSeconds * (song.Waveform?.Length ?? 0)) : 0;
        if (_playedBars == played) return;
        _playedBars = played;
        _compactWaveform?.Invalidate();
    }

    internal async Task<bool> PlaySuggestionAsync(bool play, CancellationToken caller = default)
    {
        if (_resultLifetime is not { } lifetime || ActiveSuggestion is not { } track ||
            _suggestionPlayer is null || _changingPlayback) return false;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, caller);
        _changingPlayback = true;
        _suggestionMessage = null;
        ShowSuggestionStatus();
        UpdatePlaybackPresentation();
        try
        {
            var success = await _suggestionPlayer.SetSuggestionPlaybackAsync(track, play, SuggestionDisplayTitle,
                _coverPath, TimeSpan.FromSeconds(_cuedPosition ?? 0),
                _suggestionPlaylist is { } playlist ? playlist.Cancel : null, request.Token);
            if (success && play && ReferenceEquals(track, ActiveSuggestion)) _cuedPosition = null;
            if (!success && ReferenceEquals(lifetime, _resultLifetime))
                _suggestionMessage = "MusicHome/ShellSuggestionPlaybackFailed";
            return success;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            caller.ThrowIfCancellationRequested();
            return false;
        }
        catch (Exception error)
        {
            if (ReferenceEquals(lifetime, _resultLifetime))
                _suggestionMessage = "MusicHome/ShellSuggestionPlaybackFailed";
            AppLog.Error("Unable to play the suggested song.", error);
            return false;
        }
        finally
        {
            _changingPlayback = false;
            if (IsSuggestionOpen)
            {
                ShowSuggestionStatus();
                UpdatePlaybackPresentation();
            }
        }
    }

    internal bool OpenSuggestionDetails()
    {
        if (ActiveSuggestion is not { } song || _suggestionPlayer is not { } player || _changingPlayback) return false;
        if (Desktop is { } desktop) desktop.ShowDetails(song.MusicPublicId);
        else player.NavigationService.InternalNavigate(typeof(MusicsPage), new() { [PageConstants.MUSIC_ID] = song.MusicPublicId });
        return true;
    }

    private async void Play_Click(object sender, RoutedEventArgs args) => await PlaySuggestionAsync(!IsSuggestionPlaying);

    private void Details_Click(object sender, RoutedEventArgs args) => OpenSuggestionDetails();

    private void Close_Click(object sender, RoutedEventArgs args) => CloseSuggestion();

    private async void Next_Click(object sender, RoutedEventArgs args)
    {
        if (IsSuggestionLoading || _changingPlayback) return;
        await NextSuggestionAsync();
    }
}
