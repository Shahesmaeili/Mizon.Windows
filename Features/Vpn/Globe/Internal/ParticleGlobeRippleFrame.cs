// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.Numerics;

namespace Mizon.Windows.Features.Vpn.Globe;

internal partial struct ParticleGlobeRippleFrame
{
    public Vector3 Center;
    public float Distance, Width, Lo, Hi, Amp;
    public float Lon, Merc;
}
