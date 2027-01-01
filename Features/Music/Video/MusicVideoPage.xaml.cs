using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using System.ComponentModel;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System;

namespace Mizon.Windows.Features.Music.Video;

public sealed partial class MusicVideoPage : Page
{
    private readonly MizonApi _api;
    private readonly MediaDownloader _downloader;
    private readonly IAudioPlayerService _audio;
    private readonly NavigationService _navigation;
    private CancellationTokenSource? _loadCancellation;
    private Task<bool> _load = Task.FromResult(false);
    private MediaPlayer? _player;
    private MediaSource? _source;
    private string? _title;
    private string? _persianTitle;
    private string? _demoTitleKey;
    private string? _messageKey;

    internal Guid MusicPublicId { get; private set; }
    internal Guid MusicVideoPublicId { get; private set; }
    public LocalizationService Localization => LocalizationService.Current;

    private async void ShareVideo_Click(object sender, RoutedEventArgs args)
    {
        var id = MusicPublicId;
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(TrackTitle.Text)) return;
        await global::Mizon.Windows.Messenger.MediaShareDialog.ShowAsync(this,
            new(TrackTitle.Text, "Music video", $"mizon://music/{id:D}?action=video"), valid: () => MusicPublicId == id);
    }

    public MusicVideoPage()
    {
        var services = ((App)Application.Current).Services;
        _api = services.GetRequiredService<MizonApi>();
        _downloader = services.GetRequiredService<MediaDownloader>();
        _audio = services.GetRequiredService<IAudioPlayerService>();
        _navigation = services.GetRequiredService<NavigationService>();
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private string Text(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);

    protected override void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        RetirePlayback();
        Localization.PropertyChanged += OnLanguageChanged;
        MusicPublicId = args.Parameter is Dictionary<string, object> parameters &&
            parameters.TryGetValue(PageConstants.MUSIC_ID, out var value) && value is Guid musicId ? musicId : Guid.Empty;
        ShareVideoAction.Visibility = MusicPublicId != Guid.Empty ? Visibility.Visible : Visibility.Collapsed;
        _messageKey = null;
        VideoMessage.Visibility = Visibility.Collapsed;
        VideoLoading.IsActive = true;
        VideoLoading.Visibility = Visibility.Visible;
        _title = _persianTitle = null;
        UpdateLanguage();
        var request = new CancellationTokenSource();
        _loadCancellation = request;
        var navigation = args.Parameter is Dictionary<string, object> payload &&
            payload.TryGetValue(PageConstants.MUSIC_VIDEO, out var suppliedVideo) ? suppliedVideo : null;
        MusicVideoPublicId = (navigation as MusicVideoNavigationData)?.Video.PublicId ?? Guid.Empty;
        var placeholder = MusicPublicId != Guid.Empty && navigation is MusicVideoNavigationData { Placeholder: true };
        VideoDetails.Visibility = placeholder ? Visibility.Collapsed : Visibility.Visible;
        if (placeholder)
        {
            VideoLoading.IsActive = false;
            _load = Task.FromResult(true);
            return;
        }

        _load = navigation is MusicVideoDemoNavigationData demo
            ? LoadDemoAsync(demo.Id, request.Token)
            : LoadAsync(MusicPublicId, navigation as MusicVideoNavigationData, request.Token);
    }

    internal Task<bool> WaitForContentAsync(CancellationToken token) => _load.WaitAsync(token);

    protected override void OnNavigatedFrom(NavigationEventArgs args)
    {
        RetirePlayback();
        base.OnNavigatedFrom(args);
    }

    private async Task<bool> LoadAsync(Guid musicId, MusicVideoNavigationData? supplied, CancellationToken token)
    {
        try
        {
            if (musicId == Guid.Empty)
                return ShowError("MusicVideoUnavailable");

            MusicVideoResponse? video = supplied?.Video;
            _title = supplied?.Title;
            _persianTitle = supplied?.PersianTitle;
            if (video is null)
            {
                var track = await _api.SendRequestAsync(new MusicOperation(new() { MusicPublicId = musicId }), token);
                token.ThrowIfCancellationRequested();
                if (!track.IsSuccess || track.Content is not { MusicVideo: { } item } details)
                    return ShowError("MusicVideoUnavailable");

                video = item;
                _title = details.Title;
                _persianTitle = details.PersianTitle;
            }

            MusicVideoPublicId = video.PublicId;
            UpdateLanguage();
            var result = await _api.SendRequestAsync(new MediaOperation(new() { MediaPublicId = video.MediaPublicId }), token);
            token.ThrowIfCancellationRequested();
            if (!result.IsSuccess || !Uri.TryCreate(result.Content?.StoragePath, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp && !uri.IsFile))
                return ShowError("MusicVideoUnavailable");

            AttachPlayer(MediaSource.CreateFromUri(uri), autoPlay: false);
            if (video.CoverMediaPublicId is Guid coverId && coverId != Guid.Empty)
                _ = LoadPosterAsync(coverId, token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            AppLog.Error("The music video could not be loaded.", error);
            return !token.IsCancellationRequested && ShowError("MusicVideoUnavailable");
        }
    }

    private async Task<bool> LoadDemoAsync(string id, CancellationToken token)
    {
        try
        {
            if (MusicVideoDemoCatalog.Find(id) is not { } clip) return ShowError("MusicVideoUnavailable");
            _demoTitleKey = clip.TitleKey;
            UpdateLanguage();
            var file = await StorageFile.GetFileFromApplicationUriAsync(clip.VideoUri);
            token.ThrowIfCancellationRequested();
            VideoPlayer.PosterSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(clip.PosterUri);
            AttachPlayer(MediaSource.CreateFromStorageFile(file), autoPlay: true);
            VideoPlayer.Focus(FocusState.Programmatic);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            AppLog.Error("Unable to load a bundled music video preview.", error);
            return !token.IsCancellationRequested && ShowError("MusicVideoUnavailable");
        }
    }

    private void AttachPlayer(MediaSource source, bool autoPlay)
    {
        _source = source;
        var player = _player = new MediaPlayer { AutoPlay = autoPlay };
        player.MediaFailed += Player_MediaFailed;
        player.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;
        VideoPlayer.SetMediaPlayer(player);
        VideoPlayer.Visibility = Visibility.Visible;
        player.Source = source;
        VideoLoading.IsActive = false;
        VideoLoading.Visibility = Visibility.Collapsed;
    }

    private async Task LoadPosterAsync(Guid coverId, CancellationToken token)
    {
        try
        {
            var poster = await ProfileImageLoader.LoadAsync(_api, _downloader, coverId, token);
            if (!token.IsCancellationRequested)
                VideoPlayer.PosterSource = poster.Image;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("The music-video cover could not be loaded.", error); }
    }

    private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _player))
                ShowError("MusicVideoPlaybackFailed");
        });

    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession session, object args) =>
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_player is null || !ReferenceEquals(session, _player.PlaybackSession) ||
                session.PlaybackState != MediaPlaybackState.Playing || _audio.AudioPlayerState != AudioPlayerState.Playing)
                return;

            try { await _audio.PauseAsync(); }
            catch (Exception error) { AppLog.Error("Unable to pause the track while playing its music video.", error); }
        });

    private bool ShowError(string key)
    {
        _messageKey = key;
        VideoLoading.IsActive = false;
        VideoLoading.Visibility = Visibility.Collapsed;
        VideoMessage.Visibility = Visibility.Visible;
        UpdateLanguage();
        return false;
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision))
            UpdateLanguage();
    }

    private void UpdateLanguage()
    {
        TrackTitle.Text = _demoTitleKey is { } demoKey ? Localization.GetString("MusicHome/" + demoKey)
            : Localization.IsPersian && !string.IsNullOrWhiteSpace(_persianTitle)
            ? _persianTitle : _title ?? Text("MusicVideo", Localization.Revision);
        if (_messageKey is not null)
            VideoMessage.Text = Text(_messageKey, Localization.Revision);
    }

    private void VideoSurface_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width > 0)
            VideoSurface.Height = Math.Max(180, args.NewSize.Width * 9 / 16);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalKey != VirtualKey.GamepadB || !_navigation.CanInternalGoBack) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown)
            _navigation.InternalGoBack();
    }

    private void RetirePlayback()
    {
        Localization.PropertyChanged -= OnLanguageChanged;
        _demoTitleKey = null;
        var request = _loadCancellation;
        _loadCancellation = null;
        request?.Cancel();
        request?.Dispose();
        var player = _player;
        _player = null;
        if (player is not null)
        {
            player.MediaFailed -= Player_MediaFailed;
            player.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
            player.Source = null;
            VideoPlayer.SetMediaPlayer(null);
            player.Dispose();
        }
        _source?.Dispose();
        _source = null;
        VideoPlayer.PosterSource = null;
        VideoPlayer.Visibility = Visibility.Collapsed;
    }
}

internal sealed record MusicVideoNavigationData(MusicVideoResponse Video, string Title, string? PersianTitle, bool Placeholder = false);
internal sealed record MusicVideoDemoNavigationData(string Id);
