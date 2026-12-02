using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoSceneStrip : UserControl
{
    private sealed record Cut(FeatureButton Button, Image Frame, TextBlock Timestamp, Border Line, Border Outline);

    private readonly Cut[] _cuts = new Cut[MusicVideoScenes.Count];
    private readonly UISettings _settings = new();
    private MusicVideoDemo? _clip;
    private double _position;
    private int _current = -1, _preview = -1;
    private ScalarTransition? _fade;
    private bool _loaded, _refreshQueued;

    internal event Action<int>? SceneRequested;
    internal event Action<ImageSource?, double>? PreviewChanged;

    internal ImageSource? GetFrame(int index) =>
        (uint)index < _cuts.Length ? _cuts[index].Frame.Source : null;

    public MusicVideoSceneStrip()
    {
        InitializeComponent();
        var template = (DataTemplate)Resources["SceneCut"];
        for (var index = 0; index < _cuts.Length; index++)
        {
            var button = (FeatureButton)template.LoadContent();
            var grid = (Grid)button.Content;
            _cuts[index] = new(button, (Image)grid.FindName("Frame"), (TextBlock)grid.FindName("Timestamp"),
                (Border)grid.FindName("ActiveLine"), (Border)grid.FindName("PreviewOutline"));
            button.Tag = index;
            button.PointerEntered += Cut_Entered;
            button.PointerExited += Cut_Exited;
            button.GotFocus += Cut_Focused;
            button.LostFocus += Cut_Exited;
            button.Click += Cut_Clicked;
            Grid.SetColumn(button, index);
            Cuts.ColumnDefinitions.Add(new ColumnDefinition());
            Cuts.Children.Add(button);
        }
    }

    internal void SetClip(MusicVideoDemo clip)
    {
        if (_clip?.Id == clip.Id) return;
        ClearPreview();
        _clip = clip;
        _position = 0;
        _current = -1;
        if (_loaded) LoadFrames();
    }

    private void LoadFrames()
    {
        if (_clip is not { } clip) return;
        for (var index = 0; index < _cuts.Length; index++)
        {
            var cut = _cuts[index];
            var start = MusicVideoScenes.StartSeconds(clip.Seconds, index);
            var end = index + 1 < _cuts.Length ? MusicVideoScenes.StartSeconds(clip.Seconds, index + 1) : clip.Seconds;
            Cuts.ColumnDefinitions[index].Width = new GridLength(end - start, GridUnitType.Star);
            // The same small decoded bitmap supplies both the filmstrip and the stage's transient preview.
            cut.Frame.Source = new BitmapImage(MusicVideoScenes.FrameUri(clip, index));
            cut.Timestamp.Text = TimeSpan.FromSeconds(start).ToString(@"m\:ss", CultureInfo.InvariantCulture);
            AutomationProperties.SetAutomationId(cut.Button, $"music.home.music-videos.{clip.Id}.scene.{index}");
        }
        var ticks = new GeometryGroup();
        for (var halfSecond = 0; halfSecond <= clip.Seconds * 2; halfSecond++)
        {
            ticks.Children.Add(new LineGeometry
            {
                StartPoint = new(halfSecond, halfSecond % 2 == 0 ? 0 : 3),
                EndPoint = new(halfSecond, 6)
            });
        }
        Ruler.Data = ticks;
        UpdateLabels();
        _current = -1;
        SetPosition(_position);
    }

    internal void SetPosition(double seconds)
    {
        if (_clip is not { } clip || !double.IsFinite(seconds)) return;
        _position = Math.Clamp(seconds, 0, clip.Seconds);
        if (!_loaded) return;
        MoveHead();
        var index = MusicVideoScenes.SceneAt(clip.Seconds, _position);
        if (_current == index) return;
        _current = index;
        UpdateCurrentCut();
    }

    private void MoveHead()
    {
        if (_clip is not { } clip) return;
        var x = Math.Clamp(Strip.ActualWidth * _position / clip.Seconds - Head.Width / 2, 0, Math.Max(0, Strip.ActualWidth - Head.Width));
        Head.Translation = new Vector3((float)x, 0, 0);
    }

    private void UpdateCurrentCut()
    {
        var currentLabel = LocalizationService.Current.GetString("MusicHome/MusicVideosCurrentScene");
        for (var index = 0; index < _cuts.Length; index++)
        {
            var current = index == _current;
            _cuts[index].Line.Visibility = current ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(_cuts[index].Button, current ? currentLabel : string.Empty);
        }
    }

    private void UpdateLabels()
    {
        var localization = LocalizationService.Current;
        FontFamily = localization.TextFontFamily;
        FlowDirection = localization.FlowDirection;
        StripTitle.Text = localization.GetString("MusicHome/MusicVideosSceneTitle");
        foreach (var cut in _cuts)
        {
            var time = cut.Timestamp.Text;
            AutomationProperties.SetName(cut.Button, localization.Format("MusicHome/MusicVideosPlayScene", time));
            AutomationProperties.SetHelpText(cut.Button, localization.Format("MusicHome/MusicVideosSceneAt", time));
        }
        UpdateCurrentCut();
    }

    private void Cut_Entered(object sender, PointerRoutedEventArgs args)
    {
        if (sender is FeatureButton { Tag: int index }) ShowPreview(index);
    }

    private void Cut_Focused(object sender, RoutedEventArgs args)
    {
        if (sender is FeatureButton { FocusState: FocusState.Keyboard, Tag: int index }) ShowPreview(index);
    }

    private void Cut_Exited(object sender, RoutedEventArgs args)
    {
        if (_refreshQueued || sender is not FeatureButton { Tag: int index } || index != _preview) return;
        // Focus/pointer transfers arrive as exit + enter. Let the destination claim the preview first.
        _refreshQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _refreshQueued = false;
            if (_preview < 0) return;
            var active = _cuts[_preview].Button;
            if (!active.IsPointerOver && active.FocusState != FocusState.Keyboard) ClearPreview();
        });
    }

    private void ShowPreview(int index)
    {
        if (!_loaded || _clip is not { } clip || _preview == index || _cuts[index].Frame.Source is not { } image) return;
        if (_preview >= 0) Emphasize(_cuts[_preview], false);
        _preview = index;
        Emphasize(_cuts[index], true);
        PreviewChanged?.Invoke(image, MusicVideoScenes.StartSeconds(clip.Seconds, index));
    }

    internal void ClearPreview()
    {
        if (_preview < 0) return;
        Emphasize(_cuts[_preview], false);
        _preview = -1;
        PreviewChanged?.Invoke(null, 0);
    }

    private void Emphasize(Cut cut, bool active)
    {
        cut.Outline.OpacityTransition = _loaded && _settings.AnimationsEnabled
            ? _fade ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) }
            : null;
        cut.Outline.Opacity = active ? 1 : 0;
    }

    private void Cut_Clicked(object sender, RoutedEventArgs args)
    {
        if (!_loaded || _clip is null || sender is not FeatureButton { Tag: int index }) return;
        ClearPreview();
        SceneRequested?.Invoke(index);
    }

    private void Strip_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width == args.PreviousSize.Width) return;
        Cuts.Height = Math.Clamp(args.NewSize.Width * .105, 52, 90);
        MoveHead();
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) UpdateLabels();
    }

    private void Strip_Loaded(object sender, RoutedEventArgs args)
    {
        if (_loaded || !IsLoaded) return;
        _loaded = true;
        LocalizationService.Current.PropertyChanged += LanguageChanged;
        LoadFrames();
    }

    private void Strip_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!_loaded || IsLoaded) return;
        _loaded = false;
        LocalizationService.Current.PropertyChanged -= LanguageChanged;
        ClearPreview();
        foreach (var cut in _cuts)
        {
            cut.Frame.Source = null;
            cut.Outline.OpacityTransition = null;
        }
        _fade = null;
    }
}
