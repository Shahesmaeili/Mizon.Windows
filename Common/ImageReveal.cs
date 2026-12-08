using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Common;

/// <summary>Reveals decoded artwork without changing its layout, binding or hit target.</summary>
public static class ImageReveal
{
    internal static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(190);
    private static readonly ConditionalWeakTable<FrameworkElement, Presentation> Presentations = new();

    [ThreadStatic]
    private static UISettings? _settings;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ImageReveal), new PropertyMetadata(false, EnabledChanged));

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) => target.SetValue(IsEnabledProperty, value);

    private static void EnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement element) return;
        if (Presentations.TryGetValue(element, out var previous))
        {
            previous.Detach();
            Presentations.Remove(element);
        }

        if (args.NewValue is not true) return;
        Presentation? presentation = element switch
        {
            Image image => new ImagePresentation(image),
            PersonPicture portrait => new PortraitPresentation(portrait),
            Shape shape => new BrushPresentation(shape, Shape.FillProperty),
            Panel panel => new BrushPresentation(panel, Panel.BackgroundProperty),
            _ => null
        };
        if (presentation is null) return;
        Presentations.Add(element, presentation);
        presentation.Attach();
    }

    // Surfaces with their own image handoff can use this only for an unanimated first paint.
    internal static void Play(FrameworkElement element)
    {
        using var fade = Start(element);
    }

    private static ScalarKeyFrameAnimation? Start(FrameworkElement element)
    {
        if (element.Opacity <= 0 || element.XamlRoot?.IsHostVisible != true
            || !(_settings ??= new()).AnimationsEnabled) return null;

        ScalarKeyFrameAnimation? fade = null;
        try
        {
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = nameof(UIElement.Opacity);
            fade.Duration = Duration;
            fade.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            using var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(.18f, .55f), new Vector2(.36f, 1));
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, (float)element.Opacity, easing);
            // Use the XAML composition interop without reserving the element's transform.
            element.StartAnimation(fade);
            return fade;
        }
        catch (Exception error) when (IsUnavailable(error))
        {
            // Native navigation/teardown can temporarily own the visual. Let XAML draw it.
            fade?.Dispose();
            return null;
        }
    }

    private static bool IsUnavailable(Exception error) =>
        error.HResult is unchecked((int)0x80070005) or unchecked((int)0x80000013); // E_ACCESSDENIED / RO_E_CLOSED

    private abstract class Presentation(FrameworkElement element)
    {
        private WeakReference<ImageSource>? _lastPresented;
        private ImageSource? _current;
        private ScalarKeyFrameAnimation? _fade;
        private bool _active;

        protected FrameworkElement Element => element;
        protected abstract ImageSource? Source { get; }
        protected abstract void Observe();
        protected abstract void Unobserve();

        internal void Attach()
        {
            element.Loaded += Loaded;
            element.Unloaded += Unloaded;
            if (element.IsLoaded) Activate();
        }

        internal void Detach()
        {
            element.Loaded -= Loaded;
            element.Unloaded -= Unloaded;
            Deactivate();
        }

        private void Loaded(object sender, RoutedEventArgs args) => Activate();

        private void Activate()
        {
            if (_active || !element.IsLoaded) return;
            _active = true;
            Observe();
            RefreshSource();
        }

        private void Unloaded(object sender, RoutedEventArgs args)
        {
            if (!element.IsLoaded) Deactivate();
        }

        private void Deactivate()
        {
            if (!_active) return;
            _active = false;
            Unobserve();
            _current = null;
            Stop();
        }

        protected void RefreshSource()
        {
            // Sources provided by the cache can already be decoded when bound.
            if (ObserveSource() is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } ready)
                Reveal(ready);
        }

        protected void ImageOpened()
        {
            // Read the active source, since a recycled control may receive an old notification.
            if (ObserveSource() is { } source and not (BitmapSource { PixelWidth: <= 0 } or BitmapSource { PixelHeight: <= 0 }))
                Reveal(source);
        }

        private ImageSource? ObserveSource()
        {
            if (!_active) return null;
            var source = Source;
            if (!ReferenceEquals(_current, source))
            {
                Stop();
                _current = source;
            }
            return source;
        }

        private void Reveal(ImageSource source)
        {
            if (_lastPresented?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, source)) return;
            // Keep reattachment/scrolling stable without holding a decoded bitmap in the cache.
            if (_lastPresented is null) _lastPresented = new(source);
            else _lastPresented.SetTarget(source);
            _fade = Start(element);
        }

        private void Stop()
        {
            if (_fade is not { } fade) return;
            _fade = null;
            try { element.StopAnimation(fade); }
            catch (Exception error) when (IsUnavailable(error)) { }
            finally { fade.Dispose(); }
        }
    }

    private sealed class ImagePresentation(Image image) : Presentation(image)
    {
        private long _sourceToken;
        protected override ImageSource? Source => image.Source;

        protected override void Observe()
        {
            _sourceToken = image.RegisterPropertyChangedCallback(Image.SourceProperty, SourceChanged);
            image.ImageOpened += Opened;
        }

        protected override void Unobserve()
        {
            image.ImageOpened -= Opened;
            image.UnregisterPropertyChangedCallback(Image.SourceProperty, _sourceToken);
        }

        private void SourceChanged(DependencyObject sender, DependencyProperty property) => RefreshSource();
        private void Opened(object sender, RoutedEventArgs args) => ImageOpened();
    }

    // Observe the actual photo without replacing the native PersonPicture template.
    private sealed class PortraitPresentation(PersonPicture portrait) : Presentation(portrait)
    {
        private BitmapImage? _bitmap;
        private long _sourceToken;
        protected override ImageSource? Source => portrait.ProfilePicture;

        protected override void Observe()
        {
            _sourceToken = portrait.RegisterPropertyChangedCallback(PersonPicture.ProfilePictureProperty, SourceChanged);
            ObserveBitmap();
        }

        protected override void Unobserve()
        {
            portrait.UnregisterPropertyChangedCallback(PersonPicture.ProfilePictureProperty, _sourceToken);
            SetBitmap(null);
        }

        private void ObserveBitmap() => SetBitmap(portrait.ProfilePicture as BitmapImage);

        private void SetBitmap(BitmapImage? bitmap)
        {
            if (ReferenceEquals(_bitmap, bitmap)) return;
            if (_bitmap is not null) _bitmap.ImageOpened -= Opened;
            _bitmap = bitmap;
            if (bitmap is not null) bitmap.ImageOpened += Opened;
        }

        private void SourceChanged(DependencyObject sender, DependencyProperty property)
        {
            ObserveBitmap();
            RefreshSource();
        }

        private void Opened(object sender, RoutedEventArgs args)
        {
            if (ReferenceEquals(sender, _bitmap)) ImageOpened();
        }
    }

    private sealed class BrushPresentation(FrameworkElement target, DependencyProperty property) : Presentation(target)
    {
        private ImageBrush? _brush;
        private long _brushToken;
        private long _sourceToken;
        protected override ImageSource? Source => _brush?.ImageSource;

        protected override void Observe()
        {
            _brushToken = Element.RegisterPropertyChangedCallback(property, BrushChanged);
            SetBrush(Element.GetValue(property) as ImageBrush);
        }

        protected override void Unobserve()
        {
            Element.UnregisterPropertyChangedCallback(property, _brushToken);
            SetBrush(null);
        }

        private void BrushChanged(DependencyObject sender, DependencyProperty changedProperty)
        {
            SetBrush(Element.GetValue(property) as ImageBrush);
            RefreshSource();
        }

        private void SetBrush(ImageBrush? brush)
        {
            if (ReferenceEquals(_brush, brush)) return;
            if (_brush is not null)
            {
                _brush.ImageOpened -= Opened;
                _brush.UnregisterPropertyChangedCallback(ImageBrush.ImageSourceProperty, _sourceToken);
            }
            _brush = brush;
            if (brush is null) return;
            _sourceToken = brush.RegisterPropertyChangedCallback(ImageBrush.ImageSourceProperty, SourceChanged);
            brush.ImageOpened += Opened;
        }

        private void SourceChanged(DependencyObject sender, DependencyProperty changedProperty) => RefreshSource();
        private void Opened(object sender, RoutedEventArgs args)
        {
            if (ReferenceEquals(sender, _brush)) ImageOpened();
        }
    }
}
