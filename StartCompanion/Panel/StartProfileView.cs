using Mizon.Windows.Shell.Navigation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

internal sealed partial class StartProfileView
{
    private readonly Grid root = new();
    private readonly StackPanel content = new() { Padding = new Thickness(18, 14, 18, 18), Spacing = 0 };
    private readonly Border footer = new()
    {
        Height = 62,
        CornerRadius = new CornerRadius(0, 0, 12, 12),
        BorderThickness = new Thickness(0, 1, 0, 0),
        BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(25, 255, 255, 255)),
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(43, 0, 0, 0)),
    };
    private readonly StackPanel navigationStatus = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressRing navigationProgress = new() { Width = 16, Height = 16, Visibility = Visibility.Collapsed };
    private readonly TextBlock navigationText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private CancellationTokenSource? navigation;
    private string? packageFamily;
    private bool isPersian;
    private readonly TextBlock displayName = new() { FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
    private readonly ImageBrush avatar = new() { Stretch = Stretch.UniformToFill };
    private readonly HyperlinkButton signIn = Link("login");
    private readonly HyperlinkButton[] destinations;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Border profile;
    private int generation;
    private long revision = -1;

    private StartProfileView()
    {
        var heading = CreateHeading();
        heading.Children.Add(StartPanelFonts.Render(displayName));
        displayName.FontSize = 12;
        displayName.Foreground = Ink(200, 237, 241, 252);
        profile = new Border { Child = heading, Visibility = Visibility.Collapsed, Padding = new Thickness(18, 18, 18, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(profile);
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scrollBody = CreatePanelBody();
        Grid.SetRow(scrollBody, 1);
        root.Children.Add(scrollBody);
        navigationStatus.Children.Add(navigationProgress);
        navigationStatus.Children.Add(StartPanelFonts.Render(navigationText));
        footer.Child = CreateFooter();
        AutomationProperties.SetLiveSetting(navigationText, Windows.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        destinations = [Link("music"), Link("movies"), Link("apps"), Link("vpn")];
        SetLabels(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa");
        content.Children.Add(signIn);
        foreach (var destination in destinations) content.Children.Add(destination);
        signIn.Click += OpenDestination;
        foreach (var destination in destinations) destination.Click += OpenDestination;
        ClearProfile();
        root.Loaded += (_, _) =>
        {
            timer.Start();
            Refresh();
        };
        root.Unloaded += (_, _) =>
        {
            ++generation;
            navigation?.Cancel();
            SetNavigationStatus(null, false);
            timer.Stop();
            ClearProfile();
        };
        timer.Tick += (_, _) =>
        {
            if (root.IsLoaded) Refresh();
        };
    }

    internal static StartProfileView Create() => new();
    internal UIElement Element => root;
    internal void SetFooterHeight(double height)
    {
        if (height is >= 36 and <= 100 && Math.Abs(footer.Height - height) >= .5) footer.Height = height;
    }

    private static HyperlinkButton Link(string destination) => new()
    {
        Tag = destination,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left,
        Height = 42,
        MinHeight = 42,
        Padding = new Thickness(6, 0, 6, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        Foreground = White,
    };

    private void SetLabels(bool persian)
    {
        isPersian = persian;
        AutomationProperties.SetName(cloudOpen, persian ? "پیشنهاد آهنگ" : "Suggest a song");
        displayName.FontFamily = NewsFont();
        signIn.FontFamily = NewsFont();
        root.FlowDirection = persian ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var signInLabel = persian ? "ورود به میزون" : "Sign in to Mizon";
        signIn.Content = StartPanelFonts.Render(new TextBlock { Text = signInLabel, Foreground = White });
        AutomationProperties.SetName(signIn, signInLabel);
        destinations[0].Content = persian ? "موسیقی" : "Music";
        destinations[1].Content = persian ? "فیلم و سریال" : "Movies & series";
        destinations[2].Content = persian ? "اپ‌ها" : "Apps";
        destinations[3].Content = "VPN";
        StyleDestinations();
        LocalizeFeatures();
    }

    private void Refresh()
    {
        if (!root.IsLoaded) return;
        // A dispatcher timer already runs on Start's UI thread. The channel read
        // is bounded and nonblocking. Native Start supplies no managed UI context.
        if (!StartProfileChannel.TryRead(out var snapshot)) return;
        if (snapshot is not { } account)
        {
            ClearProfile();
            return;
        }
        if (revision == account.Revision) return;
        revision = account.Revision;
        SetLabels(account.Persian);
        packageFamily = account.PackageFamily;
        displayName.Text = account.Name;
        profile.Visibility = Visibility.Visible;
        cloudSlot.Visibility = Visibility.Visible;
        RefreshCloudSlot();
        signIn.Visibility = Visibility.Collapsed;
        foreach (var destination in destinations) destination.Visibility = Visibility.Visible;
        avatar.ImageSource = null;
        portrait.Fill = PortraitPlaceholder;
        if (account.Photo is { } path && Path.IsPathFullyQualified(path) &&
            !path.StartsWith(@"\", StringComparison.Ordinal))
            _ = LoadAvatarAsync(root.Dispatcher, path, generation, account.Revision);
    }

    private async void OpenDestination(object sender, RoutedEventArgs args)
    {
        if (navigation is not null || sender is not HyperlinkButton { Tag: string route }) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        navigation = request;
        var current = generation;
        var dispatcher = root.Dispatcher;
        SetNavigationStatus(isPersian ? "در حال باز کردن میزون…" : "Opening Mizon…", true);
        string? failure = null;
        try
        {
            var uri = new Uri("mizon://" + route);
            if (packageFamily is not { Length: > 0 } family)
            {
                if (!await Windows.System.Launcher.LaunchUriAsync(uri).AsTask(request.Token))
                    failure = "not_opened";
            }
            else
            {
                var requestId = Guid.NewGuid();
                var input = new ValueSet
                {
                    [AppDeepLinkResultProtocol.VersionKey] = AppDeepLinkResultProtocol.Version,
                    [AppDeepLinkResultProtocol.RequestIdKey] = requestId.ToString("D"),
                };
                var options = new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = family };
                var response = await Windows.System.Launcher.LaunchUriForResultsAsync(uri, options, input).AsTask(request.Token);
                if (response.Status != Windows.System.LaunchUriStatus.Success)
                    failure = "not_opened";
                else if (response.Result is not { } values ||
                    !values.TryGetValue(AppDeepLinkResultProtocol.ResponseKey, out var raw) ||
                    !AppDeepLinkResultProtocol.TryParse(raw as string, requestId, out var result) ||
                    result?.Success != true)
                    failure = "not_confirmed";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { failure = "not_confirmed"; }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            failure = "not_opened";
        }
        finally
        {
            try
            {
                await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (!ReferenceEquals(navigation, request)) return;
                    navigation = null;
                    if (current != generation || !root.IsLoaded) return;
                    var status = failure switch
                    {
                        "not_confirmed" => isPersian ? "باز شدن صفحه تأیید نشد." : "Opening the page was not confirmed.",
                        "not_opened" => isPersian ? "میزون باز نشد." : "Mizon did not open.",
                        _ => null,
                    };
                    SetNavigationStatus(status, false);
                });
            }
            catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        }
    }

    private void SetNavigationStatus(string? text, bool pending)
    {
        navigationText.Text = text ?? string.Empty;
        navigationProgress.IsActive = pending;
        navigationProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        signIn.IsEnabled = !pending;
        foreach (var destination in destinations) destination.IsEnabled = !pending;
    }

    private async Task LoadAvatarAsync(CoreDispatcher dispatcher, string path, int current, long accountRevision)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            IAsyncAction? decode = null;
            await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (current != generation || !root.IsLoaded || revision != accountRevision) return;
                var image = new BitmapImage { DecodePixelWidth = 96 };
                decode = image.SetSourceAsync(stream);
                avatar.ImageSource = image;
                portrait.Fill = avatar;
            });
            if (decode is not null) await decode;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            // Profile artwork is optional during cache replacement or sign-out.
        }
    }

    private void ClearProfile()
    {
        revision = -1;
        packageFamily = null;
        profile.Visibility = Visibility.Collapsed;
        cloudSlot.Visibility = Visibility.Collapsed;
        StopCloudSlot();
        signIn.Visibility = Visibility.Visible;
        foreach (var destination in destinations) destination.Visibility = Visibility.Collapsed;
        displayName.Text = string.Empty;
        avatar.ImageSource = null;
        portrait.Fill = PortraitPlaceholder;
    }

}
