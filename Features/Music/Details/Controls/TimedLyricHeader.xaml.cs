using System.Linq;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Mizon.Windows.Shared.Controls;
using Windows.Foundation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class TimedLyricHeader : UserControl
{
    private static readonly FontFamily PersianFont = new("ms-appx:///Assets/Fonts/IRANSANS.TTF#IRANSans");
    private static readonly FontFamily DefaultFont = new("Segoe UI");
    internal static FontFamily ResolveLyricFont(string text) =>
        text.Any(static c => c is >= '\u0600' and <= '\u08ff' or >= '\ufb50' and <= '\ufeff')
            ? PersianFont : DefaultFont;

    private const double LineSlideOffset = 20;
    private static readonly TimeSpan LineSlideDuration = TimeSpan.FromMilliseconds(250);
    private readonly UISettings _motionSettings = new();
    private Storyboard? _lineSlide;
    private EventHandler<object>? _lineSlideCompleted;

    private LyricHeaderTimeline? _line;
    private Rect[] _letterBounds = [];
    private readonly Dictionary<int, Rect> _wordBounds = [];
    private int _activeLetter = -1;
    private bool _layoutPending;
    private string _playHint = string.Empty;

    internal void SetPlaybackAccent(Microsoft.UI.Xaml.Media.Brush word, Microsoft.UI.Xaml.Media.Brush letter)
    {
        WordHighlight.Background = word;
        LetterHighlight.Background = letter;
    }

    public TimedLyricHeader()
    {
        InitializeComponent();
        ResetHighlights();
        // Initialize the native text view before arrange so its caret geometry is available.
        _ = LyricText.ContentStart;
        Loaded += (_, _) => QueueWordLayout();
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return;
            StopLineSlide();
            LayoutUpdated -= BuildWordLayout;
            _layoutPending = false;
            WordTargets.Children.Clear();
            _letterBounds = [];
            _wordBounds.Clear();
            ResetHighlights();
        };
    }

    internal event Action<LyricHeaderTimeline, int>? WordInvoked;

    internal void Update(LyricHeaderTimeline? line, int activeLetter, string playHint)
    {
        var hintChanged = _playHint != playHint;
        _playHint = playHint;
        if (!ReferenceEquals(_line, line))
        {
            var previous = _line;
            var previousText = LyricRun.Text;
            var text = line?.Text ?? string.Empty;
            var changed = previous?.LineOrder != line?.LineOrder || previousText != text;
            _line = line;
            LyricText.FontFamily = LyricRun.FontFamily = ResolveLyricFont(text);
            LyricRun.Text = text;
            LyricText.InvalidateArrange();
            ResetHighlights();
            WordTargets.IsHitTestVisible = false;
            QueueWordLayout();
            if (changed) AnimateLineChange(previousText, text);
        }
        else if (hintChanged)
        {
            foreach (var child in WordTargets.Children)
                AutomationProperties.SetHelpText(child, _playHint);
        }

        UpdatePlayback(activeLetter);
    }

    private void LineViewport_SizeChanged(object sender, SizeChangedEventArgs args) =>
        LineViewportClip.Rect = new Rect(0, 0, args.NewSize.Width, args.NewSize.Height);

    private void AnimateLineChange(string previousText, string text)
    {
        StopLineSlide();
        if (!IsLoaded || XamlRoot?.IsHostVisible != true || !_motionSettings.AnimationsEnabled) return;

        var hasOutgoing = !string.IsNullOrEmpty(previousText);
        var hasIncoming = !string.IsNullOrEmpty(text);
        if (!hasOutgoing && !hasIncoming) return;

        var storyboard = new Storyboard();
        if (hasOutgoing)
        {
            OutgoingLyric.Text = previousText;
            OutgoingLyric.FontFamily = ResolveLyricFont(previousText);
            OutgoingLyric.Visibility = Visibility.Visible;
            AddLineSlide(storyboard, OutgoingLyric, fromOpacity: 1, toOpacity: 0,
                fromY: 0, toY: -LineSlideOffset, delay: TimeSpan.Zero);
        }
        if (hasIncoming)
        {
            AddLineSlide(storyboard, CurrentLine, fromOpacity: 0, toOpacity: 1,
                fromY: LineSlideOffset, toY: 0, delay: hasOutgoing ? LineSlideDuration : TimeSpan.Zero);
        }

        _lineSlide = storyboard;
        _lineSlideCompleted = (_, _) =>
        {
            if (ReferenceEquals(_lineSlide, storyboard)) StopLineSlide();
        };
        storyboard.Completed += _lineSlideCompleted;
        storyboard.Begin();
    }

    // Adapted from DevWinUI TextBlockHelper's BottomToTop transition.
    // The incoming layer includes the timed highlights and native word hit targets.
    private static void AddLineSlide(Storyboard storyboard, UIElement layer, double fromOpacity, double toOpacity,
        double fromY, double toY, TimeSpan delay)
    {
        AddSlideKeyFrames(storyboard, layer, "Opacity", fromOpacity, toOpacity, delay);
        AddSlideKeyFrames(storyboard, layer, "(UIElement.RenderTransform).(TranslateTransform.Y)", fromY, toY, delay);
    }

    private static void AddSlideKeyFrames(Storyboard storyboard, UIElement layer, string property,
        double from, double to, TimeSpan delay)
    {
        // Keep the offset in the animation. Stopping or finishing always leaves the layer in its normal position.
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = from });
        if (delay > TimeSpan.Zero)
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(delay), Value = from });
        animation.KeyFrames.Add(new EasingDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(delay + LineSlideDuration), Value = to,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });

        Storyboard.SetTarget(animation, layer);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private void StopLineSlide()
    {
        if (_lineSlide is { } storyboard)
        {
            storyboard.Completed -= _lineSlideCompleted;
            _lineSlideCompleted = null;
            _lineSlide = null;
            storyboard.Stop();
        }
        OutgoingLyric.Visibility = Visibility.Collapsed;
        OutgoingLyric.Text = string.Empty;
    }

    internal void UpdatePlayback(int activeLetter)
    {
        if (_activeLetter == activeLetter) return;
        _activeLetter = activeLetter;
        if (!_layoutPending)
            UpdatePlaybackHighlights();
    }

    private void WordTargets_SizeChanged(object sender, SizeChangedEventArgs args) => QueueWordLayout();

    private void QueueWordLayout()
    {
        if (!IsLoaded || _layoutPending) return;
        _layoutPending = true;
        LayoutUpdated += BuildWordLayout;
    }

    private void BuildWordLayout(object? sender, object args)
    {
        LayoutUpdated -= BuildWordLayout;
        _layoutPending = false;
        var focused = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Button
            { Parent: Canvas layer, Tag: WordTarget previous, FocusState: FocusState.Keyboard }
            && ReferenceEquals(layer, WordTargets) ? previous : null;

        WordTargets.Children.Clear();
        _wordBounds.Clear();
        ResetHighlights();
        _letterBounds = [];
        if (_line is not { Graphemes.Length: > 0 } line || WordTargets.ActualWidth <= 0 || WordTargets.ActualHeight <= 0)
            return;

        PlaybackHighlights.Clip = new RectangleGeometry { Rect = new(0, 0, WordTargets.ActualWidth, WordTargets.ActualHeight) };
        _letterBounds = new Rect[line.Graphemes.Length];
        var start = LyricRun.ContentStart;
        var origin = LyricText.TransformToVisual(WordTargets).TransformPoint(default);
        var style = (Style)Resources["LyricWordButtonStyle"];
        for (var index = 0; index < line.Graphemes.Length; index++)
        {
            var glyph = line.Graphemes[index];
            var leftCaret = start.GetPositionAtOffset(glyph.Offset, LogicalDirection.Forward)?.GetCharacterRect(LogicalDirection.Forward);
            var rightCaret = start.GetPositionAtOffset(glyph.Offset + glyph.Length, LogicalDirection.Backward)?.GetCharacterRect(LogicalDirection.Backward);
            if (leftCaret is not { Height: > 0 } from || rightCaret is not { Height: > 0 } to)
                continue;

            var left = origin.X + Math.Clamp(Math.Min(from.X, to.X), 0, LyricText.ActualWidth);
            var right = origin.X + Math.Clamp(Math.Max(from.X, to.X), 0, LyricText.ActualWidth);
            var top = origin.Y + Math.Max(0, from.Y);
            var height = Math.Min(from.Height, WordTargets.ActualHeight - top);
            if (right <= left || height <= 0)
                continue;

            var bounds = new Rect(left, top, right - left, height);
            _letterBounds[index] = bounds;
            if (_wordBounds.TryGetValue(glyph.Word, out var word))
                word.Union(bounds);
            else
                word = bounds;
            _wordBounds[glyph.Word] = word;
        }

        Button? restoreFocus = null;
        Button? activeTarget = null;
        var activeWord = (uint)_activeLetter < (uint)line.Graphemes.Length ? line.Graphemes[_activeLetter].Word : -1;
        foreach (var word in line.Words)
        {
            if (!_wordBounds.TryGetValue(word.Index, out var bounds))
                continue;

            var target = new FeatureButton { Style = style, Width = bounds.Width, Height = bounds.Height, Tag = new WordTarget(line, word.Index, bounds) };
            AutomationProperties.SetName(target, line.Text.Substring(word.Offset, word.Length));
            AutomationProperties.SetHelpText(target, _playHint);
            Canvas.SetLeft(target, bounds.X);
            Canvas.SetTop(target, bounds.Y);
            target.Click += Word_Click;
            target.PointerEntered += Word_PointerEntered;
            target.PointerExited += Word_PointerExited;
            target.PreviewKeyDown += Word_PreviewKeyDown;
            WordTargets.Children.Add(target);
            if (focused is not null && ReferenceEquals(focused.Line, line) && focused.Index == word.Index)
                restoreFocus = target;
            if (word.Index == activeWord)
                activeTarget = target;
        }

        WordTargets.IsHitTestVisible = WordTargets.Children.Count != 0;
        UpdatePlaybackHighlights();
        if (focused is not null && WordTargets.Children.Count > 0)
            (restoreFocus ?? activeTarget ?? (Button)WordTargets.Children[0]).Focus(FocusState.Keyboard);
    }

    private void Word_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: WordTarget target } && ReferenceEquals(_line, target.Line))
            WordInvoked?.Invoke(target.Line, target.Index);
    }

    private void Word_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || sender is not Button { Tag: WordTarget target })
            return;
        var bounds = target.Bounds;
        PointerHighlight.Width = bounds.Width;
        PointerHighlight.Height = bounds.Height;
        Canvas.SetLeft(PointerHighlight, bounds.X);
        Canvas.SetTop(PointerHighlight, bounds.Y);
        PointerHighlight.Opacity = 1;
    }

    private void Word_PointerExited(object sender, PointerRoutedEventArgs args) => PointerHighlight.Opacity = 0;

    private static void Word_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.KeyStatus.WasKeyDown && args.OriginalKey is VirtualKey.GamepadA or VirtualKey.Enter or VirtualKey.Space)
            args.Handled = true;
    }

    private void UpdatePlaybackHighlights()
    {
        // Keep the last placement between timed words, so the next one slides from it.
        if (_line is null || (uint)_activeLetter >= (uint)_letterBounds.Length)
            return;

        var word = _line.Graphemes[_activeLetter].Word;
        WordHighlight.SetPlacement(_wordBounds.TryGetValue(word, out var wordBounds) ? PadHighlight(wordBounds, 4, 2) : null);

        var bounds = _letterBounds[_activeLetter];
        LetterHighlight.SetPlacement(bounds.Width > 0 && bounds.Height > 0 ? PadHighlight(bounds, 2, 1) : null);
    }

    private static Rect PadHighlight(Rect bounds, double horizontal, double vertical) =>
        new(bounds.X - horizontal, bounds.Y - vertical, bounds.Width + 2 * horizontal, bounds.Height + 2 * vertical);

    private void ResetHighlights()
    {
        WordHighlight.SetPlacement(null);
        LetterHighlight.SetPlacement(null);
        PointerHighlight.Opacity = 0;
    }

    private sealed record WordTarget(LyricHeaderTimeline Line, int Index, Rect Bounds);
}
