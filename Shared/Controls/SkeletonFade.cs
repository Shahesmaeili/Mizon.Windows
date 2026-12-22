using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using global::Windows.UI.ViewManagement;

namespace Mizon.Windows.Shared.Controls;

// Fade a placeholder as one surface so its shimmer blocks retain their own styling.
internal static class SkeletonFade
{
    private static readonly ConditionalWeakTable<FrameworkElement, Presentation> Presentations = new();
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(180);
    [ThreadStatic] private static UISettings? _accessibility;

    internal static void SetVisible(FrameworkElement element, bool visible)
    {
        if (!visible && element.Visibility == Visibility.Collapsed && !Presentations.TryGetValue(element, out _))
            return;

        Presentations.GetValue(element, static target => new Presentation(target)).SetVisible(visible);
    }

    private sealed class Presentation
    {
        private readonly FrameworkElement _element;
        private readonly double _visibleOpacity;
        private bool? _shown;
        private bool _queued;
        private Storyboard? _animation;

        internal Presentation(FrameworkElement element)
        {
            _element = element;
            _visibleOpacity = element.Opacity;
            element.Loaded += Loaded;
            element.Unloaded += Unloaded;
        }

        private bool CanAnimate => _element.IsLoaded && _element.XamlRoot?.IsHostVisible == true &&
            (_accessibility ??= new()).AnimationsEnabled;

        internal void SetVisible(bool visible)
        {
            if (_shown == visible) return;
            _shown = visible;
            if (!_element.IsLoaded)
            {
                Commit();
                return;
            }
            if (visible && _element.Visibility == Visibility.Collapsed)
            {
                _element.Opacity = 0;
                _element.Visibility = Visibility.Visible;
            }
            Queue();
        }

        private void Loaded(object sender, RoutedEventArgs args)
        {
            if (_shown != true || !CanAnimate) return;
            _element.Opacity = 0;
            Queue();
        }

        private void Unloaded(object sender, RoutedEventArgs args)
        {
            if (!_element.IsLoaded) Commit();
        }

        private void Queue()
        {
            if (_queued) return;
            _queued = _element.DispatcherQueue.TryEnqueue(Animate);
            if (!_queued) Commit();
        }

        private void Animate()
        {
            _queued = false;
            if (!CanAnimate || _element.Visibility != Visibility.Visible)
            {
                Commit();
                return;
            }

            var from = _element.Opacity;
            Stop();
            var target = _shown == true ? _visibleOpacity : 0;
            if (Math.Abs(from - target) < .001)
            {
                Commit();
                return;
            }

            var fade = new DoubleAnimation
            {
                From = from,
                To = target,
                Duration = new Duration(FadeDuration),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, _element);
            Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));
            var animation = _animation = new Storyboard();
            animation.Children.Add(fade);
            animation.Completed += Completed;
            try { animation.Begin(); }
            catch (Exception error) when (error.HResult is unchecked((int)0x80070005) or unchecked((int)0x80000013))
            {
                Commit();
            }
        }

        private void Completed(object? sender, object args)
        {
            if (ReferenceEquals(sender, _animation)) Commit();
        }

        private void Commit()
        {
            Stop();
            _element.Visibility = _shown == true ? Visibility.Visible : Visibility.Collapsed;
            _element.Opacity = _shown == true ? _visibleOpacity : 0;
        }

        private void Stop()
        {
            if (_animation is not { } animation) return;
            _animation = null;
            animation.Completed -= Completed;
            try { animation.Stop(); }
            catch (Exception error) when (error.HResult is unchecked((int)0x80070005) or unchecked((int)0x80000013)) { }
        }
    }
}
