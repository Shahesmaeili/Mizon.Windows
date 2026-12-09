// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.Numerics;

namespace Mizon.Windows.Features.Vpn.Globe;

public sealed partial class ParticleGlobeArc
{
    internal Vector3 A, B;
    internal float Omega, Height;
    internal Vector3? Rgb;
    internal float Age;
}
