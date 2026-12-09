using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System.Numerics;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

// One decorative layer follows the native checked button without moving its hit target.
public sealed partial class TrackSegmentIndicator : Grid
{
    public static readonly DependencyProperty SelectedElementProperty = DependencyProperty.Register(
        nameof(SelectedElement), typeof(FrameworkElement), typeof(TrackSegmentIndicator),
        new PropertyMetadata(null, SelectionChanged));

    private const float BaseWidth = 100;
    private const float BaseHeight = 30;
    private const string TranslationPropertyName = "Translation";
    private static readonly UISettings Motion = new();

    private FrameworkElement? _host;
    private FrameworkElement? _positionedElement;
    private Visual? _visual;
    private Vector3 _offset;
    private Vector3 _scale;
    private bool _queued;
    private bool _manualPlacement;
    private bool _hasPlacement;

    public TrackSegmentIndicator()
    {
        Width = BaseWidth;
        Height = BaseHeight;
        CornerRadius = new CornerRadius(5);
        IsHitTestVisible = false;
        Opacity = 0;
        Loaded += Indicator_Loaded;
        Unloaded += Indicator_Unloaded;
    }

    public FrameworkElement? SelectedElement
    {
        get => (FrameworkElement?)GetValue(SelectedElementProperty);
        set => SetValue(SelectedElementProperty, value);
    }

    private static void SelectionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((TrackSegmentIndicator)sender).UpdatePlacement();

    private void Indicator_Loaded(object sender, RoutedEventArgs args)
    {
        if (_host is not null || VisualTreeHelper.GetParent(this) is not Canvas host) return;
        _host = host;
        _host.SizeChanged += Host_SizeChanged;
        Motion.AnimationsEnabledChanged += MotionChanged;
        InvalidatePlacement();
    }

    private void Indicator_Unloaded(object sender, RoutedEventArgs args)
    {
        if (IsLoaded || _host is not { } host) return;
        host.SizeChanged -= Host_SizeChanged;
        Motion.AnimationsEnabledChanged -= MotionChanged;
        _host = null;
        SnapToPlacement();
        _visual = null;
        _positionedElement = null;
        ClearPlacement();
    }

    private void Host_SizeChanged(object sender, SizeChangedEventArgs args) => InvalidatePlacement();

    private void MotionChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_host is not null && !Motion.AnimationsEnabled) SnapToPlacement();
        });

    internal void InvalidatePlacement()
    {
        if (_host is null || _queued || _manualPlacement) return;
        _queued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _queued = false;
            UpdatePlacement();
        });
    }

    private void UpdatePlacement()
    {
        if (_manualPlacement || _host is not { } host) return;
        if (SelectedElement is not { IsLoaded: true, Visibility: Visibility.Visible } selected
            || !ReferenceEquals(selected.XamlRoot, XamlRoot) || selected.XamlRoot is null
            || selected.ActualWidth <= 0 || selected.ActualHeight <= 0)
        {
            _positionedElement = null;
            ClearPlacement();
            return;
        }

        var bounds = selected.TransformToVisual(host).TransformBounds(new Rect(0, 0, selected.ActualWidth, selected.ActualHeight));
        var selectionChanged = !ReferenceEquals(_positionedElement, selected);
        _positionedElement = selected;
        MoveTo(bounds, selectionChanged);
    }

    internal void SetPlacement(Rect? bounds)
    {
        _manualPlacement = true;
        if (bounds is { Width: > 0, Height: > 0 } placement && IsLoaded)
            MoveTo(placement, animate: true);
        else
            ClearPlacement();
    }

    private void MoveTo(Rect bounds, bool animate)
    {
        var offset = new Vector3((float)bounds.X, (float)bounds.Y, 0);
        var scale = new Vector3((float)(bounds.Width / Width), (float)(bounds.Height / Height), 1);
        if (_hasPlacement && offset == _offset && scale == _scale) return;

        var slideFromCurrent = _hasPlacement && animate && XamlRoot?.IsHostVisible == true && Motion.AnimationsEnabled;
        _offset = offset;
        _scale = scale;
        _hasPlacement = true;

        if (_visual is null)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(this, true);
            _visual = ElementCompositionPreview.GetElementVisual(this);
        }

        if (slideFromCurrent)
        {
            var compositor = _visual.Compositor;
            using var easing = compositor.CreateCubicBezierEasingFunction(new(.22f, .8f), new(.22f, 1f));
            using var slide = CreateAnimation(_offset);
            using var resize = CreateAnimation(_scale);
            _visual.Properties.StartAnimation(TranslationPropertyName, slide);
            _visual.StartAnimation(nameof(Visual.Scale), resize);

            Vector3KeyFrameAnimation CreateAnimation(Vector3 target)
            {
                var animation = compositor.CreateVector3KeyFrameAnimation();
                animation.Duration = TimeSpan.FromMilliseconds(225);
                animation.InsertExpressionKeyFrame(0, "this.StartingValue");
                animation.InsertKeyFrame(1, target, easing);
                return animation;
            }
        }
        else
        {
            SnapToPlacement();
        }

        Opacity = 1;
    }

    private void ClearPlacement()
    {
        _hasPlacement = false;
        Opacity = 0;
    }

    private void SnapToPlacement()
    {
        if (_visual is not { } visual) return;
        visual.Properties.StopAnimation(TranslationPropertyName);
        visual.StopAnimation(nameof(Visual.Scale));
        visual.Properties.InsertVector3(TranslationPropertyName, _offset);
        visual.Scale = _scale;
    }
}
