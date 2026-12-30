using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Controls;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System.ComponentModel;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Video;

public sealed partial class MusicVideoShowcase : UserControl
{
    private readonly UISettings _motion = new();
    private readonly BitmapImage?[] _posters = new BitmapImage?[MusicVideoDemoCatalog.Items.Length];
    private readonly MusicVideoSleeve[] _sleeves = new MusicVideoSleeve[MusicVideoDemoCatalog.Items.Length];
    private readonly FeatureButton[] _buttons = new FeatureButton[MusicVideoDemoCatalog.Items.Length];
    private readonly FontFamily _display = new("Segoe UI Variable Display");
    private readonly FontFamily _serif = new("ms-appx:///Assets/Fonts/BodoniModa.ttf#Bodoni Moda");
    private Storyboard? _transition;
    private Window? _window;
    private bool _windowActive, _viewportVisible, _viewportQueued, _loaded;
    private bool? _wide;

    public MusicVideoShowcase()
    {
        InitializeComponent();
        for (var index = 0; index < _buttons.Length; index++)
        {
            var tile = _sleeves[index] = new();
            var button = _buttons[index] = new()
            {
                Content = tile, Padding = new(1), CornerRadius = new(12), Tag = index,
                MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Height = 82
            };
            AutomationProperties.SetAutomationId(button, $"music.home.music-videos.{MusicVideoDemoCatalog.Items[index].Id}");
            button.Click += Choice_Click;
            button.PointerEntered += SleeveInteractionChanged;
            button.PointerExited += SleeveInteractionChanged;
            button.GotFocus += SleeveInteractionChanged;
            button.LostFocus += SleeveInteractionChanged;
            Grid.SetColumn(button, index);
            Choices.Children.Add(button);
        }
    }

    private static Color InkFor(string id) => id switch
    {
        "neon-run" => Color.FromArgb(255, 139, 243, 233),
        "afterglow" => Color.FromArgb(255, 255, 179, 125),
        _ => Color.FromArgb(255, 182, 209, 250)
    };

    public LocalizationService Localization => LocalizationService.Current;
    internal ScrollViewer? PresentationViewport { get; set; }
    internal int SelectedIndex { get; private set; }
    internal event EventHandler<MusicVideoDemo>? OpenPlayerRequested;

    private MusicVideoDemo Selected => MusicVideoDemoCatalog.Items[SelectedIndex];

    internal bool Select(int index, bool animate = true)
    {
        if ((uint)index >= (uint)_buttons.Length) return false;
        if (SelectedIndex == index) return true;
        SelectedIndex = index;
        _playback?.Stop();
        RenderSelection(animate);
        return true;
    }

    internal string GetTitle(MusicVideoDemo clip) => Localization.GetString("MusicHome/" + clip.TitleKey);
    internal string GetGenre(MusicVideoDemo clip) => Localization.GetString("MusicHome/" + clip.GenreKey);

    private string Text(string key) => Localization.GetString("MusicHome/MusicVideos" + key);

    private void Showcase_Loaded(object sender, RoutedEventArgs args)
    {
        if (_loaded || !IsLoaded) return;
        _loaded = true;
        _window = App.MainMizonWindow;
        _windowActive = Mizon.Windows.Features.Authentication.AuthGamepadNavigation.IsForeground(_window);
        if (_window is not null) _window.Activated += Window_Activated;
        Localization.PropertyChanged += LanguageChanged;
        for (var index = 0; index < _buttons.Length; index++)
        {
            var clip = MusicVideoDemoCatalog.Items[index];
            _sleeves[index].Configure(null, InkFor(clip.Id), clip.Seconds);
        }
        RenderSelection(animate: false);
        ApplyLayout(StageLayout.ActualWidth);
        QueueViewportRefresh();
    }

    // Keep the stage, focus targets and labels in layout. Only the image payload
    // waits for proximity, independently of the stricter playback visibility gate.
    private void EnsurePosters()
    {
        if (!_loaded || _posters[0] is not null) return;
        for (var index = 0; index < _posters.Length; index++)
        {
            var poster = _posters[index] = new BitmapImage
            {
                DecodePixelWidth = 1280, UriSource = MusicVideoDemoCatalog.Items[index].PosterUri
            };
            _sleeves[index].SetPoster(poster);
        }
        HeroArt.ImageSource = _posters[SelectedIndex];
        if (PosterPrint is null) FindName(nameof(PosterPrint));
        PosterPrint.SetClip(Selected.Id);
    }

