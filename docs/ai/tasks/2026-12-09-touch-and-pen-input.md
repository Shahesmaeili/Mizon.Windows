# Touch and pen support across the Windows app

- Owner: Codex
- Date: 2026-12-09
- Repository: Mizon.Windows
- Base: 9dd1278
- Owned areas: Windows direct-input requirements, custom input paths, and shell gesture tests

The app-wide requirement lives in AGENTS.md and in the Windows project guide.
New interactive work must work with a touchscreen and pen while maintaining
the equivalent native actions for other input methods.

The source review covered shell and search, authentication and registration,
music discovery and track details, library, video, the two profile pages,
stories, following, settings, and VPN. Standard WinUI buttons, selections,
menus, text entry, sliders, and scrolling use platform input. The changed custom
paths now share primary-contact handling for mouse, touch and pen. A pen barrel
press or eraser does not start a drag, scrub or recording through this path.

- Track waveform seeking and timestamped comment composition commit on a
  recognized Tap so a page scroll does not submit the action. The views chart
  can retain the result of a deliberate touch after contact ends.
- The music suggestions and 3D surfaces accept direct contact. Capture is tied
  to the active pointer and released on cancel, loss, or unload.
- The fullscreen overlay can be revealed with a downward touch or pen swipe
  starting from the top edge. A gesture already owned by a control is left alone.
- Search recognizes a hold on a result as preview when the preview pane is
  visible. Normal tap still opens the result. The microphone target is 40 DIPs.
- Pen hover can drive decorative lighting on the music and story surfaces.
  Touch actions remain available through their native controls.

The existing MCP capabilities still use the same search, window, and playback
operations. The touch additions reuse those permissions. No touchscreen or
active digitizer was detected for physical verification on the development host.
The unit checks cover pointer ownership, cancellation and top-edge swipe
eligibility. Visual and physical coverage of every existing control remains a
device test.

## Validation

| Check | Result |
| --- | --- |
| WinUI MSBuild Debug x64 after merging with the Visual Studio checkout | Passed |
| WinUI MSBuild Release x64 NativeAOT publication | Passed. PE machine type x64, file version 1.0.5.0. |
| WinUI Release ARM64 managed compilation | Passed |
| WinUI Release ARM64 NativeAOT publication | Blocked by the missing Visual Studio C++ ARM64 build tools on this host. |
| Headless MCP access and input lifecycle suite | 557 assertions passed |
