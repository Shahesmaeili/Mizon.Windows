using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Common;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using VirtualKey = Windows.System.VirtualKey;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget : UserControl
{
    private readonly UISettings _settings = new();
    private readonly DispatcherQueueTimer _clock;
    private readonly DispatcherQueueTimer _reveal;
    private readonly DispatcherQueueTimer _autoClose;
    private readonly MusicCloudProjection.Dot[] _dots = new MusicCloudProjection.Dot[MusicCloudProjection.Count];
    private readonly TranslateTransform _headerOffset = new();
    private readonly TranslateTransform _titleOffset = new();
    private readonly TranslateTransform _detailsOffset = new();
    private readonly Canvas _stretchHost = new() { IsHitTestVisible = false };
    private CanvasControl? _quietSurface, _stretchSurface, _arrivalSurface;
    private MusicSuggestionSignal? _renderer;
    private MusicCloudActivity? _activity;
    private Window? _window;
    private XamlRoot? _root;
    private Pointer? _pointer;
    private Vector2 _press, _pointerSpot, _burstRest, _burstTip, _arrivalOffset;
    private MusicSuggestionPull _pull;
    private MusicCloudSpring _spring;
    private double _burstStart = -1, _arrivalStart = -1;
    private int _grabbed = -1;
    private bool _loaded, _inViewport, _windowActive = true;
    private bool _reduced, _pointerResult;
    private DiscoveryMusicItemViewModel? _previous;

    public MusicSuggestionWidget()
    {
        InitializeComponent();
        ResultHeader.RenderTransform = _headerOffset;
        TrackTitle.RenderTransform = _titleOffset;
        TrackDetails.RenderTransform = _detailsOffset;
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1d / 60);
        _clock.Tick += Tick;
        _reveal = DispatcherQueue.CreateTimer();
        _reveal.IsRepeating = false;
        _reveal.Tick += (_, _) => TryOpen(_pointerSpot, autoClose: true);
        _autoClose = DispatcherQueue.CreateTimer();
        _autoClose.IsRepeating = false;
        _autoClose.Tick += AutoClose_Tick;
    }

    public LocalizationService Localization => LocalizationService.Current;
    public MusicDiscoveryViewModel? Discovery { get; set; }
    internal Grid? OverlayHost { get; set; }
    internal DiscoveryMusicItemViewModel? ActiveSuggestion { get; private set; }
    internal bool MatchesGenre { get; private set; }
    internal int Position { get; private set; }
    internal int Count { get; private set; }

    private bool CanInteract => _loaded && _windowActive && _root?.IsHostVisible == true;
    private bool IsDark => ActualTheme != ElementTheme.Light;
    // Preserve the reference date's animation phase while measuring gestures on a monotonic clock.
    private static readonly double ReferenceClockOffset =
        (DateTime.UtcNow - new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds - MonotonicTime;
    private static double MonotonicTime => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private static double Time => ReferenceClockOffset + MonotonicTime;
    private static Vector2 AsVector(Point point) => new((float)point.X, (float)point.Y);

    private void Widget_Loaded(object sender, RoutedEventArgs args)
    {
        if (_loaded || !IsLoaded) return;
        _loaded = true;
        _windowActive = true;
        _reduced = !_settings.AnimationsEnabled;
        _root = XamlRoot;
        _window = App.MainMizonWindow;
        if (_root is not null) _root.Changed += Root_Changed;
        if (_window is not null) _window.Activated += Window_Activated;
        if (OverlayHost is { } host) host.SizeChanged += Overlay_SizeChanged;
        _settings.AnimationsEnabledChanged += Animations_Changed;
        Localization.PropertyChanged += Localization_Changed;
        UpdateClock();
    }

    private void Widget_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!_loaded || IsLoaded) return;
        _loaded = _inViewport = false;
        if (_root is not null) _root.Changed -= Root_Changed;
        if (_window is not null) _window.Activated -= Window_Activated;
        if (OverlayHost is { } host) host.SizeChanged -= Overlay_SizeChanged;
        _root = null;
        _window = null;
        _settings.AnimationsEnabledChanged -= Animations_Changed;
        Localization.PropertyChanged -= Localization_Changed;
        Dismiss();
        UpdateClock();
    }

    private void Widget_ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        var view = args.EffectiveViewport;
        var x = ActualWidth / 2;
        var y = ActualHeight / 2;
        var visible = view.Width > 0 && view.Height > 0 && view.Left <= x && view.Right >= x
            && view.Top <= y && view.Bottom >= y;
        if (_inViewport == visible) return;
        _inViewport = visible;
        if (!visible) Dismiss();
        UpdateClock();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_windowActive) Dismiss();
        UpdateClock();
    }

    private void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!sender.IsHostVisible) Dismiss();
        UpdateClock();
    }

    private void Theme_Changed(FrameworkElement sender, object args)
    {
        _quietSurface?.Invalidate();
        _stretchSurface?.Invalidate();
        _arrivalSurface?.Invalidate();
    }

    private void Animations_Changed(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_loaded) return;
        _reduced = !_settings.AnimationsEnabled;
        var open = _reveal.IsRunning;
        var offset = _pointerSpot;
        StopPull();
        StopArrival();
        UpdateClock();
        if (open && _reduced) TryOpen(offset, autoClose: true);
    });

    private void UpdateClock()
    {
        if (_loaded && _inViewport)
        {
            _activity ??= new();
            if (_quietSurface is null)
            {
                _quietSurface = CreateSurface(DrawQuiet);
                SignalHost.Children.Add(_quietSurface);
            }
            Project(Time);
            _quietSurface.Invalidate();
        }
        else
        {
            RemoveSurface(ref _quietSurface, SignalHost, DrawQuiet);
            RemoveStretch();
            _renderer?.Dispose();
            _renderer = null;
            _activity = null;
        }

        var shouldRun = CanInteract && _inViewport && !_reduced;
        if (shouldRun && !_clock.IsRunning) _clock.Start();
        else if (!shouldRun && _clock.IsRunning) _clock.Stop();
    }

    private CanvasControl CreateSurface(TypedEventHandler<CanvasControl, CanvasDrawEventArgs> handler)
    {
        var canvas = new CanvasControl { IsHitTestVisible = false };
        canvas.CreateResources += Surface_CreateResources;
        canvas.Draw += handler;
        return canvas;
    }

    private void Surface_CreateResources(CanvasControl canvas, CanvasCreateResourcesEventArgs args)
    {
        _renderer?.Dispose();
        _renderer = new(canvas);
    }

    private void RemoveSurface(ref CanvasControl? field, Panel parent,
        TypedEventHandler<CanvasControl, CanvasDrawEventArgs> handler)
    {
        if (field is not { } canvas) return;
        field = null;
        canvas.CreateResources -= Surface_CreateResources;
        canvas.Draw -= handler;
        parent.Children.Remove(canvas);
        canvas.RemoveFromVisualTree();
    }

    private void DrawQuiet(CanvasControl sender, CanvasDrawEventArgs args) => DrawSignal(sender, args);
    private void DrawStretch(CanvasControl sender, CanvasDrawEventArgs args) => DrawSignal(sender, args);

    private void DrawSignal(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_activity is not { } activity) return;
        var now = Time;
        _renderer?.Draw(args.DrawingSession, new((float)sender.ActualWidth / 2, (float)sender.ActualHeight / 2),
            _dots, activity, now, _reduced ? 0 : _pull.Strength, IsDark, _reduced,
            _burstStart < 0 ? -1 : now - _burstStart);
    }

    private void DrawArrival(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (ActiveSuggestion is null || _arrivalStart < 0 || ResultCard.ActualWidth <= 0) return;
        var card = ResultCard.TransformToVisual(ArrivalHost).TransformBounds(new(0, 0, ResultCard.ActualWidth, ResultCard.ActualHeight));
        var center = CenterIn(ArrivalHost);
        _renderer?.DrawArrival(args.DrawingSession, center, center + _arrivalOffset, card, Time - _arrivalStart, IsDark);
    }

    private void Project(double now)
    {
        var age = _burstStart < 0 ? -1 : now - _burstStart;
        var offset = _spring.At(now).Offset;
        if (age >= MusicSuggestionPull.BurstSeconds) age = -1;
        MusicCloudProjection.Project(_dots, _reduced ? 0 : now, _reduced ? -1 : _grabbed,
            _reduced ? Vector2.Zero : offset, _reduced ? 0 : _pull.Strength, _reduced ? -1 : age);
        if (!_reduced)
            _activity?.Advance(now, _pull.Strength, age, _burstRest, _burstTip, _pointerSpot, _grabbed, _dots);
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        var now = Time;
        Project(now);
        var bursting = _burstStart >= 0 && now - _burstStart < MusicSuggestionPull.BurstSeconds;
        var moving = _pointer is not null || bursting || _spring.At(now).Offset.LengthSquared() > 0.25f * 0.25f;
        if (moving && OverlayHost is { IsLoaded: true } host)
        {
            if (_stretchSurface is null)
            {
                _stretchSurface = CreateSurface(DrawStretch);
                _stretchHost.Children.Add(_stretchSurface);
                host.Children.Insert(0, _stretchHost);
                SignalHost.Opacity = 0;
            }
            var side = MusicSuggestionPull.Side * (bursting ? 4.4 : 3.2);
            if (_stretchSurface.Width != side) _stretchSurface.Width = _stretchSurface.Height = side;
            var center = CenterIn(host);
            Canvas.SetLeft(_stretchSurface, center.X - side / 2);
            Canvas.SetTop(_stretchSurface, center.Y - side / 2);
            _stretchSurface.Invalidate();
        }
        else
        {
            RemoveStretch();
            _quietSurface?.Invalidate();
        }

        if (_arrivalStart < 0) return;
        var age = now - _arrivalStart;
        if (age >= 1.12) StopArrival();
        else
        {
            RevealText(age);
            _arrivalSurface?.Invalidate();
        }
    }

    private Vector2 CenterIn(UIElement target) => AsVector(OpenButton.TransformToVisual(target)
        .TransformPoint(new(MusicSuggestionPull.Side / 2, MusicSuggestionPull.Side / 2)));

    private void RemoveStretch()
    {
        if (_stretchSurface is null) return;
        RemoveSurface(ref _stretchSurface, _stretchHost, DrawStretch);
        OverlayHost?.Children.Remove(_stretchHost);
        SignalHost.Opacity = 1;
    }

    private void Pull_Pressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(OpenButton);
        if (!CanInteract || !_inViewport || ActiveSuggestion is not null || _pointer is not null ||
            !point.Properties.IsLeftButtonPressed) return;

        var centered = AsVector(point.Position) - new Vector2((float)MusicSuggestionPull.Side / 2);
        var now = Time;
        var selected = MusicCloudProjection.FindNode(centered, _reduced ? 0 : now);
        if (selected < 0 || !PullTarget.CapturePointer(args.Pointer)) return;

        BeginPull(centered, selected);
        _pointer = args.Pointer;
        OpenButton.Focus(FocusState.Pointer);
        args.Handled = true;
    }

    private void BeginPull(Vector2 centered, int selected)
    {
        StopPending();
        _press = centered;
        _pointerSpot = centered;
        _grabbed = selected;
    }

    private void Pull_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        UpdatePull(args.GetCurrentPoint(OpenButton).Position);
        args.Handled = true;
    }

    private void UpdatePull(Point point)
    {
        _pointerSpot = AsVector(point) - new Vector2((float)MusicSuggestionPull.Side / 2);
        if (_burstStart >= 0) return;
        var now = Time;
        _pull = MusicSuggestionPull.FromTranslation(_pointerSpot - _press);
        _spring.Retarget(_pull.Offset, now);
        if (!_pull.IsArmed) return;
        Span<MusicCloudProjection.Dot> projected = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
        MusicCloudProjection.Project(projected, _reduced ? 0 : now, _grabbed, default, 1, -1);
        _burstRest = projected[_grabbed].Point;
        _burstTip = _burstRest + _spring.At(now).Offset;
        _burstStart = now;
        Settle(now);
    }

    private void Pull_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        CompletePull(args.GetCurrentPoint(OpenButton).Position);
        args.Handled = true;
    }

    private void CompletePull(Point position)
    {
        UpdatePull(position);
        ReleaseCapture();
        var now = Time;
        Settle(now);
        if (_burstStart >= 0 && CanInteract)
        {
            var remaining = MusicSuggestionPull.CollapseSeconds - (now - _burstStart);
            if (_reduced || remaining <= 0) TryOpen(_pointerSpot, autoClose: true);
            else
            {
                _reveal.Interval = TimeSpan.FromSeconds(remaining);
                _reveal.Start();
            }
        }
    }

    private void Pull_Canceled(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        StopPull();
    }

    private void Settle(double now)
    {
        _spring.Retarget(default, now);
        _pull = default;
    }

    private void ReleaseCapture()
    {
        var pointer = _pointer;
        _pointer = null;
        if (pointer is not null) PullTarget.ReleasePointerCapture(pointer);
    }

    private void StopPending()
    {
        _reveal.Stop();
        _burstStart = -1;
        _spring = default;
        _pull = default;
    }

    private void StopPull()
    {
        ReleaseCapture();
        StopPending();
        _grabbed = -1;
        _activity?.Reset();
        RemoveStretch();
    }

    private void Open_Click(object sender, RoutedEventArgs args) => TryOpen(default, autoClose: false);

    internal async Task<bool> RevealAndOpenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CanInteract) return false;
        if (!_inViewport)
        {
            var visible = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EffectiveViewportChanged += OnViewport;
            try
            {
                OpenButton.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                if (!_inViewport) await visible.Task.WaitAsync(TimeSpan.FromMilliseconds(750), token);
            }
            catch (TimeoutException) { return false; }
            finally { EffectiveViewportChanged -= OnViewport; }

            void OnViewport(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
            {
                if (_inViewport) visible.TrySetResult();
            }
        }
        token.ThrowIfCancellationRequested();
        return TryOpen(default, autoClose: false);
    }

    private bool TryOpen(Vector2 offset, bool autoClose)
    {
        if (!CanInteract || !_inViewport || Discovery is null || OverlayHost is not { IsLoaded: true } host) return false;
        if (ActiveSuggestion is not null) return true;
        _reveal.Stop();
        _pointerResult = autoClose;
        AdvanceSuggestion();
        if (ReferenceEquals(ResultParking.Content, ResultLayer)) ResultParking.Content = null;
        host.Children.Add(ResultLayer);
        UpdateCardSize();
        if (!_reduced)
        {
            _arrivalOffset = offset;
            _arrivalStart = Time;
            _arrivalSurface = CreateSurface(DrawArrival);
            ArrivalHost.Children.Add(_arrivalSurface);
            ResizeArrival();
            RevealText(0);
        }
        ResultLayer.Visibility = Visibility.Visible;
        if (!NextButton.Focus(FocusState.Programmatic))
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ActiveSuggestion is not null) NextButton.Focus(FocusState.Programmatic);
            });
        return true;
    }

    internal bool NextSuggestion() => ActiveSuggestion is not null && AdvanceSuggestion();

    private bool AdvanceSuggestion()
    {
        if (Discovery is not { } discovery) return false;
        var next = discovery.NextSuggestion(_previous);
        _previous = ActiveSuggestion = next.Item;
        MatchesGenre = next.MatchesGenre;
        Position = next.Position;
        Count = next.Count;
        UpdateResultText();
        _autoClose.Stop();
        if (_pointerResult && !HasAccessibilityClient())
        {
            _autoClose.Interval = TimeSpan.FromSeconds(Math.Min(22, 7 + (TrackTitle.Text.Length + TrackDetails.Text.Length) / 13d));
            _autoClose.Start();
        }
        return true;
    }

    private static bool HasAccessibilityClient() =>
        AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged) ||
        AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged);

    private void AutoClose_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_pointerResult && !HasAccessibilityClient()) Dismiss();
    }

    internal void Dismiss()
    {
        var wasOpen = ActiveSuggestion is not null;
        ActiveSuggestion = null;
        _autoClose.Stop();
        StopPull();
        StopArrival();
        if (!wasOpen) return;
        ResultLayer.Visibility = Visibility.Collapsed;
        OverlayHost?.Children.Remove(ResultLayer);
        if (CanInteract && _inViewport) OpenButton.Focus(FocusState.Programmatic);
    }

    private void StopArrival()
    {
        _arrivalStart = -1;
        RemoveSurface(ref _arrivalSurface, ArrivalHost, DrawArrival);
        RevealText(1.12);
    }

    private void Result_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        _pointerResult = false;
        _autoClose.Stop();
        if (args.Key is not (VirtualKey.GamepadB or VirtualKey.Escape) && args.OriginalKey != VirtualKey.GamepadB) return;
        Dismiss();
        args.Handled = true;
    }

    private void Next_Click(object sender, RoutedEventArgs args)
    {
        if (ActiveSuggestion is not null) AdvanceSuggestion();
    }

    private void Scrim_Pressed(object sender, PointerRoutedEventArgs args)
    {
        Dismiss();
        args.Handled = true;
    }

    private void Overlay_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (ActiveSuggestion is null) return;
        UpdateCardSize();
        ResizeArrival();
    }

    private void UpdateCardSize()
    {
        if (OverlayHost is { } host) ResultCard.Width = Math.Clamp(host.ActualWidth - 32, 0, 372);
    }

    private void ResizeArrival()
    {
        if (_arrivalSurface is not { } canvas || OverlayHost is not { } host) return;
        canvas.Width = host.ActualWidth;
        canvas.Height = host.ActualHeight;
    }

    private void RevealText(double age)
    {
        Reveal(ResultHeader, _headerOffset, age - 0.168);
        Reveal(TrackTitle, _titleOffset, age - 0.213);
        Reveal(TrackDetails, _detailsOffset, age - 0.258);

        static void Reveal(FrameworkElement element, TranslateTransform translation, double elapsed)
        {
            element.Opacity = 1 - Math.Pow(1 - Math.Clamp(elapsed / 0.24, 0, 1), 3);
            translation.Y = 10 * Math.Pow(1 - Math.Clamp(elapsed / 0.38, 0, 1), 3);
        }
    }

    private void Localization_Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) UpdateResultText();
    }

    private void UpdateResultText()
    {
        if (ActiveSuggestion is not { } item) return;
        TrackTitle.Text = item.DisplayTitle;
        var reason = Localization.GetString(MatchesGenre ? "MusicHome/ShellSuggestionGenreReason" : "MusicHome/ShellSuggestionSampleReason");
        TrackDetails.Text = item.Artist + " · " + item.DisplayGenre + "\n" + reason;
        ResultPosition.Text = Localization.Format("MusicHome/ShellSuggestionPosition", Position, Count);
        AutomationProperties.SetHelpText(NextButton, ResultPosition.Text);
        AccessibilityAnnouncements.Announce(TrackTitle, TrackTitle.Text + ". " + ResultPosition.Text, "music.home.suggestion");
    }
}
