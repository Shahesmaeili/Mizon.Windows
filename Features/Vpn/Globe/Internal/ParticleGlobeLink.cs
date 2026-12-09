// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.IO;
using System.Numerics;

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed partial class ParticleGlobeLink
{
    public ParticleGlobeArcState Path = null!;
    public Vector3 A, B;
    public float Age;
}
