using System.Linq;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Video;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Mcp;
using Mizon.Windows.Mcp.Contracts;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Mizon.Windows.Features.Music.Library;

public sealed record AlbumRow(Guid MusicPublicId, string Title, string Subtitle, Guid? CoverMediaPublicId,
    MusicAlbumVideoItem? Video = null);

public sealed partial class MusicAlbumPage : Page, IMcpAlbumDetailsPage
{
    private readonly MizonApi _api;
    private readonly MediaDownloader _downloader;
    private readonly NavigationService _navigation;
    private readonly SemaphoreSlim _imageSlots = new(4);
    private CancellationTokenSource? _load;
    private MusicAlbumDetailsResponse? _album;
    private Guid? _coverId;
    private int _page;
    private int _requestedPage;
    public Guid AlbumPublicId { get; private set; }
    public LocalizationService Localization => LocalizationService.Current;

    public MusicAlbumPage()
    {
        InitializeComponent();
        var services = ((App)Application.Current).Services;
        _api = services.GetRequiredService<MizonApi>();
        _downloader = services.GetRequiredService<MediaDownloader>();
        _navigation = services.GetRequiredService<NavigationService>();
    }

    private string Text(string key, int revision) => Localization.GetString($"MusicDetails/{key}", revision);
    protected override void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (args.Parameter is Dictionary<string, object> values &&
            values.TryGetValue(PageConstants.MUSIC_ALBUM_ID, out var value) && value is Guid id) AlbumPublicId = id;
    }

    private async void Album_Loaded(object sender, RoutedEventArgs args)
    {
        Localization.PropertyChanged += LanguageChanged;
        await LoadAsync(_page);
    }

    private void Album_Unloaded(object sender, RoutedEventArgs args)
    {
        Localization.PropertyChanged -= LanguageChanged;
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
    }

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision) && _album is not null) Present(_album);
    }

    private async void Retry_Click(object sender, RoutedEventArgs args) => await LoadAsync(_requestedPage);
    private async void PreviousPage_Click(object sender, RoutedEventArgs args) => await LoadAsync(_page - 1);
    private async void NextPage_Click(object sender, RoutedEventArgs args) => await LoadAsync(_page + 1);

    private async Task<bool> LoadAsync(int page, CancellationToken cancellationToken = default)
    {
        if (AlbumPublicId == Guid.Empty || page is < 0 or > 10000) return false;
        _requestedPage = page;
        _load?.Cancel();
        _load?.Dispose();
        _load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _load.Token;
        LoadingRing.Visibility = Visibility.Visible;
        LoadingRing.IsActive = true;
        RetryButton.Visibility = Visibility.Collapsed;
        PreviousPage.IsEnabled = NextPage.IsEnabled = false;
        try
        {
            var response = await _api.SendRequestAsync(new MusicAlbumDetailsOperation(new()
            {
                AlbumPublicId = AlbumPublicId, Page = page
            }), token);
            token.ThrowIfCancellationRequested();
            if (!response.IsSuccess || response.Content is not { } album)
            {
                RetryButton.Visibility = Visibility.Visible;
                return false;
            }

            _page = page;
            _album = album;
            Present(album);
            if (_coverId != album.CoverMediaPublicId || AlbumCover.Source is null)
            {
                _coverId = album.CoverMediaPublicId;
                AlbumCover.Source = null;
                if (_coverId is Guid cover) _ = LoadArtworkAsync(AlbumCover, cover, 200, token);
            }
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            AppLog.Error("Unable to load the album.", error);
            if (!token.IsCancellationRequested) RetryButton.Visibility = Visibility.Visible;
            return false;
        }
        finally
        {
            if (_load is { } current && current.Token == token)
            {
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
                PreviousPage.IsEnabled = _page > 0;
                NextPage.IsEnabled = _page < 10000 && _album?.HasNextPage == true;
                PageNavigation.Visibility = PreviousPage.IsEnabled || NextPage.IsEnabled
                    ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private string DisplayTitle(string title, string? persian) =>
        Localization.FlowDirection == FlowDirection.RightToLeft && !string.IsNullOrWhiteSpace(persian) ? persian : title;

    private void Present(MusicAlbumDetailsResponse album)
    {
        AlbumTitleText.Text = DisplayTitle(album.Title, album.PersianTitle);
        AlbumCountText.Text = Localization.Format("MusicDetails/AlbumCounts", album.MusicCount, album.VideoCount);
        TrackSection.Visibility = album.Musics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        VideoSection.Visibility = album.Videos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TracksList.ItemsSource = album.Musics.Select(track => new AlbumRow(track.PublicId,
            DisplayTitle(track.Title, track.PersianTitle),
            string.Join("، ", track.Contributors.Select(person => $"{person.FirstName} {person.LastName}".Trim())
                .Where(name => name.Length > 0).Distinct()), track.CoverMediaPublicId)).ToArray();
        VideosList.ItemsSource = album.Videos.Select(video => new AlbumRow(video.MusicPublicId,
            DisplayTitle(video.Title, video.PersianTitle), Text("MusicVideo", Localization.Revision),
            video.Video.CoverMediaPublicId, video)).ToArray();
    }

    private void RowCover_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is Image { Source: null, Tag: Guid imageId } image && _load is { } load)
            _ = LoadArtworkAsync(image, imageId, 96, load.Token);
    }

    private async Task LoadArtworkAsync(Image image, Guid id, int width, CancellationToken token)
    {
        try
        {
            await _imageSlots.WaitAsync(token);
            try
            {
                var artwork = await ProfileImageLoader.LoadAsync(_api, _downloader, id, token, decodePixelWidth: width);
                if (!token.IsCancellationRequested) image.Source = artwork.Image;
            }
            finally { _imageSlots.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to load album artwork.", error); }
    }

    private void Media_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: AlbumRow row }) OpenMedia(row);
    }

    private void OpenMedia(AlbumRow row)
    {
        var parameters = new Dictionary<string, object> { [PageConstants.MUSIC_ID] = row.MusicPublicId };
        if (row.Video is { } video)
        {
            parameters[PageConstants.MUSIC_VIDEO] = new MusicVideoNavigationData(video.Video, video.Title, video.PersianTitle);
            _navigation.InternalNavigate(typeof(MusicVideoPage), parameters);
        }
        else _navigation.InternalNavigate(typeof(MusicsPage), parameters);
    }

    McpAlbumState IMcpAlbumDetailsPage.ReadAlbum() => new(AlbumPublicId, AlbumTitleText.Text, _page,
        LoadingRing.IsActive, RetryButton.Visibility == Visibility.Visible,
        _album?.MusicCount ?? 0, _album?.VideoCount ?? 0, NextPage.IsEnabled,
        _album?.Musics.Select(track => track.PublicId).ToArray() ?? [],
        _album?.Videos.Select(video => video.Video.PublicId).ToArray() ?? []);

    async Task<bool> IMcpAlbumDetailsPage.ApplyAlbumActionAsync(string action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsLoaded || LoadingRing.IsActive) return false;
        if (action == "next" && NextPage.IsEnabled) return await LoadAsync(_page + 1, token);
        if (action == "previous" && PreviousPage.IsEnabled) return await LoadAsync(_page - 1, token);
        if (action == "retry" && RetryButton.Visibility == Visibility.Visible) return await LoadAsync(_requestedPage, token);
        if (!Guid.TryParseExact(action, "D", out var id)) return false;
        if (TracksList.ItemsSource is AlbumRow[] tracks && tracks.FirstOrDefault(row => row.MusicPublicId == id) is { } track)
            OpenMedia(track);
        else if (VideosList.ItemsSource is AlbumRow[] videos && videos.FirstOrDefault(row => row.Video?.Video.PublicId == id) is { } video)
            OpenMedia(video);
        else return false;
        return true;
    }
}
