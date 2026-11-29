using System;
using System.Collections.Generic;
namespace Mizon.Windows.Controls;

public partial class StoreCarousel
{
    public bool UseImageEdgeOverContentColor
    {
        get { return (bool)GetValue(UseImageEdgeOverContentColorProperty); }
        set { SetValue(UseImageEdgeOverContentColorProperty, value); }
    }

    public static readonly DependencyProperty UseImageEdgeOverContentColorProperty =
        DependencyProperty.Register(nameof(UseImageEdgeOverContentColor), typeof(bool), typeof(StoreCarousel), new PropertyMetadata(false, OnImageEdgeOverContentColor));

    private static void OnImageEdgeOverContentColor(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (StoreCarousel)d;
    }

    public TimeSpan ShuffleDuration
    {
        get { return (TimeSpan)GetValue(ShuffleDurationProperty); }
        set { SetValue(ShuffleDurationProperty, value); }
    }

    public static readonly DependencyProperty ShuffleDurationProperty =
        DependencyProperty.Register(nameof(ShuffleDuration), typeof(TimeSpan), typeof(StoreCarousel), new PropertyMetadata(TimeSpan.FromSeconds(5), OnTimerIntervalChanged));
    private static void OnTimerIntervalChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (StoreCarousel)d;
        if (ctl != null && ctl.timer != null)
        {
            ctl.RestartRotation();
        }
    }

    public bool AutoShuffle
    {
        get => (bool)GetValue(AutoShuffleProperty);
        set => SetValue(AutoShuffleProperty, value);
    }

    public static readonly DependencyProperty AutoShuffleProperty =
        DependencyProperty.Register(nameof(AutoShuffle), typeof(bool), typeof(StoreCarousel), new PropertyMetadata(true, OnAutoShuffleChanged));

    private static void OnAutoShuffleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (StoreCarousel)d;
        if (ctl != null && ctl.timer != null)
        {
            ctl.RestartRotation();
        }
    }

    public Visibility PipsPagerVisibility
    {
        get { return (Visibility)GetValue(PipsPagerVisibilityProperty); }
        set { SetValue(PipsPagerVisibilityProperty, value); }
    }

    public static readonly DependencyProperty PipsPagerVisibilityProperty =
        DependencyProperty.Register(nameof(PipsPagerVisibility), typeof(Visibility), typeof(StoreCarousel), new PropertyMetadata(Visibility.Visible));

    public Uri? PrimaryImageSource
    {
        get { return (Uri?)GetValue(PrimaryImageSourceProperty); }
        set { SetValue(PrimaryImageSourceProperty, value); }
    }

    public static readonly DependencyProperty PrimaryImageSourceProperty =
        DependencyProperty.Register(nameof(PrimaryImageSource), typeof(Uri), typeof(StoreCarousel), new PropertyMetadata(null));

    public Uri? SecondaryImageSource
    {
        get { return (Uri?)GetValue(SecondaryImageSourceProperty); }
        set { SetValue(SecondaryImageSourceProperty, value); }
    }

    public static readonly DependencyProperty SecondaryImageSourceProperty =
        DependencyProperty.Register(nameof(SecondaryImageSource), typeof(Uri), typeof(StoreCarousel), new PropertyMetadata(null));

    public Uri? TertiaryImageSource
    {
        get { return (Uri?)GetValue(TertiaryImageSourceProperty); }
        set { SetValue(TertiaryImageSourceProperty, value); }
    }

    public static readonly DependencyProperty TertiaryImageSourceProperty =
        DependencyProperty.Register(nameof(TertiaryImageSource), typeof(Uri), typeof(StoreCarousel), new PropertyMetadata(null));

    public IList<StoreCarouselItem>? ItemsSource
    {
        get { return GetValue(ItemsSourceProperty) as IList<StoreCarouselItem>; }
        set { SetValue(ItemsSourceProperty, value); }
    }

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IList<StoreCarouselItem>), typeof(StoreCarousel), new PropertyMetadata(null, OnItemsSourceChanged));
    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (StoreCarousel)d;
        control.OnItemsSourceChanged(e.NewValue as IList<StoreCarouselItem>);
    }
}
