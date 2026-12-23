using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Mizon.Windows.Features.Music.Details;

public class EqualizerBarItemViewModel : ViewModelBase
{
    public Thickness TopHitMargin => new(0, 0, 0, MusicWaveformTimeline.SeekLaneClearance);
    public Thickness BottomHitMargin => new(0, MusicWaveformTimeline.CommentLaneClearance, 0, 0);

    public int TopHeight
    {
        get => field;
        set => SetField(ref field, value);
    }

    public LinearGradientBrush? DemoIntensityBrush { get; init; }
    public double DemoIntensityHeight { get; init; }

    public SolidColorBrush TopColor
    {
        get => field;
        set => SetField(ref field, value);
    } = null!;

    public int BottomHeight
    {
        get => field;
        set => SetField(ref field, value);
    }

    public SolidColorBrush BottomColor
    {
        get => field;
        set => SetField(ref field, value);
    } = null!;

}
