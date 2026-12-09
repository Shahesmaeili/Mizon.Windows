using Mizon.API.Client.Responses.Musics;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

internal sealed record MusicContributorCredits(MusicContributorItemResponse Person, Guid? PortraitPublicId,
    MusicContributorItemResponse[] Roles)
{
    internal static IEnumerable<MusicContributorCredits> Group(IEnumerable<MusicContributorItemResponse> credits) =>
        credits.Where(credit => credit.PersonPublicId != Guid.Empty)
            .GroupBy(credit => credit.PersonPublicId)
            .Select(person => new MusicContributorCredits(
                person.First(),
                person.Select(credit => credit.ProfileMediaPublicId).FirstOrDefault(id => id.GetValueOrDefault() != Guid.Empty),
                person.Where(credit => !string.IsNullOrWhiteSpace(credit.MusicContributorTypeTitle))
                    .DistinctBy(credit => (credit.MusicContributorTypePublicId, credit.MusicContributorTypePublicId == Guid.Empty
                        ? credit.MusicContributorTypeTitle.ToUpperInvariant() : null))
                    .ToArray()));
}
