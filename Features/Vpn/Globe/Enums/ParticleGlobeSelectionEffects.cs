// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.

namespace Mizon.Windows.Features.Vpn.Globe;

[Flags]
public enum ParticleGlobeSelectionEffects
{
    None = 0,
    Highlight = 1,
    Pulse = 2,
    Outline = 4,
    DimOthers = 8,
    All = Highlight | Pulse | Outline | DimOthers,
}
