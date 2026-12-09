// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.

namespace Mizon.Windows.Features.Vpn.Globe;

internal sealed partial record ParticleGlobeCountryEntry(string Code, string Name, float LatRad = 0f, float LonRad = 0f, float Spread = 0f, int[]? Border = null);
