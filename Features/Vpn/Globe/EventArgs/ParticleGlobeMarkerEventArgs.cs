// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.

namespace Mizon.Windows.Features.Vpn.Globe;

public sealed partial class ParticleGlobeMarkerEventArgs : EventArgs
{
    public ParticleGlobeMarkerEventArgs(ParticleGlobeMarker marker) => Marker = marker;

    public ParticleGlobeMarker Marker { get; }
}
