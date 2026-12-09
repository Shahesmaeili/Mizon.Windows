using System.Linq;
using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Shared.Controls;
using Windows.Foundation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class TimedLyricHeader : UserControl
{
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(135);
    private static readonly FontFamily PersianFont = new("ms-appx:///Assets/Fonts/IRANSANS.TTF#IRANSans");
    private readonly UISettings _settings = new();
    private LyricHeaderTimeline? _line;
    private Rect[] _letterBounds = [];
    private readonly Dictionary<int, Rect> _wordBounds = [];
    private int _activeLetter = -1;
    private int _highlightedWord = -1;
    private bool _layoutPending;
    private string _playHint = string.Empty;

    public TimedLyricHeader()
    {
        InitializeComponent();
        // Initialize the native text view before arrange so its caret geometry is available.
        _ = LyricText.ContentStart;
        Loaded += (_, _) => QueueLetterLayout();
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return;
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

            var left = Math.Clamp(Math.Min(from.X, to.X), 0, LetterTargets.ActualWidth);
            var right = Math.Clamp(Math.Max(from.X, to.X), 0, LetterTargets.ActualWidth);
            var top = Math.Max(0, from.Y);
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
        if (_line is null || (uint)_activeLetter >= (uint)_letterBounds.Length)
        {
            WordHighlight.Opacity = LetterHighlight.Opacity = 0;
            _highlightedWord = -1;
            return;
        }

        var word = _line.Graphemes[_activeLetter].Word;
        var animate = _settings.AnimationsEnabled;
        if (_highlightedWord != word && _wordBounds.TryGetValue(word, out var wordBounds))
            MoveHighlight(WordHighlight, wordBounds, animate);
        else if (!_wordBounds.ContainsKey(word))
            WordHighlight.Opacity = 0;
        _highlightedWord = word;
        var bounds = _letterBounds[_activeLetter];
        if (bounds.Width > 0 && bounds.Height > 0)
            MoveHighlight(LetterHighlight, bounds, animate);
        else
            LetterHighlight.Opacity = 0;
    }

    private static void MoveHighlight(Border highlight, Rect bounds, bool animate)
    {
        if (animate && highlight.Opacity > 0)
        {
            highlight.TranslationTransition ??= new Vector3Transition { Duration = SlideDuration };
            highlight.ScaleTransition ??= new Vector3Transition { Duration = SlideDuration };
        }
        else
        {
            highlight.TranslationTransition = null;
            highlight.ScaleTransition = null;
        }
        highlight.Height = bounds.Height;
        highlight.Translation = new Vector3((float)bounds.X, (float)bounds.Y, 0);
        highlight.Scale = new Vector3((float)bounds.Width, 1, 1);
        highlight.Opacity = 1;
    }

    private void ResetHighlights()
    {
        _highlightedWord = -1;
        WordHighlight.Opacity = LetterHighlight.Opacity = PointerHighlight.Opacity = 0;
    }

    private sealed record LetterTarget(LyricHeaderTimeline Line, int Index, Rect Bounds);
}
