using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace Mizon.Windows.Shell;

using Mizon.Windows.Messenger;
using Mizon.Windows.Shared.Controls;
using Mizon.Windows.Infrastructure.Localization;
using System.Linq;
public sealed partial class SectionLandingPage : Page
{
    private readonly StackPanel _catalog = new() { Spacing = 10 };
    private readonly Image _icon = new() { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _title = new() { FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Left };
    public string Destination { get; private set; } = string.Empty;

    public SectionLandingPage()
    {
        FontFamily = (FontFamily)Application.Current.Resources["IranSansFont"];
        var content = new StackPanel { Spacing = 16, MaxWidth = 480, Padding = new Thickness(28), FlowDirection = FlowDirection.RightToLeft };
        content.Children.Add(_icon);
        content.Children.Add(_title);
        content.Children.Add(_catalog);
        Content = new Border
        {
            Child = content, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(16, 255, 255, 255))
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs args)
    {
        base.OnNavigatedTo(args);
        Destination = args.Parameter is Dictionary<string, object> parameters && parameters.TryGetValue("Section", out var section) && section is "apps" ? "apps" : "movies";
        _title.Text = Destination == "apps" ? "برنامه‌ها" : "فیلم و سریال";
        _icon.Source = new BitmapImage(new Uri($"ms-appx:///Assets/JumpList/{(Destination == "apps" ? "Apps" : "Video")}.png"));
        var link = (args.Parameter as Dictionary<string, object>)?.GetValueOrDefault("Media") as string;
        ShowItem(MessengerMediaLink.Screen.FirstOrDefault(m => m.Link == link));
    }

    private void ShowItem(MessengerMediaLink? selected)
    {
        bool fa = LocalizationService.Current.IsPersian;
        _catalog.Children.Clear();
        _title.Text = selected?.Title ?? (fa ? "فیلم و سریال" : "TV and Movies");
        if (selected == null)
        {
            foreach (var item in MessengerMediaLink.Screen)
            {
                var row = new FeatureButton { HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = new StackPanel { Children = { new TextBlock { Text = item.Title },
                        new TextBlock { Text = item.Caption, Opacity = .7, FontSize = 12 } } } };
                row.Click += (_, _) => ShowItem(item);
                _catalog.Children.Add(row);
            }
            return;
        }
        _catalog.Children.Add(new TextBlock { Text = selected.Caption });
        var share = new FeatureButton { Content = fa ? "اشتراک‌گذاری در گفتگو" : "Share in chat" };
        share.Click += async (_, _) => await MediaShareDialog.ShowAsync(this, selected);
        _catalog.Children.Add(share);
        var back = new FeatureButton { Content = fa ? "همهٔ عنوان‌ها" : "All titles" };
        back.Click += (_, _) => ShowItem(null);
        _catalog.Children.Add(back);
    }
}
