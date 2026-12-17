using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Following;
using Mizon.Windows.Features.Music.Catalog;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Features.Music.Video;
using Mizon.Windows.Features.Profiles;
using Mizon.Windows.Features.Stories;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Accessibility;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Mizon.Windows.Features.Music.Discovery;

public sealed partial class MusicPage : Page
{
    public LocalizationService Localization => LocalizationService.Current;

    public MusicPageViewModel ViewModel { get; }
    public MusicDiscoveryViewModel Discovery { get; } = new();
    public MusicLibraryViewModel Library { get; private set; }
    public FeaturedArtistsViewModel FeaturedArtists { get; }
    public MusicFeaturesViewModel? Features { get; private set; }
    public FollowingActivitiesViewModel? FollowingActivities { get; private set; }
    private global::Mizon.Windows.Features.Stories.StoryViewer? _storyViewer;
    private MainWindow? _storyWindow;
    private Button? _storySource;
    private Guid _storySourceId;
    private FollowingActivityStoryPresenter? _followingStoryPresenter;
    private string? _layoutState;
    private bool _dialogOpen;
    private bool _homeWidgetsActive;
    private bool _homeDataRequested;
    private bool _libraryNeedsRefresh;
    private int _homeLanguageRevision = -1;
    private global::Mizon.Windows.Shared.Composition.WidgetPointerGlow? _sideWidgetGlow;
    private readonly Microsoft.UI.Xaml.Media.RectangleGeometry _pageViewportClip = new();
    private readonly global::Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private sealed class RailState { public long LastWheelTime; public double Target; }
    private readonly ConditionalWeakTable<ScrollViewer, RailState> _rails = new();
    private readonly HashSet<global::Mizon.Windows.Features.Music.Discovery.TopArtistCard> _artistCards = [];
    private double _artistCardWidth = 224;
    private readonly NavigationScrollPositions _scrollPositions;

