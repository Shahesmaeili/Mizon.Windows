using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;

namespace Mizon.Windows.Controls;

/// <summary>Fits the shell header around the real native caption button insets.</summary>
public sealed partial class HomeHeaderPanel : Panel
{
    private const double MinimumCaptionHeight = 48;
    private const double CompactRowHeight = 48;
    private const double Edge = 8;
    private const double Gap = 8;
    private const double MinimumInlineNavigationWidth = 360;
    private const double MinimumInlineSearchWidth = 176;
    private const double MinimumCompactNavigationWidth = 200;
    private const double MinimumCompactSearchWidth = 112;
    private const double MaximumSearchWidth = 560;

    private double _leftInset, _rightInset;

    internal double CaptionHeight { get; private set; } = MinimumCaptionHeight;
    internal bool HasArrangedCaptionInsets { get; private set; }

    internal bool SetCaptionInsets(double left, double right, double height)
    {
        height = Math.Max(MinimumCaptionHeight, height);
        if (Math.Abs(_leftInset - left) <= .01 && Math.Abs(_rightInset - right) <= .01 &&
            Math.Abs(CaptionHeight - height) <= .01) return false;

        _leftInset = left;
        _rightInset = right;
        CaptionHeight = height;
        HasArrangedCaptionInsets = false;
        InvalidateMeasure();
        return true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 3) return base.MeasureOverride(availableSize);

        // The profile, mood and nearby devices remain together on the title row.
        var accounts = Children[2];
        accounts.Measure(new Size(double.PositiveInfinity, CaptionHeight));
        var navigation = Children[0];
        var width = availableSize.Width;
        if (!double.IsFinite(width))
        {
            navigation.Measure(new Size(double.PositiveInfinity, CaptionHeight));
            width = _leftInset + _rightInset + Math.Max(MinimumInlineNavigationWidth, navigation.DesiredSize.Width) +
                MinimumInlineSearchWidth + accounts.DesiredSize.Width + 2 * Edge + 2 * Gap;
        }

        var limit = GetLayout(width, accounts.DesiredSize.Width, double.PositiveInfinity);
        navigation.Measure(new Size(limit.Navigation.Width, limit.Navigation.Height));
        var layout = GetLayout(width, accounts.DesiredSize.Width, navigation.DesiredSize.Width);
        Children[1].Measure(new Size(layout.Search.Width, layout.Search.Height));
        return new Size(width, layout.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 3) return base.ArrangeOverride(finalSize);

        var layout = GetLayout(finalSize.Width, Children[2].DesiredSize.Width, Children[0].DesiredSize.Width);
        Children[0].Arrange(layout.Navigation);
        Children[1].Arrange(layout.Search);
        Children[2].Arrange(layout.Accounts);
        HasArrangedCaptionInsets = true;
        return finalSize;
    }

    private HeaderLayout GetLayout(double width, double desiredAccountWidth, double desiredNavigationWidth)
    {
        var left = Math.Min(width, _leftInset + Edge);
        var right = Math.Max(left, width - _rightInset - Edge);
        var available = right - left;
        var accountWidth = Math.Min(available, desiredAccountWidth);
        var accounts = new Rect(right - accountWidth, 0, accountWidth, CaptionHeight);

        var inlineNavigation = available - accountWidth - MinimumInlineSearchWidth - 2 * Gap;
        if (inlineNavigation >= MinimumInlineNavigationWidth)
        {
            var navigationWidth = Math.Min(desiredNavigationWidth, inlineNavigation);
            var navigation = new Rect(left, 0, navigationWidth, CaptionHeight);
            var search = CenterSearch(left + navigationWidth + Gap, 0,
                available - navigationWidth - accountWidth - 2 * Gap, CaptionHeight);
            return new(navigation, search, accounts, CaptionHeight);
        }

        var titleSearchWidth = available - accountWidth - Gap;
        if (titleSearchWidth >= MinimumCompactSearchWidth)
        {
            // Move only navigation while search still fits inside the caption insets.
            var navigation = new Rect(Edge, CaptionHeight,
                Math.Min(desiredNavigationWidth, Math.Max(0, width - 2 * Edge)), CompactRowHeight);
            var search = CenterSearch(left, 0, titleSearchWidth, CaptionHeight);
            return new(navigation, search, accounts, CaptionHeight + CompactRowHeight);
        }

        // Below the native caption, give the remaining width to search and overflow navigation.
        var lowerWidth = Math.Max(0, width - 2 * Edge - Gap);
        var lowerNavigationLimit = Math.Min(Math.Max(MinimumCompactNavigationWidth, Math.Ceiling(lowerWidth / 2)),
            Math.Max(0, lowerWidth - MinimumCompactSearchWidth));
        var lowerNavigationWidth = Math.Min(desiredNavigationWidth, lowerNavigationLimit);
        var lowerNavigation = new Rect(Edge, CaptionHeight, lowerNavigationWidth, CompactRowHeight);
        var lowerSearch = CenterSearch(Edge + lowerNavigationWidth + Gap, CaptionHeight,
            lowerWidth - lowerNavigationWidth, CompactRowHeight);
        return new(lowerNavigation, lowerSearch, accounts, CaptionHeight + CompactRowHeight);
    }

    private static Rect CenterSearch(double left, double top, double slotWidth, double height)
    {
        var width = Math.Min(slotWidth, MaximumSearchWidth);
        return new Rect(left + (slotWidth - width) / 2, top, width, height);
    }

    private readonly record struct HeaderLayout(Rect Navigation, Rect Search, Rect Accounts, double Height);
}