    private void Showcase_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!_loaded || IsLoaded) return;
        _loaded = _viewportVisible = false;
        if (_window is not null) _window.Activated -= Window_Activated;
        _window = null;
        Localization.PropertyChanged -= LanguageChanged;
        RetirePlayback();
        StopTransition();
        BackArt.ImageSource = HeroArt.ImageSource = null;
        foreach (var sleeve in _sleeves) sleeve.SetPoster(null);
        Array.Clear(_posters);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision))
        {
            UpdateLabels();
            UpdateTransport();
        }
    }

    private void RenderSelection(bool animate)
    {
        var previousArt = HeroArt.ImageSource;
        var poster = _posters[SelectedIndex];
        var crossFade = animate && CanPresent && _motion.AnimationsEnabled && previousArt is not null
            && poster is { PixelWidth: > 0, PixelHeight: > 0 };
        StopTransition();
        ImageReveal.SetIsEnabled(HeroPhoto, !crossFade);
        HeroArt.ImageSource = poster;
        var ink = InkFor(Selected.Id);
        var palette = (ResourceDictionary)Resources.ThemeDictionaries["Default"];
        ((SolidColorBrush)palette["SpotInk"]).Color = ink;
        PosterPrint?.SetClip(Selected.Id);
        UpdateLabels();
        UpdateTransport();
        for (var index = 0; index < _buttons.Length; index++)
        {
            _sleeves[index].SetSelected(index == SelectedIndex);
        }

        if (!crossFade) return;
        BackArt.ImageSource = previousArt;
        var transition = _transition = new();
        AddMotion(transition, FreshPrint, "Opacity", 0, 1, 330);
        AddMotion(transition, ArtScale, "ScaleX", 1.035, 1, 480);
        AddMotion(transition, ArtScale, "ScaleY", 1.035, 1, 480);
        AddMotion(transition, PosterCaption, "Opacity", 0, 1, 240);
        AddMotion(transition, CaptionOffset, "Y", 9, 0, 380);
        transition.Completed += Transition_Completed;
        transition.Begin();
    }

    private static void AddMotion(Storyboard board, DependencyObject target, string property, double from, double to, int milliseconds)
    {
        var motion = new DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(motion, target);
        Storyboard.SetTargetProperty(motion, property);
        board.Children.Add(motion);
    }

    private void Transition_Completed(object? sender, object args)
    {
        if (ReferenceEquals(sender, _transition)) StopTransition();
    }

    private void StopTransition()
    {
        if (_transition is { } transition)
        {
            _transition = null;
            transition.Completed -= Transition_Completed;
            transition.Stop();
        }
        BackArt.ImageSource = null;
    }

    private void UpdateLabels()
    {
        ScreenTitle.Text = ClipTitle.Text = GetTitle(Selected);
        var serif = Selected.Id == "afterglow";
        ClipTitle.FontFamily = Localization.IsPersian ? Localization.TextFontFamily : serif ? _serif : _display;
        ClipTitle.FontWeight = Selected.Id == "neon-run" ? Microsoft.UI.Text.FontWeights.Black : Microsoft.UI.Text.FontWeights.SemiBold;
        ClipTitle.FontStyle = serif && !Localization.IsPersian ? global::Windows.UI.Text.FontStyle.Italic : global::Windows.UI.Text.FontStyle.Normal;
        ClipGenre.Text = GetGenre(Selected);
        for (var index = 0; index < _buttons.Length; index++)
        {
            var title = GetTitle(MusicVideoDemoCatalog.Items[index]);
            _sleeves[index].SetTitle(title);
            AutomationProperties.SetName(_buttons[index], title);
            AutomationProperties.SetItemStatus(_buttons[index], index == SelectedIndex ? Text("Selected") : string.Empty);
        }
    }

    private void Layout_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (_loaded && args.NewSize.Width != args.PreviousSize.Width) ApplyLayout(args.NewSize.Width);
    }

    private void ApplyLayout(double width)
    {
        if (width <= 0) return;
        var layout = MusicVideoStageLayout.ForWidth(width, _buttons.Length);
        var wide = layout.HasSideRail;
        Stage.Height = layout.StageHeight;
        ClipTitle.FontSize = layout.TitleSize;
        var stageWidth = width - layout.RailWidth;
        var inset = Math.Clamp(stageWidth * .045, 13, 36);
        PosterCaption.Margin = new Thickness(inset, 0, 0, Math.Clamp(stageWidth * .12, 59, 96));
        PosterCaption.MaxWidth = Math.Max(0, stageWidth * .78 - inset);
        ShelfColumn.Width = new GridLength(layout.RailWidth);
        TimeLabel.Visibility = layout.ShowTime ? Visibility.Visible : Visibility.Collapsed;
        if (_wide != wide)
        {
            _wide = wide;
            Choices.Margin = wide ? new Thickness(MusicVideoStageLayout.RailGap, 0, 0, 0) : new Thickness(0, 10, 0, 0);
            Grid.SetRow(Choices, wide ? 0 : 1);
            Grid.SetColumn(Choices, wide ? 1 : 0);
            for (var index = 0; index < _buttons.Length; index++)
            {
                Choices.RowDefinitions[index].Height = index == 0 || wide ? new(1, GridUnitType.Star) : new(0);
                Choices.ColumnDefinitions[index].Width = index == 0 || !wide ? new(1, GridUnitType.Star) : new(0);
                Grid.SetRow(_buttons[index], wide ? index : 0);
                Grid.SetColumn(_buttons[index], wide ? 0 : index);
                _sleeves[index].SetWide(wide);
            }
        }
        foreach (var button in _buttons) button.Height = layout.TileHeight;
        QueueViewportRefresh();
    }

    private void Showcase_ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        var view = args.EffectiveViewport;
        if (!_loaded) return;
        if (view.Width > 0 && MusicVideoStageLayout.ShouldLoadPosters(-view.Top, ActualHeight, view.Height))
            EnsurePosters();
        SetViewportVisible(view.Width > 0 && view.Height > 0 &&
            view.Contains(new global::Windows.Foundation.Point(ActualWidth / 2, Math.Min(Stage.Height / 2 + 50, ActualHeight / 2))));
    }

    internal void QueueViewportRefresh()
    {
        if (!_loaded || _viewportQueued) return;
        _viewportQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _viewportQueued = false;
            if (!_loaded || PresentationViewport is not { IsLoaded: true, ViewportHeight: > 0, ViewportWidth: > 0 } viewport ||
                XamlRoot is not { } root || !ReferenceEquals(root, viewport.XamlRoot) || Stage.ActualWidth <= 0) return;
            var center = Stage.TransformToVisual(viewport).TransformPoint(new(Stage.ActualWidth / 2, Stage.ActualHeight / 2));
            if (MusicVideoStageLayout.ShouldLoadPosters(center.Y - Stage.ActualHeight / 2, Stage.ActualHeight, viewport.ViewportHeight))
                EnsurePosters();
            SetViewportVisible(center.X >= 0 && center.X <= viewport.ViewportWidth && center.Y >= 0 && center.Y <= viewport.ViewportHeight);
        });
    }

    private void SetViewportVisible(bool visible)
    {
        if (_viewportVisible == visible) return;
        _viewportVisible = visible;
        if (!visible) _playback?.Pause();
        UpdatePlaybackSurface();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_windowActive) _playback?.Pause();
        UpdatePlaybackSurface();
    }

    private void Choice_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FeatureButton { Tag: int index }) Select(index);
    }

    private void SleeveInteractionChanged(object sender, RoutedEventArgs args)
    {
        if (sender is FeatureButton button) UpdateSleeveEmphasis(button);
    }

    private void UpdateSleeveEmphasis(FeatureButton button)
    {
        var active = CanPresent;
        var emphasize = active && (button.IsPointerOver || button.FocusState == FocusState.Keyboard);
        ((MusicVideoSleeve)button.Content).SetEmphasized(emphasize, animate: active);
    }

    private void OpenPlayer_Click(object sender, RoutedEventArgs args)
    {
        _playback?.Pause();
        OpenPlayerRequested?.Invoke(this, Selected);
    }
}
