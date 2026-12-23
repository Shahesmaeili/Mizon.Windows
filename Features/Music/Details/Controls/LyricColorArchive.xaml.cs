using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Mizon.Windows.Shared.Controls;
using Mizon.Windows.Infrastructure.Diagnostics;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details.Controls;

// Row placement and inertial interpolation adapted from DevWinUI ColorArchiveScroll.
// See LyricColorArchive.LICENSE.txt for the original MIT notice and source revision.
public sealed partial class LyricColorArchive : UserControl
{
    private const double RulerGutter = 84;
    private const double CompactGutter = 28;
    private const double RulerBreakpoint = 768;
    private const double ActiveAnchor = .68;
    private const double StageVerticalPadding = 12;
    private const double VerseGap = 2;
    private const double RowVerticalPadding = 6;
    private const double ScrollThreshold = 90;
    private const int MaximumRulerMarks = 64;

    private static readonly Uri RowTickSource = new("ms-appx:///Assets/Audio/LyricArchiveTick.wav");

    private readonly UISettings _settings = new();
    private MediaPlayer? _rowTickPlayer;
    private MediaSource? _rowTickMedia;
    private bool _rowTickUnavailable;
    private readonly Dictionary<int, Row> _realized = [];
    private readonly Stack<Row> _recycled = [];
    private readonly List<int> _retired = [];
    private readonly List<Rectangle> _marks = [];
    private readonly RectangleGeometry _clip = new();
    private ObservableCollection<MusicLyricLineItemViewModel>? _lines;
    private IReadOnlyDictionary<int, string>? _translations;

    internal void SetTranslation(IReadOnlyDictionary<int, string>? translations)
    {
        _translations = translations;
        foreach (var row in _realized.Values)
        {
            if (row.Button.DataContext is MusicLyricLineItemViewModel line) BindTranslation(row, line);
        }
    }
    private int? _latestPlaybackOrder;
    private int _active = -1;
    private double _position, _targetPosition;
    private double _wheelDelta, _touchDelta;
    private double _fontSize, _translationFontSize, _rowHeight, _anchorY, _rowWidth, _rowLeft;
    private int _originalMaxLines;
    private double _rulerY = double.NaN, _lastFrame = double.NaN;
    private bool _rightToLeft;
    private bool _rendering, _refreshQueued, _focusActiveAfterMotion;

    internal event Action<MusicLyricLineItemViewModel>? LineInvoked;

    public LyricColorArchive()
    {
        InitializeComponent();
        Stage.Clip = _clip;
        Loaded += (_, _) => LayoutStage();
        Unloaded += (_, _) => SetLines(null);
        SizeChanged += (_, _) => LayoutStage();
        PreviewKeyDown += NavigateRows;
        Rows.PointerWheelChanged += ScrollRows;
        Ruler.PointerWheelChanged += ScrollRows;
        Rows.ManipulationStarted += (_, _) => _touchDelta = 0;
        Rows.ManipulationDelta += DragRows;
        Ruler.PointerMoved += (_, args) =>
        {
            _rulerY = args.GetCurrentPoint(Ruler).Position.Y;
            StartRendering();
        };
        Ruler.PointerExited += (_, _) =>
        {
            _rulerY = double.NaN;
            StartRendering();
        };
        Ruler.Tapped += SelectRulerMark;
    }

    internal void SetLines(ObservableCollection<MusicLyricLineItemViewModel>? lines)
    {
        if (ReferenceEquals(_lines, lines)) return;
        if (_lines is not null) _lines.CollectionChanged -= LinesChanged;
        _lines = lines;
        if (_lines is not null) _lines.CollectionChanged += LinesChanged;
        else
        {
            ReleaseRowTick();
            _rowTickUnavailable = false;
        }
        ResetRows();
        ApplyPlaybackLine(snap: true);
    }

    internal void SelectPlaybackLine(int? lineOrder)
    {
        if (_latestPlaybackOrder == lineOrder) return;
        _latestPlaybackOrder = lineOrder;
        ApplyPlaybackLine(snap: _active < 0);
    }

