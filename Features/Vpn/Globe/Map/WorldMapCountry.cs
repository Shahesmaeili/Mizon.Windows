// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using Windows.Foundation;

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed class WorldMapCountry
{
    internal WorldMapCountry(string code, string name, Rect mainBounds, List<WorldMapShapeData> shapes)
    {
        Code = code;
        Name = name;
        MainBounds = mainBounds;
        Shapes = shapes;
    }

    public string Code { get; }
    public string Name { get; }
    public Rect MainBounds { get; }
    internal List<WorldMapShapeData> Shapes { get; }
}
