using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Discovery;

/// <summary>Passive, width-aware placeholders for the music surfaces that actually wait for data.</summary>
public sealed partial class MusicLoadingLayout : Panel
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(MusicLoadingLayoutKind), typeof(MusicLoadingLayout),
        new PropertyMetadata(MusicLoadingLayoutKind.None,
            static (sender, _) => ((MusicLoadingLayout)sender).Reset()));

    private readonly RectangleGeometry _clip = new();
    private readonly MusicLoadingGeometry _geometry = new();

    public MusicLoadingLayout()
    {
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Clip = _clip;
    }

    public MusicLoadingLayoutKind Kind
    {
        get => (MusicLoadingLayoutKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void Reset()
    {
        Children.Clear();
        // Allocate once. Each layout describes the same slots at every width, including offscreen rail cards.
        _geometry.Calculate(Kind, 920);
        var slots = _geometry.Slots;
        if (slots.IsEmpty) return;
        var resources = Application.Current.Resources;
        var surface = (Style)resources["DiscoverySkeletonSurfaceStyle"];
        var block = (Style)resources["DiscoverySkeletonBlockStyle"];
        foreach (var slot in slots)
        {
            Children.Add(new Border
            {
                Style = slot.Surface ? surface : block,
                CornerRadius = new CornerRadius(slot.Radius),
                IsHitTestVisible = false
            });
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 380;
        var height = _geometry.Calculate(Kind, width);
        var slots = _geometry.Slots;
        var children = Children;
        var count = Math.Min(children.Count, slots.Length);
        for (var i = 0; i < count; i++)
        {
            var bounds = slots[i].Bounds;
            children[i].Measure(new Size(bounds.Width, bounds.Height));
        }
        return new Size(width, double.IsFinite(availableSize.Height) ? Math.Min(height, availableSize.Height) : height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var bounds = new Rect(0, 0, finalSize.Width, finalSize.Height);
        if (_clip.Rect != bounds) _clip.Rect = bounds;
        _geometry.Calculate(Kind, finalSize.Width);
        var slots = _geometry.Slots;
        var children = Children;
        var count = Math.Min(children.Count, slots.Length);
        for (var i = 0; i < count; i++)
            children[i].Arrange(slots[i].Bounds);
        return finalSize;
    }
}
