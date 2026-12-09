// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.Numerics;

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed partial class ParticleGlobeOrbit
{
    public Matrix4x4 Basis;
    public float[] Angle = null!, Radius = null!, Lift = null!;
    public float Speed;
    public int Count;
}
