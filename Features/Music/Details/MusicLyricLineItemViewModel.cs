using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using Mizon.Windows.Features.Music.Details.Controls;

namespace Mizon.Windows.Features.Music.Details;

public sealed class MusicLyricLineItemViewModel : ViewModelBase
{
    private static readonly Brush ActiveLineBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(54, 0, 120, 212));
    private static readonly Brush TransparentBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));

    public int StartTimeInMilliseconds { get; init; }
    public int EndTimeInMilliseconds { get; init; }
    public int LineOrder { get; init; }
    public string Text { get; init; } = string.Empty;
    public ObservableCollection<MusicLyricWordItemViewModel> Words { get; } = [];

    public FontFamily LineFont => TimedLyricHeader.ResolveLyricFont(Text);
    public double LineOpacity => IsActive ? 1 : .68;

    public bool HasTimedWords => Words.Count > 0;

    public string UntimedText => HasTimedWords ? string.Empty : Text;

    public bool IsActive
    {
        get => field;
        set
        {
            if (!SetField(ref field, value))
                return;

            OnPropertyChanged(nameof(Background));
            OnPropertyChanged(nameof(LineOpacity));
        }
    }

    // A line without word timing is highlighted as one unit.
    public Brush Background => HasTimedWords || !IsActive ? TransparentBrush : ActiveLineBrush;
}

public sealed class MusicLyricWordItemViewModel : ViewModelBase
{
    private static readonly Brush ActiveWordBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(190, 0, 120, 212));
    private static readonly Brush TransparentBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));

    public int StartTimeInMilliseconds { get; init; }
    public int EndTimeInMilliseconds { get; init; }
    public int WordOrder { get; init; }
    public string Text { get; init; } = string.Empty;

    public bool IsActive
    {
        get => field;
        set
        {
            if (!SetField(ref field, value))
                return;

            OnPropertyChanged(nameof(Background));
        }
    }

    public Brush Background => IsActive ? ActiveWordBrush : TransparentBrush;
}
