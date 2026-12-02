using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Globalization;
using System.Numerics;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoSleeve : UserControl
{
    private readonly UISettings _motion = new();
    private Vector3Transition? _pushIn;

    public MusicVideoSleeve()
    {
        InitializeComponent();
    }

    internal void Configure(ImageSource? poster, Color accent, int seconds)
    {
        SetPoster(poster);
        ((SolidColorBrush)Resources["PrintAccent"]).Color = accent;
        DurationText.Text = TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    internal void SetPoster(ImageSource? poster)
    {
        if (ReferenceEquals(poster, Poster.Source)) return;
        SetEmphasized(false, animate: false);
        Poster.Source = poster;
    }

    internal void SetEmphasized(bool emphasized, bool animate)
    {
        var motionEnabled = _motion.AnimationsEnabled && IsLoaded;
        var scale = emphasized && motionEnabled ? new Vector3(1.065f, 1.065f, 1) : Vector3.One;
        if (animate && motionEnabled && Poster.Scale == scale) return;

        Poster.ScaleTransition = animate && motionEnabled
            ? _pushIn ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(220) }
            : null;
        Poster.CenterPoint = new Vector3((float)(Poster.ActualWidth * .5), (float)(Poster.ActualHeight * .5), 0);
        Poster.Scale = scale;
    }

    private void Sleeve_Unloaded(object sender, RoutedEventArgs args)
    {
        SetEmphasized(false, animate: false);
        _pushIn = null;
    }

    internal void SetTitle(string title) => TitleText.Text = title;

    internal void SetSelected(bool selected) =>
        SelectedFrame.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;

    internal void SetWide(bool wide)
    {
        PaperEdge.Width = wide ? 13 : 7;
        TitleText.FontSize = wide ? 17 : 12;
        TitleText.Margin = wide ? new Thickness(23, 0, 10, 8) : new Thickness(12, 0, 5, 5);
        TimeTab.Margin = wide ? new Thickness(9) : new Thickness(5);
    }
}
