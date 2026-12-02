using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Common;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using System;
using System.ComponentModel;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoShowcase : UserControl
{
    private readonly UISettings _motion = new();
    private readonly BitmapImage?[] _posters = new BitmapImage?[MusicVideoDemoCatalog.Items.Length];
    private readonly Image[] _thumbnails = new Image[MusicVideoDemoCatalog.Items.Length];
    private readonly FeatureButton[] _buttons = new FeatureButton[MusicVideoDemoCatalog.Items.Length];
    private readonly Border[] _marks = new Border[MusicVideoDemoCatalog.Items.Length];
    private readonly TextBlock[] _tileTitles = new TextBlock[MusicVideoDemoCatalog.Items.Length];
    private Storyboard? _transition;
    private Window? _window;
    private bool _windowActive, _viewportVisible, _viewportQueued, _loaded;
    private bool? _wide;
    private Color _accent;

    public MusicVideoShowcase()
    {
        InitializeComponent();
        for (var index = 0; index < _buttons.Length; index++)
        {
            var preview = _thumbnails[index] = new() { Stretch = Stretch.UniformToFill };
            AutomationProperties.SetAccessibilityView(preview, AccessibilityView.Raw);
            var title = _tileTitles[index] = new()
            {
                FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new(8, 0, 8, 8), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1
            };
            AutomationProperties.SetAccessibilityView(title, AccessibilityView.Raw);
            var mask = new Border { Background = MakeTileGradient(), IsHitTestVisible = false };
            var mark = _marks[index] = new()
            {
                Height = 2, CornerRadius = new(1), VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(8, 0, 8, 3), IsHitTestVisible = false
            };
            var tile = new Grid { CornerRadius = new(11), Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
            tile.Children.Add(preview);
            tile.Children.Add(mask);
            tile.Children.Add(title);
            tile.Children.Add(mark);
            var button = _buttons[index] = new()
            {
                Content = tile, Padding = new(2), CornerRadius = new(13), Tag = index,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Height = 82
            };
            AutomationProperties.SetAutomationId(button, $"music.home.music-videos.{MusicVideoDemoCatalog.Items[index].Id}");
            button.Click += Choice_Click;
            Grid.SetColumn(button, index);
            Choices.Children.Add(button);
        }
    }

    private static LinearGradientBrush MakeTileGradient() => new()
    {
        StartPoint = new(0, 0), EndPoint = new(0, 1),
        GradientStops =
        {
            new GradientStop { Color = Color.FromArgb(0, 8, 10, 17), Offset = .3 },
            new GradientStop { Color = Color.FromArgb(220, 8, 10, 17), Offset = 1 }
        }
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
        _windowActive = Mizon.Windows.Common.AuthGamepadNavigation.IsForeground(_window);
        if (_window is not null) _window.Activated += Window_Activated;
        Localization.PropertyChanged += LanguageChanged;
        for (var index = 0; index < _buttons.Length; index++)
        {
            _thumbnails[index].Source = _posters[index] ??= new BitmapImage
            {
                DecodePixelWidth = 1280, UriSource = MusicVideoDemoCatalog.Items[index].PosterUri
            };
        }
        RenderSelection(animate: false);
        ApplyLayout(StageLayout.ActualWidth);
        QueueViewportRefresh();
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
        BackArt.Source = HeroArt.Source = null;
        foreach (var thumbnail in _thumbnails) thumbnail.Source = null;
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
        var previousArt = HeroArt.Source;
        StopTransition();
        HeroArt.Source = _posters[SelectedIndex];
        _accent = SelectedIndex switch
        {
            0 => Color.FromArgb(255, 91, 222, 236),
            1 => Color.FromArgb(255, 255, 170, 140),
            _ => Color.FromArgb(255, 151, 185, 255)
        };
        GenreDot.Fill = new SolidColorBrush(_accent);
        StageOutline.BorderBrush = new SolidColorBrush(Color.FromArgb(125, _accent.R, _accent.G, _accent.B));
        UpdateLabels();
        UpdateTransport();
        for (var index = 0; index < _buttons.Length; index++)
        {
            var selected = index == SelectedIndex;
            _marks[index].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            _marks[index].Background = new SolidColorBrush(_accent);
            _thumbnails[index].Opacity = selected ? 1 : .72;
        }

        if (!animate || !_motion.AnimationsEnabled || previousArt is null || HeroArt.Source is null) return;
        BackArt.Source = previousArt;
        var fade = new DoubleAnimation
        {
            From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(280),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(fade, HeroArt);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var transition = _transition = new();
        transition.Children.Add(fade);
        transition.Completed += Transition_Completed;
        transition.Begin();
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
        BackArt.Source = null;
    }

    private void UpdateLabels()
    {
        ClipTitle.Text = GetTitle(Selected);
        ClipGenre.Text = GetGenre(Selected);
        for (var index = 0; index < _buttons.Length; index++)
        {
            var title = GetTitle(MusicVideoDemoCatalog.Items[index]);
            _tileTitles[index].Text = title;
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
            }
        }
        foreach (var button in _buttons) button.Height = layout.TileHeight;
        QueueViewportRefresh();
    }

    private void Showcase_ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        var view = args.EffectiveViewport;
        if (_loaded) SetViewportVisible(view.Width > 0 && view.Height > 0 &&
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

    private void OpenPlayer_Click(object sender, RoutedEventArgs args)
    {
        _playback?.Pause();
        OpenPlayerRequested?.Invoke(this, Selected);
    }
}
