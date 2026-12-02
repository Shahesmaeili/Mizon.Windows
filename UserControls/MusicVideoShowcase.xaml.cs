using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using System;
using System.ComponentModel;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoShowcase : UserControl
{
    private readonly UISettings _motion = new();
    private readonly BitmapImage?[] _posters = new BitmapImage?[MusicVideoDemoCatalog.Items.Length];
    private readonly Image[] _thumbnails = new Image[MusicVideoDemoCatalog.Items.Length];
    private readonly FeatureButton[] _buttons = new FeatureButton[MusicVideoDemoCatalog.Items.Length];
    private readonly Border[] _selectionMarks = new Border[MusicVideoDemoCatalog.Items.Length];
    private Storyboard? _transition;

    public MusicVideoShowcase()
    {
        InitializeComponent();
        for (var index = 0; index < _buttons.Length; index++)
        {
            var preview = _thumbnails[index] = new() { Stretch = Stretch.UniformToFill, Opacity = 0.8 };
            AutomationProperties.SetAccessibilityView(preview, AccessibilityView.Raw);
            var mark = _selectionMarks[index] = new()
            {
                Height = 2, CornerRadius = new(1), VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(8, 0, 8, 5),
                Background = new SolidColorBrush(Microsoft.UI.Colors.White), IsHitTestVisible = false
            };
            var tile = new Grid { Height = 52, CornerRadius = new(8), Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
            tile.Children.Add(preview);
            tile.Children.Add(mark);
            var button = _buttons[index] = new()
            {
                Content = tile, Padding = new(2), CornerRadius = new(10), Tag = index,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(button, $"music.home.music-videos.{MusicVideoDemoCatalog.Items[index].Id}");
            button.Click += Choice_Click;
            Grid.SetColumn(button, index);
            Choices.Children.Add(button);
        }
    }

    public LocalizationService Localization => LocalizationService.Current;
    internal int SelectedIndex { get; private set; }
    internal event EventHandler<MusicVideoDemo>? PlayRequested;

    internal bool Select(int index, bool animate = true)
    {
        if ((uint)index >= (uint)_buttons.Length) return false;
        if (SelectedIndex == index) return true;
        SelectedIndex = index;
        RenderSelection(animate);
        return true;
    }

    internal string GetTitle(MusicVideoDemo clip) => Localization.GetString("MusicHome/" + clip.TitleKey);
    internal string GetGenre(MusicVideoDemo clip) => Localization.GetString("MusicHome/" + clip.GenreKey);

    private void Showcase_Loaded(object sender, RoutedEventArgs args)
    {
        if (!IsLoaded) return;
        Localization.PropertyChanged -= LanguageChanged;
        Localization.PropertyChanged += LanguageChanged;
        for (var index = 0; index < _buttons.Length; index++)
        {
            var clip = MusicVideoDemoCatalog.Items[index];
            _thumbnails[index].Source = _posters[index] ??= new BitmapImage
            {
                DecodePixelWidth = 960, UriSource = clip.PosterUri
            };
        }
        RenderSelection(animate: false);
    }

    private void Showcase_Unloaded(object sender, RoutedEventArgs args)
    {
        if (IsLoaded) return;
        Localization.PropertyChanged -= LanguageChanged;
        StopTransition();
        HeroArt.Source = null;
        foreach (var thumbnail in _thumbnails) thumbnail.Source = null;
        Array.Clear(_posters);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) UpdateLabels();
    }

    private void RenderSelection(bool animate)
    {
        StopTransition();
        HeroArt.Source = _posters[SelectedIndex];
        UpdateLabels();
        for (var index = 0; index < _buttons.Length; index++)
        {
            _selectionMarks[index].Visibility = index == SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
            _thumbnails[index].Opacity = index == SelectedIndex ? 1 : 0.75;
        }

        if (!animate || !_motion.AnimationsEnabled) return;
        var fade = new DoubleAnimation
        {
            From = 0.45, To = 1, Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(fade, HeroArt);
        Storyboard.SetTargetProperty(fade, "Opacity");
        _transition = new();
        _transition.Children.Add(fade);
        _transition.Begin();
    }

    private void StopTransition()
    {
        _transition?.Stop();
        _transition = null;
    }

    private void UpdateLabels()
    {
        var selected = MusicVideoDemoCatalog.Items[SelectedIndex];
        ClipTitle.Text = GetTitle(selected);
        ClipMeta.Text = $"{GetGenre(selected)}  ·  0:{selected.Seconds:D2}";
        AutomationProperties.SetName(PreviewPlayButton, Localization.GetString("MusicHome/MusicVideosWatch") + " " + ClipTitle.Text);
        for (var index = 0; index < _buttons.Length; index++)
        {
            AutomationProperties.SetName(_buttons[index], GetTitle(MusicVideoDemoCatalog.Items[index]));
            AutomationProperties.SetItemStatus(_buttons[index], index == SelectedIndex
                ? Localization.GetString("MusicHome/MusicVideosSelected") : string.Empty);
        }
    }

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width <= 0 || args.NewSize.Width == args.PreviousSize.Width) return;
        Stage.Height = Math.Clamp(args.NewSize.Width * 0.5, 185, 320);
        ClipTitle.FontSize = Math.Clamp(args.NewSize.Width / 15, 23, 38);
    }

    private void Choice_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FeatureButton { Tag: int index }) Select(index);
    }

    private void Play_Click(object sender, RoutedEventArgs args) =>
        PlayRequested?.Invoke(this, MusicVideoDemoCatalog.Items[SelectedIndex]);
}
