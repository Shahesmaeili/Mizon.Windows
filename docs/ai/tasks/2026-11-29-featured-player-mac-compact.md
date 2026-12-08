# Match the featured music player compact layout to macOS

- Owner: Codex
- Date: 2026-11-29
- Windows baseline: 7e7afc43bc1ca7d374ffe712313187469f3219c9
- Reference: [Apple feature layout at 8ee5455](https://github.com/Shahesmaeili/Mizon.Apple/blob/8ee5455fd8ded5cbbf77013770751ccc1f496a5f/Sources/MizonAppleUI/Pages/MusicHomePage.swift#L855)
- Owned files: Features/Music/Discovery/DiscoveryFeatureHero.xaml and this handoff

WinUI state groups live on the UserControl layout root so its existing
width check can enter the compact state below a 560-DIP media surface.
The compact version follows macOS thumbnail size, two-column title and
artist placement, spacing and overlay insets. XAML states affect the same
controls that own playback, featured selection, link actions and focus.

The isolated Debug x64 WinUI fixture loaded the actual featured hero with
three synthetic tracks. It verified compact and wide states in both
resize directions, a 296-DIP media surface at the 340-DIP window width,
24-DIP thumbnails and reachable control bounds. It checked that changing
the featured item through the same action used by MCP still updates its
selection at minimum width. The build promoted obsolete-use diagnostics
to errors. Physical controller, Narrator and live playback were outside
this run.
