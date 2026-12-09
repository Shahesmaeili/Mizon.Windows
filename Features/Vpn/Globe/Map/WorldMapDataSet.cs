// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using Windows.Foundation;

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed partial class WorldMapDataSet
{
    public WorldMapDataSet(Size mapSize, List<WorldMapCountry> countries)
    {
        MapSize = mapSize;
        Countries = countries;
    }

    public Size MapSize { get; }
    public List<WorldMapCountry> Countries { get; }
}
