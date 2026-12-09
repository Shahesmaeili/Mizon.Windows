# DevWinUI ParticleGlobe

The VPN page hosts the original DevWinUI ParticleGlobe renderer and default palette. The public control options remain available in the local namespace. The centered host uses the Gallery's 480 DIP desktop height and shrinks to 264 DIP in the compact layout.

Upstream revision: [bd008396fee54514f0e19c6bca93bf46d0db7634](https://github.com/ghost1372/DevWinUI/tree/bd008396fee54514f0e19c6bca93bf46d0db7634).

- [Renderer and options](https://github.com/ghost1372/DevWinUI/tree/bd008396fee54514f0e19c6bca93bf46d0db7634/dev/DevWinUI/Controls/Win2DAndComposition/ParticleGlobe)
- [WinUI template](https://github.com/ghost1372/DevWinUI/blob/bd008396fee54514f0e19c6bca93bf46d0db7634/dev/DevWinUI/Themes/Styles/Controls/ParticleGlobe.xaml)
- [World map asset](https://github.com/ghost1372/DevWinUI/blob/bd008396fee54514f0e19c6bca93bf46d0db7634/tools/Assets/WorldMap/WorldMap.bin)
- [MIT license](LICENSE.txt), Copyright (c) 2023 Mahdi Hosseini

The embedded map retains the upstream bytes. The local loader reads embedded and local package data without the DevWinUI file helpers. Win2D comes from the existing Mizon dependency. Mizon owns canvas lifetime, motion preference, keyboard and Xbox focus engagement, pen and touch contact handling, and localized accessibility text.
