using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mizon.Windows.Features.Music.Video;

public sealed partial class MusicVideoPrint : UserControl
{
    public MusicVideoPrint() => InitializeComponent();

    internal void SetClip(string id)
    {
        Neon.Visibility = id == "neon-run" ? Visibility.Visible : Visibility.Collapsed;
        Ember.Visibility = id == "afterglow" ? Visibility.Visible : Visibility.Collapsed;
        Tide.Visibility = id == "blue-hour" ? Visibility.Visible : Visibility.Collapsed;
    }
}
