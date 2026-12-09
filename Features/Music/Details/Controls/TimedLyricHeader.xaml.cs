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
    private readonly UISettings _settings = new();
    private readonly PlaybackHighlight _wordMotion;
    private readonly PlaybackHighlight _letterMotion;
    private LyricHeaderTimeline? _line;
    private Rect[] _letterBounds = [];
    private readonly Dictionary<int, Rect> _wordBounds = [];
    private int _activeLetter = -1;
    private bool _layoutPending;
    private string _playHint = string.Empty;

    public TimedLyricHeader()
    {
        InitializeComponent();
        _wordMotion = new(WordHighlight, TimeSpan.FromMilliseconds(175), new QuarticEase { EasingMode = EasingMode.EaseOut });
        _letterMotion = new(LetterHighlight, TimeSpan.FromMilliseconds(115), new CubicEase { EasingMode = EasingMode.EaseOut });
        // Initialize the native text view before arrange so its caret geometry is available.
        _ = LyricText.ContentStart;
        Loaded += (_, _) =>
        {
            _settings.AnimationsEnabledChanged -= MotionChanged;
            _settings.AnimationsEnabledChanged += MotionChanged;
            QueueLetterLayout();
        };
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return;
            _settings.AnimationsEnabledChanged -= MotionChanged;
            LayoutUpdated -= BuildLetterLayout;
            _layoutPending = false;
            LetterTargets.Children.Clear();
            _letterBounds = [];
            _wordBounds.Clear();
            ResetHighlights();
        };
    }

    internal event Action<LyricHeaderTimeline, int>? GraphemeInvoked;

    internal void Update(LyricHeaderTimeline? line, int activeLetter, string playHint)
    {
        var hintChanged = _playHint != playHint;
        _playHint = playHint;
        if (!ReferenceEquals(_line, line))
        {
            _line = line;
            var text = line?.Text ?? string.Empty;
            if (text.Any(static c => c is >= '\u0600' and <= '\u08ff'))
                LyricText.FontFamily = PersianFont;
            else
                LyricText.ClearValue(TextBlock.FontFamilyProperty);
            LyricRun.Text = text;
            LyricText.InvalidateArrange();
            ResetHighlights();
            LetterTargets.IsHitTestVisible = false;
            QueueLetterLayout();
        }
        else if (hintChanged)
        {
            foreach (var child in LetterTargets.Children)
                AutomationProperties.SetHelpText(child, _playHint);
        }

        UpdatePlayback(activeLetter);
    }

    internal void UpdatePlayback(int activeLetter)
    {
        if (_activeLetter == activeLetter) return;
        _activeLetter = activeLetter;
        if (!_layoutPending)
            UpdatePlaybackHighlights();
    }

    private void MotionChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && !_settings.AnimationsEnabled)
                UpdatePlaybackHighlights();
        });

    private void LetterTargets_SizeChanged(object sender, SizeChangedEventArgs args) => QueueLetterLayout();

    private void QueueLetterLayout()
    {
        if (!IsLoaded || _layoutPending) return;
        _layoutPending = true;
        LayoutUpdated += BuildLetterLayout;
    }

    private void BuildLetterLayout(object? sender, object args)
    {
        LayoutUpdated -= BuildLetterLayout;
        _layoutPending = false;
        var focused = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Button
            { Parent: Canvas layer, Tag: LetterTarget previous, FocusState: FocusState.Keyboard }
            && ReferenceEquals(layer, LetterTargets) ? previous : null;

        LetterTargets.Children.Clear();
        _wordBounds.Clear();
        ResetHighlights();
        _letterBounds = [];
        if (_line is not { Graphemes.Length: > 0 } line || LetterTargets.ActualWidth <= 0 || LetterTargets.ActualHeight <= 0)
            return;

        PlaybackHighlights.Clip = new RectangleGeometry { Rect = new(0, 0, LetterTargets.ActualWidth, LetterTargets.ActualHeight) };
        _letterBounds = new Rect[line.Graphemes.Length];
        var start = LyricRun.ContentStart;
        var origin = LyricText.TransformToVisual(LetterTargets).TransformPoint(default);
        var style = (Style)Resources["LyricLetterButtonStyle"];
        Button? restoreFocus = null;
        Button? activeTarget = null;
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
            var height = Math.Min(from.Height, LetterTargets.ActualHeight - top);
            if (right <= left || height <= 0)
                continue;

            var bounds = new Rect(left, top, right - left, height);
            _letterBounds[index] = bounds;
            if (_wordBounds.TryGetValue(glyph.Word, out var word))
                word.Union(bounds);
            else
                word = bounds;
            _wordBounds[glyph.Word] = word;

            var target = new FeatureButton { Style = style, Width = bounds.Width, Height = bounds.Height, Tag = new LetterTarget(line, index, bounds) };
            AutomationProperties.SetName(target, line.Text.Substring(glyph.Offset, glyph.Length));
            AutomationProperties.SetHelpText(target, _playHint);
            Canvas.SetLeft(target, bounds.X);
            Canvas.SetTop(target, bounds.Y);
            target.Click += Letter_Click;
            target.PointerEntered += Letter_PointerEntered;
            target.PointerExited += Letter_PointerExited;
            target.PreviewKeyDown += Letter_PreviewKeyDown;
            LetterTargets.Children.Add(target);
            if (focused is not null && ReferenceEquals(focused.Line, line) && focused.Index == index)
                restoreFocus = target;
            if (index == _activeLetter)
                activeTarget = target;
        }

        LetterTargets.IsHitTestVisible = LetterTargets.Children.Count != 0;
        UpdatePlaybackHighlights();
        if (focused is not null && LetterTargets.Children.Count > 0)
            (restoreFocus ?? activeTarget ?? (Button)LetterTargets.Children[0]).Focus(FocusState.Keyboard);
    }

    private void Letter_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: LetterTarget target } && ReferenceEquals(_line, target.Line))
            GraphemeInvoked?.Invoke(target.Line, target.Index);
    }

    private void Letter_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || sender is not Button { Tag: LetterTarget target })
            return;
        var bounds = target.Bounds;
        PointerHighlight.Width = bounds.Width;
        PointerHighlight.Height = bounds.Height;
        Canvas.SetLeft(PointerHighlight, bounds.X);
        Canvas.SetTop(PointerHighlight, bounds.Y);
        PointerHighlight.Opacity = 1;
    }

    private void Letter_PointerExited(object sender, PointerRoutedEventArgs args) => PointerHighlight.Opacity = 0;

    private static void Letter_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.KeyStatus.WasKeyDown && args.OriginalKey is VirtualKey.GamepadA or VirtualKey.Enter or VirtualKey.Space)
            args.Handled = true;
    }

    private void UpdatePlaybackHighlights()
    {
        var animate = _settings.AnimationsEnabled;
        if (_line is null || (uint)_activeLetter >= (uint)_letterBounds.Length)
        {
            _wordMotion.Hide(animate);
            _letterMotion.Hide(animate);
            return;
        }

        var word = _line.Graphemes[_activeLetter].Word;
        if (_wordBounds.TryGetValue(word, out var wordBounds))
            _wordMotion.Show(PadHighlight(wordBounds, 4, 2), animate);
        else
            _wordMotion.Hide(animate);

        var bounds = _letterBounds[_activeLetter];
        if (bounds.Width > 0 && bounds.Height > 0)
            _letterMotion.Show(PadHighlight(bounds, 2, 1), animate);
        else
            _letterMotion.Hide(animate);
    }

    private static Rect PadHighlight(Rect bounds, double horizontal, double vertical) =>
        new(bounds.X - horizontal, bounds.Y - vertical, bounds.Width + 2 * horizontal, bounds.Height + 2 * vertical);

    private void ResetHighlights()
    {
        _wordMotion.Reset();
        _letterMotion.Reset();
        PointerHighlight.Opacity = 0;
    }

    private sealed class PlaybackHighlight
    {
        private readonly Border _border;
        private readonly CompositeTransform _transform = new();
        private readonly Storyboard _storyboard = new();
        private readonly DoubleAnimation _translation;
        private readonly DoubleAnimation _scale;
        private readonly DoubleAnimation _opacity;
        private readonly EasingFunctionBase _ease;
        private readonly TimeSpan _duration;
        private Rect? _bounds;
        private Pose _start = new(0, 1, 0);
        private Pose _end = new(0, 1, 0);

        internal PlaybackHighlight(Border border, TimeSpan duration, EasingFunctionBase ease)
        {
            _border = border;
            _duration = duration;
            _ease = ease;
            _border.RenderTransform = _transform;
            _translation = AddAnimation(_transform, nameof(CompositeTransform.TranslateX));
            _scale = AddAnimation(_transform, nameof(CompositeTransform.ScaleX));
            _opacity = AddAnimation(_border, nameof(UIElement.Opacity));
        }

        internal void Show(Rect bounds, bool animate)
        {
            if (!Nullable.Equals(_bounds, bounds))
            {
                _transform.TranslateY = bounds.Y;
                _border.Height = bounds.Height;
            }

            var hasPlacement = _bounds.HasValue;
            _bounds = bounds;
            SetPose(new Pose(bounds.X, bounds.Width / _border.Width, 1), animate && hasPlacement);
        }

        // A short gap fades the highlight while retaining its location for the next word.
        internal void Hide(bool animate) => SetPose(_end with { Opacity = 0 }, animate && _bounds.HasValue);

        internal void Reset()
        {
            Hide(animate: false);
            _bounds = null;
        }

        private DoubleAnimation AddAnimation(DependencyObject target, string property)
        {
            var animation = new DoubleAnimation
            {
                Duration = new Duration(_duration),
                EasingFunction = _ease,
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            _storyboard.Children.Add(animation);
            return animation;
        }

        private void SetPose(Pose target, bool animate)
        {
            var state = _storyboard.GetCurrentState();
            if (_end == target && (animate || state == ClockState.Stopped))
                return;

            // Sample the outgoing storyboard using the same easing curve when playback moves on mid-slide.
            var start = _end;
            if (animate && state == ClockState.Active)
            {
                var progress = Math.Clamp(_storyboard.GetCurrentTime().Ticks / (double)_duration.Ticks, 0, 1);
                var eased = _ease.Ease(progress);
                start = new Pose(
                    _start.X + (_end.X - _start.X) * eased,
                    _start.WidthScale + (_end.WidthScale - _start.WidthScale) * eased,
                    _start.Opacity + (_end.Opacity - _start.Opacity) * eased);
            }

            if (state != ClockState.Stopped)
                _storyboard.Stop();

            _start = start;
            _end = target;
            _transform.TranslateX = target.X;
            _transform.ScaleX = target.WidthScale;
            _border.Opacity = target.Opacity;
            if (!animate || start == target)
                return;

            _translation.From = start.X;
            _translation.To = target.X;
            _scale.From = start.WidthScale;
            _scale.To = target.WidthScale;
            _opacity.From = start.Opacity;
            _opacity.To = target.Opacity;
            _storyboard.Begin();
        }

        private readonly record struct Pose(double X, double WidthScale, double Opacity);
    }

    private sealed record LetterTarget(LyricHeaderTimeline Line, int Index, Rect Bounds);
}
