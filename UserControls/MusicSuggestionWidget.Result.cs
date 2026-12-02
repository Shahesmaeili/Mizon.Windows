using Symbol = FluentIcons.Common.Symbol;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Common;
using Mizon.Windows.Pages;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget
{
    private MizonApi? _suggestionApi;
    private MediaDownloader? _suggestionDownloader;
    private MusicPageViewModel? _suggestionPlayer;
    private MusicPlaylistPlaybackService? _suggestionPlaylist;
    private CancellationTokenSource? _resultLifetime, _coverLoad;
    private Task<bool>? _suggestionRequest;
    private DispatcherQueueTimer? _playbackTimer;
    private CanvasControl? _compactWaveform;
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
    internal double SuggestionPosition => ActiveSuggestion is { } song ?
        (_suggestionPlayer?.SuggestionPlaybackPosition(song.MusicPublicId).TotalSeconds ?? 0) : 0;
    internal string? SuggestionMessage => _suggestionMessage is { } key ? Localization.GetString(key) : null;
    internal string SuggestionDisplayTitle => ActiveSuggestion is { } song
        ? Localized(song.Title, song.PersianTitle) ?? string.Empty : string.Empty;

    internal void Configure(MizonApi api, MediaDownloader downloader, MusicPageViewModel player, MusicPlaylistPlaybackService playlist)
    {
        _suggestionApi = api;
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
        ClearSuggestion();
        UpdateResultText();
        try
        {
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

            ActiveSuggestion = track;
            _lastSuggestion = track.MusicPublicId;
            if (track.Waveform is { Length: > 0 and <= 48 })
            {
                _compactWaveform = new() { IsHitTestVisible = false };
                _compactWaveform.Draw += DrawCompactWaveform;
                WaveformHost.Children.Add(_compactWaveform);
            }
            if (track.CoverMediaPublicId is Guid cover && cover != Guid.Empty)
            {
                var load = _coverLoad = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                _ = LoadCoverAsync(track, cover, load);
            }
            AccessibilityAnnouncements.Announce(TrackTitle, SuggestionDisplayTitle, "music.home.suggestion");
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (caller.IsCancellationRequested && ReferenceEquals(lifetime, _resultLifetime)) Dismiss();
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

    private async Task LoadCoverAsync(MusicSuggestionResponse track, Guid cover, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            var response = await _suggestionApi!.SendRequestAsync(new MediaOperation(new() { MediaPublicId = cover }), token);
            if (!response.IsSuccess || response.Content is not { } media ||
                !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri)) return;

            var path = await _suggestionDownloader!.DownloadToCacheAsync(media, uri, cancellationToken: token);
            var image = await ImageSourceFactory.LoadNavigationCoverAsync(path, 128, token);
            if (!token.IsCancellationRequested && ReferenceEquals(track, ActiveSuggestion))
            {
                _coverPath = path;
                TrackCover.Source = image;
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
        _coverLoad?.Cancel();
        _coverLoad = null;
        ActiveSuggestion = null;
        TrackCover.Source = null;
        _coverPath = null;
        _playedBars = -1;
        _shownPosition = -1;
        if (_compactWaveform is not { } canvas) return;
        _compactWaveform = null;
        canvas.Draw -= DrawCompactWaveform;
        WaveformHost.Children.Remove(canvas);
        canvas.RemoveFromVisualTree();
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
    }

    private void UpdateResultText()
    {
        if (!IsSuggestionOpen) return;
        var song = ActiveSuggestion;
        TrackTitle.Text = IsSuggestionLoading ? Localization.GetString("MusicHome/ShellSuggestionLoading")
            : song is null ? Localization.GetString("MusicHome/ShellSuggestionTitle") : SuggestionDisplayTitle;
        var genre = song is null ? null : Localized(song.GenreTitle, song.PersianGenreTitle);
        TrackDetails.Text = song?.Artist is { Length: > 0 } artist
            ? string.IsNullOrWhiteSpace(genre) ? artist : artist + " · " + genre : genre ?? string.Empty;
        if (song is null) TrackDuration.Text = string.Empty;
        ShowSuggestionStatus();
        UpdatePlaybackPresentation();
    }

    private static string FormatDuration(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    private void ShowSuggestionStatus()
    {
        SuggestionStatus.Text = SuggestionMessage ?? string.Empty;
        SuggestionStatus.Visibility = string.IsNullOrEmpty(SuggestionStatus.Text) ? Visibility.Collapsed : Visibility.Visible;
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
        PlayButton.IsEnabled = ActiveSuggestion is not null && !_changingPlayback;
        DetailsButton.IsEnabled = ActiveSuggestion is not null && !_changingPlayback;
        NextButton.IsEnabled = !IsSuggestionLoading && !_changingPlayback;
        if (ActiveSuggestion is not { } song) return;
        var position = Math.Clamp(SuggestionPosition, 0, song.Duration.TotalSeconds);
        if (_shownPosition != (int)position)
        {
            _shownPosition = (int)position;
            TrackDuration.Text = _shownPosition > 0
                ? FormatDuration(position) + " / " + FormatDuration(song.Duration.TotalSeconds)
                : FormatDuration(song.Duration.TotalSeconds);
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
                _coverPath, _suggestionPlaylist is { } playlist ? playlist.Cancel : null, request.Token);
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
        Dismiss();
        player.NavigationService.InternalNavigate(typeof(MusicsPage), new() { [PageConstants.MUSIC_ID] = song.MusicPublicId });
        return true;
    }

    private async void Play_Click(object sender, RoutedEventArgs args)
    {
        await PlaySuggestionAsync(!IsSuggestionPlaying);
        if (IsSuggestionOpen && PlayButton.IsEnabled) PlayButton.Focus(FocusState.Programmatic);
    }

    private void Details_Click(object sender, RoutedEventArgs args) => OpenSuggestionDetails();

    private void Close_Click(object sender, RoutedEventArgs args) => Dismiss(playSound: true);

    private async void Next_Click(object sender, RoutedEventArgs args)
    {
        PlaySuggestionSound(MusicSuggestionSoundCue.Next, 0.72f, center: true);
        await NextSuggestionAsync();
        if (IsSuggestionOpen && NextButton.IsEnabled) NextButton.Focus(FocusState.Programmatic);
    }
}
