using Mizon.Windows.Infrastructure.Localization;
using Symbol = FluentIcons.Common.Symbol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Discovery;

public sealed partial class DiscoverySectionHeader : UserControl
{
    public LocalizationService Localization => LocalizationService.Current;

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(DiscoverySectionHeader), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(Symbol), typeof(DiscoverySectionHeader), new PropertyMetadata(Symbol.MusicNote1));
    public static readonly DependencyProperty AccentColorProperty = DependencyProperty.Register(
        nameof(AccentColor), typeof(Color), typeof(DiscoverySectionHeader),
        new PropertyMetadata(Color.FromArgb(255, 126, 204, 246), AccentChanged));
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(DiscoverySectionHeader), new PropertyMetadata(false, CompactChanged));

    public DiscoverySectionHeader()
    {
        InitializeComponent();
        UpdateHeadingInk();
        Loaded += LocalizationLoaded;
        Unloaded += LocalizationUnloaded;
    }

    private static void AccentChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((DiscoverySectionHeader)sender).UpdateHeadingInk();

    private void HeadingThemeChanged(FrameworkElement sender, object args) => UpdateHeadingInk();

    private void UpdateHeadingInk()
    {
        if (TitleAccent is null || IconInk is null) return;
        TitleAccent.Color = IconInk.Color = DiscoveryAccentInk.ForTheme(AccentColor, ActualTheme);
    }

    private void LocalizationLoaded(object sender, RoutedEventArgs args) => Bindings.Initialize();
    private void LocalizationUnloaded(object sender, RoutedEventArgs args)
    {
        if (!IsLoaded) Bindings.StopTracking();
    }

    // These headers place the title/icon on the visual end; invert only the header
    // grid in English, leaving the page's independent columns and media untouched.
    public FlowDirection HeaderLayoutDirection(int revision) =>
        Localization.IsPersian ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public Symbol Icon
    {
        get => (Symbol)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Color AccentColor
    {
        get => (Color)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private static void CompactChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var header = (DiscoverySectionHeader)sender;
        var compact = (bool)args.NewValue;
        header.TitleText.FontSize = compact ? 14 : 20;
        header.TitleText.FontWeight = compact ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Bold;
        header.TitleText.LineHeight = compact ? 24 : 32;
        header.IconFrame.Width = header.IconFrame.Height = compact ? 30 : 38;
        header.IconFrame.CornerRadius = new CornerRadius(compact ? 10 : 12);
        header.HeaderIcon.FontSize = compact ? 15 : 18;
    }
}
