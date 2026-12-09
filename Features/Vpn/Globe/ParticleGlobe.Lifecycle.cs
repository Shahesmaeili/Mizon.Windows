using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Numerics;

namespace Mizon.Windows.Features.Vpn.Globe;

public sealed partial class ParticleGlobe
{
    private const string PartCanvasHost = "PART_CanvasHost";
    private Grid? _canvasHost;
    private XamlRoot? _hostRoot;
    private long _visibilityRegistration;
    private volatile bool _animate = true;

    public bool IsAnimationEnabled
    {
        get => (bool)GetValue(IsAnimationEnabledProperty);
        set => SetValue(IsAnimationEnabledProperty, value);
    }

    public static readonly DependencyProperty IsAnimationEnabledProperty =
        DependencyProperty.Register(nameof(IsAnimationEnabled), typeof(bool), typeof(ParticleGlobe),
            new PropertyMetadata(true, static (sender, _) => ((ParticleGlobe)sender).UpdateCanvas()));

    private void GlobeLoaded(object sender, RoutedEventArgs e)
    {
        _hostRoot = XamlRoot;
        if (_hostRoot is not null) _hostRoot.Changed += HostRootChanged;
        _visibilityRegistration = RegisterPropertyChangedCallback(VisibilityProperty, GlobeVisibilityChanged);
        SyncSettings();
        UpdateCanvas();
    }

    private void GlobeUnloaded(object sender, RoutedEventArgs e)
    {
        UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityRegistration);
        if (_hostRoot is not null) _hostRoot.Changed -= HostRootChanged;
        _hostRoot = null;
        ReleasePointerCaptures();
        _pressed = false;
        EndDrag(null);
        DetachCanvas();
    }

    private void HostRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateCanvas();
    private void GlobeVisibilityChanged(DependencyObject sender, DependencyProperty property) => UpdateCanvas();

    private void UpdateCanvas()
    {
        _animate = IsAnimationEnabled;
        _flyOnSelect = _animate && IsFlyToOnSelectEnabled;
        if (!IsLoaded || Visibility != Visibility.Visible)
        {
            DetachCanvas();
            return;
        }

        var hostVisible = _hostRoot?.IsHostVisible != false;
        if (_canvas is null && hostVisible && _canvasHost is { } host)
        {
            var renderer = _canvas = new CanvasAnimatedControl { ClearColor = Colors.Transparent, Paused = !_animate };
            renderer.CreateResources += OnCreateResources;
            renderer.Update += OnUpdate;
            renderer.Draw += OnDraw;
            host.Children.Add(renderer);
        }
        if (_canvas is not { } canvas) return;
        canvas.Paused = !hostVisible || !_animate;
        InvalidateStillFrame();
    }

    protected override void OnApplyTemplate()
    {
        DetachCanvas();
        base.OnApplyTemplate();
        _canvasHost = GetTemplateChild(PartCanvasHost) as Grid;
        SyncSettings();
        UpdateCanvas();
    }

    private void DetachCanvas()
    {
        if (_canvas is not { } canvas) return;
        _canvas = null;
        canvas.Paused = true;
        canvas.CreateResources -= OnCreateResources;
        canvas.Update -= OnUpdate;
        canvas.Draw -= OnDraw;
        canvas.RemoveFromVisualTree();
        ReleaseDrawingResources();
    }

    private void InvalidateStillFrame()
    {
        if (!_animate && IsLoaded && _hostRoot?.IsHostVisible != false)
            _canvas?.Invalidate();
    }

    private void PrepareStillFrame()
    {
        if (_needsRebuild) Rebuild();
        lock (_inputLock)
        {
            _yaw += _pendingYaw;
            _pitch = Math.Clamp(_pitch + _pendingPitch, -1.1f, 1.1f);
            _pendingYaw = _pendingPitch = _velYaw = 0f;
            _zoom = _zoomTarget;
        }
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !_interactive) return;

        var step = GlobeKeyboardInput.Resolve(e.OriginalKey, IsFocusEngaged);
        if (step == default) return;
        lock (_inputLock)
        {
            _pendingYaw += step.Yaw;
            _pendingPitch += step.Pitch;
            _zoomTarget = Math.Clamp(_zoomTarget * step.Zoom, MinZoom, MaxZoom);
            _velYaw = 0f;
            if (step.Select)
            {
                _clickPos = new Vector2((float)ActualWidth / 2f, (float)ActualHeight / 2f);
                _clickPending = true;
            }
        }
        InvalidateStillFrame();
        e.Handled = true;
    }
}
