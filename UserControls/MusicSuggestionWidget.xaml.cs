using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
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
    private readonly DispatcherQueueTimer _holdFeedback;
    private readonly MusicSuggestionHaptics _haptics = new();
    private readonly MusicCloudProjection.Dot[] _dots = new MusicCloudProjection.Dot[MusicCloudProjection.Count];
    private readonly TranslateTransform _headerOffset = new();
    private readonly TranslateTransform _titleOffset = new();
    private readonly TranslateTransform _detailsOffset = new();
    private readonly Canvas _stretchHost = new() { IsHitTestVisible = false };
    private CanvasControl? _quietSurface, _stretchSurface, _arrivalSurface;
    private SpriteVisual? _resultShadowVisual;
    private MusicSuggestionSignal? _renderer;
    private MusicCloudActivity? _activity;
    private Window? _window;
    private XamlRoot? _root;
    private Pointer? _pointer;
    private Vector2 _press, _burstRest, _burstTip, _arrivalOffset;
    private Vector2? _pointerSpot;
    private MusicCloudTearGate _tearGate;
    private MusicSuggestionFeedback _feedback;
    private bool _inputFeedback, _rgbGesture;
    private float _pulseStrength;
    private double _pulseStart = -1;
    private double _lightingReleased = -1;
    private bool _tracking, _illuminated, _samplingPull;
    private bool _wantStretch, _stretchReady;
    private CanvasControl? _pendingSurfaceSwap;
    private double _illumination = 0.42, _illuminationFrom = 0.42, _illuminationStart;
    private double _frameTime, _textStart = -1;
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
        _reveal.Tick += (_, _) => OpenAfterTear();
        _autoClose = DispatcherQueue.CreateTimer();
        _autoClose.IsRepeating = false;
        _autoClose.Tick += AutoClose_Tick;
        _holdFeedback = DispatcherQueue.CreateTimer();
        _holdFeedback.Interval = TimeSpan.FromMilliseconds(40);
        _holdFeedback.Tick += HoldFeedback_Tick;
    }

    public LocalizationService Localization => LocalizationService.Current;
    public MusicDiscoveryViewModel? Discovery { get; set; }
    internal Grid? OverlayHost { get; set; }
    internal RgbMusicLightingService? Lighting { get; set; }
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
        if (!_windowActive)
        {
            Dismiss();
            _sound?.Suspend();
        }
        UpdateClock();
    }

    private void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!sender.IsHostVisible)
        {
            Dismiss();
            _sound?.Suspend();
        }
        UpdateClock();
    }

    private void Theme_Changed(FrameworkElement sender, object args)
    {
        _quietSurface?.Invalidate();
        _stretchSurface?.Invalidate();
        _arrivalSurface?.Invalidate();
        _overflowSurface?.Invalidate();
    }

    private void Animations_Changed(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_loaded) return;
        _reduced = !_settings.AnimationsEnabled;
        var open = _reveal.IsRunning;
        var offset = _pointerSpot;
        StopPull();
        StopArrival();
        FinishText();
        FinishScrim();
        UpdateClock();
        if (open && _reduced) TryOpen(offset.GetValueOrDefault(), autoClose: true);
    });

    private void UpdateClock()
    {
        if (_loaded && _inViewport)
        {
            _activity ??= new();
            if (_quietSurface is null)
            {
                _quietSurface = CreateSurface(DrawQuiet);
                _quietSurface.Opacity = _illumination;
                SignalHost.Children.Add(_quietSurface);
            }
            Project(Time);
            _quietSurface.Invalidate();
        }
        else
        {
            _sound?.Suspend();
            PullTarget.Suspend();
            RemoveSurface(ref _quietSurface, SignalHost, DrawQuiet);
            RemoveStretch();
            _renderer?.Dispose();
            _renderer = null;
            _activity = null;
        }

        UpdateOverflow(Time, _burstStart >= 0);
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        var shouldRun = CanInteract && _inViewport && (!_reduced || _rgbGesture);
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

    private void DrawQuiet(CanvasControl sender, CanvasDrawEventArgs args)
    {
        DrawSignal(sender, args);
        if (!_wantStretch && _stretchSurface is { } stretch) QueueSurfaceSwap(stretch, useStretch: false);
    }

    private void DrawStretch(CanvasControl sender, CanvasDrawEventArgs args)
    {
        DrawSignal(sender, args);
        if (_wantStretch && !_stretchReady) QueueSurfaceSwap(sender, useStretch: true);
    }

    private void QueueSurfaceSwap(CanvasControl stretch, bool useStretch)
    {
        if (ReferenceEquals(_pendingSurfaceSwap, stretch)) return;
        _pendingSurfaceSwap = stretch;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(_pendingSurfaceSwap, stretch)) _pendingSurfaceSwap = null;
            if (!ReferenceEquals(_stretchSurface, stretch) || _wantStretch != useStretch) return;
            if (useStretch)
            {
                _stretchReady = true;
                stretch.Opacity = _illumination;
                SignalHost.Opacity = 0.001;
            }
            else RemoveStretch();
        })) _pendingSurfaceSwap = null;
    }

    private void DrawSignal(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_activity is not { } activity) return;
        _renderer?.Draw(args.DrawingSession, new((float)sender.ActualWidth / 2, (float)sender.ActualHeight / 2),
            _dots, activity, _reduced ? 0 : _frameTime, IsDark, _reduced,
            _burstStart < 0 ? -1 : _frameTime - _burstStart);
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
        _frameTime = now;
        var activity = _activity;
        if (_reduced || activity is null)
        {
            MusicCloudProjection.Project(_dots, 0, -1, default, -1, null);
            if (_quietSurface is { } quiet) quiet.Opacity = _tracking ? 1 : 0.42;
            return;
        }

        var age = _burstStart >= 0 ? now - _burstStart : -1;
        var offset = _spring.At(now).Offset;
        Span<Vector3> rests = stackalloc Vector3[MusicCloudProjection.Count];
        var motion = activity.Motion;
        var computedRests = motion.Advance(now, age is > 0 and < MusicSuggestionPull.CollapseSeconds ? 1 : _pull.Strength,
            offset, rests);
        MusicCloudProjection.Project(_dots, now, _grabbed, offset, age, motion, computedRests ? rests : default);
        activity.Advance(now, age, _burstRest, _burstTip,
            _pointerSpot is { } pointer ? BoundedSignalPoint(pointer) : null, _dots);
    }

    private void Tick(DispatcherQueueTimer sender, object args) => AdvanceFrame(Time);

    private void AdvanceFrame(double now)
    {

        Project(now);
        var bursting = !_reduced && _burstStart >= 0 && now - _burstStart < MusicSuggestionPull.ExpandedSeconds;
        var tension = _activity?.Motion.Tension ?? 0;
        var returning = _activity?.Motion.IsReturning(now) == true;
        var spring = _spring.At(now);
        var moving = !_reduced && (_tracking || bursting || returning || spring.Offset.LengthSquared() > 0.25f * 0.25f);
        var opacity = UpdateIllumination(now, _tracking || bursting || tension > 0.01);
        UpdateCloudLighting(now, (float)opacity, (float)tension);
        UpdateSuggestionSound(now, spring);
        _wantStretch = moving && OverlayHost is { IsLoaded: true };
        if (_wantStretch && OverlayHost is { } host)
        {
            if (_stretchSurface is null)
            {
                _stretchSurface = CreateSurface(DrawStretch);
                _stretchSurface.Opacity = 0.001;
                _stretchHost.Children.Add(_stretchSurface);
                host.Children.Insert(0, _stretchHost);
            }
            var side = StretchSide(bursting);
            if (double.IsFinite(_stretchSurface.Width)) side = Math.Max(side, _stretchSurface.Width);
            if (_stretchSurface.Width != side) _stretchSurface.Width = _stretchSurface.Height = side;
            var center = CenterIn(host);
            Canvas.SetLeft(_stretchSurface, center.X - side / 2);
            Canvas.SetTop(_stretchSurface, center.Y - side / 2);
            if (_stretchReady) _stretchSurface.Opacity = opacity;
            _stretchSurface.Invalidate();
        }
        if (!_wantStretch || !_stretchReady)
        {
            if (_quietSurface is { } quiet)
            {
                quiet.Opacity = opacity;
                quiet.Invalidate();
            }
            // Keep the previous surface until the replacement has painted a current frame.
            if (!_wantStretch && _stretchSurface is { } previous)
            {
                previous.Opacity = opacity;
                previous.Invalidate();
            }
        }

        if (_textStart >= 0)
        {
            var elapsed = now - _textStart;
            RevealText(elapsed);
            if (elapsed >= 0.638) _textStart = -1;
        }
        if (_arrivalStart >= 0)
        {
            if (now - _arrivalStart >= 1.12) StopArrival();
            else _arrivalSurface?.Invalidate();
        }
        AdvanceScrim(now);
        UpdateOverflow(now, bursting);
        UpdateTimer();
    }

    private double UpdateIllumination(double now, bool illuminated)
    {
        if (_illuminated != illuminated)
        {
            _illuminated = illuminated;
            _illuminationFrom = _illumination;
            _illuminationStart = now;
        }
        var target = _illuminated ? 1 : 0.42;
        var duration = _illuminated ? 0.20 : 0.55;
        var progress = _reduced ? 1 : Math.Clamp((now - _illuminationStart) / duration, 0, 1);
        _illumination = _illuminationFrom + (target - _illuminationFrom) * EaseInOut(progress);
        return _illumination;
    }

    private static double EaseInOut(double progress)
    {
        if (progress is <= 0 or >= 1) return progress;
        const double x1 = 0.42;
        const double x2 = 0.58;
        // Solve the same cubic curve used by the Mac animation's opacity transition.
        var parameter = progress;
        for (var step = 0; step < 5; step++)
        {
            var remaining = 1 - parameter;
            var position = 3 * remaining * remaining * parameter * x1
                + 3 * remaining * parameter * parameter * x2 + parameter * parameter * parameter;
            var slope = 3 * remaining * remaining * x1 + 6 * remaining * parameter * (x2 - x1)
                + 3 * parameter * parameter * (1 - x2);
            parameter -= (position - progress) / slope;
        }
        return MusicCloudBurst.Smooth(parameter);
    }

    private Vector2 CenterIn(UIElement target) => AsVector(OpenButton.TransformToVisual(target)
        .TransformPoint(new(MusicSuggestionPull.Side / 2, MusicSuggestionPull.Side / 2)));

    private void RemoveStretch()
    {
        if (_stretchSurface is null) return;
        _stretchReady = false;
        _wantStretch = false;
        _pendingSurfaceSwap = null;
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
        var selected = MusicCloudProjection.FindNode(centered, _reduced ? 0 : now, _reduced ? null : _activity?.Motion);
        if (selected < 0 || !PullTarget.CapturePointer(args.Pointer)) return;

        BeginPull(centered, selected);
        _pointer = args.Pointer;
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
        {
            PullTarget.SetGrabbing(true);
            _inputFeedback = true;
            _haptics.Begin();
            _holdFeedback.Start();
        }
        BeginCloudLighting(Time);
        OpenButton.Focus(FocusState.Pointer);
        args.Handled = true;
    }

    private void BeginPull(Vector2 centered, int selected)
    {
        StopPending();
        _overflowUnavailable = false;
        var now = Time;
        _tracking = true;
        _tearGate.Begin(now);
        if (!_samplingPull)
        {
            CompositionTarget.Rendering += SamplePullOnRender;
            _samplingPull = true;
        }
        _press = centered;
        _pointerSpot = centered;
        _grabbed = selected;
        if (!_reduced && _activity?.Motion is { } motion)
        {
            Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
            MusicCloudProjection.Project(dots, now, -1, default, -1, motion);
            motion.BeginGrab(selected, dots[selected].Point, now);
        }
        else if (_reduced && _quietSurface is { } quiet) quiet.Opacity = 1;
        PlaySuggestionSound(MusicSuggestionSoundCue.Grab, 0.48f, center: true);
        UpdateSuggestionSound(now, default);
        UpdateTimer();
    }

    private void Pull_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        UpdatePull(args.GetCurrentPoint(OpenButton).Position);
        args.Handled = true;
    }

    private void UpdatePull(Point point)
    {
        var pointer = PointerPosition(point);
        _pointerSpot = pointer;
        UpdateSuggestionPan(pointer);
        if (_burstStart >= 0) return;
        var now = Time;
        _pull = MusicSuggestionPull.FromTranslation(pointer - _press);
        _tearGate.Update(_pull.Strength, now);
        _spring.Retarget(_pull.Offset, now);
        if (_reduced) UpdateSuggestionSound(now, _spring.At(now));
        if (_inputFeedback) ApplyFeedback(_feedback.Move(_pull.Strength, now), now);
    }

    private static Vector2 PointerPosition(Point point) => AsVector(point) - new Vector2((float)MusicSuggestionPull.Side / 2);

    private void SamplePullOnRender(object? sender, object args) => SamplePull(Time);

    private void StopSamplingPull()
    {
        _tearGate.End();
        if (!_samplingPull) return;
        CompositionTarget.Rendering -= SamplePullOnRender;
        _samplingPull = false;
    }

    private void SamplePull(double time)
    {
        if (!CanInteract || !_tracking || ActiveSuggestion is not null || _burstStart >= 0 || !_tearGate.TrySample(time))
            return;

        var spring = _spring.At(time);
        if (!_reduced && _activity?.Motion is { } motion)
        {
            Span<MusicCloudProjection.Dot> dots = stackalloc MusicCloudProjection.Dot[MusicCloudProjection.Count];
            MusicCloudProjection.Project(dots, time, _grabbed, spring.Offset, -1, motion);
            _burstRest = dots[_grabbed].Rest;
            _burstTip = dots[_grabbed].Point;
            motion.EndGrab();
        }
        StopSamplingPull();
        _burstStart = time;
        PlaySuggestionSound(MusicSuggestionSoundCue.Tear, 0.68f + 0.32f * Math.Clamp(spring.Velocity.Length() / 810, 0, 1));
        _holdFeedback.Stop();
        if (_inputFeedback) ApplyFeedback(_feedback.Tear(time), time);
        else MarkLightingPulse(MusicSuggestionPulse.LevelChange, time);
        Settle(time);
    }

    private void Pull_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        CompletePull(args.GetCurrentPoint(OpenButton).Position);
        args.Handled = true;
    }

    private void CompletePull(Point position)
    {
        if (!_tracking) return;
        // A release between frames never promotes its endpoint into an armed pull.
        StopSamplingPull();
        _tracking = false;
        var pointer = PointerPosition(position);
        _pointerSpot = pointer;
        UpdateSuggestionPan(pointer);
        var now = Time;
        EndFeedback(now);
        ReleaseCapture(position);
        if (_burstStart < 0)
        {
            var spring = _spring.At(now);
            _activity?.Motion.Release(now, spring);
            var strength = (float)_pull.Strength + spring.Velocity.Length() / 1000;
            PlaySuggestionSound(MusicSuggestionSoundCue.Release, Math.Clamp(strength, 0, 1));
            _spring = default;
            _pull = default;
            _pointerSpot = null;
        }
        else if (CanInteract)
        {
            var remaining = MusicSuggestionPull.CollapseSeconds - (now - _burstStart);
            if (_reduced || remaining <= 0) OpenAfterTear();
            else
            {
                _reveal.Interval = TimeSpan.FromSeconds(remaining);
                _reveal.Start();
            }
        }
        UpdateTimer();
        if (_reduced && _quietSurface is { } quiet)
        {
            quiet.Opacity = 0.42;
            quiet.Invalidate();
        }
    }

    private void OpenAfterTear() => TryOpen(_pointerSpot.GetValueOrDefault(), autoClose: true,
        _burstStart + MusicSuggestionPull.CollapseSeconds, playSound: true);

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

    private void ReleaseCapture(Point? position = null)
    {
        var pointer = _pointer;
        _pointer = null;
        if (pointer?.PointerDeviceType == PointerDeviceType.Mouse) PullTarget.SetGrabbing(false, position);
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
        _sound?.Cancel();
        CancelFeedback();
        ReleaseCapture();
        PullTarget.ClearState();
        _tracking = _illuminated = false;
        _illumination = _illuminationFrom = 0.42;
        StopSamplingPull();
        StopPending();
        _grabbed = -1;
        _pointerSpot = null;
        _activity?.Reset();
        RemoveStretch();
        CloseOverflow();
        if (_quietSurface is { } quiet) quiet.Opacity = 0.42;
        UpdateTimer();
    }

    private void Widget_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (!_tracking || (args.Key is not (VirtualKey.Escape or VirtualKey.GamepadB)
            && args.OriginalKey != VirtualKey.GamepadB)) return;
        StopPull();
        args.Handled = true;
    }

    private void Open_Click(object sender, RoutedEventArgs args) => TryOpen(default, autoClose: false, playSound: true);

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

    private bool TryOpen(Vector2 offset, bool autoClose, double arrivalTime = -1, bool playSound = false)
    {
        if (!CanInteract || !_inViewport || Discovery is null || OverlayHost is not { IsLoaded: true } host) return false;
        if (ActiveSuggestion is not null) return true;
        if (_tracking) StopPull();
        _reveal.Stop();
        _pointerResult = autoClose;
        if (!autoClose) _overflowUnavailable = false;
        AdvanceSuggestion();
        if (ReferenceEquals(ResultParking.Content, ResultLayer)) ResultParking.Content = null;
        if (!host.Children.Contains(ResultLayer)) host.Children.Add(ResultLayer);
        ResultLayer.IsHitTestVisible = true;
        ResultCard.Visibility = Visibility.Visible;
        ShowScrim();
        UpdateCardSize();
        if (!_reduced)
        {
            var now = Time;
            _textStart = now;
            _arrivalOffset = BoundedSignalPoint(offset);
            if (arrivalTime < 0) arrivalTime = now;
            if (now - arrivalTime < 1.12)
            {
                _arrivalStart = arrivalTime;
                _arrivalSurface = CreateSurface(DrawArrival);
                ArrivalHost.Children.Add(_arrivalSurface);
                ResizeArrival();
            }
            RevealText(0);
        }
        ResultLayer.Visibility = Visibility.Visible;
        if (playSound && ActiveSuggestion is not null)
            PlaySuggestionSound(MusicSuggestionSoundCue.Arrive, autoClose ? 1 : 0.65f, center: !autoClose);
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
        if (_pointerResult && !HasAccessibilityClient()) Dismiss(playSound: true);
    }

    internal void Dismiss(bool playSound = false)
    {
        var wasOpen = ActiveSuggestion is not null;
        ActiveSuggestion = null;
        _autoClose.Stop();
        StopPull();
        StopArrival();
        FinishText();
        CloseOverflow();
        if (!CanInteract || !_inViewport)
        {
            FinishScrim();
            return;
        }

        if (!wasOpen) return;
        ResultLayer.IsHitTestVisible = false;
        ResultCard.Visibility = Visibility.Collapsed;
        HideScrim();
        if (playSound) PlaySuggestionSound(MusicSuggestionSoundCue.Dismiss, 0.58f, center: true);
        OpenButton.Focus(FocusState.Programmatic);
    }

    private void StopArrival()
    {
        _arrivalStart = -1;
        RemoveSurface(ref _arrivalSurface, ArrivalHost, DrawArrival);
    }

    private void FinishText()
    {
        _textStart = -1;
        RevealText(1.12);
    }

    private void Result_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        _pointerResult = false;
        _autoClose.Stop();
        if (args.Key is not (VirtualKey.GamepadB or VirtualKey.Escape) && args.OriginalKey != VirtualKey.GamepadB) return;
        Dismiss(playSound: true);
        args.Handled = true;
    }

    private void Next_Click(object sender, RoutedEventArgs args)
    {
        if (NextSuggestion()) PlaySuggestionSound(MusicSuggestionSoundCue.Next, 0.72f, center: true);
    }

    private void Scrim_Pressed(object sender, PointerRoutedEventArgs args)
    {
        Dismiss(playSound: true);
        args.Handled = true;
    }

    private void ResultShadow_Loaded(object sender, RoutedEventArgs args)
    {
        if (!ResultShadowHost.IsLoaded || _resultShadowVisual is not null) return;

        var compositor = ElementCompositionPreview.GetElementVisual(ResultShadowHost).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.Mask = ResultShadowMask.GetAlphaMask();
        shadow.Opacity = 0.20f;
        shadow.BlurRadius = 40;
        shadow.Offset = Vector3.Zero;

        var visual = compositor.CreateSpriteVisual();
        visual.RelativeSizeAdjustment = Vector2.One;
        visual.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(ResultShadowHost, visual);
        _resultShadowVisual = visual;
    }

    private void ResultShadow_Unloaded(object sender, RoutedEventArgs args)
    {
        if (ResultShadowHost.IsLoaded || _resultShadowVisual is not { } visual) return;

        _resultShadowVisual = null;
        ElementCompositionPreview.SetElementChildVisual(ResultShadowHost, null);
        using var shadow = (DropShadow)visual.Shadow;
        visual.Shadow = null;
        shadow.Mask = null;
        visual.Dispose();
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
