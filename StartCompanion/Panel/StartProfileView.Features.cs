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
    private readonly TextBlock featureHeading = new() { FontSize = 13, Foreground = White };
    private readonly TextBlock featureTitle = new() { FontSize = 18, Foreground = White, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock featureCaption = new() { FontSize = 12, Foreground = Ink(215, 255, 255, 255) };
    private readonly TextBlock featureCount = new() { FontSize = 11, Foreground = White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border featureCard = new() { CornerRadius = new CornerRadius(10), MinHeight = 112, Padding = new Thickness(12) };
    private readonly Button previous = new() { Content = new SymbolIcon(Symbol.Back), MinWidth = 34 };
    private readonly Button next = new() { Content = new SymbolIcon(Symbol.Forward), MinWidth = 34 };
    private readonly Button overflow = new() { Content = new SymbolIcon(Symbol.More), VerticalAlignment = VerticalAlignment.Center };
    private readonly MenuFlyout menu = new() { Placement = Windows.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedRight };
    private readonly MenuFlyoutItem openApp = new() { Icon = new SymbolIcon(Symbol.OpenPane) };
    private readonly MenuFlyoutItem nextFeature = new() { Icon = new SymbolIcon(Symbol.Video) };
    private Storyboard? featureTransition;
    private int featureIndex;

    private static SymbolIcon Icon(Symbol symbol, double size) => new()
    {
        Symbol = symbol, Foreground = White, Width = size, Height = size,
        RenderTransformOrigin = new Point(.5, .5),
        RenderTransform = new ScaleTransform { ScaleX = .8, ScaleY = .8 },
    };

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
        var heading = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 12) };
        heading.Children.Add(portraitBox);
        heading.Children.Add(identity);
        return heading;
    }

    private UIElement CreatePanelBody()
    {
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(content);

        var features = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(18, 8, 18, 16), VerticalAlignment = VerticalAlignment.Bottom,
        };
        features.Children.Add(featureHeading);
        var copy = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
        copy.Children.Add(featureCaption);
        copy.Children.Add(featureTitle);
        featureCard.Child = copy;
        features.Children.Add(featureCard);
        var controls = new Grid { FlowDirection = FlowDirection.LeftToRight };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.Children.Add(previous);
        Grid.SetColumn(featureCount, 1);
        controls.Children.Add(featureCount);
        Grid.SetColumn(next, 2);
        controls.Children.Add(next);
        features.Children.Add(controls);
        previous.Click += (_, _) => MoveFeature(-1);
        next.Click += (_, _) => MoveFeature(1);
        AutomationProperties.SetLiveSetting(featureTitle, Windows.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Grid.SetRow(features, 1);
        body.Children.Add(features);
        var scroll = new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        scroll.SizeChanged += (_, args) => body.MinHeight = args.NewSize.Height;
        return scroll;
    }

    private Grid CreateFooter()
    {
        var shelf = new Grid { Padding = new Thickness(12, 0, 14, 0) };
        shelf.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        shelf.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shelf.Children.Add(navigationStatus);
        Grid.SetColumn(overflow, 1);
        shelf.Children.Add(overflow);
        menu.Items.Add(openApp);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(nextFeature);
        overflow.Flyout = menu;
        openApp.Click += (_, args) => OpenDestination(profile.Visibility == Visibility.Visible ? destinations[1] : signIn, args);
        nextFeature.Click += (_, _) => MoveFeature(1);
        root.Unloaded += (_, _) => { featureTransition?.Stop(); menu.Hide(); };
        return shelf;
    }

    private void StyleDestinations()
    {
        Symbol[] symbols = [Symbol.Audio, Symbol.Video, Symbol.AllApps, Symbol.World];
        for (var index = 0; index < destinations.Length; index++)
        {
            var button = destinations[index];
            var label = (string)button.Content;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.Add(Icon(symbols[index], 18));
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = White, VerticalAlignment = VerticalAlignment.Center });
            button.Content = row;
            AutomationProperties.SetName(button, label);
        }
    }

    private void LocalizeFeatures()
    {
        featureHeading.Text = isPersian ? "پیشنهاد فیلم و سریال" : "Film & series picks";
        AutomationProperties.SetName(previous, isPersian ? "پیشنهاد قبلی" : "Previous pick");
        AutomationProperties.SetName(next, isPersian ? "پیشنهاد بعدی" : "Next pick");
        AutomationProperties.SetName(overflow, isPersian ? "گزینه‌های بیشتر" : "More options");
        openApp.Text = isPersian ? "باز کردن میزون" : "Open Mizon";
        nextFeature.Text = isPersian ? "پیشنهاد بعدی" : "Next pick";
        ShowFeature();
    }

    private void MoveFeature(int direction)
    {
        featureIndex = (featureIndex + direction + 3) % 3;
        var opacity = featureCard.Opacity;
        featureTransition?.Stop();
        ShowFeature();
        if (!new UISettings().AnimationsEnabled) return;
        var fade = new DoubleAnimation
        {
            From = Math.Min(.5, opacity), To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(fade, featureCard);
        Storyboard.SetTargetProperty(fade, "Opacity");
        featureTransition = new Storyboard();
        featureTransition.Children.Add(fade);
        featureTransition.Begin();
    }

    private void ShowFeature()
    {
        var (title, caption, color) = featureIndex switch
        {
            0 => ("Silo", isPersian ? "سریال · علمی‌تخیلی" : "Series · Science fiction", Color.FromArgb(255, 33, 86, 107)),
            1 => ("Dune: Part Two", isPersian ? "فیلم · ماجراجویی" : "Film · Adventure", Color.FromArgb(255, 128, 69, 40)),
            _ => ("Severance", isPersian ? "سریال · معمایی" : "Series · Mystery", Color.FromArgb(255, 65, 77, 134)),
        };
        featureTitle.Text = title;
        featureCaption.Text = caption;
        featureCount.Text = $"{featureIndex + 1} / 3";
        var gradient = new LinearGradientBrush { StartPoint = new Point(1, 0), EndPoint = new Point(0, 1) };
        gradient.GradientStops.Add(new GradientStop { Color = color, Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 18, 24, 41), Offset = 1 });
        featureCard.Background = gradient;
    }
}
