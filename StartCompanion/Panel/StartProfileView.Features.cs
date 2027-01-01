using Windows.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;

internal sealed partial class StartProfileView
{
    private static SolidColorBrush Ink(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));
    private static SolidColorBrush White => Ink(255, 255, 255, 255);
    private static SolidColorBrush PortraitPlaceholder => Ink(255, 59, 72, 101);
    private readonly Windows.UI.Xaml.Shapes.Path portrait = new() { Fill = PortraitPlaceholder };
    private TextBlock categoryBadge = null!;
    private readonly TextBlock previewBadge = new() { Foreground = Ink(255, 153, 207, 250), FontSize = 10 };
    private readonly TextBlock featureHeading = new() { FontSize = 13, Foreground = White };
    private TextBlock featureTitle = null!;
    private TextBlock featureCaption = null!;
    private readonly TextBlock featureCount = new() { FontSize = 11, Foreground = White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private Border featureCard = null!;
    private readonly Grid slideControls = new() { FlowDirection = FlowDirection.LeftToRight };
    private readonly Button previous = new() { Content = Icon("chevron_left"), MinWidth = 34 };
    private readonly Button next = new() { Content = Icon("chevron_right"), MinWidth = 34 };
    private readonly Button overflow = new() { Content = Icon("more_horizontal"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Flyout menu = new() { Placement = Windows.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedRight };
    private readonly Button openApp = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button nextFeature = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private Storyboard? featureTransition;
    private readonly Grid slideViewport = new();
    private Border? outgoingCard;
    private int requestedIndex;
    private int requestedDirection;
    private int featureIndex;
    private Image featureCover = null!;
    private TextBlock featureDescription = null!;
    private TextBlock featureReadingTime = null!;
    private readonly StackPanel markers = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Button readFeature = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button pause = new();
    private readonly DispatcherTimer rotation = new() { Interval = TimeSpan.FromSeconds(8) };
    private bool paused;
    private bool panelVisible;

    internal void SetPanelVisible(bool visible)
    {
        if (panelVisible == visible) return;
        panelVisible = visible;
        if (!visible)
        {
            suggestionCard?.Dismiss(immediate: true);
            rotation.Stop();
            FinishTransition();
        }
        else UpdateRotation();
    }
    private static readonly string[] Covers = ["slow-motion.jpg", "artist-stage-02.jpg", "city-lights.jpg", "quiet-room.jpg"];

    private static Image Icon(string glyph, double size = 16)
    {
        var bitmap = new BitmapImage();
        var image = new Image { Width = size, Height = size, Source = bitmap };
        _ = LoadGlyphAsync(bitmap, glyph);
        return image;
    }

    private static async Task LoadGlyphAsync(BitmapImage bitmap, string glyph)
    {
        try
        {
            using var stream = typeof(StartProfileView).Assembly.GetManifestResourceStream("StartIcons." + glyph + ".png");
            if (stream is null) return;
            using var input = stream.AsRandomAccessStream();
            await bitmap.SetSourceAsync(input);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine(error.Message);
        }
    }

    private StackPanel CreateHeading()
    {
        var figure = new PathFigure { StartPoint = new Point(64, 47), IsClosed = true, IsFilled = true };
        figure.Segments.Add(new ArcSegment { Point = new Point(47, 64), Size = new Size(33, 33), IsLargeArc = true, SweepDirection = SweepDirection.Counterclockwise });
        figure.Segments.Add(new ArcSegment { Point = new Point(64, 47), Size = new Size(12, 12), SweepDirection = SweepDirection.Clockwise });
        var outline = new PathGeometry();
        outline.Figures.Add(figure);
        portrait.Data = outline;
        var portraitBox = new Canvas { Width = 66, Height = 66, HorizontalAlignment = HorizontalAlignment.Center };
        portraitBox.Children.Add(portrait);
        var dot = new Ellipse { Width = 15, Height = 15, Fill = Ink(255, 53, 215, 139) };
        Canvas.SetLeft(dot, 49);
        Canvas.SetTop(dot, 49);
        portraitBox.Children.Add(dot);
        AutomationProperties.SetName(portraitBox, "Online · preview");
        var identity = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center,
            FlowDirection = FlowDirection.LeftToRight,
        };
        identity.Children.Add(new TextBlock { Text = "\U0001F608", FontSize = 15, FontFamily = new FontFamily("Segoe UI Emoji") });
        identity.Children.Add(new TextBlock { Text = "@mizon", Foreground = White, FontSize = 15 });
        var heading = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 6) };
        heading.Children.Add(portraitBox);
        heading.Children.Add(identity);
        return heading;
    }

    private ScrollViewer CreatePanelBody()
    {
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(content);

        var features = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(12, 8, 12, 16), VerticalAlignment = VerticalAlignment.Bottom,
        };
        var header = new Grid();
        featureHeading.HorizontalAlignment = HorizontalAlignment.Left;
        header.Children.Add(StartPanelFonts.Render(featureHeading));
        header.Children.Add(new Border
        {
            Child = StartPanelFonts.Render(previewBadge), HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 3, 6, 3),
            Background = Ink(30, 153, 207, 250),
        });
        features.Children.Add(header);
        CreateSlide();
        features.Children.Add(slideViewport);
        slideViewport.SizeChanged += (_, args) =>
        {
            slideViewport.Clip = new RectangleGeometry { Rect = new Rect(0, 0, args.NewSize.Width, args.NewSize.Height) };
        };
        features.Children.Add(markers);
        for (var index = 0; index < Covers.Length; index++)
        {
            var target = index;
            var indicator = new Button
            {
                Padding = new Thickness(2, 6, 2, 6),
                Content = new Border { Width = 42, Height = 3, CornerRadius = new CornerRadius(2), Background = Ink(255, 153, 207, 250) },
            };
            indicator.Click += (_, _) => MoveFeature(target - requestedIndex);
            markers.Children.Add(indicator);
        }

        var controls = slideControls;
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.Children.Add(previous);
        Grid.SetColumn(featureCount, 1);
        var playback = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center };
        playback.Children.Add(StartPanelFonts.Render(featureCount));
        playback.Children.Add(pause);
        Grid.SetColumn(playback, 1);
        controls.Children.Add(playback);
        pause.Click += (_, _) =>
        {
            paused = !paused;
            UpdateRotation();
        };
        rotation.Tick += (_, _) => MoveFeature(1);
        root.Loaded += (_, _) => UpdateRotation();
        root.Unloaded += (_, _) => rotation.Stop();
        Grid.SetColumn(next, 2);
        controls.Children.Add(next);
        features.Children.Add(controls);
        features.Children.Add(readFeature);
        features.Children.Add(cloudSlot);
        foreach (var button in new[] { previous, next, pause, readFeature })
            StyleNewsButton(button, button == readFeature);
        readFeature.Click += (_, args) => OpenDestination(destinations[1], args);
        previous.Click += (_, _) => MoveFeature(-1);
        next.Click += (_, _) => MoveFeature(1);
        Grid.SetRow(features, 1);
        body.Children.Add(features);
        var scroll = new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        scroll.SizeChanged += (_, args) => body.MinHeight = args.NewSize.Height;
        BindCloudSlot(scroll);
        return scroll;
    }

    private void CreateSlide()
    {
        featureTitle = new() { FontSize = 13, MinHeight = 46, LineHeight = 23, MaxLines = 2, FontWeight = new Windows.UI.Text.FontWeight { Weight = 600 }, Foreground = White, TextWrapping = TextWrapping.Wrap };
        featureCaption = new() { FontSize = 12, Foreground = Ink(215, 255, 255, 255) };
        featureDescription = new() { FontSize = 10, MaxLines = 2, LineHeight = 19, Foreground = White, TextWrapping = TextWrapping.Wrap, MinHeight = 38 };
        featureReadingTime = new() { FontSize = 9, Foreground = Ink(255, 153, 207, 250) };
        featureCover = new() { Height = 154, Stretch = Stretch.UniformToFill };
        categoryBadge = new() { Foreground = White, FontSize = 10 };
        featureCard = new() { CornerRadius = new CornerRadius(10), MinHeight = 112, Padding = new Thickness(12) };
        var copy = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };

        AutomationProperties.SetLiveSetting(featureTitle, Windows.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        copy.Children.Add(StartPanelFonts.Render(featureTitle));
        copy.Children.Add(StartPanelFonts.Render(featureDescription));
        copy.Children.Add(StartPanelFonts.Render(featureReadingTime));
        copy.Padding = new Thickness(12);
        var article = new StackPanel();
        var artwork = new Grid();
        artwork.Height = 154;
        artwork.Background = Ink(255, 18, 28, 43);
        artwork.Children.Add(featureCover);
        artwork.Children.Add(new Border
        {
            Child = StartPanelFonts.Render(categoryBadge), Background = Ink(210, 23, 31, 48),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 4, 7, 4),
            BorderBrush = Ink(48, 255, 255, 255), BorderThickness = new Thickness(1),
            Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
        });
        featureCaption.FontSize = 10;
        featureCaption.Margin = new Thickness(9, 0, 9, 9);
        featureCaption.VerticalAlignment = VerticalAlignment.Bottom;
        artwork.Children.Add(StartPanelFonts.Render(featureCaption));
        article.Children.Add(artwork);
        article.Children.Add(copy);
        foreach (var label in new[] { featureTitle, featureDescription, featureReadingTime, categoryBadge, featureCaption })
            label.FontFamily = NewsFont();
        featureCard.BorderThickness = new Thickness(1);
        featureCard.BorderBrush = Ink(22, 255, 255, 255);
        featureCard.Padding = new Thickness(0);
        featureCard.Child = article;
        featureCard.RenderTransform = new TranslateTransform();
        slideViewport.Children.Add(featureCard);
    }

    private Grid CreateFooter()
    {
        var shelf = new Grid { Padding = new Thickness(12, 0, 14, 0) };
        shelf.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        shelf.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shelf.Children.Add(navigationStatus);
        Grid.SetColumn(overflow, 1);
        shelf.Children.Add(overflow);
        var menuItems = new StackPanel { Spacing = 4 };
        menuItems.Children.Add(openApp);
        menuItems.Children.Add(nextFeature);
        menu.Content = menuItems;
        overflow.Flyout = menu;
        openApp.Click += (_, args) =>
        {
            menu.Hide();
            OpenDestination(profile.Visibility == Visibility.Visible ? destinations[1] : signIn, args);
        };
        nextFeature.Click += (_, _) => { menu.Hide(); MoveFeature(1); };
        root.Unloaded += (_, _) => FinishTransition();
        return shelf;
    }

    private uint chatUnread;
    private void StyleDestinations()
    {
        string[] symbols = ["music_note_2", "movies_and_tv", "chat", "shield"];
        for (var index = 0; index < destinations.Length; index++)
        {
            var button = destinations[index];
            var label = (string)button.Content;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(Icon(symbols[index], 16));
            row.Children.Add(StartPanelFonts.Render(new TextBlock { Text = label, FontSize = 12, FontFamily = NewsFont(), Foreground = White, VerticalAlignment = VerticalAlignment.Center }));
            if (index == 2 && chatUnread > 0)
            {
                var count = chatUnread > 99 ? "99+" : chatUnread.ToString();
                row.Children.Add(new Border
                {
                    MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(9),
                    Background = Ink(255, 207, 32, 61), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = count, Foreground = White, FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
                label += " · " + chatUnread;
            }
            button.Content = row;
            AutomationProperties.SetName(button, label);
        }
    }

    private void LocalizeFeatures()
    {
        previewBadge.Text = isPersian ? "نمونه" : "Preview";
        featureHeading.Text = isPersian ? "پیشنهاد فیلم و سریال" : "Film & series picks";
        AutomationProperties.SetName(previous, isPersian ? "پیشنهاد قبلی" : "Previous pick");
        AutomationProperties.SetName(next, isPersian ? "پیشنهاد بعدی" : "Next pick");
        AutomationProperties.SetName(overflow, isPersian ? "گزینه‌های بیشتر" : "More options");
        SetMenuLabel(openApp, Symbol.OpenPane, isPersian ? "باز کردن میزون" : "Open Mizon");
        SetMenuLabel(nextFeature, Symbol.Video, isPersian ? "پیشنهاد بعدی" : "Next pick");
        foreach (var label in new[] { featureHeading, previewBadge, featureCount, featureTitle, featureCaption, categoryBadge, featureDescription, featureReadingTime })
            label.FontFamily = NewsFont();
        Grid.SetColumn(previous, isPersian ? 2 : 0);
        Grid.SetColumn(next, isPersian ? 0 : 2);
        previous.Content = Icon(isPersian ? "chevron_right" : "chevron_left", 14);
        next.Content = Icon(isPersian ? "chevron_left" : "chevron_right", 14);
        var read = new Grid();
        read.Children.Add(StartPanelFonts.Render(new TextBlock
        {
            Text = isPersian ? "خواندن معرفی" : "Read feature", FontSize = 11, FontFamily = NewsFont(),
            Foreground = Ink(255, 148, 201, 245), HorizontalAlignment = HorizontalAlignment.Right,
        }));
        var arrow = Icon(isPersian ? "chevron_left" : "chevron_right", 13);
        arrow.HorizontalAlignment = HorizontalAlignment.Left;
        read.Children.Add(arrow);
        readFeature.Content = read;
        UpdateRotationLabel();
        ShowFeature();
    }

    private static void SetMenuLabel(Button button, Symbol symbol, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new SymbolIcon(symbol) { Width = 16, Height = 16, Foreground = White });
        row.Children.Add(StartPanelFonts.Render(new TextBlock { Text = text, Foreground = White, FontSize = 12 }));
        button.Content = row;
        AutomationProperties.SetName(button, text);
    }

    private FontFamily NewsFont() => isPersian
        ? StartPanelFonts.Persian
        : new FontFamily("Segoe UI");

    private static void StyleNewsButton(Button button, bool footer)
    {
        button.MinWidth = 0;
        button.MinHeight = footer ? 38 : 0;
        button.Padding = new Thickness(footer ? 10 : 0);
        button.CornerRadius = new CornerRadius(footer ? 11 : 10);
        button.Background = Ink(7, 148, 201, 245);
        button.BorderThickness = new Thickness(1);
        button.BorderBrush = Ink(0, 148, 201, 245);
        button.Resources["ButtonBackgroundPointerOver"] = Ink(16, 148, 201, 245);
        button.Resources["ButtonBackgroundPressed"] = Ink(16, 148, 201, 245);
        button.Resources["ButtonBorderBrushPointerOver"] = Ink(71, 148, 201, 245);
        button.Resources["ButtonBorderBrushPressed"] = Ink(71, 148, 201, 245);
        button.Resources["ButtonForegroundPointerOver"] = Ink(255, 148, 201, 245);
        button.Resources["ButtonForegroundPressed"] = Ink(179, 148, 201, 245);
        if (!footer) button.Width = button.Height = 32;
        button.HorizontalContentAlignment = footer ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
    }

    private void UpdateRotationLabel()
    {
        pause.Content = Icon(paused ? "play" : "pause", 12);
        AutomationProperties.SetName(pause, paused
            ? (isPersian ? "ادامهٔ اسلایدر" : "Resume slideshow")
            : (isPersian ? "توقف اسلایدر" : "Pause slideshow"));
    }

    private void UpdateRotation()
    {
        UpdateRotationLabel();
        rotation.Stop();
        if (panelVisible && !paused && root.IsLoaded && new UISettings().AnimationsEnabled) rotation.Start();
    }

    private void MoveFeature(int direction)
    {
        if (direction == 0) return;
        requestedIndex = (requestedIndex + direction + Covers.Length) % Covers.Length;
        requestedDirection = Math.Sign(direction);
        rotation.Stop();
        if (featureTransition is null) StartTransition();
    }

    private void StartTransition()
    {
        if (requestedIndex == featureIndex)
        {
            UpdateRotation();
            return;
        }

        featureIndex = requestedIndex;
        outgoingCard = featureCard;
        outgoingCard.IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(outgoingCard, Windows.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        CreateSlide();
        ShowFeature();

        if (!panelVisible || !new UISettings().AnimationsEnabled)
        {
            FinishTransition();
            UpdateRotation();
            return;
        }

        var distance = Math.Min(48, Math.Max(20, slideViewport.ActualWidth * .14))
            * (requestedDirection > 0 ? -1 : 1) * (isPersian ? 1 : -1);
        var storyboard = featureTransition = new Storyboard();
        Animate(storyboard, (TranslateTransform)featureCard.RenderTransform, "X", distance, 0);
        Animate(storyboard, featureCard, "Opacity", 0, 1);
        Animate(storyboard, (TranslateTransform)outgoingCard.RenderTransform, "X", 0, -distance);
        Animate(storyboard, outgoingCard, "Opacity", 1, 0);
        storyboard.Completed += TransitionCompleted;
        storyboard.Begin();
    }

    private static void Animate(Storyboard storyboard, DependencyObject target, string property, double from, double to)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(360)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private void TransitionCompleted(object? sender, object args)
    {
        FinishTransition();
        if (panelVisible && root.IsLoaded) StartTransition();
    }

    private void FinishTransition()
    {
        if (featureTransition is { } storyboard)
        {
            storyboard.Completed -= TransitionCompleted;
            storyboard.Stop();
            featureTransition = null;
        }
        if (outgoingCard is { } outgoing)
        {
            slideViewport.Children.Remove(outgoing);
            outgoingCard = null;
        }
        if (!panelVisible || !root.IsLoaded) requestedIndex = featureIndex;
    }

    private void ShowFeature()
    {
        var (title, caption) = featureIndex switch
        {
            0 => ("Silo", isPersian ? "سریال · علمی‌تخیلی" : "Series · Science fiction"),
            1 => ("Dune: Part Two", isPersian ? "فیلم · ماجراجویی" : "Film · Adventure"),
            2 => ("Severance", isPersian ? "سریال · معمایی" : "Series · Mystery"),
            _ => ("Arrival", isPersian ? "فیلم · علمی‌تخیلی" : "Film · Science fiction"),
        };
        featureTitle.Text = title;
        categoryBadge.Text = caption;
        featureCaption.Text = isPersian ? $"پروندهٔ {featureIndex + 1}" : $"Edition {featureIndex + 1}";
        featureCount.Text = $"{featureIndex + 1} / {Covers.Length}";
        featureDescription.Text = isPersian ? "معرفی کوتاه و نگاهی به فضای داستان" : "A short introduction to the story and its world";
        featureReadingTime.Text = isPersian ? "◷  ۲ دقیقه مطالعه" : "◷  2 min read";
        for (var index = 0; index < markers.Children.Count; index++)
        {
            var indicator = (Button)markers.Children[index];
            ((Border)indicator.Content).Opacity = index == featureIndex ? 1 : .25;
            AutomationProperties.SetName(indicator, isPersian ? $"پیشنهاد {index + 1}" : $"Pick {index + 1}");
        }
        _ = LoadCoverAsync(featureIndex, featureCover);
        featureCard.Background = Ink(11, 255, 255, 255);
    }
    private async Task LoadCoverAsync(int index, Image target)
    {
        try
        {
            using var stream = typeof(StartProfileView).Assembly.GetManifestResourceStream("StartNews." + Covers[index]);
            if (stream is null) return;
            using var input = stream.AsRandomAccessStream();
            var cover = new BitmapImage { DecodePixelWidth = 480 };
            await cover.SetSourceAsync(input);
            await root.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                target.Source = cover;
            });
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine(error.Message);
        }
    }
}
