using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

internal sealed class StartProfileView
{
    private readonly StackPanel root = new() { Padding = new Thickness(18), Spacing = 8 };
    private readonly TextBlock displayName = new() { FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Image avatar = new() { Width = 48, Height = 48, Stretch = Stretch.UniformToFill };
    private readonly HyperlinkButton signIn = Link("login");
    private readonly HyperlinkButton[] destinations;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Border profile;
    private int generation;
    private long revision = -1;
    private bool refreshing;

    private StartProfileView()
    {
        var avatarFrame = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Child = avatar,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(55, 128, 128, 128)),
        };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        displayName.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(avatarFrame);
        heading.Children.Add(displayName);
        profile = new Border { Child = heading, Visibility = Visibility.Collapsed };
        root.Children.Add(profile);
        destinations = [Link("music"), Link("movies"), Link("apps"), Link("vpn")];
        SetLabels(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa");
        root.Children.Add(signIn);
        foreach (var destination in destinations) root.Children.Add(destination);
        ClearProfile();
        root.Loaded += (_, _) =>
        {
            timer.Start();
            Refresh();
        };
        root.Unloaded += (_, _) =>
        {
            ++generation;
            timer.Stop();
            ClearProfile();
        };
        timer.Tick += (_, _) =>
        {
            if (root.IsLoaded) Refresh();
        };
    }

    internal static UIElement Create() => new StartProfileView().root;

    private static HyperlinkButton Link(string destination) => new()
    {
        NavigateUri = new Uri("mizon://" + destination),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left,
        MinHeight = 38,
    };

    private void SetLabels(bool persian)
    {
        root.FlowDirection = persian ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        signIn.Content = persian ? "ورود به میزون" : "Sign in to Mizon";
        destinations[0].Content = persian ? "موسیقی" : "Music";
        destinations[1].Content = persian ? "فیلم و سریال" : "Movies & series";
        destinations[2].Content = persian ? "اپ‌ها" : "Apps";
        destinations[3].Content = "VPN";
    }

    private async void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        var current = generation;
        try
        {
            var snapshot = await Task.Run(StartProfileChannel.Read);
            if (current != generation || !root.IsLoaded) return;
            if (snapshot is not { } account)
            {
                ClearProfile();
                return;
            }
            if (revision == account.Revision) return;
            revision = account.Revision;
            SetLabels(account.Persian);
            displayName.Text = account.Name;
            profile.Visibility = Visibility.Visible;
            signIn.Visibility = Visibility.Collapsed;
            foreach (var destination in destinations) destination.Visibility = Visibility.Visible;
            avatar.Source = null;
            if (account.Photo is not { } path || !Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\", StringComparison.Ordinal)) return;

            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var image = new BitmapImage { DecodePixelWidth = 96 };
            await image.SetSourceAsync(stream);
            if (current == generation && root.IsLoaded && revision == account.Revision)
                avatar.Source = image;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            // Profile artwork is optional during cache replacement or sign-out.
        }
        finally { refreshing = false; }
    }

    private void ClearProfile()
    {
        revision = -1;
        profile.Visibility = Visibility.Collapsed;
        signIn.Visibility = Visibility.Visible;
        foreach (var destination in destinations) destination.Visibility = Visibility.Collapsed;
        displayName.Text = string.Empty;
        avatar.Source = null;
    }

}
