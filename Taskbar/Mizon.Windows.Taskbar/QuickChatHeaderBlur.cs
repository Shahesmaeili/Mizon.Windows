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
    private readonly FrameworkElement _host, _fallback;
    private readonly AccessibilitySettings _accessibility = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;
    private CompositionBackdropBrush? _source;
    private CompositionEffectBrush? _blur;
    private SpriteVisual? _visual;
    private bool _disposed;

    internal QuickChatHeaderBlur(FrameworkElement host, FrameworkElement fallback)
    {
        _host = host;
        _fallback = fallback;
        _queue = host.DispatcherQueue;
        try { QuickChatMotion.Settings.AdvancedEffectsEnabledChanged += SettingsChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat transparency notifications unavailable ({e.HResult:X8})."); }
        try { _accessibility.HighContrastChanged += ContrastChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat contrast notifications unavailable ({e.HResult:X8})."); }
        Update();
    }

    private void SettingsChanged(UISettings sender, object args) => _queue.TryEnqueue(Update);
    private void ContrastChanged(AccessibilitySettings sender, object args) => _queue.TryEnqueue(Update);

    private void Update()
    {
        if (_disposed) return;
        try
        {
            if (!QuickChatMotion.Settings.AdvancedEffectsEnabled || _accessibility.HighContrast)
            {
                Release();
                return;
            }
            if (_visual is not null) return;
            var compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
            using var effect = new GaussianBlurEffect
            {
                Source = new CompositionEffectSourceParameter("history"),
                BlurAmount = 9f,
                BorderMode = EffectBorderMode.Hard
            };
            using var factory = compositor.CreateEffectFactory(effect);
            _source = compositor.CreateBackdropBrush();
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
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { QuickChatMotion.Settings.AdvancedEffectsEnabledChanged -= SettingsChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat transparency cleanup ({e.HResult:X8})."); }
        try { _accessibility.HighContrastChanged -= ContrastChanged; }
        catch (Exception e) { TaskbarPaths.Log($"Chat contrast cleanup ({e.HResult:X8})."); }
        Release();
    }
}
