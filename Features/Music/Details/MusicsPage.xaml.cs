using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback.PictureInPicture;
using Mizon.Windows.Features.Music.Video;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Mizon.Windows.Features.Music.Details
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MusicsPage : Page
    {
        private MusicPageViewModel ViewModel { get; }
        private ContentDialog? _createPlaylistDialog;
        public LocalizationService Localization => LocalizationService.Current;
        private string Text(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);
        private string Text(string key) => Localization.GetString("MusicDetails/" + key);
        internal string? CaptionTitle => GetTrackTitles().Primary;

        private (string? Primary, string? Alternate) GetTrackTitles()
        {
            if (!IsMusicDetailsActive) return default;

            var title = ViewModel.Title;
            var persian = ViewModel.PersianTitle?.Trim('(', ')').Trim();
            var hasPersianTitle = !string.IsNullOrWhiteSpace(persian);
            var hasTitle = !string.IsNullOrWhiteSpace(title);
            var showPersianFirst = hasPersianTitle && (Localization.IsPersian || !hasTitle);
            var primary = showPersianFirst ? persian : hasTitle ? title : null;
            var alternate = hasTitle && hasPersianTitle ? $"({(showPersianFirst ? title : persian)})" : null;
            return (primary, alternate);
        }

        private void RefreshTrackTitle()
        {
            var (primary, alternate) = GetTrackTitles();
            TrackTitleText.Text = primary ?? string.Empty;
            TrackPersianTitleText.Text = alternate ?? string.Empty;
            TrackPersianTitleText.Visibility = alternate is not null ? Visibility.Visible : Visibility.Collapsed;
            if (ReferenceEquals(ViewModel.NavigationService.CurrentInternalPage, this) && App.MainMizonWindow is MainWindow window)
                window.RefreshTitle();
        }
        private string AudienceButtonLabel(string key, int count, int revision) =>
            Localization.Format("MusicDetails/AudienceButtonLabel", Text(key, revision), count);
        private void TrackAlbum_Click(object sender, RoutedEventArgs args) => OpenAlbum();

        private bool OpenAlbum()
        {
            if (!IsMusicDetailsActive || ViewModel.AlbumPublicId is not Guid albumId || albumId == Guid.Empty)
                return false;
            ViewModel.NavigationService.InternalNavigate(typeof(MusicAlbumPage), new() { [PageConstants.MUSIC_ALBUM_ID] = albumId });
            return ViewModel.NavigationService.CurrentInternalPage is MusicAlbumPage;
        }

        private void OpenMusicVideo_Click(object sender, RoutedEventArgs args) => OpenMusicVideo();

        private bool OpenMusicVideo()
        {
            if (!IsMusicDetailsActive || !ViewModel.HasMusicVideo || ViewModel.MusicVideo is not { } video) return false;

            ViewModel.NavigationService.InternalNavigate(typeof(MusicVideoPage), new()
            {
                [PageConstants.MUSIC_ID] = MusicPublicId,
                [PageConstants.MUSIC_VIDEO] = new MusicVideoNavigationData(video, ViewModel.Title, ViewModel.PersianTitle?.Trim('(', ')'), Placeholder: true)
            });
            return true;
        }

        private async void DesktopShortcut_Click(object sender, RoutedEventArgs args) =>
            await RunTrackToolbarActionAsync(ShortcutIcon, ShortcutProgress,
                () => ViewModel.DesktopShortcutAsync(null, CancellationToken.None));

        private async void PictureInPicture_Click(object sender, RoutedEventArgs args) =>
            await RunTrackToolbarActionAsync(FloatingIcon, FloatingProgress, async () =>
            {
                try { await ((App)App.Current).Services.GetRequiredService<PictureInPictureService>().ShowMusicAsync(); }
                catch (Exception error)
                {
                    AppLog.Error("Unable to open the picture-in-picture player.", error);
                    ((App)App.Current).Services.GetRequiredService<TeachingTipService>()
                        .ShowMessage(Text("FloatingPlayer"), Text("FloatingPlayerFailed"), Text("Dismiss"));
                }
            });

        private async Task RunTrackToolbarActionAsync(FrameworkElement icon, ProgressRing progress, Func<Task> action)
        {
            if (progress.IsActive) return;

            icon.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Visible;
            progress.IsActive = true;
            try
            {
                await action();
            }
            finally
            {
                progress.IsActive = false;
                progress.Visibility = Visibility.Collapsed;
                icon.Visibility = Visibility.Visible;
            }
        }

        private Compositor _compositor = App.MainMizonWindow!.Compositor;
        private SpringVector3NaturalMotionAnimation? _musicSpringVector3NaturalMotionAnimation;
        private Visual? _musicVisual;
        private SpriteVisual? _coverShadowVisual;
        private DropShadow? _coverShadow;
        private bool _coverShadowVisible;
        private ShapeVisual? _coverMaskVisual;
        private CompositionRoundedRectangleGeometry? _coverMaskGeometry;
        private CompositionSpriteShape? _coverMaskShape;
        private CompositionColorBrush? _coverMaskFill;
        private CompositionVisualSurface? _coverMaskSurface;
        private CompositionSurfaceBrush? _coverMaskBrush;
        private bool _pageActive;
        private Dictionary<string, object>? _trackNavigationParameters;
        public Guid MusicPublicId { get; private set; }
        internal Task<bool> WaitForDetailsAsync(CancellationToken token) =>
            ViewModel.WaitForMusicDetailsAsync(MusicPublicId, token);
        private MusicCoverTransition? _coverTransition;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _coverTransitionTimeout;
        private bool _coverTransitionStarted, _coverTransitionCompleted;
        private Storyboard? _coverHandoff;
        private bool _coverHandoffQueued;
        private CancellationTokenSource? _coverPreviewCancellation;
        private bool _navigationPreviewReady;
        private bool _coverWaitingForScrollTop;
    public MusicsPage()
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            ViewModel = ((App)App.Current).Services.GetRequiredService<MusicPageViewModel>();
            InitializeComponent();
            RelatedTracksRail.ArtworkLoader = ViewModel.LoadRelatedArtworkAsync;
            DataContext = ViewModel;
            System.Diagnostics.Debug.WriteLine($"[MusicNavigation] Page construction: {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
        }

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs args)
        {
            base.OnNavigatedTo(args);
            CloseTrackAudience();
            CloseWaveformCommentPreview();
            ResetDiscussionComposer();
            CancelCommentNavigation();
            ClearCoverTransition();
            _trackNavigationParameters = args.Parameter as Dictionary<string, object>;
            if (_trackNavigationParameters is not { } parameters) return;
            MusicPublicId = parameters.TryGetValue(PageConstants.MUSIC_ID, out var value)
                && Guid.TryParse(value?.ToString(), out var id) ? id : Guid.Empty;
            _pendingCommentPublicId = parameters.TryGetValue(PageConstants.MUSIC_COMMENT_ID, out var comment)
                && Guid.TryParse(comment?.ToString(), out var commentId) ? commentId : Guid.Empty;
            CommentNavigationNotice.IsOpen = false;
            TrackCoverImage.Opacity = HasCurrentDestinationCover() ? 1 : 0;
            PresentCoverShadow(TrackCoverImage.Opacity > 0, animate: false);
            RefreshTrackLoadingPresentation();
            if (!parameters.Remove(MusicCoverTransition.ParameterKey, out var payload)
                || payload is not MusicCoverTransition transition) return;
            BeginCoverTransition(transition);
        }

        private void BeginCoverTransition(MusicCoverTransition transition, bool waitForScrollTop = false)
        {
            _coverTransition = transition;
            _coverWaitingForScrollTop = waitForScrollTop;
            if (waitForScrollTop) DetailsScroller.ViewChanged += CoverTransition_ViewChanged;
            _coverNavigationSettled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            // Hide both cached and newly-arriving destination content before the first
            // frame. Only the connected animation may reveal the incoming artwork.
            TrackCoverImage.Opacity = 0;
            PresentCoverShadow(false, animate: false);
            NavigationCoverImage.Opacity = 0;
            _musicVisual?.StopAnimation("Scale");
            if (_musicVisual is not null) _musicVisual.Scale = Vector3.One;
            NavigationCoverImage.Visibility = Visibility.Visible;
            transition.Animation.Completed += CoverTransition_Completed;
            _coverTransitionTimeout = DispatcherQueue.CreateTimer();
            _coverTransitionTimeout.Interval = TimeSpan.FromSeconds(3);
            _coverTransitionTimeout.IsRepeating = false;
            _coverTransitionTimeout.Tick += CoverTransition_Timeout;
            _coverTransitionTimeout.Start();
            _coverPreviewCancellation = new();
            _ = LoadNavigationPreviewAsync(transition, _coverPreviewCancellation.Token);
        }

        private async Task LoadNavigationPreviewAsync(MusicCoverTransition transition, CancellationToken token)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var scale = XamlRoot?.RasterizationScale ?? App.MainMizonWindow?.Content?.XamlRoot?.RasterizationScale ?? 1;
                var pixels = Math.Clamp((int)Math.Ceiling(280 * scale), 280, 1680);
                var preview = await transition.TakePreviewAsync(pixels, token);
                if (token.IsCancellationRequested || !ReferenceEquals(_coverTransition, transition)) return;
                if (preview is null) { ClearCoverTransition(); return; }
                NavigationCoverBrush.ImageSource = preview;
                _navigationPreviewReady = true;
                System.Diagnostics.Debug.WriteLine($"[MusicNavigation] Cover ready: {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
                TryStartCoverAnimation();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                AppLog.Error("Unable to decode the full-size navigation cover.", error);
                if (ReferenceEquals(_coverTransition, transition)) ClearCoverTransition();
            }
        }

        private bool HasCurrentDestinationCover()
        {
            if (MusicPublicId == Guid.Empty || ViewModel.CurrentMusicPublicId != MusicPublicId
                || string.IsNullOrWhiteSpace(ViewModel.CoverImagePath)
                || TrackCoverImage.Source is not BitmapImage { PixelWidth: > 0, UriSource: { } actual }) return false;
            return Uri.TryCreate(ViewModel.CoverImagePath, UriKind.Absolute, out var expected) && actual.Equals(expected);
        }

        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs args)
        {
            _reactionEffectRequest?.Cancel();
            ReleaseWarmReaction();
            TrackInsights.Detach();
            CloseTrackStorySurfaces();
            CancelCommentNavigation();
            ResetCoverPreview();
            ClearCoverTransition();
            _trackNavigationParameters = null;
            RestoreTrackWindowBorder();
            _trackAccent = null;
            base.OnNavigatedFrom(args);
        }

        internal MusicCoverTransition? PrepareReturnCover()
        {
            if (VisibleCoverElement.Opacity <= 0) return null;
            FrameworkElement target = IsNavigationCoverVisible ? NavigationCoverImage : CoverImageSurface;
            return MusicCoverTransition.Prepare(target, VisibleCoverSource);
        }

        private void NavigationCoverImage_Ready(object sender, RoutedEventArgs args) => TryStartCoverAnimation();
        private void NavigationCoverImage_SizeChanged(object sender, SizeChangedEventArgs args) => TryStartCoverAnimation();

        private void CoverTransition_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
        {
            if (!args.IsIntermediate) TryStartCoverAnimation();
        }

        private void TryStartCoverAnimation()
        {
            if (!_pageActive || _coverTransition is null || _coverTransitionStarted || !_navigationPreviewReady
                || NavigationCoverImage.ActualWidth <= 0 || NavigationCoverImage.ActualHeight <= 0
                || (_coverWaitingForScrollTop && DetailsScroller.VerticalOffset > 0.5)) return;
            StopWaitingForCoverScroll();
            _coverTransitionStarted = true;
            try
            {
                // These changes happen in one UI turn; the target is never rendered
                // at full size before ConnectedAnimation takes ownership of it.
                NavigationCoverImage.Opacity = 1;
                if (!_coverTransition.Animation.TryStart(NavigationCoverImage)) ClearCoverTransition();
            }
            catch (Exception error)
            {
                AppLog.Error("Music cover transition could not start.", error);
                ClearCoverTransition();
            }
        }

        private void CoverTransition_Completed(ConnectedAnimation sender, object args)
        {
            if (!ReferenceEquals(_coverTransition?.Animation, sender)) return;
            SettleCoverTransition(sender);
        }

        private void SettleCoverTransition(ConnectedAnimation animation)
        {
            animation.Completed -= CoverTransition_Completed;
            _coverTransitionCompleted = true;
            _coverNavigationSettled?.TrySetResult();
            StopCoverTransitionTimeout();
            PresentCoverShadow(true, animate: true);
            TryHandoffCover();
        }

        private void TrackCoverImage_ImageOpened(object sender, RoutedEventArgs args)
        {
            if (!HasCurrentDestinationCover()) return;
            if (_coverTransition is not null)
            {
                TryHandoffCover();
                return;
            }

            var reveal = TrackCoverImage.Opacity == 0;
            TrackCoverImage.Opacity = 1;
            if (reveal) ImageReveal.Play(TrackCoverImage);
            PresentCoverShadow(true, animate: reveal);
        }

        private void TryHandoffCover()
        {
            if (!_coverTransitionCompleted || _coverTransition is not { } transition
                || _coverHandoffQueued || _coverHandoff is not null || !HasCurrentDestinationCover()) return;

            // Paint the decoded detail cover underneath the landed preview. Fade only the
            // preview so the skeleton and a separate image entrance never show through.
            TrackCoverImage.Opacity = 1;
            _coverHandoffQueued = DispatcherQueue.TryEnqueue(() => BeginCoverHandoff(transition));
            if (!_coverHandoffQueued) ClearCoverTransition();
        }

        private void BeginCoverHandoff(MusicCoverTransition transition)
        {
            if (!ReferenceEquals(_coverTransition, transition)) return;
            _coverHandoffQueued = false;
            if (!HasCurrentDestinationCover())
            {
                TrackCoverImage.Opacity = 0;
                return;
            }
            if (!CanAnimateTrackLoad || ReferenceEquals(TrackCoverImage.Source, NavigationCoverBrush.ImageSource))
            {
                ClearCoverTransition();
                return;
            }

            var fade = new DoubleAnimation
            {
                From = 1,
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(120)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(fade, NavigationCoverImage);
            Storyboard.SetTargetProperty(fade, nameof(Opacity));
            var handoff = _coverHandoff = new Storyboard();
            handoff.Children.Add(fade);
            handoff.Completed += CoverHandoff_Completed;
            try { handoff.Begin(); }
            catch (Exception error)
            {
                AppLog.Error("Music cover handoff could not start.", error);
                ClearCoverTransition();
            }
        }

        private void CoverHandoff_Completed(object? sender, object args)
        {
            if (ReferenceEquals(sender, _coverHandoff)) ClearCoverTransition();
        }

        private void CoverTransition_Timeout(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
        {
            if (!_coverTransitionStarted || _coverTransition is not { } transition)
            {
                ClearCoverTransition();
                return;
            }

            // A missed completion signal must not discard a visible preview while its
            // decoded replacement is still on the way.
            SettleCoverTransition(transition.Animation);
            transition.Animation.Cancel();
        }

        private void ClearCoverTransition()
        {
            _coverNavigationSettled?.TrySetResult();
            _coverNavigationSettled = null;
            _coverPreviewCancellation?.Cancel();
            _coverPreviewCancellation?.Dispose();
            _coverPreviewCancellation = null;
            StopCoverTransitionTimeout();
            StopWaitingForCoverScroll();
            if (_coverTransition is { } transition)
            {
                _coverTransition = null;
                transition.Animation.Completed -= CoverTransition_Completed;
                transition.Dispose();
            }
            TrackCoverImage.Opacity = HasCurrentDestinationCover() ? 1 : 0;
            NavigationCoverImage.Opacity = 0;
            NavigationCoverImage.Visibility = Visibility.Collapsed;
            if (_coverHandoff is { } handoff)
            {
                _coverHandoff = null;
                handoff.Completed -= CoverHandoff_Completed;
                handoff.Stop();
            }
            NavigationCoverBrush.ImageSource = null;
            PresentCoverShadow(TrackCoverImage.Opacity > 0, animate: true);
            _navigationPreviewReady = false;
            _coverTransitionStarted = _coverTransitionCompleted = _coverHandoffQueued = false;
        }

        private void StopWaitingForCoverScroll()
        {
            if (!_coverWaitingForScrollTop) return;
            _coverWaitingForScrollTop = false;
            DetailsScroller.ViewChanged -= CoverTransition_ViewChanged;
        }

        private void StopCoverTransitionTimeout()
        {
            if (_coverTransitionTimeout is not null)
            {
                _coverTransitionTimeout.Stop();
                _coverTransitionTimeout.Tick -= CoverTransition_Timeout;
                _coverTransitionTimeout = null;
            }
        }

        private CancellationTokenSource? _playlistFlyoutLoad;

        private void MusicPlaylistsFlyout_Closed(object sender, object args) => _playlistFlyoutLoad?.Cancel();

        private async void MusicPlaylistsFlyout_Opened(object sender, object e)
        {
            _playlistFlyoutLoad?.Cancel();
            using var load = new CancellationTokenSource();
            _playlistFlyoutLoad = load;
            try
            {
                var musicId = MusicPublicId;
                while (MusicPlaylistsMenuFlyout.Items.Count > 1)
                    MusicPlaylistsMenuFlyout.Items.RemoveAt(1);
                var indicator = new MenuFlyoutItem
                {
                    IsEnabled = false,
                    Template = (ControlTemplate)Resources["MusicPlaylistProgressTemplate"]
                };
                AutomationProperties.SetName(indicator, Text("AddToPlaylist"));
                MusicPlaylistsMenuFlyout.Items.Add(indicator);
                try { await ViewModel.LoadMusicPlaylistsAsync(cancellationToken: load.Token); }
                finally { MusicPlaylistsMenuFlyout.Items.Remove(indicator); }
                if (load.IsCancellationRequested || !IsMusicDetailsActive || MusicPublicId != musicId) return;

                while (MusicPlaylistsMenuFlyout.Items.Count > 1)
                    MusicPlaylistsMenuFlyout.Items.RemoveAt(1);

                if (ViewModel.MusicPlaylists.Count > 0)
                    MusicPlaylistsMenuFlyout.Items.Add(new MenuFlyoutSeparator());

                foreach (var playlist in ViewModel.MusicPlaylists)
                    MusicPlaylistsMenuFlyout.Items.Add(CreateMusicPlaylistMenuItem(playlist));
            }
            catch (OperationCanceledException) when (load.IsCancellationRequested) { }
            catch (Exception exception)
            {
                AppLog.Error("Music playlist flyout could not be opened.", exception);
            }
            finally
            {
                if (ReferenceEquals(_playlistFlyoutLoad, load)) _playlistFlyoutLoad = null;
            }
        }

        private void MusicPlaylistCheckBox_Loaded(object sender, RoutedEventArgs args)
        {
            if (sender is not CheckBox checkbox || !_waveformAnimations.AnimationsEnabled) return;
            var fade = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
            {
                From = 0, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(180))
            };
            var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, checkbox);
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, nameof(Opacity));
            storyboard.Children.Add(fade);
            storyboard.Completed += (_, _) => storyboard.Stop();
            storyboard.Begin();
        }

        private void ContributorProfile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Controls.MusicContributorChip { Contributor: { } contributor } chip)
                OpenTrackContributor(contributor.PersonPublicId, chip.Portrait);
        }

        private bool OpenTrackContributor(Guid id, PersonPicture? portrait = null)
        {
            if (!IsMusicDetailsActive || id == Guid.Empty || !ViewModel.Contributors.Any(person => person.PersonPublicId == id))
                return false;
            ViewModel.NavigationService.OpenPersonProfile(id, portrait);
            return true;
        }

        private async void MusicPlaylistCheckBox_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await ViewModel.UpdateMusicPlaylistMembershipAsync((sender as FrameworkElement)?.DataContext as MusicPlaylistItemViewModel);
            }
            catch (Exception exception)
            {
                AppLog.Error("Music playlist membership could not be updated.", exception);
            }
        }

        private MenuFlyoutItem CreateMusicPlaylistMenuItem(MusicPlaylistItemViewModel playlist)
        {
            return new MenuFlyoutItem
            {
                DataContext = playlist,
                Language = Localization.LanguageTag,
                FontFamily = Localization.TextFontFamily,
                Template = (ControlTemplate)Resources["MusicPlaylistMenuFlyoutItemTemplate"]
            };
        }

        private async void CreateMusicPlaylistButton_Click(object sender, RoutedEventArgs e)
        {
            if (!IsMusicDetailsActive || _createPlaylistDialog is not null || XamlRoot is not { } root) return;

            var titleTextBox = new TextBox { MaxLength = 60 };
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Content = titleTextBox,
                DefaultButton = ContentDialogButton.Primary
            };
            _createPlaylistDialog = dialog;
            var musicId = MusicPublicId;
            try
            {
                MusicPlaylistsMenuFlyout.Hide();
                if (await ShowLocalizedTrackDialogAsync(dialog, () =>
                {
                    titleTextBox.PlaceholderText = Text("PlaylistTitle");
                    AutomationProperties.SetName(titleTextBox, Text("PlaylistTitle"));
                    dialog.Title = Text("NewPlaylist");
                    dialog.PrimaryButtonText = Text("CreateAndAddTrack");
                    dialog.CloseButtonText = Text("Cancel");
                }) == ContentDialogResult.Primary && IsMusicDetailsActive && musicId == MusicPublicId)
                    await ViewModel.CreateMusicPlaylistAsync(titleTextBox.Text);
            }
            catch (Exception exception)
            {
                AppLog.Error("Music playlist could not be created.", exception);
            }
            finally
            {
                _createPlaylistDialog = null;
            }
        }







        private void CreateOrUpdateSpringAnimation(float rms)
        {
            if (!_pageActive || _coverTransition is not null || _isCoverPreviewOpen ||
                _coverPreviewMotion is not null || _musicVisual is null || !float.IsFinite(rms))
                return;

            Playback.CoverWaveformSpring.Apply(_musicVisual, ref _musicSpringVector3NaturalMotionAnimation, rms);
        }







        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_pageActive) return;
            _pageActive = true;
            ViewModel.StartAudioRenderWatching();
            AttachInsightsPresentation();
            ApplyDetailLayout(ActualWidth);
            RefreshTrackTitle();
            RefreshTrackLoadingPresentation();
            ViewModel.GetCompletedMusicDownloadPath();
            RefreshTrackDownloadButton();
            AttachWaveformMotion();
            CurrentLyricText.WordInvoked += LyricHeader_WordInvoked;
            RefreshLyricHeader();
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
            AttachTrackPalette();
            SetTrackLyricBodyOpen(TrackLyricsExpander.IsExpanded, animate: false);
            ViewModel.MusicDetailsComments.CollectionChanged += DiscussionRows_Changed;
            UpdateDetailsTabSelection();
            QueueDetailsTabPresentation();
            Localization.PropertyChanged -= TrackDetailsLanguageChanged;
            Localization.PropertyChanged += TrackDetailsLanguageChanged;
            ObserveSelectedAudioOutput();
            CoverArtwork.SizeChanged += CoverArtwork_SizeChanged;
            InitializeCoverVisual();
            _ = RefreshCoverShadowColorAsync();
            RefreshTrackAccent();
            DispatcherQueue.TryEnqueue(async () =>
            {
                if (!_pageActive) return;
                TryStartCoverAnimation();
                if (_pendingCommentPublicId != Guid.Empty) await OpenCommentAsync(_pendingCommentPublicId);
            });

        }

        private void MusicPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _reactionEffectRequest?.Cancel();
            ReleaseWarmReaction();
            _trackShareRequest?.Cancel();
            if (IsLoaded || !_pageActive) return;
            _pageActive = false;
            RestoreTrackWindowBorder();
            _trackAccent = null;
            _lyricTranslationLoad?.Cancel();
            _playlistFlyoutLoad?.Cancel();
            TrackDownloadProgressRing.IsActive = false;
            CloseTrackAudience();
            CloseWaveformCommentPreview();
            StopTrackLoadMotion();
            ResetDiscussionComposer();
            _createPlaylistDialog?.Hide();
            if (_audioOutputMenuOpen) AudioOutputPopup.IsOpen = false;
            CloseAudioOutputMenu();
            UnobserveSelectedAudioOutput();
            ViewModel.StopAudioRenderWatching();
            Localization.PropertyChanged -= TrackDetailsLanguageChanged;
            DetachInsightsPresentation();
            CancelCommentNavigation();
            ViewModel.CancelDiscussionLoad();
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            DetachTrackPalette();
            ViewModel.MusicDetailsComments.CollectionChanged -= DiscussionRows_Changed;
            ResetDetailsTabPresentation();
            StopDiscussionPortraitLoads();
            _waveformAnimations.AnimationsEnabledChanged -= WaveformMotionChanged;
            ViewModel.SetWaveformProgressMotion(false);
            ViewModel.ClearWaveformHover();
            ClearWaveformCommentEmphasis();
            _waveformStructurePlayback?.Cancel();
            _lyricHeaderPlayback?.Cancel();
            SetTrackLyricBodyOpen(false, animate: false);
            CurrentLyricText.WordInvoked -= LyricHeader_WordInvoked;
            ClearCoverTransition();
            CoverArtwork.SizeChanged -= CoverArtwork_SizeChanged;
            CloseTrackStorySurfaces();
            _musicVisual?.StopAnimation("Scale");
            if (_musicVisual is not null) _musicVisual.Scale = Vector3.One;
            _musicSpringVector3NaturalMotionAnimation?.Dispose();
            _musicSpringVector3NaturalMotionAnimation = null;
            _musicVisual = null;
            ReleaseCoverShadow();
            ResetCoverPreview();
        }

        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ViewModel.PrimaryAccentColor) or nameof(ViewModel.IsTrackMetadataLoading))
            {
                RefreshTrackAccent();
                RefreshTrackPalette();
            }

            if (e.PropertyName == nameof(ViewModel.CoverImagePath))
                _ = RefreshCoverShadowColorAsync();

            if (e.PropertyName == nameof(ViewModel.SelectedDetailsSection))
            {
                UpdateDetailsTabSelection();
                QueueDetailsTabPresentation();
            }
            else if (e.PropertyName is nameof(ViewModel.RelatedLoading) or nameof(ViewModel.DiscussionLoading))
                QueueDetailsTabPresentation();
            else if (e.PropertyName == nameof(ViewModel.DiscussionSort))
                SyncDiscussionSort();
            else if (e.PropertyName == nameof(ViewModel.LyricHeader))
                RefreshLyricHeader();
            else if (e.PropertyName == nameof(ViewModel.ActiveLyricHeaderGrapheme))
                CurrentLyricText.UpdatePlayback(ViewModel.ActiveLyricHeaderGrapheme);
            else if (e.PropertyName == nameof(ViewModel.ServerWaveformIntensity))
                CreateOrUpdateSpringAnimation(ViewModel.ServerWaveformIntensity);
            else if (e.PropertyName is nameof(ViewModel.Title) or nameof(ViewModel.PersianTitle))
                RefreshTrackTitle();
            else if (e.PropertyName == nameof(ViewModel.WaveformStructures))
                RevealTrackStructures();
            else if (e.PropertyName == nameof(ViewModel.IsTrackContributorsLoading))
                RefreshContributorLoading();
            else if (e.PropertyName is nameof(ViewModel.IsTrackMetadataLoading) or nameof(ViewModel.TrackMetadataLoadFailed)
                or nameof(ViewModel.IsTrackWaveformLoading) or nameof(ViewModel.IsTrackCommentsLoading))
                RefreshTrackLoadingPresentation();
            else if (e.PropertyName is nameof(ViewModel.HasDownloadedMusic) or nameof(ViewModel.IsMusicDownloading))
                RefreshTrackDownloadButton();
            else if (e.PropertyName == nameof(ViewModel.IsAudioDeviceListReady))
                SyncAudioOutputMenu();
            else if (e.PropertyName is nameof(ViewModel.PendingHeadsetDevice) or nameof(ViewModel.IsEarbudSpatialAudioEnabled)
                or nameof(ViewModel.IsEarbudSpatialAudioPending))
                SyncAudioAccessory();
            else if (e.PropertyName == nameof(ViewModel.PendingAudioOutputVolume))
                SyncSelectedOutputVolume();
            else if (e.PropertyName is nameof(ViewModel.SelectedAudioDevice) or nameof(ViewModel.PendingAudioDevice))
            {
                if (e.PropertyName == nameof(ViewModel.SelectedAudioDevice))
                    ObserveSelectedAudioOutput();
                else
                {
                    SyncSelectedOutputVolume();
                    SyncAudioAccessory();
                }
                SyncAudioOutputMenu();
            }
        }

        private async void Waveform_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!IsMusicDetailsActive || _isCoverPreviewOpen ||
                !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), WaveformScroller)) return;

            if (e.OriginalKey is VirtualKey.GamepadA or VirtualKey.Enter)
            {
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown)
                {
                    var contentX = WaveformScroller.HorizontalOffset + WaveformScroller.ViewportWidth / 2;
                    await ShowWaveformCommentAsync(contentX);
                }
                return;
            }

            var seconds = e.OriginalKey switch
            {
                VirtualKey.GamepadLeftTrigger or VirtualKey.PageUp => -5,
                VirtualKey.GamepadRightTrigger or VirtualKey.PageDown => 5,
                _ => 0
            };
            if (seconds == 0) return;
            e.Handled = e.KeyStatus.WasKeyDown || ViewModel.SeekRelative(seconds);
        }

        private Visibility LyricsContentVisibility(int lineCount) =>
            lineCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        private Visibility LyricsEmptyVisibility(int lineCount) =>
            lineCount == 0 ? Visibility.Visible : Visibility.Collapsed;

        private void MusicDetails_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            var gamepadBack = e.OriginalKey == VirtualKey.GamepadB;
            if (!gamepadBack && e.Key != VirtualKey.Escape) return;
            if (AudioOutputPopup.IsOpen)
            {
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) AudioOutputExpansionRequested(this, false);
                return;
            }
            if (e.KeyStatus.WasKeyDown)
            {
                // A held B can close the preview or go back, but must not do both.
                e.Handled = gamepadBack || _isCoverPreviewOpen || _previewComment is not null;
                return;
            }
            if (_isCoverPreviewOpen)
            {
                e.Handled = SetCoverPreview(false, restoreFocus: true);
                return;
            }
            if (CloseWaveformCommentPreview())
            {
                e.Handled = true;
                return;
            }
            if (CloseDiscussionComposer())
            {
                e.Handled = true;
                return;
            }
            if (ViewModel.IsCommentsDetailsSelected && ViewModel.DiscussionHasSelection)
            {
                e.Handled = true;
                if (ViewModel.DiscussionIsThread) ParentDiscussion_Click(this, e);
                else ShowAllMusicComments_Click(this, e);
                return;
            }
            if (gamepadBack && Frame?.CanGoBack == true)
            {
                e.Handled = true;
                Frame.GoBack();
            }
        }

        private void WaveformTimeline_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_pageActive || e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;

            var position = e.GetCurrentPoint(WaveformTimeline).Position;
            var lane = GetWaveformBarLane(position);
            if (lane == WaveformBarLane.None)
                ViewModel.ClearWaveformHover();
            else
                ViewModel.UpdateWaveformHover(position.X, lane == WaveformBarLane.Comment);
        }

        private WaveformBarLane GetWaveformBarLane(global::Windows.Foundation.Point position) =>
            IsInsideWaveform(position)
                ? MusicWaveformTimeline.GetBarLane(position.Y - WaveformSeekRow.ActualHeight)
                : WaveformBarLane.None;

        private bool IsInsideWaveform(global::Windows.Foundation.Point position) =>
            position.X >= 0 && position.X < WaveformTimeline.ActualWidth &&
            position.Y >= 0 && position.Y < WaveformTimeline.ActualHeight;

        private void WaveformTimeline_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (!IsInsideWaveform(e.GetCurrentPoint(WaveformTimeline).Position) ||
                ReferenceEquals(e.OriginalSource, WaveformTimeline))
                ViewModel.ClearWaveformHover();
        }

        private void WaveformScroller_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(WaveformScroller).Position;
            if (ReferenceEquals(e.OriginalSource, WaveformScroller) ||
                point.X < 0 || point.Y < 0 ||
                point.X >= WaveformScroller.ActualWidth || point.Y >= WaveformScroller.ActualHeight)
                ViewModel.ClearWaveformHover();
        }

        private void WaveformTimeline_PointerCanceled(object sender, PointerRoutedEventArgs e) =>
            ViewModel.ClearWaveformHover();

        private void TopEqualizerGrid_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            var position = e.GetPosition(WaveformTimeline);
            if (GetWaveformBarLane(position) == WaveformBarLane.Seek)
                ViewModel.SeekWaveform(position.X);
        }

        private async void BottomEqualizerGrid_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            var position = e.GetPosition(WaveformTimeline);
            if (GetWaveformBarLane(position) == WaveformBarLane.Comment)
                await ShowWaveformCommentAsync(position.X);
        }

        private Task ShowWaveformCommentAsync(double contentX) =>
            ViewModel.GetWaveformCommentTimestamp(contentX) is { } position
                ? StartDiscussionComposerAsync(null, position) : Task.CompletedTask;

        private async Task<ContentDialogResult> ShowLocalizedTrackDialogAsync(ContentDialog dialog, Action applyText)
        {
            void ApplyLanguage()
            {
                dialog.FontFamily = Localization.TextFontFamily;
                dialog.Language = Localization.LanguageTag;
                applyText();
            }

            void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(LocalizationService.Revision))
                    ApplyLanguage();
            }

            ApplyLanguage();
            Localization.PropertyChanged += LanguageChanged;
            try { return await dialog.ShowAsync(); }
            finally { Localization.PropertyChanged -= LanguageChanged; }
        }

        private void InitializeCoverVisual()
        {
            _musicVisual = ElementCompositionPreview.GetElementVisual(CoverArtwork);
            _compositor = _musicVisual.Compositor;

            // Depth belongs to the shadow only. Keep the artwork and native input in one 2D layout slot.
            _coverShadow = _compositor.CreateDropShadow();
            // Keep the mask off the visual tree so its solid fill never shows under the cover.
            _coverMaskGeometry = _compositor.CreateRoundedRectangleGeometry();
            _coverMaskGeometry.CornerRadius = new Vector2(8);
            _coverMaskShape = _compositor.CreateSpriteShape(_coverMaskGeometry);
            _coverMaskFill = _compositor.CreateColorBrush(Microsoft.UI.Colors.White);
            _coverMaskShape.FillBrush = _coverMaskFill;
            _coverMaskVisual = _compositor.CreateShapeVisual();
            _coverMaskVisual.Shapes.Add(_coverMaskShape);
            _coverMaskSurface = _compositor.CreateVisualSurface();
            _coverMaskSurface.SourceVisual = _coverMaskVisual;
            _coverMaskBrush = _compositor.CreateSurfaceBrush(_coverMaskSurface);
            _coverShadow.Mask = _coverMaskBrush;
            _coverShadow.BlurRadius = global::Mizon.Windows.Shared.Controls.FeatureArtwork.DefaultShadowBlurRadius;
            _coverShadow.Opacity = 1;
            _coverShadow.Offset = Vector3.Zero;
            _coverShadowVisual = _compositor.CreateSpriteVisual();
            _coverShadowVisual.Shadow = _coverShadow;
            _coverShadowVisual.Opacity = _coverShadowVisible ? 1 : 0;
            _coverShadowVisual.IsHitTestVisible = false;
            ElementCompositionPreview.SetElementChildVisual(CoverShadowHost, _coverShadowVisual);

            UpdateCoverVisualBounds();
            _musicVisual.Scale = Vector3.One;
        }

        private void PresentCoverShadow(bool visible, bool animate)
        {
            if (_coverShadowVisible == visible) return;
            _coverShadowVisible = visible;
            if (_coverShadowVisual is not { } visual) return;
            var target = visible ? 1f : 0f;
            if (!animate || !CanAnimateTrackLoad)
            {
                visual.StopAnimation("Opacity");
                visual.Opacity = target;
                return;
            }

            // Start at the current value when a new track interrupts the reveal.
            using var easing = _compositor.CreateCubicBezierEasingFunction(new(.215f, .61f), new(.355f, 1));
            using var fade = _compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = ImageReveal.Duration;
            fade.InsertKeyFrame(1, target, easing);
            visual.StartAnimation("Opacity", fade);
        }

        private void CoverArtwork_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCoverVisualBounds();

        private void UpdateCoverVisualBounds()
        {
            if (_musicVisual is null) return;
            var size = new Vector2((float)CoverArtwork.ActualWidth, (float)CoverArtwork.ActualHeight);
            _musicVisual.CenterPoint = new Vector3(size / 2, 0);
            if (_coverShadowVisual is { } visual) visual.Size = size;
            if (_coverMaskVisual is { } mask) mask.Size = size;
            if (_coverMaskGeometry is { } geometry) geometry.Size = size;
            if (_coverMaskSurface is { } surface) surface.SourceSize = size;
        }

        private void ReleaseCoverShadow()
        {
            _coverShadowSample?.Cancel();
            if (_coverShadowVisual is not { } visual || _coverShadow is not { } shadow) return;
            ElementCompositionPreview.SetElementChildVisual(CoverShadowHost, null);
            visual.Shadow = null;
            shadow.Mask = null;
            visual.Dispose();
            shadow.Dispose();
            _coverMaskBrush?.Dispose();
            _coverMaskSurface?.Dispose();
            _coverMaskVisual?.Dispose();
            _coverMaskShape?.Dispose();
            _coverMaskFill?.Dispose();
            _coverMaskGeometry?.Dispose();
            _coverMaskBrush = null;
            _coverMaskSurface = null;
            _coverMaskVisual = null;
            _coverMaskShape = null;
            _coverMaskFill = null;
            _coverMaskGeometry = null;
            _coverShadowVisual = null;
            _coverShadow = null;
        }

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyDetailLayout(e.NewSize.Width);
            CancelCoverPreviewForLayoutChange();
        }
    }
}
