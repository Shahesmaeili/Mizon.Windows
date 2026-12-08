using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml.Media;


namespace Mizon.Windows.Features.Music.Details;

public class EqualizerCommentItemViewModel : ViewModelBase
{
    public Guid PublicId { get; init; }
    public TimeSpan? Timestamp { get; init; }
    public string Text { get; init; } = string.Empty;
    public double CanvasTop { get; init; }
    public bool IsOwnComment { get; init; }
    public bool IsOtherComment => !IsOwnComment;
    public LocalizationService Localization => LocalizationService.Current;

    public string OwnerHint(int revision) =>
        IsOwnComment ? Localization.GetString("MusicDetails/OwnWaveformComment", revision) : string.Empty;


    public double CanvasLeft
    {
        get => field;
        set => SetField(ref field, value);
    } = 80;

    public ImageSource? ImageSource { get => field; set => SetField(ref field, value); }
}
