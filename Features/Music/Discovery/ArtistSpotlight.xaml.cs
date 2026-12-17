using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Music.Catalog;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Discovery;

public sealed partial class ArtistSpotlight : UserControl
{
    public LocalizationService Localization => LocalizationService.Current;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IReadOnlyList<ArtistSpotlightItemViewModel>), typeof(ArtistSpotlight),
        new PropertyMetadata(null, ItemsChanged));

    private readonly global::Windows.UI.ViewManagement.UISettings _settings = new();
    private readonly RectangleGeometry _clip = new();
    private SpriteVisual? _modelGlowVisual;
    private CompositionRadialGradientBrush? _modelGlowBrush;
    private readonly List<CompositionColorGradientStop> _modelGlowStops = [];
    private ArtistSpotlightItemViewModel? _current;
    private CancellationTokenSource? _selectionRequest;
    private int _index;
    private bool _loaded;
    private string? _layout;

    public ArtistSpotlight()
    {
        InitializeComponent();
        CardClip.Clip = _clip;
    }

    public IReadOnlyList<ArtistSpotlightItemViewModel>? ItemsSource
    {
        get => (IReadOnlyList<ArtistSpotlightItemViewModel>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public event EventHandler<TopArtistItemViewModel>? ProfileRequested;
    public event EventHandler<TopArtistItemViewModel>? FollowRequested;
    public event EventHandler<DiscoveryMusicItemViewModel>? MusicRequested;
    internal ScrollViewer NavigationScrollViewer => TracksScroll;

    private static void ItemsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (ArtistSpotlight)sender;
        if (control._loaded) control.ResetContentMotion();
        var previous = control._current?.Artist.PublicId;
        control._index = 0;
        if (previous is Guid id && control.ItemsSource is { } items)
            for (var index = 0; index < items.Count; index++)
                if (items[index].Artist.PublicId == id) { control._index = index; break; }
        control.RenderSelection();
    }

    private void Spotlight_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded || !IsLoaded) return;
        var previous = _current;
        _loaded = true;
        Bindings.Update();
        Localization.PropertyChanged -= SpotlightLocalizationChanged;
        Localization.PropertyChanged += SpotlightLocalizationChanged;
        UpdateLayout(ActualWidth, ActualHeight);
        if (previous is not null && ReferenceEquals(_current, previous))
        {
            previous.Artist.PropertyChanged -= ArtistChanged;
            previous.Artist.PropertyChanged += ArtistChanged;
            var request = _selectionRequest = new();
            _ = PresentSelectionAsync(previous, request);
            UpdateModelGlow();
        }
        else if (_current is null)
        {
            RenderSelection();
            AnimateEntrance(1);
        }
    }

    private void Spotlight_Unloaded(object sender, RoutedEventArgs e)
    {
        if (IsLoaded || !_loaded) return;
        _loaded = false;
        Localization.PropertyChanged -= SpotlightLocalizationChanged;
        Bindings.StopTracking();
        ResetContentMotion();
        if (_current is not null) _current.Artist.PropertyChanged -= ArtistChanged;
        CancelSelection();
        ReleaseModelGlow();
    }

    private void Spotlight_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateLayout(e.NewSize.Width, e.NewSize.Height);

    private void UpdateLayout(double width, double height)
    {
        _clip.Rect = new global::Windows.Foundation.Rect(0, 0, Math.Max(0, width), Math.Max(0, height));
        if (width <= 0) return;
        var state = width < MusicHomeGeometry.SpotlightWideWidth ? "Compact" : "Wide";
        if (_layout == state) return;
        _layout = state;
        ApplyResponsiveLayout(state == "Compact");
        TracksScroll.ChangeView(0, 0, null, true);
    }

    private void ApplyResponsiveLayout(bool compact)
    {
        Surface.Height = compact ? 244 : 220;
        BottomTracksRow.Height = compact ? new(76) : new(0);
        PortraitColumn.Width = compact ? new(0.65, GridUnitType.Star) : new(0.75, GridUnitType.Star);
        TracksColumn.Width = compact ? new(0) : new(1, GridUnitType.Star);
        InformationColumn.Width = compact ? new(1.35, GridUnitType.Star) : new(1.25, GridUnitType.Star);
        InformationColumnPanel.Margin = compact ? new(4, 8, 10, 8) : new(12, 14, 16, 14);
        InformationColumnPanel.RowSpacing = compact ? 8 : 10;
        ArtistName.FontSize = compact ? 19 : 24;
        ListeningInsight.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Information.RowSpacing = compact ? 3 : 4;
        InformationStatsRow.Height = compact ? new(49) : new(54);
        Stats.Height = compact ? 49 : 54;
        WeeklyPlaysText.FontSize = compact ? 16 : 18;
        FollowersText.FontSize = compact ? 16 : 18;
        SongsText.FontSize = compact ? 16 : 18;
        PortraitOrbit.Width = compact ? 118 : 174;
        PortraitOrbit.Height = compact ? 118 : 174;
        StageLabel.Margin = compact ? new(10, 10, 0, 0) : new(14, 14, 0, 0);
        StageCaption.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        RotationHint.Visibility = !compact && ResetModelButton.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        ProfileText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ProfileButton.Padding = compact ? new(4, 0, 4, 0) : new(6, 0, 6, 0);
        Grid.SetColumn(TrackArea, compact ? 0 : 1);
        Grid.SetColumnSpan(TrackArea, compact ? 3 : 1);
        Grid.SetRow(TrackArea, compact ? 1 : 0);
        TrackArea.Margin = compact ? new(12, 0, 12, 6) : new(10, 16, 10, 16);
        TrackArea.RowSpacing = compact ? 2 : 8;
        TracksScroll.HorizontalScrollMode = compact ? ScrollMode.Enabled : ScrollMode.Disabled;
        TracksScroll.VerticalScrollMode = compact ? ScrollMode.Disabled : ScrollMode.Enabled;
        TracksLayout.Orientation = compact ? Orientation.Horizontal : Orientation.Vertical;
    }

    private void RenderSelection()
    {
        CancelSelection();
        if (_current is not null) _current.Artist.PropertyChanged -= ArtistChanged;
        _current = null;
        if (ItemsSource is not { Count: > 0 } items)
        {
            Visibility = Visibility.Collapsed;
            Tracks.ItemsSource = null;
            PortraitFallback.ProfilePicture = null;
            ArtistAvatar.ProfilePicture = null;
            ArtistModel.ModelPath = string.Empty;
            UpdateListeningChart(null);
            return;
        }

        Visibility = Visibility.Visible;
        _index = (_index % items.Count + items.Count) % items.Count;
        _current = items[_index];
        var artist = _current.Artist;
        if (_loaded) artist.PropertyChanged += ArtistChanged;
        ArtistName.Text = artist.DisplayName;
        ArtistAvatar.DisplayName = artist.DisplayName;
        ArtistAvatar.ProfilePicture = artist.AvatarImage;
        GenreText.Text = artist.DisplayGenre;
        PortraitFallback.DisplayName = artist.DisplayName;
        PortraitFallback.ProfilePicture = artist.AvatarImage;
        PortraitFallback.Visibility = Visibility.Visible;
        ToolTipService.SetToolTip(ArtistModel, _current.ModelAttribution);
        ArtistModel.Visibility = Visibility.Collapsed;
        ArtistModel.ModelPath = string.Empty;
        ResetModelButton.Visibility = RotationHint.Visibility = Visibility.Collapsed;
        if (_loaded)
        {
            var request = _selectionRequest = new();
            _ = PresentSelectionAsync(_current, request);
        }
        Tracks.ItemsSource = _current.LatestMusics;
        EmptyTracks.Visibility = _current.LatestMusics.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TracksScroll.Visibility = _current.LatestMusics.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        TracksScroll.ChangeView(0, 0, null, true);
        SongsText.Text = _current.SongCountText;
        WeeklyPlaysText.Text = _current.WeeklyPlaysText;
        ListenerText.Text = artist.MonthlyListenersFullText;
        UpdateListeningChart(artist);
        PageNumber.Text = $"{_index + 1:00} / {items.Count:00}";
        ((SolidColorBrush)Resources["SpotlightAccent"]).Color = artist.AccentColor;
        UpdateSpotlightInk(artist.AccentColor);
        UpdateModelGlow();
        PreviousButton.IsEnabled = NextButton.IsEnabled = items.Count > 1;
        UpdateFollow();
        UpdateProfileAutomationName(artist.DisplayName);
    }

    private void SpotlightThemeChanged(FrameworkElement sender, object args)
    {
        if (_current is { } item) UpdateSpotlightInk(item.Artist.AccentColor);
    }

    private void UpdateSpotlightInk(global::Windows.UI.Color accent)
    {
        if (Resources.TryGetValue("SpotlightInk", out var resource) && resource is SolidColorBrush ink)
            ink.Color = DiscoveryAccentInk.ForTheme(accent, ActualTheme);
    }

    private void UpdateListeningChart(TopArtistItemViewModel? artist)
    {
        var geometry = artist?.CreateActivityPath();
        ListeningTrend.Data = geometry;
        ListeningChart.Visibility = geometry is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SpotlightLocalizationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_loaded || _current is not { } current || args.PropertyName != nameof(LocalizationService.Revision)) return;
        // Text-only refresh: keep model orientation, scroll and the current selection.
        GenreText.Text = current.Artist.DisplayGenre;
        ToolTipService.SetToolTip(ArtistModel, current.ModelAttribution);
        SongsText.Text = current.SongCountText;
        WeeklyPlaysText.Text = current.WeeklyPlaysText;
        ListenerText.Text = current.Artist.MonthlyListenersFullText;
        UpdateProfileAutomationName(current.Artist.DisplayName);
        UpdateFollow();
    }

    private void UpdateProfileAutomationName(string artistName)
    {
        var label = Localization.Format("MusicHome/ArtistProfileName", artistName);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ProfileButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ArtistAvatarButton, label);
    }

    private void ArtistChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _current?.Artist)) return;
        // IsFollowed also raises several derived-property notifications. Update
        // the persistent controls once instead of replacing their content repeatedly.
        if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(TopArtistItemViewModel.IsFollowBusy))
            UpdateFollow();
        if (args.PropertyName == nameof(TopArtistItemViewModel.AvatarImage))
            ArtistAvatar.ProfilePicture = PortraitFallback.ProfilePicture = _current!.Artist.AvatarImage;
    }

    private void CancelSelection()
    {
        var request = _selectionRequest;
        _selectionRequest = null;
        request?.Cancel();
    }

    private async Task PresentSelectionAsync(ArtistSpotlightItemViewModel item, CancellationTokenSource request)
    {
        using (request)
        {
            var token = request.Token;
            try
            {
                await Task.WhenAll(LoadModelAsync(item, token), item.Artist.LoadArtworkAsync(false, token),
                    LoadTrackCoversAsync(item, token));
            }
            finally
            {
                if (ReferenceEquals(_selectionRequest, request)) _selectionRequest = null;
            }
        }
    }

    private async Task LoadModelAsync(ArtistSpotlightItemViewModel item, CancellationToken token)
    {
        if (item.ModelMediaId is not Guid id || !string.IsNullOrEmpty(ArtistModel.ModelPath)) return;
        try
        {
            var path = await item.Artist.GetMediaPathAsync(id, 32 * 1024 * 1024, token);
            token.ThrowIfCancellationRequested();
            if (!_loaded || !ReferenceEquals(item, _current)) return;
            ArtistModel.InitialYawInDegrees = item.ModelYawInDegrees;
            ArtistModel.ViewScale = item.ModelViewScale;
            ArtistModel.VerticalFocus = item.ModelVerticalFocus;
            ArtistModel.Visibility = Visibility.Visible;
            ArtistModel.ModelPath = path;
            PortraitFallback.Visibility = Visibility.Collapsed;
            ResetModelButton.Visibility = Visibility.Visible;
            RotationHint.Visibility = _layout == "Compact" ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Featured artist model could not be loaded.", error); }
    }

    private static async Task LoadTrackCoversAsync(ArtistSpotlightItemViewModel item, CancellationToken token)
    {
        foreach (var track in item.LatestMusics)
        {
            if (token.IsCancellationRequested) return;
            if (track.CoverMediaPublicId is not Guid id || track.CoverImage is not null) continue;
            try
            {
                var path = await item.Artist.GetMediaPathAsync(id, 8 * 1024 * 1024, token);
                token.ThrowIfCancellationRequested();
                var image = await global::Mizon.Windows.Shared.Imaging.ImageSourceFactory.LoadFileAsync(path, track.CoverDecodeWidth, token);
                token.ThrowIfCancellationRequested();
                track.SetCoverImage(image);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) { AppLog.Error("Featured artist track artwork could not be loaded.", error); }
        }
    }

    private void UpdateModelGlow()
    {
        if (!_loaded || _current is null) return;
        if (_modelGlowVisual is null)
        {
            var compositor = ElementCompositionPreview.GetElementVisual(ModelGlow).Compositor;
            _modelGlowBrush = compositor.CreateRadialGradientBrush();
            _modelGlowBrush.EllipseCenter = new Vector2(.5f, .72f);
            _modelGlowBrush.EllipseRadius = new Vector2(.48f, .25f);
            // A soft floor light stays inside the portrait column, behind the model.
            foreach (var offset in new[] { 0f, .45f, .78f, 1f })
            {
                var stop = compositor.CreateColorGradientStop();
                stop.Offset = offset;
                _modelGlowStops.Add(stop);
                _modelGlowBrush.ColorStops.Add(stop);
            }
            _modelGlowVisual = compositor.CreateSpriteVisual();
            _modelGlowVisual.RelativeSizeAdjustment = Vector2.One;
            _modelGlowVisual.Brush = _modelGlowBrush;
            ElementCompositionPreview.SetElementChildVisual(ModelGlow, _modelGlowVisual);
        }

        var color = _current.Artist.AccentColor;
        ReadOnlySpan<byte> alpha = [86, 43, 12, 0];
        for (var index = 0; index < _modelGlowStops.Count; index++)
            _modelGlowStops[index].Color = global::Windows.UI.Color.FromArgb(alpha[index], color.R, color.G, color.B);
    }

    private void ReleaseModelGlow()
    {
        ElementCompositionPreview.SetElementChildVisual(ModelGlow, null);
        if (_modelGlowVisual is not null) _modelGlowVisual.Brush = null;
        _modelGlowVisual?.Dispose();
        _modelGlowVisual = null;
        _modelGlowBrush?.ColorStops.Clear();
        foreach (var stop in _modelGlowStops) stop.Dispose();
        _modelGlowStops.Clear();
        _modelGlowBrush?.Dispose();
        _modelGlowBrush = null;
    }

    private void UpdateFollow()
    {
        if (_current is null) return;
        var artist = _current.Artist;
        if (!Equals(FollowButton.Content, artist.FollowButtonText))
            FollowButton.Content = artist.FollowButtonText;
        FollowButton.IsEnabled = artist.CanFollow;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(FollowButton,
            artist.IsFollowBusy ? Localization.GetString("MusicHome/FeaturedFollowPending") : string.Empty);
        FollowersText.Text = artist.FollowersText;
        ToolTipService.SetToolTip(FollowersText, artist.FollowersFullText);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FollowButton,
            $"{artist.FollowButtonText} · {artist.DisplayName}");
    }

    private void Follow_Click(object sender, RoutedEventArgs e)
    {
        if (_current?.Artist is { CanToggleFollow: true } artist) FollowRequested?.Invoke(this, artist);
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not null) ProfileRequested?.Invoke(ArtistAvatar, _current.Artist);
    }

    private void Track_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DiscoveryMusicItemViewModel track }) MusicRequested?.Invoke(this, track);
    }

    private void TracksScroll_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        // Wide layouts keep the ScrollViewer's native vertical wheel handling.
        if (_layout != "Compact") return;
        if (TracksScroll.ScrollableWidth <= 0) return;
        var delta = e.GetCurrentPoint(TracksScroll).Properties.MouseWheelDelta;
        if (delta == 0) return;
        var offset = Math.Clamp(TracksScroll.HorizontalOffset - delta * .65, 0, TracksScroll.ScrollableWidth);
        if (Math.Abs(offset - TracksScroll.HorizontalOffset) < .5) return;
        TracksScroll.ChangeView(offset, null, null, false);
        e.Handled = true;
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => SelectRelative(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => SelectRelative(1);

    private void SelectRelative(int direction)
    {
        if (!_loaded || ItemsSource is not { Count: > 1 } items) return;
        _index = (_index + direction + items.Count) % items.Count;
        // Commit data and action targets together. The action bar is a persistent
        // sibling of Information and never participates in the content transition.
        RenderSelection();
        AnimateEntrance(direction);
    }

    private void ResetContentMotion()
    {
        ResetMotion(ArtistModel);
        ResetMotion(Information);
        ResetMotion(TrackArea);
        ResetMotion(PortraitOrbit);
    }

    private void AnimateEntrance(int direction)
    {
        ResetMotion(ArtistModel);
        ResetMotion(Information);
        ResetMotion(TrackArea);
        if (!_loaded || !_settings.AnimationsEnabled) return;
        Reveal(ArtistModel, new Vector3(direction * 24, 0, 0), 420);
        Reveal(Information, new Vector3(direction * 10, 8, 0), 330);
        Reveal(TrackArea, new Vector3(direction * 12, 4, 0), 360);
    }

    private static Visual TranslationVisual(FrameworkElement element)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (visual.Properties.TryGetVector3("Translation", out _) != CompositionGetValueStatus.Succeeded)
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        return visual;
    }

    private static void Reveal(FrameworkElement element, Vector3 from, int milliseconds)
    {
        var visual = TranslationVisual(element);
        using var easing = visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.85f), Vector2.One);
        using var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, from);
        slide.InsertKeyFrame(1, Vector3.Zero, easing);
        slide.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.Properties.StartAnimation("Translation", slide);
        visual.Opacity = 0;
        Fade(element, 1, milliseconds);
    }

    private static void Fade(FrameworkElement element, float opacity, int milliseconds)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity);
        fade.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Opacity", fade);
    }

    private void ResetModel_Click(object sender, RoutedEventArgs e) => ArtistModel.ResetView();

    private static void ResetMotion(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = 1;
        if (visual.Properties.TryGetVector3("Translation", out _) != CompositionGetValueStatus.Succeeded) return;
        visual.Properties.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }
}
