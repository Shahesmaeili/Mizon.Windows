// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.

namespace Mizon.Windows.Features.Vpn.Globe;

public sealed partial class ParticleGlobeCountryEventArgs : EventArgs
{
    public ParticleGlobeCountryEventArgs(string code, string name)
    {
        Code = code;
        Name = name;
    }

    public string Code { get; }
    public string Name { get; }
}
