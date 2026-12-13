
using Mizon.Windows.Shared.Mvvm;
namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicReactionItemViewModel : ViewModelBase
{
    public int Count
    {
        get => field;
        set => SetField(ref field, value);
    }

    public string Emoji { get; set; } = null!;

    public bool ReactedByMe
    {
        get => field;
        set => SetField(ref field, value);
    }


    internal bool IsSaving { get; set; }

    public Guid MusicReactionTypePublicId { get; set; }
}
