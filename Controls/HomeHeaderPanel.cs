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
    private const double PreferredNavigationWidth = 560;
    private const double MinimumInlineNavigationWidth = 360;
    private const double MinimumInlineSearchWidth = 176;
    private const double MaximumCompactSearchWidth = 320;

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
        var width = double.IsFinite(availableSize.Width)
            ? availableSize.Width
            : _leftInset + _rightInset + PreferredNavigationWidth + MinimumInlineSearchWidth +
                accounts.DesiredSize.Width + 2 * Edge + 2 * Gap;
        var layout = GetLayout(width, accounts.DesiredSize.Width);
        Children[0].Measure(new Size(layout.Navigation.Width, layout.Navigation.Height));
        Children[1].Measure(new Size(layout.Search.Width, layout.Search.Height));
        return new Size(width, layout.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 3) return base.ArrangeOverride(finalSize);

        var layout = GetLayout(finalSize.Width, Children[2].DesiredSize.Width);
        Children[0].Arrange(layout.Navigation);
        Children[1].Arrange(layout.Search);
        Children[2].Arrange(layout.Accounts);
        HasArrangedCaptionInsets = true;
        return finalSize;
    }

    private HeaderLayout GetLayout(double width, double desiredAccountWidth)
    {
        var left = Math.Min(width, _leftInset + Edge);
        var right = Math.Max(left, width - _rightInset - Edge);
        var available = right - left;
        var accountWidth = Math.Min(available, desiredAccountWidth);
        var accounts = new Rect(right - accountWidth, 0, accountWidth, CaptionHeight);

        var inlineNavigation = available - accountWidth - MinimumInlineSearchWidth - 2 * Gap;
        if (inlineNavigation >= MinimumInlineNavigationWidth)
        {
            var navigationWidth = Math.Min(PreferredNavigationWidth, inlineNavigation);
            var navigation = new Rect(left, 0, navigationWidth, CaptionHeight);
            var search = new Rect(left + navigationWidth + Gap, 0,
                available - navigationWidth - accountWidth - 2 * Gap, CaptionHeight);
            return new(navigation, search, accounts, CaptionHeight);
        }

        // Below the native caption, NavigationView can use its usual overflow
        // menu and the existing search field gets a usable width.
        var lowerWidth = Math.Max(0, width - 2 * Edge - Gap);
        var lowerSearchWidth = Math.Min(MaximumCompactSearchWidth, Math.Floor(lowerWidth / 2));
        var lowerNavigation = new Rect(Edge, CaptionHeight, lowerWidth - lowerSearchWidth, CompactRowHeight);
        var lowerSearch = new Rect(width - Edge - lowerSearchWidth, CaptionHeight, lowerSearchWidth, CompactRowHeight);
        return new(lowerNavigation, lowerSearch, accounts, CaptionHeight + CompactRowHeight);
    }

    private readonly record struct HeaderLayout(Rect Navigation, Rect Search, Rect Accounts, double Height);
}