    private void LinesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.Action == NotifyCollectionChangedAction.Reset)
        {
            ResetRows();
            return;
        }

        // Lyrics arrive as one batch of collection notifications on the UI thread.
        if (_refreshQueued) return;
        _refreshQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _refreshQueued = false;
            if (_lines is null || !IsLoaded) return;
            ApplyPlaybackLine(snap: _active < 0);
        });
    }

    private void ResetRows()
    {
        StopRendering();
        foreach (var row in _realized.Values) RecycleRow(row);
        _realized.Clear();
        foreach (var mark in _marks) mark.Visibility = Visibility.Collapsed;
        _active = -1;
        _targetPosition = _position = _wheelDelta = _touchDelta = 0;
        _rulerY = double.NaN;
        _focusActiveAfterMotion = false;
    }

    private void ApplyPlaybackLine(bool snap)
    {
        if (_lines is not { Count: > 0 } lines) return;
        var index = -1;
        if (_latestPlaybackOrder is int order)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].LineOrder != order) continue;
                index = i;
                break;
            }
        }
        if (index >= 0 || _active < 0) SelectIndex(Math.Max(0, index), snap, moveFocus: false);
    }

    private void SelectIndex(int index, bool snap, bool moveFocus)
    {
        if (_lines is not { Count: > 0 } lines) return;
        index = Math.Clamp(index, 0, lines.Count - 1);
        if (_active != index)
        {
            var playTick = _active >= 0 && !snap;
            _active = index;
            _targetPosition = index;
            var rightToLeft = ReadsRightToLeft(lines[index].Text);
            if (_rightToLeft != rightToLeft)
            {
                _rightToLeft = rightToLeft;
                _rulerY = double.NaN;
                LayoutStage();
            }
            if (playTick) PlayRowTick();
        }

        _focusActiveAfterMotion |= moveFocus;
        if (snap || !_settings.AnimationsEnabled)
        {
            _position = _targetPosition;
            ApplyRows();
            FinishFocus();
        }
        StartRendering();
    }

    private void PlayRowTick()
    {
        if (_rowTickUnavailable || XamlRoot?.IsHostVisible != true) return;
        try
        {
            if (_rowTickPlayer is null)
            {
                _rowTickPlayer = new MediaPlayer
                {
                    AutoPlay = false,
                    AudioCategory = MediaPlayerAudioCategory.SoundEffects,
                    Volume = .25
                };
                _rowTickPlayer.CommandManager.IsEnabled = false;
                _rowTickMedia = MediaSource.CreateFromUri(RowTickSource);
                _rowTickPlayer.Source = _rowTickMedia;
            }
            else if (_rowTickPlayer.PlaybackSession.CanSeek)
                _rowTickPlayer.PlaybackSession.Position = TimeSpan.Zero;

            _rowTickPlayer.Play();
        }
        catch (Exception error)
        {
            _rowTickUnavailable = true;
            ReleaseRowTick();
            AppLog.Error("Lyric archive tick could not play.", error);
        }
    }

    private void ReleaseRowTick()
    {
        _rowTickPlayer?.Dispose();
        _rowTickPlayer = null;
        _rowTickMedia?.Dispose();
        _rowTickMedia = null;
    }

    private void LayoutStage()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        _clip.Rect = new Rect(0, 0, width, height);
        var showRuler = width >= RulerBreakpoint;
        Ruler.Visibility = showRuler ? Visibility.Visible : Visibility.Collapsed;
        Ruler.HorizontalAlignment = _rightToLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var gutter = showRuler ? RulerGutter : CompactGutter;
        _rowLeft = _rightToLeft ? 24 : gutter;
        _rowWidth = Math.Max(0, width - gutter - 24);
        var compact = _rowWidth < 480;
        _fontSize = Math.Clamp(_rowWidth * .04, 14, 21) * (compact ? .94 : 1);
        _translationFontSize = Math.Clamp(_fontSize * .62, 10, 13);
        _originalMaxLines = compact ? 2 : 1;
        _rowHeight = OriginalLineHeight * _originalMaxLines + VerseGap +
            TranslationLineHeight * 2 + RowVerticalPadding * 2;
        _anchorY = height * ActiveAnchor;
        foreach (var row in _realized.Values) ApplyRowLayout(row);
        ApplyRows();
        StartRendering();
    }

    private void ApplyRows()
    {
        if (_rowHeight <= 0 || _rowWidth <= 0 || _lines is not { Count: > 0 } lines || _active < 0) return;
        // Follow the active row in the middle of the song without scrolling beyond the lyrics.
        var contentHeight = lines.Count * _rowHeight + 2 * StageVerticalPadding;
        var preferredOffset = StageVerticalPadding + (_position + .5) * _rowHeight - _anchorY;
        var offset = Math.Clamp(preferredOffset, 0, Math.Max(0, contentHeight - ActualHeight));
        var firstIndex = Math.Max(0, (int)Math.Floor((offset - StageVerticalPadding) / _rowHeight));
        var lastIndex = Math.Min(lines.Count - 1, (int)Math.Ceiling((offset + ActualHeight - StageVerticalPadding) / _rowHeight) - 1);
        _retired.Clear();
        foreach (var (index, row) in _realized)
        {
            if (index >= firstIndex && index <= lastIndex) continue;
            if (row.Button.FocusState != FocusState.Unfocused)
            {
                // Preserve keyboard focus while playback moves the old row offscreen.
                row.Button.IsTabStop = false;
                row.Button.Opacity = 0;
                continue;
            }
            _retired.Add(index);
        }
        foreach (var index in _retired)
        {
            RecycleRow(_realized[index]);
            _realized.Remove(index);
        }
        for (var index = firstIndex; index <= lastIndex; index++)
        {
            var distance = index - _position;
            if (!_realized.TryGetValue(index, out var row))
            {
                row = _recycled.Count > 0 ? _recycled.Pop() : CreateRow();
                _realized.Add(index, row);
                BindRow(row, lines[index]);
                ApplyRowLayout(row);
            }

            var absolute = Math.Abs(distance);
            row.Transform.TranslateY = index * _rowHeight - offset;
            row.Transform.TranslateX = (_rightToLeft ? -1 : 1) * 18 * (1 - Math.Min(1, absolute));
            var opacity = Math.Max(.08, 1 / (1 + 1.6 * absolute));
            row.Button.Opacity = opacity;
            row.Button.IsTabStop = index == _active;
        }
    }

    private double OriginalLineHeight => Math.Ceiling(_fontSize * 1.4);
    private double TranslationLineHeight => Math.Ceiling(_translationFontSize * 1.4);

    private void ApplyRowLayout(Row row)
    {
        row.Button.Width = _rowWidth;
        row.Button.Height = _rowHeight;
        Canvas.SetLeft(row.Button, _rowLeft);
        Canvas.SetTop(row.Button, StageVerticalPadding);
        row.Text.FontSize = _fontSize;
        row.Text.LineHeight = OriginalLineHeight;
        row.Text.MaxLines = _originalMaxLines;
        row.Translation.FontSize = _translationFontSize;
        row.Translation.LineHeight = TranslationLineHeight;
        row.Verses.RowDefinitions[0].Height = new GridLength(OriginalLineHeight * _originalMaxLines);
        row.Verses.RowDefinitions[2].Height = new GridLength(TranslationLineHeight * 2);
        row.Time.FontSize = Math.Max(11, _fontSize * .26);
    }
    private Row CreateRow()
    {
        var text = new TextBlock
        {
            FontWeight = FontWeights.SemiBold, TextReadingOrder = TextReadingOrder.DetectFromContent,
            TextAlignment = TextAlignment.Start,
            TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        var time = new TextBlock { Opacity = .7, FlowDirection = FlowDirection.LeftToRight,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var content = new Grid { ColumnSpacing = 16, ColumnDefinitions = { new() { Width = new GridLength(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        Grid.SetColumn(time, 1);
        var translation = new TextBlock
        {
            Opacity = .72, TextReadingOrder = TextReadingOrder.DetectFromContent,
            TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        var verses = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            RowDefinitions = { new(), new() { Height = new GridLength(VerseGap) }, new() }
        };
        Grid.SetRow(translation, 2);
        verses.Children.Add(text);
        verses.Children.Add(translation);
        content.Children.Add(verses);
        content.Children.Add(time);
        AutomationProperties.SetAccessibilityView(content, AccessibilityView.Raw);

        var transform = new CompositeTransform();
        var button = new FeatureButton { Style = (Style)Resources["ArchiveRowStyle"], Content = content, RenderTransform = transform };
        button.Click += (_, _) =>
        {
            if (button.DataContext is MusicLyricLineItemViewModel line) InvokeLine(line, button.FocusState == FocusState.Keyboard);
        };
        Rows.Children.Add(button);
        return new(button, content, verses, text, translation, time, transform);
    }

    private void BindRow(Row row, MusicLyricLineItemViewModel line)
    {
        row.Button.DataContext = line;
        row.Button.Visibility = Visibility.Visible;
        row.Content.FlowDirection = ReadsRightToLeft(line.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        row.Text.FontFamily = line.LineFont;
        row.Text.Text = line.Text;
        var offset = TimeSpan.FromMilliseconds(Math.Max(0, line.StartTimeInMilliseconds));
        row.Time.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)offset.TotalMinutes}:{offset.Seconds:00}");
        AutomationProperties.SetItemStatus(row.Button, row.Time.Text);
        BindTranslation(row, line);
    }

    private void BindTranslation(Row row, MusicLyricLineItemViewModel line)
    {
        var translated = _translations?.GetValueOrDefault(line.LineOrder);
        row.Translation.Text = translated ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(translated))
        {
            var direction = ReadsRightToLeft(translated) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            row.Translation.FontFamily = TimedLyricHeader.ResolveLyricFont(translated);
            row.Translation.FlowDirection = direction;
            row.Translation.TextAlignment = direction == row.Content.FlowDirection ? TextAlignment.Start : TextAlignment.End;
        }
        AutomationProperties.SetName(row.Button, string.IsNullOrWhiteSpace(translated) ? line.Text : $"{line.Text} / {translated}");
    }
    private void InvokeLine(MusicLyricLineItemViewModel line, bool moveFocus)
    {
        if (_lines is null) return;
        var index = _lines.IndexOf(line);
        if (index < 0) return;
        SelectIndex(index, snap: false, moveFocus);
        LineInvoked?.Invoke(line);
    }

    private void RecycleRow(Row row)
    {
        row.Button.Visibility = Visibility.Collapsed;
        row.Button.IsTabStop = false;
        row.Button.DataContext = null;
        _recycled.Push(row);
    }

    private static bool ReadsRightToLeft(string text)
    {
        foreach (var character in text)
        {
            if (!char.IsLetter(character)) continue;
            return character is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufefc';
        }
        return false;
    }

    private void ScrollRows(object sender, PointerRoutedEventArgs args)
    {
        if (_active < 0) return;
        var properties = args.GetCurrentPoint(Stage).Properties;
        if (properties.IsHorizontalMouseWheel || _lines is null) return;
        // Let the parent page continue scrolling once the lyric list reaches an edge.
        if ((_active == 0 && properties.MouseWheelDelta > 0) ||
            (_active == _lines.Count - 1 && properties.MouseWheelDelta < 0))
        {
            _wheelDelta = 0;
            return;
        }
        _wheelDelta += -properties.MouseWheelDelta * .75;
        Drain(ref _wheelDelta);
        args.Handled = true;
    }

    private void DragRows(object sender, ManipulationDeltaRoutedEventArgs args)
    {
        if (_active < 0) return;
        _touchDelta -= args.Delta.Translation.Y;
        Drain(ref _touchDelta);
        args.Handled = true;
    }

    private void Drain(ref double delta)
    {
        var steps = (int)(delta / ScrollThreshold);
        if (steps == 0) return;
        delta -= steps * ScrollThreshold;
        SelectIndex(_active + steps, snap: false, moveFocus: false);
    }

    private void NavigateRows(object sender, KeyRoutedEventArgs args)
    {
        if (_active < 0 || _lines is not { Count: > 0 } lines) return;
        if (_focusActiveAfterMotion && args.OriginalKey is (VirtualKey.GamepadA or VirtualKey.Enter or VirtualKey.Space))
        {
            if (!args.KeyStatus.WasKeyDown) InvokeLine(lines[_active], moveFocus: true);
            args.Handled = true;
            return;
        }
        var page = Math.Max(1, (int)(ActualHeight / Math.Max(1, _rowHeight)) / 2);
        var index = args.OriginalKey switch
        {
            VirtualKey.Down or VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown => _active + 1,
            VirtualKey.Up or VirtualKey.GamepadDPadUp or VirtualKey.GamepadLeftThumbstickUp => _active - 1,
            VirtualKey.PageDown => _active + page,
            VirtualKey.PageUp => _active - page,
            VirtualKey.Home => 0,
            VirtualKey.End => lines.Count - 1,
            _ => int.MinValue
        };
        if (index == int.MinValue) return;
        // Move controller focus back out of the archive at its time boundaries.
        if ((index < 0 && args.OriginalKey is (VirtualKey.GamepadDPadUp or VirtualKey.GamepadLeftThumbstickUp)) ||
            (index >= lines.Count && args.OriginalKey is (VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown))) return;
        SelectIndex(index, snap: false, moveFocus: true);
        args.Handled = true;
    }

    private void SelectRulerMark(object sender, TappedRoutedEventArgs args)
    {
        if (_lines is not { Count: > 0 } lines) return;
        var marks = Math.Min(MaximumRulerMarks, lines.Count);
        var spacing = GetRulerSpacing(marks);
        var slot = (int)Math.Round((args.GetPosition(Ruler).Y - GetRulerOrigin(marks, spacing)) / spacing);
        SelectIndex(RulerIndex(Math.Clamp(slot, 0, marks - 1), marks, lines.Count), snap: false, moveFocus: false);
        args.Handled = true;
    }

    private double GetRulerSpacing(int marks) => Math.Max(1, Math.Min(16, ActualHeight * .7 / marks));
    private double GetRulerOrigin(int marks, double spacing) => ActualHeight / 2 - (marks - 1) * spacing / 2;
    private static int RulerIndex(int slot, int marks, int count) =>
        marks > 1 ? (int)Math.Round((double)slot * (count - 1) / (marks - 1)) : 0;

    private bool UpdateRuler(double factor)
    {
        if (Ruler.Visibility != Visibility.Visible || _lines is not { Count: > 0 } lines) return false;
        var count = lines.Count;
        var marks = Math.Min(MaximumRulerMarks, count);
        var activeSlot = count > 1 ? (int)Math.Round((double)_active * (marks - 1) / (count - 1)) : 0;
        var spacing = GetRulerSpacing(marks);
        var origin = GetRulerOrigin(marks, spacing);
        var moving = false;
        while (_marks.Count < marks)
        {
            var dash = new Rectangle { Width = 10, Height = 2, Fill = Foreground, IsHitTestVisible = false };
            _marks.Add(dash);
            Ruler.Children.Add(dash);
        }
        for (var i = 0; i < _marks.Count; i++)
        {
            var dash = _marks[i];
            dash.Visibility = i < marks ? Visibility.Visible : Visibility.Collapsed;
            if (i >= marks) continue;
            var y = origin + i * spacing;
            Canvas.SetTop(dash, y - 1);
            var boost = double.IsNaN(_rulerY) ? 0 : Math.Exp(-Math.Pow((y - _rulerY) / 32, 2));
            var targetWidth = 10 + 26 * boost + (i == activeSlot ? 12 : 0);
            if (!ReferenceEquals(dash.Fill, Foreground)) dash.Fill = Foreground;
            dash.Width = Approach(dash.Width, targetWidth, factor, .2, ref moving);
            Canvas.SetLeft(dash, _rightToLeft ? RulerGutter - 24 - dash.Width : 24);
            dash.Opacity = i == activeSlot ? 1 : .35 + .45 * boost;
        }
        return moving;
    }

    private void StartRendering()
    {
        if (_rendering || !IsLoaded || _active < 0) return;
        _rendering = true;
        _lastFrame = double.NaN;
        CompositionTarget.Rendering += RenderFrame;
    }

    private void StopRendering()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= RenderFrame;
    }

    private void RenderFrame(object? sender, object args)
    {
        var now = args is RenderingEventArgs frame ? frame.RenderingTime.TotalSeconds :
            (double.IsNaN(_lastFrame) ? 0 : _lastFrame) + 1d / 60;
        var dt = double.IsNaN(_lastFrame) ? 1d / 60 : Math.Clamp(now - _lastFrame, .001, .05);
        _lastFrame = now;
        var motion = _settings.AnimationsEnabled;
        var moving = false;
        if (_position != _targetPosition)
        {
            _position = Approach(_position, _targetPosition, motion ? 1 - Math.Exp(-dt * 9) : 1, .002, ref moving);
            ApplyRows();
        }
        moving |= UpdateRuler(motion ? 1 - Math.Exp(-dt * 14) : 1);
        if (_position == _targetPosition) FinishFocus();
        if (!moving) StopRendering();
    }

    private static double Approach(double current, double target, double factor, double epsilon, ref bool moving)
    {
        current += (target - current) * factor;
        if (Math.Abs(target - current) < epsilon) return target;
        moving = true;
        return current;
    }

    private void FinishFocus()
    {
        if (!_focusActiveAfterMotion) return;
        _focusActiveAfterMotion = false;
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Button
            { DataContext: MusicLyricLineItemViewModel, Parent: Canvas canvas } &&
            ReferenceEquals(canvas, Rows) && _realized.TryGetValue(_active, out var row))
            row.Button.Focus(FocusState.Keyboard);
    }

    private sealed record Row(Button Button, Grid Content, Grid Verses, TextBlock Text, TextBlock Translation, TextBlock Time, CompositeTransform Transform);
}
