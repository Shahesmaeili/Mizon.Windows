// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.Numerics;
using Windows.UI;

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed partial class ParticleGlobeSatellite
{
    public Matrix4x4 Basis;
    public float Radius, Speed, Phase;
    public Vector4 Color;
}
