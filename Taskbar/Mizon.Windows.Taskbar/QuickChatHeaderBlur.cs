using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Taskbar;

// The window already supplies desktop acrylic. Sample only the in-app layer
// behind the header so the history blurs without a second opaque acrylic tint.
internal sealed class QuickChatHeaderBlur : IDisposable
{
    private readonly FrameworkElement _host, _fallback, _history;
    private readonly AccessibilitySettings _accessibility = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;
    private CompositionVisualSurface? _surface;
    private CompositionSurfaceBrush? _source;
    private CompositionEffectBrush? _blur;
    private SpriteVisual? _visual;
    private bool _disposed;

    internal QuickChatHeaderBlur(FrameworkElement host, FrameworkElement fallback, FrameworkElement history)
    {
        _host = host;
        _fallback = fallback;
        _history = history;
        _host.SizeChanged += Resize;
        _queue = host.DispatcherQueue;
        try { QuickChatMotion.Settings.AdvancedEffectsEnabledChanged += SettingsChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat transparency notifications unavailable ({e.HResult:X8})."); }
        try { _accessibility.HighContrastChanged += ContrastChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat contrast notifications unavailable ({e.HResult:X8})."); }
        Update();
    }

    private void SettingsChanged(UISettings sender, object args) => _queue.TryEnqueue(Update);
    private void ContrastChanged(AccessibilitySettings sender, object args) => _queue.TryEnqueue(Update);

    private void Resize(object sender, SizeChangedEventArgs args) => Update();

    private void Update()
    {
        if (_disposed) return;
        try
        {
            var size = _host.ActualSize;
            if (size.X <= 0 || size.Y <= 0 || !QuickChatMotion.Settings.AdvancedEffectsEnabled || _accessibility.HighContrast)
            {
                Release();
                return;
            }
            if (_surface is not null)
            {
                _surface.SourceSize = size;
                return;
            }
            var compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
            using var effect = new GaussianBlurEffect
            {
                Source = new CompositionEffectSourceParameter("history"),
                BlurAmount = 7f,
                BorderMode = EffectBorderMode.Hard
            };
            using var factory = compositor.CreateEffectFactory(effect);
            // Never sample the header's output. Composition tracks the scrolling
            // child directly, including inertial scrolling between UI frames.
            _surface = compositor.CreateVisualSurface();
            _surface.SourceSize = size;
            _surface.SourceVisual = ElementCompositionPreview.GetElementVisual(_history);
            _source = compositor.CreateSurfaceBrush(_surface);
            _blur = factory.CreateBrush();
            _blur.SetSourceParameter("history", _source);
            _visual = compositor.CreateSpriteVisual();
            _visual.RelativeSizeAdjustment = Vector2.One;
            _visual.Brush = _blur;
            ElementCompositionPreview.SetElementChildVisual(_host, _visual);
            _fallback.Visibility = Visibility.Collapsed;
        }
        catch (Exception e)
        {
            Release();
            TaskbarPaths.Log($"Chat header blur unavailable ({e.HResult:X8}).");
        }
    }

    private void Release()
    {
        _fallback.Visibility = Visibility.Visible;
        if (_visual is not null) ElementCompositionPreview.SetElementChildVisual(_host, null);
        _visual?.Dispose();
        _visual = null;
        _blur?.Dispose();
        _blur = null;
        _source?.Dispose();
        _source = null;
        if (_surface is not null) _surface.SourceVisual = null;
        _surface?.Dispose();
        _surface = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.SizeChanged -= Resize;
        try { QuickChatMotion.Settings.AdvancedEffectsEnabledChanged -= SettingsChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat transparency cleanup ({e.HResult:X8})."); }
        try { _accessibility.HighContrastChanged -= ContrastChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat contrast cleanup ({e.HResult:X8})."); }
        Release();
    }
}
