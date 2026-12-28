using Mizon.Windows.Shared.Input;
using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Composition;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using VirtualKey = Windows.System.VirtualKey;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicSuggestionWidget : UserControl
{
    private readonly UISettings _settings = new();
    private readonly DispatcherQueueHandler _renderFrame;
    private MusicCloudFrameCadence _frameCadence;
    private bool _rendering, _frameQueued;
    private readonly DispatcherQueueTimer _reveal;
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
    private CanvasDevice? _renderDevice;
    private MusicCloudActivity? _activity;
    private Window? _window;
    private XamlRoot? _root;
    private Pointer? _pointer;
    private Vector2 _press, _burstRest, _burstTip, _arrivalOffset;
    private Rect _arrivalBounds;
    private (double Left, double Top)? _stretchPosition;
    private Vector2? _pointerSpot;
    private MusicCloudTearGate _tearGate;
    private MusicSuggestionFeedback _feedback;
    private bool _inputFeedback, _rgbGesture;
    private float _pulseStrength;
    private double _pulseStart = -1;
    private double _lightingReleased = -1;
    private bool _tracking, _illuminated;
    private bool _wantStretch, _stretchReady;
    private CanvasControl? _pendingSurfaceSwap;
    private double _illumination = 0.42, _illuminationFrom = 0.42, _illuminationStart;
    private double _frameTime, _textStart = -1;
    private MusicSuggestionPull _pull;
    private MusicCloudSpring _spring;
    private double _burstStart = -1, _arrivalStart = -1;
    private int _grabbed = -1;
    private bool _loaded, _inViewport, _windowActive = true;
    private bool _viewportRefreshQueued;
    private bool _reduced;

    public MusicSuggestionWidget()
    {
        InitializeComponent();
        ResultHeader.RenderTransform = _headerOffset;
        TrackTitle.RenderTransform = _titleOffset;
        TrackDetails.RenderTransform = _detailsOffset;
        _renderFrame = RenderFrame;
        _reveal = DispatcherQueue.CreateTimer();
        _reveal.IsRepeating = false;
        _reveal.Tick += (_, _) => OpenAfterTear();
        _holdFeedback = DispatcherQueue.CreateTimer();
        _holdFeedback.Interval = TimeSpan.FromMilliseconds(40);
        _holdFeedback.Tick += HoldFeedback_Tick;
    }

    public LocalizationService Localization => LocalizationService.Current;
    internal Grid? OverlayHost { get; set; }
    internal StartSuggestionWindow? Desktop { get; set; }
    internal bool OpenFromStart()
    {
        if (_tracking && _burstStart >= 0)
        {
            CompletePull(_startRelease);
            return _reveal.IsRunning || IsSuggestionOpen;
        }
        return TryOpen(default, fromPull: false, playSound: true);
    }
    internal ScrollViewer? PresentationViewport { get; set; }
    internal RgbMusicLightingService? Lighting { get; set; }

    private bool CanInteract => _preview || (_loaded && _windowActive && _root?.IsHostVisible == true);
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
        _reduced = !_settings.AnimationsEnabled;
        _root = XamlRoot;
        _window = Desktop ?? App.MainMizonWindow;
        _windowActive = Desktop is not null || AuthGamepadNavigation.IsForeground(_window);
        if (_root is not null) _root.Changed += Root_Changed;
        if (_window is not null) _window.Activated += Window_Activated;
        if (OverlayHost is { } host) host.SizeChanged += Overlay_SizeChanged;
        _settings.AnimationsEnabledChanged += Animations_Changed;
        Localization.PropertyChanged += Localization_Changed;
        if (Desktop is not null) _inViewport = true;
        UpdateClock();
        QueueViewportRefresh();
        UpdatePlaybackTimer();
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
        PauseInteraction();
        UpdateClock();
    }

    private void Widget_ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (!_loaded) return;
        var view = args.EffectiveViewport;
        SetViewportVisibility(view.Width > 0 && view.Height > 0 &&
            view.Contains(new Point(ActualWidth / 2, ActualHeight / 2)));
    }

    internal void QueueViewportRefresh()
    {
        if (!_loaded || _viewportRefreshQueued) return;
        _viewportRefreshQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _viewportRefreshQueued = false;
            RefreshViewport();
        });
    }

    private void RefreshViewport()
    {
        // A retained page can reattach with an identical effective viewport.
        // Recompute from the current scroll host even if XAML sends no change.
        if (!_loaded || PresentationViewport is not { IsLoaded: true } viewport ||
            _root is null || !ReferenceEquals(_root, viewport.XamlRoot) ||
            ActualWidth <= 0 || ActualHeight <= 0 || viewport.ViewportWidth <= 0 || viewport.ViewportHeight <= 0) return;
        var center = TransformToVisual(viewport).TransformPoint(new Point(ActualWidth / 2, ActualHeight / 2));
        SetViewportVisibility(center.X >= 0 && center.X <= viewport.ViewportWidth &&
            center.Y >= 0 && center.Y <= viewport.ViewportHeight);
    }

    private void SetViewportVisibility(bool visible)
    {
        if (_inViewport == visible) return;
        _inViewport = visible;
        if (!visible) FinishCloudGesture();
        UpdateClock();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_windowActive) PauseInteraction();
        else QueueViewportRefresh();
        UpdateClock();
        UpdatePlaybackTimer();
    }

    private void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!sender.IsHostVisible) PauseInteraction();
        else QueueViewportRefresh();
        UpdateClock();
        UpdatePlaybackTimer();
    }

    private void PauseInteraction()
    {
        CancelWaveformPreview();
        StopSongTransitions();
        FinishCloudGesture();
        _sound?.Suspend();
        UpdatePlaybackTimer();
    }

    private void FinishCloudGesture()
    {
        StopPull();
        StopArrival();
        FinishText();
        FinishScrim();
    }

    private void Theme_Changed(FrameworkElement sender, object args)
    {
        _quietSurface?.Invalidate();
        _stretchSurface?.Invalidate();
        _arrivalSurface?.Invalidate();
        _overflowSurface?.Invalidate();
        _compactWaveform?.Invalidate();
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
        StopSongTransitions();
        UpdateClock();
        if (open && _reduced) TryOpen(offset.GetValueOrDefault(), fromPull: true);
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
            var now = Time;
            Project(now, _spring.At(now).Offset);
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
            _renderDevice = null;
            _activity = null;
        }

        UpdateOverflow(_burstStart >= 0);
        UpdateRendering();
    }

    private void UpdateRendering()
    {
        var active = !_preview && _inViewport && CanInteract && (!_reduced || _rgbGesture || _tearGate.IsTracking);
        if (_rendering == active) return;
        _rendering = active;
        _frameCadence = default;
        if (active) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object args)
    {
        if (!_rendering) return;
        // The tear gate must see every display sample, even with reduced motion
        // or a refresh rate above the simulation rate.
        if (_tearGate.IsTracking) SamplePull(Time);
        if (_frameQueued || (_reduced && !_rgbGesture)) return;
        var presentation = args is RenderingEventArgs frame ? frame.RenderingTime.TotalSeconds : 0;
        if (presentation <= 0) presentation = MonotonicTime;
        if (!_frameCadence.TrySchedule(presentation)) return;

        // CanvasControl also consumes Rendering. Invalidate after its pending
        // Draw callbacks have run, regardless of subscription order.
        _frameQueued = DispatcherQueue.TryEnqueue(_renderFrame);
    }

    private void RenderFrame()
    {
        _frameQueued = false;
        if (!_rendering || (_reduced && !_rgbGesture)) return;
        AdvanceFrame(Time);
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
        var device = canvas.Device;
        if (ReferenceEquals(device, _renderDevice) && _renderer is not null) return;
        _renderer?.Dispose();
        _renderer = new(device);
        _renderDevice = device;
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
        if (!IsSuggestionOpen || _arrivalStart < 0 || ResultCard.ActualWidth <= 0) return;
        var card = ResultCard.TransformToVisual(ArrivalHost).TransformBounds(new(0, 0, ResultCard.ActualWidth, ResultCard.ActualHeight));
        var center = CenterIn(ArrivalHost);
        var drawing = args.DrawingSession;
        drawing.Transform = Matrix3x2.CreateTranslation(-(float)_arrivalBounds.X, -(float)_arrivalBounds.Y);
        _renderer?.DrawArrival(drawing, center, center + _arrivalOffset, card, ArrivalAge, IsDark);
    }

    private void Project(double now, Vector2 offset)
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
        Span<Vector3> rests = stackalloc Vector3[MusicCloudProjection.Count];
        var motion = activity.Motion;
        var computedRests = motion.Advance(now, age is > 0 and < MusicSuggestionPull.CollapseSeconds ? 1 : _pull.Strength,
            offset, rests);
        MusicCloudProjection.Project(_dots, now, _grabbed, offset, age, motion, computedRests ? rests : default);
        activity.Advance(now, age, _burstRest, _burstTip,
            _pointerSpot is { } pointer ? BoundedSignalPoint(pointer) : null, _dots);
    }

    private void AdvanceFrame(double now)
    {
        var spring = _spring.At(now);
        Project(now, spring.Offset);
        var bursting = !_reduced && _burstStart >= 0 && now - _burstStart < MusicSuggestionPull.ExpandedSeconds;
        var tension = _activity?.Motion.Tension ?? 0;
        var returning = _activity?.Motion.IsReturning(now) == true;
        var moving = !_reduced && (_tracking || bursting || returning || spring.Offset.LengthSquared() > 0.25f * 0.25f);
        var previousOpacity = _illumination;
        var opacity = UpdateIllumination(now, _tracking || bursting || tension > 0.01);
        if (_rgbGesture) UpdateCloudLighting(now, (float)opacity, (float)tension, spring.Offset);
        if (_tracking) UpdateSuggestionSound(now, spring);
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
            var width = _stretchSurface.Width;
            if (double.IsFinite(width)) side = Math.Max(side, width);
            if (width != side) _stretchSurface.Width = _stretchSurface.Height = side;
            var center = CenterIn(host);
            var position = (Left: center.X - side / 2, Top: center.Y - side / 2);
            if (_stretchPosition != position)
            {
                Canvas.SetLeft(_stretchSurface, position.Left);
                Canvas.SetTop(_stretchSurface, position.Top);
                _stretchPosition = position;
            }
            if (_stretchReady && previousOpacity != opacity) _stretchSurface.Opacity = opacity;
            _stretchSurface.Invalidate();
        }
        if (!_wantStretch || !_stretchReady)
        {
            if (_quietSurface is { } quiet)
            {
                if (previousOpacity != opacity || _stretchReady) quiet.Opacity = opacity;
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
            else
            {
                ResizeArrival();
                _arrivalSurface?.Invalidate();
            }
        }
        AdvanceScrim(now);
        UpdateOverflow(bursting);
        if (_reduced && !_rgbGesture) UpdateRendering();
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
        _stretchPosition = null;
        _pendingSurfaceSwap = null;
        RemoveSurface(ref _stretchSurface, _stretchHost, DrawStretch);
        OverlayHost?.Children.Remove(_stretchHost);
        SignalHost.Opacity = 1;
    }

    private void Pull_Pressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(OpenButton);
        if (!CanInteract || !_inViewport || IsSuggestionOpen || _pointer is not null ||
            !PointerContact.IsPrimaryContact(point)) return;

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
        UpdateRendering();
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

    private void SamplePull(double time)
    {
        if (!CanInteract || !_tracking || IsSuggestionOpen || _burstStart >= 0 || !_tearGate.TrySample(time))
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
        if (_reduced && !_rgbGesture) UpdateRendering();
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
        _tearGate.End();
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
        UpdateRendering();
        if (_reduced && _quietSurface is { } quiet)
        {
            quiet.Opacity = 0.42;
            quiet.Invalidate();
        }
    }

    private void OpenAfterTear() => TryOpen(_pointerSpot.GetValueOrDefault(), fromPull: true,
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
        _tearGate.End();
        StopPending();
        _grabbed = -1;
        _pointerSpot = null;
        _activity?.Reset();
        RemoveStretch();
        CloseOverflow();
        if (_quietSurface is { } quiet) quiet.Opacity = 0.42;
        UpdateRendering();
    }

    private void Widget_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (!_tracking || (args.Key is not (VirtualKey.Escape or VirtualKey.GamepadB)
            && args.OriginalKey != VirtualKey.GamepadB)) return;
        StopPull();
        args.Handled = true;
    }

    private void Open_Click(object sender, RoutedEventArgs args) => TryOpen(default, fromPull: false, playSound: true);

    internal async Task<bool> RevealAndOpenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CanInteract) return false;
        if (!_inViewport) RefreshViewport();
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
        if (!TryOpen(default, fromPull: false, token: token)) return false;
        return _suggestionRequest is { } pending ? await pending.WaitAsync(token) : ActiveSuggestion is not null;
    }

    private bool TryOpen(Vector2 offset, bool fromPull, double arrivalTime = -1, bool playSound = false,
        CancellationToken token = default)
    {
        if (!CanInteract || !_inViewport || _suggestionApi is null || OverlayHost is not { IsLoaded: true } host) return false;
        if (IsSuggestionOpen) return true;
        Desktop?.Expand();
        if (_tracking) StopPull();
        _reveal.Stop();
        _resultLifetime = new CancellationTokenSource();
        if (!fromPull) _overflowUnavailable = false;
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
        if (playSound)
            PlaySuggestionSound(MusicSuggestionSoundCue.Arrive, fromPull ? 1 : 0.65f, center: !fromPull);
        _ = NextSuggestionAsync(token);
        UpdatePlaybackTimer();
        if (!CloseButton.Focus(FocusState.Programmatic))
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsSuggestionOpen) CloseButton.Focus(FocusState.Programmatic);
            });
        return true;
    }

    internal bool CloseSuggestion() => CloseResult(leavingPage: false);

    internal void LeavePage() => CloseResult(leavingPage: true);

    private bool CloseResult(bool leavingPage)
    {
        var lifetime = _resultLifetime;
        _resultLifetime = null;
        _suggestionRequest = null;
        IsSuggestionLoading = HasSuggestionError = false;
        _suggestionMessage = null;
        _playbackTimer?.Stop();
        lifetime?.Cancel();
        ClearSuggestion();
        lifetime?.Dispose();
        StopArrival();
        FinishText();
        if (leavingPage || !CanInteract || !_inViewport)
        {
            StopPull();
            FinishScrim();
            return lifetime is not null;
        }

        if (lifetime is null) return false;
        // The released cloud is still visible through the fading scrim.
        // Let it finish settling on the same timeline after the card closes.
        ResultLayer.IsHitTestVisible = false;
        ResultCard.Visibility = Visibility.Collapsed;
        HideScrim();
        OpenButton.Focus(FocusState.Programmatic);
        return true;
    }

    private void StopArrival()
    {
        _arrivalStart = -1;
        _arrivalBounds = default;
        RemoveSurface(ref _arrivalSurface, ArrivalHost, DrawArrival);
    }

    private void FinishText()
    {
        _textStart = -1;
        RevealText(1.12);
    }

    private void Result_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (TryHandleWaveformController(args))
        {
            args.Handled = true;
            return;
        }
        if (args.Key is not (VirtualKey.GamepadB or VirtualKey.Escape) && args.OriginalKey != VirtualKey.GamepadB) return;
        CancelWaveformPreview();
        UpdatePlaybackPresentation();
        CloseButton.Focus(FocusState.Keyboard);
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
        QueueViewportRefresh();
        if (!IsSuggestionOpen) return;
        UpdateCardSize();
        ResizeArrival();
    }

    private void UpdateCardSize()
    {
        if (Desktop is { } desktop)
        {
            desktop.PositionCard(ResultCard);
            return;
        }
        if (OverlayHost is { } host) ResultCard.Width = Math.Clamp(host.ActualWidth - 32, 0, 372);
    }

    // Both sides of the page clip must sample the same part of a moving strand.
    private double ArrivalAge => Math.Max(0, _frameTime - _arrivalStart);

    private void ResizeArrival()
    {
        if (_arrivalSurface is not { } canvas || OverlayHost is not { } host) return;
        // The result is centered. Until it has a measured height, keep the full
        // vertical extent. Subsequent frames need only the tiles around the paths.
        var width = host.ActualWidth;
        var height = host.ActualHeight;
        var cardWidth = Math.Max(ResultCard.Width, ResultCard.ActualWidth);
        var cardHeight = ResultCard.ActualHeight;
        if (cardHeight <= 0) cardHeight = height;
        var center = CenterIn(host);
        var end = center + _arrivalOffset;
        var card = Desktop is not null && ResultCard.IsLoaded && ResultCard.ActualHeight > 0
            ? ResultCard.TransformToVisual(host).TransformBounds(new Rect(0, 0, ResultCard.ActualWidth, ResultCard.ActualHeight))
            : new Rect((width - cardWidth) / 2, (height - cardHeight) / 2, cardWidth, cardHeight);
        var bounds = MusicSuggestionSignal.ArrivalBounds(center, end, card, width, height);
        if (_arrivalBounds.Equals(bounds)) return;
        _arrivalBounds = bounds;
        Canvas.SetLeft(canvas, bounds.X);
        Canvas.SetTop(canvas, bounds.Y);
        canvas.Width = bounds.Width;
        canvas.Height = bounds.Height;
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

}
