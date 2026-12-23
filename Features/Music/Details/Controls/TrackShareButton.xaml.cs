using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Infrastructure.Localization;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class TrackShareButton : UserControl
{
    internal void SetAccent(Microsoft.UI.Xaml.Media.Brush brush)
    {
        ShareOutline.Stroke = brush;
        ShareProgress.Foreground = brush;
        CopyProgress.Foreground = brush;
    }

    public TrackShareButton() => InitializeComponent();

    public event RoutedEventHandler? ShareRequested;
    public event RoutedEventHandler? CopyRequested;

    public LocalizationService Localization => LocalizationService.Current;

    private string Text(string key, int revision) => Localization.GetString($"MusicDetails/{key}", revision);

    internal void SetSharePending(bool pending)
    {
        ShareIcon.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
        ShareProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        ShareProgress.IsActive = pending;
    }

    internal bool IsCopyPending => CopyProgress.IsActive;

    internal void SetCopyPending(bool pending)
    {
        CopyIcon.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
        CopyProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        CopyProgress.IsActive = pending;
    }

    private void Share_Click(object sender, RoutedEventArgs args) => ShareRequested?.Invoke(this, args);
    private void Copy_Click(object sender, RoutedEventArgs args) => CopyRequested?.Invoke(this, args);
}
