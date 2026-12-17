using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml.Media;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

public sealed class MusicContributorItemViewModel : ViewModelBase
{
    public Guid PersonPublicId { get; init; }
    public Guid? ProfileMediaPublicId { get; init; }
    public ImageSource? Portrait
    {
        get => field;
        set => SetField(ref field, value);
    }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName => string.IsNullOrWhiteSpace(FirstName) ? LastName : $"{FirstName} {LastName}";
    public string Initials => $"{(FirstName.Length > 0 ? FirstName[0] : ' ')}{(LastName.Length > 0 ? LastName[0] : ' ')}".Trim().ToUpperInvariant();
    public MusicContributorRoleViewModel[] Roles { get; init; } = [];
    public LocalizationService Localization => LocalizationService.Current;
    public string RoleSummary(int revision) => string.Join(Localization.IsPersian ? "، " : ", ",
        Roles.Select(role => role.DisplayName(revision)));
}

public sealed class MusicContributorRoleViewModel(Guid publicId, string title, string? persianTitle)
{
    public Guid PublicId { get; } = publicId;
    public bool IsVocal => title is "LeadVocal" or "FeaturedVocal";
    public LocalizationService Localization => LocalizationService.Current;

    public string DisplayName(int revision)
    {
        if (Localization.IsPersian && !string.IsNullOrWhiteSpace(persianTitle))
            return persianTitle;

        return title switch
        {
            "LeadVocal" => Localization.GetString("MusicDetails/RoleLeadVocal"),
            "FeaturedVocal" => Localization.GetString("MusicDetails/RoleFeaturedVocal"),
            "MixingEngineer" => Localization.GetString("MusicDetails/RoleMixingEngineer"),
            "MasteringEngineer" => Localization.GetString("MusicDetails/RoleMasteringEngineer"),
            "RecordingEngineer" => Localization.GetString("MusicDetails/RoleRecordingEngineer"),
            "Composer" => Localization.GetString("MusicDetails/RoleComposer"),
            "Arranger" => Localization.GetString("MusicDetails/RoleArranger"),
            "Remixer" => Localization.GetString("MusicDetails/RoleRemixer"),
            "Lyricist" => Localization.GetString("MusicDetails/RoleLyricist"),
            "Producer" => Localization.GetString("MusicDetails/RoleProducer"),
            "Instrumentalist" => Localization.GetString("MusicDetails/RoleInstrumentalist"),
            "Guitarist" => Localization.GetString("MusicDetails/RoleGuitarist"),
            "Director" => Localization.GetString("MusicDetails/RoleDirector"),
            "Artwork" => Localization.GetString("MusicDetails/RoleArtwork"),
            "Publisher" => Localization.GetString("MusicDetails/RolePublisher"),
            _ => title
        };
    }

    public FluentIcons.Common.Symbol Icon => title switch
    {
        "LeadVocal" or "FeaturedVocal" => FluentIcons.Common.Symbol.PersonVoice,
        "Composer" or "Arranger" or "Remixer" => FluentIcons.Common.Symbol.MusicNote1,
        "Lyricist" => FluentIcons.Common.Symbol.Edit,
        "Producer" or "MixingEngineer" or "MasteringEngineer" or "RecordingEngineer" => FluentIcons.Common.Symbol.HeadphonesSoundWave,
        "Instrumentalist" => FluentIcons.Common.Symbol.MusicNote2,
        "Guitarist" => FluentIcons.Common.Symbol.Guitar,
        "Director" => FluentIcons.Common.Symbol.Video,
        "Artwork" => FluentIcons.Common.Symbol.Camera,
        "Publisher" => FluentIcons.Common.Symbol.Building,
        _ => FluentIcons.Common.Symbol.Record
    };
}
