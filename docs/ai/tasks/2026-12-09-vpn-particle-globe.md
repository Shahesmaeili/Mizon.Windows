# ParticleGlobe on VPN

- Status: implemented
- Owner: Windows client
- Date: 2026-12-09
- Branch: `codex/vpn-particle-globe`
- Scope: VPN page, local DevWinUI control, VPN MCP state and resources

Center the DevWinUI Earth control between the VPN header and existing cards. Keep the upstream palette, map and rendering code. The viewport adapts to compact mode. Map data remains available offline. The shared VPN appearance preference controls visibility, and Windows reduced motion keeps the globe still until the user moves it. The renderer pauses when the host is hidden and detaches Win2D resources when removed. The globe supports mouse, touch and pen rotation or country selection, keyboard navigation, and Xbox focus engagement, rotation, zoom and selection.

The existing VPN state read permission covers the visualization's selected country and whether its animation is enabled. The existing VPN appearance control also shows or hides the globe. This selection is local to the visual and represents no VPN connection or geographic location of the user.

The .NET 11 x64 Debug build, 594 headless MCP and feature assertions, and eight VPN state and lifecycle scenarios passed. The checks decode the embedded map and verify keyboard and Xbox mappings, authorization, reduced motion and active-page lifetime. No live pixel comparison, Narrator session, ARM64 build or physical controller, touch or pen test was performed.
