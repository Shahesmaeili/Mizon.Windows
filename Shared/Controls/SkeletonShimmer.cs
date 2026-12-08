// The sweep's geometry, colors and timing follow CommunityToolkit Labs Shimmer.
// See SkeletonShimmer.LICENSE.txt for the upstream attribution.
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shared.Composition;
using Microsoft.UI.Composition;
using Microsoft.UI.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Shared.Controls;

/// <summary>Adds the shared shimmer to an existing skeleton border or vector shape.</summary>
public static partial class SkeletonShimmer
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SkeletonShimmer), new PropertyMetadata(false, OnEnabledChanged));

    private static readonly ConditionalWeakTable<FrameworkElement, Attachment> Attachments = new();
    private static readonly ConditionalWeakTable<Compositor, Sweeps> SharedSweeps = new();
    private static readonly UISettings Motion = new();
    private static AccessibilitySettings? _accessibility;

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) => target.SetValue(IsEnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element || element is not (Border or Shape)) return;
        if (args.NewValue is true)
            Attachments.GetValue(element, static target => new Attachment(target));
        else if (Attachments.TryGetValue(element, out var attachment))
        {
            attachment.Dispose();
            Attachments.Remove(element);
        }
    }

    private sealed class Attachment : IDisposable
    {
        private readonly FrameworkElement _element;
        private readonly List<(UIElement Element, long Token)> _visibility = [];
        private XamlRoot? _root;
        private ThemeSettings? _windowTheme;
        private Rect _viewport;
        private bool _inViewport, _needsLayoutViewport, _queued, _nativeUnavailable;
        private bool _attached;
        private Sweeps? _sweeps;
        private Sweep? _sweep;
        private Visual? _layer;
        private CompositionRoundedRectangleGeometry? _geometry;
        private CompositionSpriteShape? _roundedShape;
        private CompositionMaskBrush? _mask;
        private bool _installed;

        internal Attachment(FrameworkElement element)
        {
            _element = element;
            element.Loaded += Loaded;
            element.Unloaded += Unloaded;
            Attach();
        }

        private void Loaded(object sender, RoutedEventArgs args) => Attach();
        private void Unloaded(object sender, RoutedEventArgs args)
        {
            if (_element.XamlRoot is { } root && IsInTree(root)) return;
            Detach();
        }

        private bool IsInTree(XamlRoot root)
        {
            var content = root.Content;
            for (DependencyObject? node = _element; node is not null; node = VisualTreeHelper.GetParent(node))
                if (ReferenceEquals(node, content)) return true;
            return false;
        }

        private void Attach()
        {
            if (_element.XamlRoot is not { } root || !IsInTree(root)) return;
            if (_attached && ReferenceEquals(_root, root))
            {
                ObserveVisibility();
                _needsLayoutViewport = true;
                QueueRefresh();
                return;
            }
            Detach();
            _attached = true;
            _needsLayoutViewport = true;
            _root = root;
            root.Changed += RootChanged;
            _element.EffectiveViewportChanged += ViewportChanged;
            _element.SizeChanged += SizeChanged;
            _element.ActualThemeChanged += ActualThemeChanged;
            Motion.AnimationsEnabledChanged += MotionChanged;
            _windowTheme = ObserveTheme(root);
            ObserveVisibility();
            QueueRefresh();
        }

        private void ObserveVisibility()
        {
            ClearVisibility();
            // WinUI does not always raise a new viewport event when an ancestor
            // collapses. Stop the effect immediately when a loading surface hides.
            for (DependencyObject? node = _element; node is UIElement element; node = VisualTreeHelper.GetParent(node))
                _visibility.Add((element, element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, VisibilityChanged)));
        }

        private void ClearVisibility()
        {
            foreach (var (element, token) in _visibility)
                element.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            _visibility.Clear();
        }

        private ThemeSettings? ObserveTheme(XamlRoot root)
        {
            try
            {
                if (root.ContentIslandEnvironment is not { AppWindowId.Value: > 0 } environment) return null;
                var theme = ThemeSettings.CreateForWindowId(environment.AppWindowId);
                theme.Changed += WindowThemeChanged;
                return theme;
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException) { return null; }
        }

        private bool HighContrast()
        {
            try { return _windowTheme?.HighContrast ?? (_accessibility ??= new()).HighContrast; }
            catch (COMException) { return true; }
        }

        private void VisibilityChanged(DependencyObject sender, DependencyProperty property)
        {
            _needsLayoutViewport = true;
            QueueRefresh();
        }
        private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => QueueRefresh();
        private void ActualThemeChanged(FrameworkElement sender, object args) => QueueRefresh();
        private void WindowThemeChanged(ThemeSettings sender, object args) => RequestRefresh();
        private void MotionChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) => RequestRefresh();

        private void RequestRefresh() => _element.DispatcherQueue.TryEnqueue(QueueRefresh);

        private void ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
        {
            _viewport = args.EffectiveViewport;
            UpdateViewport();
        }

        private void SizeChanged(object sender, SizeChangedEventArgs args)
        {
            ResizeGeometry();
            if (_needsLayoutViewport) QueueRefresh();
            else UpdateViewport();
        }

        private void UpdateViewport()
        {
            var visible = _viewport.Width > 0 && _viewport.Height > 0 &&
                _viewport.Right > 0 && _viewport.Bottom > 0 &&
                _viewport.Left < _element.ActualWidth && _viewport.Top < _element.ActualHeight;
            if (_inViewport == visible && !_needsLayoutViewport) return;
            _inViewport = visible;
            QueueRefresh();
        }

        private void QueueRefresh()
        {
            if (!_attached || _queued) return;
            _queued = _element.DispatcherQueue.TryEnqueue(Refresh);
        }

        private void Refresh()
        {
            _queued = false;
            if (!_attached || _root?.IsHostVisible != true || !ReferenceEquals(_element.XamlRoot, _root) ||
                !Motion.AnimationsEnabled || HighContrast())
            {
                ReleaseLayer();
                return;
            }
            foreach (var (element, _) in _visibility)
            {
                if (element.Visibility == Visibility.Visible) continue;
                ReleaseLayer();
                return;
            }

            if (_needsLayoutViewport)
            {
                _inViewport = IsVisibleInLayout();
                _needsLayoutViewport = _element.ActualWidth <= 0 || _element.ActualHeight <= 0;
            }
            if (!_inViewport)
            {
                ReleaseLayer();
                return;
            }

            var light = _element.ActualTheme == ElementTheme.Light;
            if (_nativeUnavailable || _sweep?.Light == light) return;
            ReleaseLayer();
            try { CreateLayer(light); }
            catch (Exception error) when (error is COMException or InvalidOperationException)
            {
                ReleaseLayer();
                _nativeUnavailable = true;
                AppLog.Information($"Skeleton shimmer could not be attached ({error.HResult:X8}).");
            }
        }

        // A reparent or a newly visible ancestor can retain the prior viewport
        // without sending a new EffectiveViewportChanged event.
        private bool IsVisibleInLayout()
        {
            var width = _element.ActualWidth;
            var height = _element.ActualHeight;
            if (width <= 0 || height <= 0 || _root is not { } root) return false;
            var local = new Rect(0, 0, width, height);
            try
            {
                if (!Intersects(_element.TransformToVisual(null).TransformBounds(local), root.Size.Width, root.Size.Height))
                    return false;
                foreach (var (ancestor, _) in _visibility)
                {
                    if (ancestor is ScrollViewer viewport &&
                        !Intersects(_element.TransformToVisual(viewport).TransformBounds(local),
                            viewport.ActualWidth, viewport.ActualHeight)) return false;
                }
                return true;
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException) { return false; }
        }

        private static bool Intersects(Rect bounds, double width, double height) =>
            bounds.Width > 0 && bounds.Height > 0 && bounds.Right > 0 && bounds.Bottom > 0 &&
            bounds.Left < width && bounds.Top < height;

        private void CreateLayer(bool light)
        {
            if (ElementCompositionPreview.GetElementChildVisual(_element) is not null) return;
            var compositor = ElementCompositionPreview.GetElementVisual(_element).Compositor;
            _sweeps = SharedSweeps.GetValue(compositor, static source => new Sweeps(source));
            _sweep = _sweeps.Rent(light);

            if (_element is Border)
            {
                _geometry = compositor.CreateRoundedRectangleGeometry();
                ResizeGeometry();
                _roundedShape = compositor.CreateSpriteShape(_geometry);
                _roundedShape.FillBrush = _sweep.Brush;
                var visual = compositor.CreateShapeVisual();
                _layer = visual;
                visual.Shapes.Add(_roundedShape);
            }
            else if (_element is Shape shape)
            {
                // The mask keeps the original outline and stroke thickness.
                _mask = compositor.CreateMaskBrush();
                _mask.Mask = shape.GetAlphaMask();
                _mask.Source = _sweep.Brush;
                var visual = compositor.CreateSpriteVisual();
                _layer = visual;
                visual.Brush = _mask;
            }

            _layer!.RelativeSizeAdjustment = Vector2.One;
            ElementCompositionPreview.SetElementChildVisual(_element, _layer);
            _installed = true;
        }

        private void ResizeGeometry()
        {
            if (_geometry is null || _element is not Border border) return;
            var size = new Vector2((float)border.ActualWidth, (float)border.ActualHeight);
            _geometry.Size = size;
            _geometry.CornerRadius = new Vector2(Math.Clamp((float)border.CornerRadius.TopLeft, 0, Math.Min(size.X, size.Y) / 2));
        }

        private void ReleaseLayer()
        {
            if (_installed)
            {
                _installed = false;
                if (ReferenceEquals(ElementCompositionPreview.GetElementChildVisual(_element), _layer))
                    ElementCompositionPreview.SetElementChildVisual(_element, null);
            }
            _layer?.Dispose();
            _layer = null;
            _roundedShape?.Dispose();
            _roundedShape = null;
            _geometry?.Dispose();
            _geometry = null;
            _mask?.Dispose();
            _mask = null;
            if (_sweep is not null) _sweeps!.Return(_sweep);
            _sweep = null;
            _sweeps = null;
        }

        private void Detach()
        {
            if (!_attached) return;
            _attached = false;
            _inViewport = false;
            _viewport = default;
            _nativeUnavailable = false;
            _element.EffectiveViewportChanged -= ViewportChanged;
            _element.SizeChanged -= SizeChanged;
            _element.ActualThemeChanged -= ActualThemeChanged;
            Motion.AnimationsEnabledChanged -= MotionChanged;
            _root!.Changed -= RootChanged;
            _root = null;
            if (_windowTheme is not null) _windowTheme.Changed -= WindowThemeChanged;
            _windowTheme = null;
            ClearVisibility();
            ReleaseLayer();
        }

        public void Dispose()
        {
            _element.Loaded -= Loaded;
            _element.Unloaded -= Unloaded;
            Detach();
        }
    }

    private sealed class Sweeps(Compositor compositor)
    {
        private Sweep? _dark, _light;

        internal Sweep Rent(bool light)
        {
            ref var slot = ref (light ? ref _light : ref _dark);
            slot ??= new Sweep(compositor, light);
            slot.Users++;
            return slot;
        }

        internal void Return(Sweep sweep)
        {
            if (--sweep.Users != 0) return;
            if (sweep.Light) _light = null;
            else _dark = null;
            sweep.Dispose();
        }
    }

    private sealed class Sweep : IDisposable
    {
        private const float Travel = 7.92f;
        private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(1600);
        private readonly CompositionColorGradientStop[] _stops;

        internal Sweep(Compositor compositor, bool light)
        {
            Light = light;
            Brush = compositor.CreateLinearGradientBrush();
            Brush.StartPoint = new Vector2(-Travel, 0);
            Brush.EndPoint = new Vector2(1, 0);
            var outer = light ? Color.FromArgb(13, 0, 0, 0) : Color.FromArgb(15, 255, 255, 255);
            var inner = light ? Color.FromArgb(7, 0, 0, 0) : Color.FromArgb(8, 255, 255, 255);
            _stops =
            [
                compositor.CreateColorGradientStop(.273f, outer),
                compositor.CreateColorGradientStop(.436f, inner),
                compositor.CreateColorGradientStop(.482f, inner),
                compositor.CreateColorGradientStop(.643f, outer)
            ];
            foreach (var stop in _stops) Brush.ColorStops.Add(stop);

            Animate(compositor, nameof(CompositionLinearGradientBrush.StartPoint), Brush.StartPoint, Vector2.Zero);
            Animate(compositor, nameof(CompositionLinearGradientBrush.EndPoint), Brush.EndPoint, new Vector2(Travel, 1));
        }

        internal CompositionLinearGradientBrush Brush { get; }
        internal bool Light { get; }
        internal int Users { get; set; }

        private void Animate(Compositor compositor, string property, Vector2 from, Vector2 to)
        {
            using var animation = compositor.CreateVector2KeyFrameAnimation();
            animation.Duration = Duration;
            animation.IterationBehavior = AnimationIterationBehavior.Forever;
            animation.InsertKeyFrame(0, from);
            animation.InsertKeyFrame(1, to);
            Brush.StartAnimation(property, animation);
        }

        public void Dispose()
        {
            Brush.StopAnimation(nameof(CompositionLinearGradientBrush.StartPoint));
            Brush.StopAnimation(nameof(CompositionLinearGradientBrush.EndPoint));
            Brush.ColorStops.Clear();
            foreach (var stop in _stops) stop.Dispose();
            Brush.Dispose();
        }
    }
}
