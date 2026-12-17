using Mizon.Windows.Infrastructure.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class MusicContributorChip : UserControl
{
    public MusicContributorChip() => InitializeComponent();

    public static readonly DependencyProperty ContributorProperty = DependencyProperty.Register(
        nameof(Contributor), typeof(MusicContributorItemViewModel), typeof(MusicContributorChip), new PropertyMetadata(null));

    public MusicContributorItemViewModel? Contributor
    {
        get => (MusicContributorItemViewModel?)GetValue(ContributorProperty);
        set => SetValue(ContributorProperty, value);
    }

    public LocalizationService Localization => LocalizationService.Current;
    internal PersonPicture Portrait => ContributorPortrait;
    public event RoutedEventHandler? ProfileInvoked;

    private void Profile_Click(object sender, RoutedEventArgs args) => ProfileInvoked?.Invoke(this, args);
}
