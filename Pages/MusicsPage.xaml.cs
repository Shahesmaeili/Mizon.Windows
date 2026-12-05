using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Common;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Mizon.Windows.Pages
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
        private void OpenMusicVideo_Click(object sender, RoutedEventArgs args)
        {
            if (!IsMusicDetailsActive || !ViewModel.HasMusicVideo || ViewModel.MusicVideo is not { } video) return;

            ViewModel.NavigationService.InternalNavigate(typeof(MusicVideoPage), new()
            {
                [PageConstants.MUSIC_ID] = MusicPublicId,
                [PageConstants.MUSIC_VIDEO] = new MusicVideoNavigationData(video, ViewModel.Title, ViewModel.PersianTitle?.Trim('(', ')'))
            });
        }

        private async void PictureInPicture_Click(object sender, RoutedEventArgs args)
        {
            try { await ((App)App.Current).Services.GetRequiredService<PictureInPictureService>().ShowMusicAsync(); }
            catch (Exception error)
            {
                AppLog.Error("Unable to open the picture-in-picture player.", error);
                ((App)App.Current).Services.GetRequiredService<TeachingTipService>()
                    .ShowMessage(Text("FloatingPlayer"), Text("FloatingPlayerFailed"), Text("Dismiss"));
            }
        }
        private Compositor _compositor = App.MainMizonWindow!.Compositor;
        private SpringVector3NaturalMotionAnimation? _musicSpringVector3NaturalMotionAnimation;
        private Visual? _musicVisual;
        private SpriteVisual? _coverShadowVisual;
        private DropShadow? _coverShadow;
        private bool _pageActive;
        public Guid MusicPublicId { get; private set; }
        internal Task<bool> WaitForDetailsAsync(CancellationToken token) =>
            ViewModel.WaitForMusicDetailsAsync(MusicPublicId, token);
        private MusicCoverTransition? _coverTransition;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _coverTransitionTimeout;
        private bool _coverTransitionStarted, _coverTransitionCompleted, _destinationCoverReady;
        private CancellationTokenSource? _coverPreviewCancellation;
        private bool _navigationPreviewReady;
        private UserControls.StoryViewer? _storyViewer;
        private Button? _storySource;
    public MusicsPage()
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            ViewModel = ((App)App.Current).Services.GetRequiredService<MusicPageViewModel>();
            InitializeComponent();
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
            if (args.Parameter is not Dictionary<string, object> parameters) return;
            MusicPublicId = parameters.TryGetValue(PageConstants.MUSIC_ID, out var value)
                && Guid.TryParse(value?.ToString(), out var id) ? id : Guid.Empty;
            _pendingCommentPublicId = parameters.TryGetValue(PageConstants.MUSIC_COMMENT_ID, out var comment)
                && Guid.TryParse(comment?.ToString(), out var commentId) ? commentId : Guid.Empty;
            CommentNavigationNotice.IsOpen = false;
            TrackCoverImage.Opacity = HasCurrentDestinationCover() ? 1 : 0;
            TrackCoverSkeleton.Visibility = TrackCoverImage.Opacity > 0 ? Visibility.Collapsed : Visibility.Visible;
            RefreshTrackLoadingPresentation();
            if (!parameters.Remove(MusicCoverTransition.ParameterKey, out var payload)
                || payload is not MusicCoverTransition transition) return;

            _coverTransition = transition;
            _coverNavigationSettled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            // Hide both cached and newly-arriving destination content before the first
            // frame. Only the connected animation may reveal the incoming artwork.
            TrackCoverImage.Opacity = 0;
            NavigationCoverImage.Opacity = 0;
            _musicVisual?.StopAnimation("Scale");
            if (_musicVisual is not null) _musicVisual.Scale = Vector3.One;
            _destinationCoverReady = HasCurrentDestinationCover();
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
                NavigationCoverImage.Source = preview;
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
            TrackInsights.Detach();
            CancelCommentNavigation();
            ResetCoverPreview();
            ClearCoverTransition();
            base.OnNavigatedFrom(args);
        }

        internal MusicCoverTransition? PrepareReturnCover()
        {
            var source = PrepareReturnSource();
            if (source.Opacity <= 0) return null;
            return MusicCoverTransition.Prepare(source);
        }

        private void NavigationCoverImage_Ready(object sender, RoutedEventArgs args) => TryStartCoverAnimation();
        private void NavigationCoverImage_SizeChanged(object sender, SizeChangedEventArgs args) => TryStartCoverAnimation();

        private void TryStartCoverAnimation()
        {
            if (!_pageActive || _coverTransition is null || _coverTransitionStarted || !_navigationPreviewReady
                || NavigationCoverImage.ActualWidth <= 0 || NavigationCoverImage.ActualHeight <= 0) return;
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
            _coverTransitionCompleted = true;
            _coverNavigationSettled?.TrySetResult();
            StopCoverTransitionTimeout();
            _destinationCoverReady = HasCurrentDestinationCover();
            if (_destinationCoverReady) ClearCoverTransition();
        }

        private void TrackCoverImage_ImageOpened(object sender, RoutedEventArgs args)
        {
            _destinationCoverReady = HasCurrentDestinationCover();
            if (!_destinationCoverReady) return;
            if (_coverTransition is null)
            {
                TrackCoverImage.Opacity = 1;
                TrackCoverSkeleton.Visibility = Visibility.Collapsed;
            }
            if (_coverTransitionCompleted) ClearCoverTransition();
        }

        private void CoverTransition_Timeout(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => ClearCoverTransition();

        private void ClearCoverTransition()
        {
            _coverNavigationSettled?.TrySetResult();
            _coverNavigationSettled = null;
            _coverPreviewCancellation?.Cancel();
            _coverPreviewCancellation?.Dispose();
            _coverPreviewCancellation = null;
            StopCoverTransitionTimeout();
            if (_coverTransition is not null)
            {
                _coverTransition.Animation.Completed -= CoverTransition_Completed;
                _coverTransition.Dispose();
                _coverTransition = null;
            }
            TrackCoverImage.Opacity = HasCurrentDestinationCover() ? 1 : 0;
            TrackCoverSkeleton.Visibility = TrackCoverImage.Opacity > 0 ? Visibility.Collapsed : Visibility.Visible;
            NavigationCoverImage.Opacity = 0;
            NavigationCoverImage.Source = null;
            NavigationCoverImage.Visibility = Visibility.Collapsed;
            _navigationPreviewReady = false;
            _coverTransitionStarted = _coverTransitionCompleted = _destinationCoverReady = false;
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

        private async void MusicPlaylistsFlyout_Opened(object sender, object e)
        {
            try
            {
                var musicId = MusicPublicId;
                await ViewModel.LoadMusicPlaylistsAsync();
                if (!IsMusicDetailsActive || MusicPublicId != musicId) return;

                while (MusicPlaylistsMenuFlyout.Items.Count > 1)
                    MusicPlaylistsMenuFlyout.Items.RemoveAt(1);

                if (ViewModel.MusicPlaylists.Count > 0)
                    MusicPlaylistsMenuFlyout.Items.Add(new MenuFlyoutSeparator());

                foreach (var playlist in ViewModel.MusicPlaylists)
                    MusicPlaylistsMenuFlyout.Items.Add(CreateMusicPlaylistMenuItem(playlist));
            }
            catch (Exception exception)
            {
                AppLog.Error("Music playlist flyout could not be opened.", exception);
            }
        }

        private async void DetailsTab_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
        {
            if (!_pageActive || ViewModel.CurrentMusicPublicId != MusicPublicId) return;
            try
            {
                if (sender.SelectedItem == AlbumDetailsTab && !ViewModel.IsAlbumDetailsSelected)
                {
                    CancelCommentNavigation();
                    CommentNavigationNotice.IsOpen = false;
                    await ViewModel.SelectAlbumDetailsAsync();
                }
                else if (sender.SelectedItem == ContributorDetailsTab && !ViewModel.IsContributorDetailsSelected)
                {
                    CancelCommentNavigation();
                    CommentNavigationNotice.IsOpen = false;
                    await ViewModel.SelectContributorDetailsAsync();
                }
                else if (sender.SelectedItem == CommentsDetailsTab && !ViewModel.IsCommentsDetailsSelected)
                {
                    CancelCommentNavigation();
                    CommentNavigationNotice.IsOpen = false;
                    await ViewModel.SelectCommentsDetailsAsync();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { AppLog.Error("Music details tab could not be loaded.", error); }
        }

        private void ContributorProfile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: Guid id } button)
                OpenTrackContributor(id, button.CommandParameter as PersonPicture ??
                    (button.Content as StackPanel)?.Children.OfType<PersonPicture>().FirstOrDefault());
        }

        private bool OpenTrackContributor(Guid id, PersonPicture? portrait = null)
        {
            if (!IsMusicDetailsActive || id == Guid.Empty || !ViewModel.Contributors.Any(person => person.PersonPublicId == id))
                return false;
            ViewModel.NavigationService.OpenPersonProfile(id, portrait);
            return true;
        }

        private void MusicDetailsMusicCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: MusicDetailsMusicItemViewModel music })
                return;

            ViewModel.NavigationService.InternalNavigate(typeof(MusicsPage), new()
            {
                [PageConstants.MUSIC_ID] = music.PublicId
            });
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

            float intensity = rms * 1f;
            intensity = Math.Clamp(intensity, 0f, 1f); // بین 0 و 1

            float scale = 1.0f + intensity * 0.10f;

            if (_musicSpringVector3NaturalMotionAnimation == null)
            {
                _musicSpringVector3NaturalMotionAnimation = _compositor.CreateSpringVector3Animation();
                _musicSpringVector3NaturalMotionAnimation.Target = "Scale";
                _musicSpringVector3NaturalMotionAnimation.DampingRatio = 0.01f;
                _musicSpringVector3NaturalMotionAnimation.Period = TimeSpan.FromMilliseconds(5);
            }

            _musicSpringVector3NaturalMotionAnimation.FinalValue = new Vector3(scale);
            _musicVisual.StartAnimation("Scale", _musicSpringVector3NaturalMotionAnimation);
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
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
            Localization.PropertyChanged -= TrackDetailsLanguageChanged;
            Localization.PropertyChanged += TrackDetailsLanguageChanged;
            ObserveSelectedAudioOutput();
            CoverArtwork.SizeChanged += CoverArtwork_SizeChanged;
            InitializeCoverVisual();
            DispatcherQueue.TryEnqueue(async () =>
            {
                if (!_pageActive) return;
                TryStartCoverAnimation();
                if (_pendingCommentPublicId != Guid.Empty) await OpenCommentAsync(_pendingCommentPublicId);
            });

        }

        private void MusicPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (IsLoaded || !_pageActive) return;
            _pageActive = false;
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
            _waveformAnimations.AnimationsEnabledChanged -= WaveformMotionChanged;
            ViewModel.SetWaveformProgressMotion(false);
            ViewModel.ClearWaveformHover();
            ClearWaveformCommentEmphasis();
            ClearCoverTransition();
            CoverArtwork.SizeChanged -= CoverArtwork_SizeChanged;
            _storyViewer?.Close();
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
            if (e.PropertyName == nameof(ViewModel.DiscussionSort))
                SyncDiscussionSort();
            else if (e.PropertyName == nameof(ViewModel.ServerWaveformIntensity))
                CreateOrUpdateSpringAnimation(ViewModel.ServerWaveformIntensity);
            else if (e.PropertyName is nameof(ViewModel.Title) or nameof(ViewModel.PersianTitle))
                RefreshTrackTitle();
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
            if (_isCoverPreviewOpen)
            {
                e.Handled = SetCoverPreview(false, restoreFocus: true);
                return;
            }
            if (ViewModel.IsCommentsDetailsSelected && ViewModel.DiscussionHasSelection)
            {
                e.Handled = true;
                ShowAllMusicComments_Click(this, e);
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
            if (!IsInsideWaveform(position))
            {
                ViewModel.ClearWaveformHover();
                return;
            }

            ViewModel.UpdateWaveformHover(position.X, position.Y >= WaveformSeekRow.ActualHeight);
        }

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

        private void TopEqualizerGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(WaveformTimeline);
            if (!point.Properties.IsLeftButtonPressed) return;

            ViewModel.SeekWaveform(point.Position.X);
            e.Handled = true;
        }

        private async void BottomEqualizerGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(WaveformTimeline);
            if (!point.Properties.IsLeftButtonPressed)
                return;

            e.Handled = true;
            await ShowWaveformCommentAsync(point.Position.X);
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
            _coverShadow.Mask = CoverShadowMask.GetAlphaMask();
            _coverShadow.BlurRadius = 28;
            _coverShadow.Opacity = .4f;
            _coverShadow.Offset = new Vector3(0, 9, 0);
            _coverShadowVisual = _compositor.CreateSpriteVisual();
            _coverShadowVisual.Shadow = _coverShadow;
            _coverShadowVisual.IsHitTestVisible = false;
            ElementCompositionPreview.SetElementChildVisual(CoverShadowHost, _coverShadowVisual);

            UpdateCoverVisualBounds();
            _musicVisual.Scale = Vector3.One;
        }

        private void CoverArtwork_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCoverVisualBounds();

        private void UpdateCoverVisualBounds()
        {
            if (_musicVisual is null) return;
            var size = new Vector2((float)CoverArtwork.ActualWidth, (float)CoverArtwork.ActualHeight);
            _musicVisual.CenterPoint = new Vector3(size / 2, 0);
            if (_coverShadowVisual is { } visual) visual.Size = size;
        }

        private void ReleaseCoverShadow()
        {
            if (_coverShadowVisual is not { } visual || _coverShadow is not { } shadow) return;
            ElementCompositionPreview.SetElementChildVisual(CoverShadowHost, null);
            visual.Shadow = null;
            shadow.Mask = null;
            visual.Dispose();
            shadow.Dispose();
            _coverShadowVisual = null;
            _coverShadow = null;
        }

        private async void StoryCard_Click(object sender, RoutedEventArgs e)
        {
            if (!_pageActive || (sender as FrameworkElement)?.Tag is not StoryItemViewModel story ||
                App.MainMizonWindow is not MainWindow window)
                return;
            var stories = new List<StoryItemViewModel>(ViewModel.Stories);
            var index = stories.IndexOf(story);
            if (index < 0) return;
            _storyViewer?.Close();
            var preview = ((sender as Button)?.Content as FrameworkElement)?.FindName("StoryPreviewArtwork") as Image;
            var transition = MusicCoverTransition.Prepare(preview);
            var transitionHandedOff = false;
            var viewer = new UserControls.StoryViewer();
            _storyViewer = viewer;
            _storySource = sender as Button;
            viewer.CloseRequested += StoryViewer_CloseRequested;
            try
            {
                window.ShowWindowOverlay(viewer);
                transitionHandedOff = true;
                await viewer.OpenWithTransitionAsync(ViewModel, stories, index, transition, CancellationToken.None);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (ReferenceEquals(_storyViewer, viewer)) viewer.Close();
                AppLog.Error("Music story could not be opened.", error);
            }
            finally
            {
                if (!transitionHandedOff) transition?.Dispose();
            }
        }

        private void StoryViewer_CloseRequested(object? sender, EventArgs e)
        {
            if (sender is not UserControls.StoryViewer viewer) return;
            viewer.CloseRequested -= StoryViewer_CloseRequested;
            if (App.MainMizonWindow is MainWindow window) window.HideWindowOverlay(viewer);
            if (!ReferenceEquals(_storyViewer, viewer)) return;
            _storyViewer = null;
            if (_pageActive && _storySource is { IsLoaded: true }) _storySource.Focus(FocusState.Programmatic);
            _storySource = null;
        }

        private void StoryCard_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is UIElement element)
                element.Opacity = 1;
            
        }

        private void StoryCard_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is UIElement element)
                element.Opacity = 0.8;
        }

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyDetailLayout(e.NewSize.Width);
            CancelCoverPreviewForLayoutChange();
        }
    }
}
