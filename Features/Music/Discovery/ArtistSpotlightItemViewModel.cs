using Mizon.Windows.Features.Music.Catalog;
using Mizon.Windows.Infrastructure.Localization;
using System.Globalization;
using System.Linq;

namespace Mizon.Windows.Features.Music.Discovery;

public sealed class ArtistSpotlightItemViewModel
{
    private static LocalizationService Localization => LocalizationService.Current;

    public required TopArtistItemViewModel Artist { get; init; }
    public Guid? ModelMediaId { get; init; }
    public string? ModelAttribution { get; init; }
    public float ModelYawInDegrees { get; init; }
    public float ModelViewScale { get; init; } = 1;
    public float ModelVerticalFocus { get; init; }
    public int SongCount { get; init; }
    public int[] DailyPlays { get; init; } = [];
    public IReadOnlyList<DiscoveryMusicItemViewModel> LatestMusics { get; init; } = [];
    public string SongCountText => Format(SongCount);
    public string WeeklyPlaysText => Format(DailyPlays.Sum(x => (long)x));

    private static string Format(long value) => value.ToString("N0", CultureInfo.GetCultureInfo(Localization.LanguageTag));
}