    public MusicPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<MusicPageViewModel>();
        var api = services.GetRequiredService<Mizon.API.MizonApi>();
        var downloader = services.GetRequiredService<Mizon.API.Client.Operations.Media.MediaDownloader>();
        Library = new(api, downloader);
        FollowingActivities = new(api, downloader, "music", 4);
        Features = new(api, downloader);
        FeaturedArtists = new(api, downloader);
        InitializeComponent();
        MusicVideos.OpenPlayerRequested += (_, clip) => OpenMusicVideoDemo(clip);
        MusicVideos.Configure(downloader, services.GetRequiredService<IAudioPlayerService>(), MainFeedScroll);
        SongSuggestion.OverlayHost = SuggestionOverlayHost;
        SongSuggestion.PresentationViewport = MainFeedScroll;
        SongSuggestion.Lighting = services.GetRequiredService<RgbMusicLightingService>();
        SongSuggestion.Configure(api, downloader, ViewModel, services.GetRequiredService<MusicPlaylistPlaybackService>());
        FeatureHero.SpectrumPointerRoot = LayoutRoot;
        FeatureHero.PresentationViewport = MainFeedScroll;
        _scrollPositions = new(LayoutRoot, MainFeedScroll, EditorialScroll, CommunityScroll, TopArtistsScroll,
            MusicStories.NavigationScrollViewer, FeaturedArtist.NavigationScrollViewer);
        // Let the hero shadow cross column boundaries, while keeping scrolled content inside the page.
        LayoutRoot.Clip = _pageViewportClip;
        DataContext = ViewModel;
    }

    private MusicVideoPage? OpenMusicVideoDemo(MusicVideoDemo clip)
    {
        ViewModel.NavigationService.InternalNavigate(typeof(MusicVideoPage), new() { [PageConstants.MUSIC_VIDEO] = new MusicVideoDemoNavigationData(clip.Id) });
        return ViewModel.NavigationService.CurrentInternalPage as MusicVideoPage;
    }

    private async void MusicPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateViewportClip(ActualWidth, ActualHeight);
        UpdateLayout(ActualWidth);
        if (_homeWidgetsActive)
        {
            RestoreHomeScroll();
            return;
        }
        _homeWidgetsActive = true;
        _sideWidgetGlow = new(LayoutRoot,
            (LibraryWidget, WidgetAccent(LibraryWidget, "LibraryAccent")),
            (RhythmWidget, WidgetAccent(RhythmWidget, "MusicAccent")),
            (NewsWidget, WidgetAccent(NewsWidget, "NewsAccent")),
            (TrendingWidget, WidgetAccent(TrendingWidget, "WaveAccent")),
            (FollowingActivitiesHost, WidgetAccent(FollowingActivitiesHost, "FriendAccent")));
        ActivateMcpHome();
        Localization.PropertyChanged -= MusicHomeLocalizationChanged;
        Localization.PropertyChanged += MusicHomeLocalizationChanged;
        if (_homeLanguageRevision != Localization.Revision) RefreshHomeLanguage();
        var isNewSession = Features is null;
        if (Features is null)
        {
            var services = ((App)Application.Current).Services;
            Features = new(services.GetRequiredService<Mizon.API.MizonApi>(),
                services.GetRequiredService<Mizon.API.Client.Operations.Media.MediaDownloader>());
        }
        if (FollowingActivities is null)
        {
            var services = ((App)Application.Current).Services;
            FollowingActivities = new(services.GetRequiredService<Mizon.API.MizonApi>(),
                services.GetRequiredService<Mizon.API.Client.Operations.Media.MediaDownloader>(), "music", 4);
        }
        Bindings.Update();
        if (isNewSession)
        {
            LibraryWidget.ResetPresentation();
            FeaturedMediaHost.ResetPresentation();
            FollowingActivitiesHost.ResetPresentation();
        }
        RestoreHomeScroll();
        // The signed-in shell owns the bounded feed. Let its initial request
        // finish once even if the user opens a detail before all widgets arrive.
        if (_homeDataRequested)
        {
            await RefreshChangedLibraryAsync();
            return;
        }
        _homeDataRequested = true;
        ViewModel.HomeLibraryChanged += HomeLibraryChanged;
        ViewModel.NavigationService.PersonFollowingChanged += FeaturedFollowingChanged;
        await Task.WhenAll(ViewModel.RefreshHomeWidgetsAsync(), Library.RefreshAsync(),
            FollowingActivities.RefreshAsync(), Features.RefreshAsync(), FeaturedArtists.RefreshAsync());
    }

    private void RestoreHomeScroll()
    {
        _scrollPositions.Restore();
        FeatureHero.QueuePresentationViewportRefresh();
        MusicVideos.QueueViewportRefresh();
        SongSuggestion.QueueViewportRefresh();
    }

    private void MusicPage_Unloaded(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) return;
        SuspendHomeView();
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs args)
    {
        _scrollPositions.Capture();
        SongSuggestion.LeavePage();
        base.OnNavigatedFrom(args);
    }

    private void SuspendHomeView()
    {
        _scrollPositions.Suspend();
        if (!_homeWidgetsActive) return;
        _homeWidgetsActive = false;
        _sideWidgetGlow?.Dispose();
        _sideWidgetGlow = null;
        DeactivateMcpHome();
        SongSuggestion.LeavePage();
        Localization.PropertyChanged -= MusicHomeLocalizationChanged;
        CloseStory();
        _followingStoryPresenter?.Dispose();
        _followingStoryPresenter = null;
        Bindings.StopTracking();
    }

    internal void EndHomeSession()
    {
        SuspendHomeView();
        _homeDataRequested = false;
        _libraryNeedsRefresh = false;
        ViewModel.HomeLibraryChanged -= HomeLibraryChanged;
        ViewModel.NavigationService.PersonFollowingChanged -= FeaturedFollowingChanged;
        _scrollPositions.Reset();
        ViewModel.ClearHomeWidgetData();
        FeaturedArtists.Clear();
        // Compiled bindings are disconnected while the cached view is away.
        FeaturedArtist.ItemsSource = null;
        ArtistItems.ItemsSource = null;
        Library.Dispose();
        var services = ((App)Application.Current).Services;
        Library = new(services.GetRequiredService<Mizon.API.MizonApi>(),
            services.GetRequiredService<Mizon.API.Client.Operations.Media.MediaDownloader>());
        FollowingActivities?.Dispose();
        FollowingActivities = null;
        Features?.Dispose();
        Features = null;
        FeatureHero.ReleaseRetainedArtwork();
    }

    private async void HomeLibraryChanged(object? sender, EventArgs args)
    {
        _libraryNeedsRefresh = true;
        if (_homeWidgetsActive && ReferenceEquals(ViewModel.NavigationService.CurrentInternalPage, this))
            await RefreshChangedLibraryAsync();
    }

    private Task RefreshChangedLibraryAsync()
    {
        if (!_libraryNeedsRefresh) return Task.CompletedTask;
        _libraryNeedsRefresh = false;
        return Library.RefreshAsync();
    }

    private void FeaturedFollowingChanged(Guid personId, bool following, int followersCount) =>
        FeaturedArtists.ApplyFollowing(personId, following, followersCount);

    private static global::Windows.UI.Color WidgetAccent(global::Mizon.Windows.Shared.Controls.WidgetLoadHost host, string key) =>
        ((Microsoft.UI.Xaml.Media.SolidColorBrush)((FrameworkElement)host.Widget!).Resources[key]).Color;

    private void SideWidgets_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        _sideWidgetGlow?.ViewportChanged();
        if (SongSuggestion is { } suggestion && ReferenceEquals(sender, suggestion.PresentationViewport))
            suggestion.QueueViewportRefresh();
        if (ReferenceEquals(sender, MainFeedScroll))
        {
            MusicVideos?.QueueViewportRefresh();
            FeatureHero.RefreshSpectrumProximity();
            if (!args.IsIntermediate) FeatureHero.QueuePresentationViewportRefresh();
        }
    }

    private void MusicHomeLocalizationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_homeWidgetsActive && args.PropertyName == nameof(LocalizationService.Revision)) RefreshHomeLanguage();
    }

    private void RefreshHomeLanguage()
    {
        _homeLanguageRevision = Localization.Revision;
        Discovery.RefreshLocalization();
        FeaturedArtists.RefreshLocalization();
        ViewModel.RefreshHomeLocalization();
        Features?.RefreshLocalization();
        _refreshPreviewDialog?.Invoke();
    }

    private async void Library_RefreshRequested(object? sender, EventArgs e) => await Library.RefreshAsync();

    private void Library_RecentRequested(object? sender, EventArgs e) => ScrollTo(RecentSection);

    private void MusicPage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateViewportClip(e.NewSize.Width, e.NewSize.Height);
        if (e.NewSize.Width != e.PreviousSize.Width) UpdateLayout(e.NewSize.Width);
    }

    private void UpdateViewportClip(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        var bounds = new global::Windows.Foundation.Rect(0, 0, Math.Max(0, width), Math.Max(0, height));
        if (_pageViewportClip.Rect != bounds) _pageViewportClip.Rect = bounds;
    }

    private void UpdateLayout(double width)
    {
        if (LayoutRoot is null || !double.IsFinite(width) || width <= 0) return;
        // Use the page's actual width, including when hosted in a narrower navigation frame.
        var state = width >= 1440 ? "WideLayout" : width >= 1040 ? "MediumLayout" : "NarrowLayout";
        if (_layoutState == state) return;
        _layoutState = state;
        var wide = state == "WideLayout";
        var narrow = state == "NarrowLayout";
        // Apply the layout on these concrete elements without reentering the
        // projected GoToElementStateCore callback while WinUI handles a resize.
        LeftColumn.MinWidth = wide ? 220 : 0;
        LeftColumn.Width = wide ? new(20, GridUnitType.Star) : new(0);
        CenterColumn.Width = new(wide ? 60 : narrow ? 1 : 80, GridUnitType.Star);
        RightColumn.MinWidth = narrow ? 0 : 220;
        RightColumn.Width = narrow ? new(0) : new(20, GridUnitType.Star);
        PageContent.Margin = narrow ? new(14, 12, 14, 0) : new(28, 16, 28, 0);
        CommunityScroll.Margin = new(wide || narrow ? 24 : 20, 0, 0, 0);

        // Only visible columns own a viewport; collapsed columns join the main feed.
        MoveRail(EditorialRail, EditorialScroll, InlineEditorialHost, wide);
        MoveRail(CommunityRail, CommunityScroll, InlineCommunityHost, !narrow);
        EditorialScroll.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        CommunityScroll.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        SongSuggestion.PresentationViewport = state == "WideLayout" ? EditorialScroll : MainFeedScroll;
        SongSuggestion.QueueViewportRefresh();
    }

    private static void MoveRail(StackPanel rail, ScrollViewer column, Border inlineHost, bool separateColumn)
    {
        inlineHost.Visibility = separateColumn ? Visibility.Collapsed : Visibility.Visible;
        if (separateColumn)
        {
            if (ReferenceEquals(column.Content, rail)) return;
            inlineHost.Child = null;
            column.Content = rail;
        }
        else
        {
            if (ReferenceEquals(inlineHost.Child, rail)) return;
            column.Content = null;
            inlineHost.Child = rail;
        }
    }

    private void MainFeed_ViewChanging(object sender, ScrollViewerViewChangingEventArgs args)
    {
        RecommendedRail?.ResetInteraction(animate: true);
        RecentRail?.ResetInteraction(animate: true);
    }

    private void HorizontalRail_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ScrollViewer rail || _rails.TryGetValue(rail, out _)) return;
        _rails.Add(rail, new RailState());
        rail.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(HorizontalRail_Wheel), true);
    }

    private void HorizontalRail_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ScrollViewer rail || rail.IsLoaded || !_rails.TryGetValue(rail, out _)) return;
        rail.RemoveHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(HorizontalRail_Wheel));
        _rails.Remove(rail);
    }

    private void HorizontalRail_Wheel(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not ScrollViewer rail || !_rails.TryGetValue(rail, out var state)) return;
        var properties = e.GetCurrentPoint(rail).Properties;
        if (properties.IsHorizontalMouseWheel || properties.MouseWheelDelta == 0 ||
            e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Control) || rail.ScrollableWidth <= 0) return;
        var now = Environment.TickCount64;
        var offset = now - state.LastWheelTime > 350 ? rail.HorizontalOffset : state.Target;
        state.Target = Math.Clamp(offset - properties.MouseWheelDelta / 120d * 160, 0, rail.ScrollableWidth);
        state.LastWheelTime = now;
        if (Math.Abs(rail.HorizontalOffset - state.Target) < 0.5) return;
        var animations = _uiSettings.AnimationsEnabled;
        rail.ChangeView(state.Target, null, null, !animations);
        e.Handled = true;
    }

    private async void Stories_RefreshRequested(object? sender, EventArgs args) => await ViewModel.RefreshHomeWidgetsAsync();

    private async void Stories_AddRequested(object? sender, EventArgs args) => await ShowPreviewDialogAsync(Localization.GetString("MusicHome/NewStory"),
        new TextBlock { Text = Localization.GetString("MusicHome/StoryPreviewExplanation"), TextWrapping = TextWrapping.Wrap, FlowDirection = Localization.FlowDirection },
        dialog =>
        {
            dialog.Title = Localization.GetString("MusicHome/NewStory");
            if (dialog.Content is TextBlock text) { text.Text = Localization.GetString("MusicHome/StoryPreviewExplanation"); text.FlowDirection = Localization.FlowDirection; }
        });

    private async void Stories_StoryRequested(object? sender, global::Mizon.Windows.Features.Stories.StoryRequestedEventArgs args)
    {
        if (!_homeWidgetsActive || App.MainMizonWindow is not MainWindow window) return;
        var stories = new List<StoryItemViewModel>(ViewModel.HomeStories);
        var index = stories.IndexOf(args.Story);
        if (index < 0) return;
        CloseStory();
        var transition = MusicCoverTransition.Prepare(args.Artwork);
        var transitionHandedOff = false;
        var viewer = new global::Mizon.Windows.Features.Stories.StoryViewer();
        _storyViewer = viewer;
        _storyWindow = window;
        _storySource = args.Source;
        _storySourceId = args.Story.PublicId;
        viewer.CloseRequested += Story_Closed;
        try
        {
            // Capture the live thumbnail before the overlay covers the page.
            // The viewer owns decoding and the destination animation.
            window.ShowWindowOverlay(viewer);
            transitionHandedOff = true;
            await viewer.OpenWithTransitionAsync(ViewModel, stories, index, transition, System.Threading.CancellationToken.None);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            AppLog.Error("Home story could not be opened.", exception);
            if (ReferenceEquals(_storyViewer, viewer)) CloseStory(restoreFocus: true);
        }
        finally
        {
            if (!transitionHandedOff) transition?.Dispose();
        }
    }

    private void Story_Closed(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _storyViewer)) CloseStory(restoreFocus: true);
    }

    private void CloseStory(bool restoreFocus = false)
    {
        var viewer = _storyViewer;
        var window = _storyWindow;
        var source = _storySource;
        var sourceStoryId = _storySourceId;
        _storySourceId = Guid.Empty;
        _storyViewer = null;
        _storyWindow = null;
        _storySource = null;
        if (viewer is null) return;
        viewer.CloseRequested -= Story_Closed;
        try { viewer.Close(); }
        finally { window?.HideWindowOverlay(viewer); }
        if (restoreFocus && _homeWidgetsActive && source is not null) MusicStories.RestoreFocus(source, sourceStoryId);
    }

    private async void Discovery_MusicRequested(object? sender, DiscoveryMusicItemViewModel item) =>
        await OpenMusicAsync(item);

    private async void FeatureHero_OpenMusicRequested(object? sender, DiscoveryMusicItemViewModel item) =>
        await OpenMusicAsync(item);

    private void MainFeature_OpenMusicRequested(object? sender, MusicFeatureItemViewModel item) =>
        ViewModel.NavigationService.InternalNavigate(typeof(MusicsPage), new()
        {
            [PageConstants.MUSIC_ID] = item.MusicPublicId
        });

    private async void MainFeature_PlayMusicRequested(object? sender, MusicFeatureItemViewModel item)
    {
        MainFeature_OpenMusicRequested(sender, item);
        try
        {
            // Explicit play survives leaving this home page. The existing music player
            // owns cancellation when a newer music activation supersedes this request.
            await ViewModel.ActivateMusicAsync(item.MusicPublicId, MusicActivationAction.Play, System.Threading.CancellationToken.None);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { AppLog.Error("Featured music playback could not be started.", exception); }
    }

    private async void TrendingMusic_OpenMusicRequested(object? sender, DiscoveryMusicItemViewModel item) =>
        await OpenMusicAsync(item);

    private async void FriendActivity_OpenRequested(object? sender, FollowingActivityRequestedEventArgs args) =>
        await FollowingActivityNavigation.OpenAsync(args.Activity, ViewModel.NavigationService,
            () => _followingStoryPresenter ??= new(), args.CoverSource);

    private void FriendActivity_MoreRequested(object? sender, EventArgs args) =>
        ViewModel.NavigationService.OpenFollowingActivities();

    private async void FriendActivity_RefreshRequested(object? sender, EventArgs args)
    {
        if (FollowingActivities is { IsLoading: false } activities) await activities.RefreshAsync();
    }
    private async Task OpenMusicAsync(DiscoveryMusicItemViewModel item)
    {
        if (item.PublicId != Guid.Empty)
        {
            ViewModel.NavigationService.InternalNavigate(typeof(MusicsPage), new()
            {
                [PageConstants.MUSIC_ID] = item.PublicId
            });
            return;
        }
        var panel = new StackPanel { Spacing = 12, MaxWidth = 360 };
        panel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12),
            Child = new Image { Source = item.CoverImage, Height = 240, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill }
        });
        panel.Children.Add(new TextBlock { Text = item.DisplayTitle, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = item.Artist, Opacity = 0.65 });
        panel.Children.Add(new TextBlock { Text = Localization.Format("MusicHome/PreviewDurationLikes", item.DurationText, item.LikesCountText), Opacity = 0.6 });
        panel.Children.Add(new TextBlock { Text = Localization.GetString("MusicHome/TrackPreviewExplanation"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.55, FlowDirection = Localization.FlowDirection });
        await ShowPreviewDialogAsync(item.DisplayTitle, panel, dialog =>
        {
            dialog.Title = item.DisplayTitle;
            ((TextBlock)panel.Children[1]).Text = item.DisplayTitle;
            ((TextBlock)panel.Children[3]).Text = Localization.Format("MusicHome/PreviewDurationLikes", item.DurationText, item.LikesCountText);
            var description = (TextBlock)panel.Children[4];
            description.Text = Localization.GetString("MusicHome/TrackPreviewExplanation");
            description.FlowDirection = Localization.FlowDirection;
        });
    }

    private Action? _refreshPreviewDialog;
    private async Task ShowPreviewDialogAsync(string title, UIElement content, Action<ContentDialog>? refresh = null)
    {
        if (_dialogOpen || LatestNews.McpDialogOpen || XamlRoot is null) return;
        _dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                FlowDirection = Localization.FlowDirection, FontFamily = Localization.TextFontFamily, Language = Localization.LanguageTag,
                Title = title, Content = content, CloseButtonText = Localization.GetString("MusicHome/Close")
            };
            _mcpPreviewDialog = dialog;
            _refreshPreviewDialog = () =>
            {
                dialog.FlowDirection = Localization.FlowDirection;
                dialog.FontFamily = Localization.TextFontFamily;
                dialog.Language = Localization.LanguageTag;
                dialog.CloseButtonText = Localization.GetString("MusicHome/Close");
                refresh?.Invoke(dialog);
            };
            _refreshPreviewDialog();
            await dialog.ShowAsync();
        }
        catch (Exception exception) { AppLog.Error("Home preview could not be opened.", exception); }
        finally { _refreshPreviewDialog = null; _mcpPreviewDialog = null; _dialogOpen = false; }
    }

    private void TopArtist_ProfileRequested(object? sender, TopArtistItemViewModel artist)
    {
        var spotlight = FeaturedArtists.Spotlights.FirstOrDefault(item => item.Artist.PublicId == artist.PublicId);
        PersonProfileModelPose? modelPose = spotlight?.ModelMediaId is Guid mediaId
            ? new(mediaId, spotlight.ModelYawInDegrees) : null;
        ViewModel.NavigationService.OpenPersonProfile(artist.PublicId, sender as PersonPicture, modelPose);
    }

    private async void Artist_FollowRequested(object? sender, TopArtistItemViewModel artist)
    {
        var followed = !artist.IsFollowed;
        var changed = await FeaturedArtists.SetFollowingAsync(artist, followed, default);
        if (!_homeWidgetsActive || !FeaturedArtists.Artists.Any(item => item.PublicId == artist.PublicId)) return;
        global::Mizon.Windows.Shared.Accessibility.AccessibilityAnnouncements.Announce(sender as FrameworkElement ?? this,
            Localization.Format(!changed ? "MusicHome/FeaturedFollowFailed" :
                followed ? "MusicHome/FeaturedFollowed" : "MusicHome/FeaturedUnfollowed", artist.DisplayName), "FeaturedArtistFollow");
    }

    private async void Artists_RefreshRequested(object sender, RoutedEventArgs args) => await FeaturedArtists.RefreshAsync();

    private void TopArtistsScroll_Loaded(object sender, RoutedEventArgs e)
    {
        HorizontalRail_Loaded(sender, e);
        UpdateArtistCardWidth(TopArtistsScroll.ActualWidth);
        UpdateArtistNavigation();
    }

    private void TopArtistsScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width) UpdateArtistCardWidth(e.NewSize.Width);
        UpdateArtistNavigation();
    }

    private void UpdateArtistCardWidth(double width)
    {
        if (!double.IsFinite(width) || width <= 0) return;
        var next = Math.Min(224, width);
        if (Math.Abs(next - _artistCardWidth) < .5) return;
        _artistCardWidth = next;
        foreach (var card in _artistCards) card.Width = next;
    }

    private void Artist_Prepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is not global::Mizon.Windows.Features.Music.Discovery.TopArtistCard card) return;
        _artistCards.Add(card);
        card.Width = _artistCardWidth;
    }

    private void Artist_Clearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element is global::Mizon.Windows.Features.Music.Discovery.TopArtistCard card) _artistCards.Remove(card);
    }
    private void TopArtistsScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateArtistNavigation();
    private void PreviousArtists_Click(object sender, RoutedEventArgs e) => ScrollArtists(-1);
    private void NextArtists_Click(object sender, RoutedEventArgs e) => ScrollArtists(1);

    private void ScrollArtists(int direction)
    {
        var cardStep = _artistCardWidth + 12;
        var step = cardStep * Math.Max(1, Math.Floor(TopArtistsScroll.ViewportWidth / cardStep));
        var now = Environment.TickCount64;
        var current = TopArtistsScroll.HorizontalOffset;
        if (_rails.TryGetValue(TopArtistsScroll, out var state))
        {
            if (now - state.LastWheelTime <= 350) current = state.Target;
            state.Target = Math.Clamp(current + direction * step, 0, TopArtistsScroll.ScrollableWidth);
            state.LastWheelTime = now;
        }
        var offset = Math.Clamp(current + direction * step, 0, TopArtistsScroll.ScrollableWidth);
        TopArtistsScroll.ChangeView(offset, null, null, !_uiSettings.AnimationsEnabled);
    }

    private void UpdateArtistNavigation()
    {
        if (TopArtistsScroll is null || PreviousArtistsButton is null || NextArtistsButton is null) return;
        PreviousArtistsButton.IsEnabled = TopArtistsScroll.HorizontalOffset > 0.5;
        NextArtistsButton.IsEnabled = TopArtistsScroll.HorizontalOffset < TopArtistsScroll.ScrollableWidth - 0.5;
    }

    private async void Genres_RefreshRequested(object? sender, EventArgs args) => await ViewModel.RefreshHomeWidgetsAsync();

    private void GoRecent_Click(object sender, RoutedEventArgs e) => ScrollTo(RecentSection);
    private void ScrollTo(FrameworkElement section)
    {
        section.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = _uiSettings.AnimationsEnabled,
            VerticalAlignmentRatio = 0, VerticalOffset = -12
        });
    }
}
