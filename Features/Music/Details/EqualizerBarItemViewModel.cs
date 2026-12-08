using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml.Media;

namespace Mizon.Windows.Features.Music.Details;

public class EqualizerBarItemViewModel : ViewModelBase
{
    public int TopHeight
    {
        get => field;
        set => SetField(ref field, value);
    }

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
