# Smooth the music suggestion recovery, RGB and window-edge effect

- Owner: Codex
- Date: 2026-12-01
- Windows baseline: 9b6a432052880f4919b91986260f5bf3747c10c5
- Scope: suggestion cloud, result backdrop, WinUI overlay and OpenRGB.

The card scrim eases to 65% black over 380 ms and clears over 230 ms.
The model uses one continuous compression curve for the particle
projection and its glow, then fades the returning particles before
retiring the expanded layer. The receiving surface paints the current
frame before it replaces the previous surface.

A WinUI popup with unconstrained root bounds carries the exterior strip
of the stretch and arrival rim. Coordinates come from the widget in
XAML-root DIPs. Clipping and tile-aligned extents keep the popup surface
small. The interactive card stays centered with the existing focus,
dismissal and scoped MCP actions. Reduced motion uses a static result,
and leaving the page or losing window activation releases the popup.

RGB.NET coalesces close pulse accents and limits the per-LED gain change
at each keyboard update. The burst advances more gradually and settles
back onto the previous lighting state. In a 2.45-second scripted gesture,
the 95th percentile of the largest change between adjacent OpenRGB
readbacks fell from 84 to 15 on the Razer DeathStalker V2 and from 25 to
15 on the single-zone ASUS TUF keyboard, on an 8-bit channel scale. Both
controllers returned to their starting color values.

The WinUI fixture painted the exterior clip, checked that the native
window bounds extended beyond the owner, and exercised activation, the
independent arrival rim, darkness ramp, cleanup, and reduced motion.
The .NET 11 and x64 NativeAOT particle suites passed 206,870 assertions.
The existing scoped MCP suite passed 386 and the synthetic controller
navigator passed 70. The RGB readings come from OpenRGB's controller
state. Physical color output and multi-monitor DPI were outside the
native fixture.

## Backdrop and pull distance follow-up

Baseline: cb1ff71b002abd5aaead71314f8ae54a08449f05.

The scrim's black alpha is halved from 166 to 83. The card retains its
fade and original arrival paths. The expanding decorative halo has been
removed. Pulling about 276 DIPs triggers a frame-sampled tear, compared
with about 184 DIPs before. Pointer-driven paths can still travel past the
edge of the owner window.

The WinUI fixture verified half alpha, the absence of the exterior rim
on direct opening, a held pull both below and above the new threshold,
and the existing window-edge cleanup. The JIT and x64 NativeAOT particle
checks each passed 206,872 assertions, and the scoped MCP suite passed 386.

## Shell header follow-up

Baseline: 466b021b5c1d12d23037269ea38a2fade5d20c43.

The music-page frame clips its inline canvases below the shell header.
The native popup now draws the part of the effect outside that page
rectangle in XAML-root coordinates, which includes the shell tabs and
the area beyond the window. The popup and the inline surfaces share
one drawing boundary. This boundary follows header height changes
within the same window size and keeps the popup input-transparent.

The WinUI fixture confirmed that the native drawing clip includes a
tab above the page and excludes a point already covered by the inline
canvas. It also checked a live header-height change, focus after
dismissal and extension beyond the owner window. The scoped MCP suite
passed 386 assertions.

## Result card material and shadow follow-up

Baseline: 5cecd675a329ac668dd4e1998fd291d931012224.

The card uses a theme-aware in-app AcrylicBrush so it softens the music
page beneath it. The rim uses the header profile menu's theme resources.
The card's theme dictionary follows it into the overlay after reparenting.
A centered Composition drop shadow uses a rounded mask, 20% opacity and
40 DIPs of blur. The decorative visual is input-transparent and is released
when the overlay unmounts. The page scrim, gesture and result actions retain
their existing behavior.

The Debug x64 build passed with nullable warnings treated as errors.
An isolated native WinUI fixture used the card's XAML and shadow handlers to
verify dark and light theme brushes after reparenting, resize, release and
reopen. The scoped MCP access suite passed 386 assertions. The signed-in app's
rendered appearance and physical controller were outside this check.

### Black backdrop correction

WinUI's in-app acrylic can sample transparent black where the host uses a
window-level backdrop. A translucent theme tint now sits over the acrylic
inside the card. High Contrast uses the system window color and no added
tint. The card still samples the music content in its own XAML window.

A native capture from a separate window with Desktop Acrylic, colored in-app
content and the production scrim measured the dark card's neutral area at RGB
64/64/64 (previously 34/34/34) and the light card at 219/219/219 (previously
176/176/176). The colored area was still visible in both themes. The fixture
also checked a live theme change and that removal released the shadow.

### Restore the original glass background

The result card uses the Desktop Acrylic and theme fill from `5cecd67`
again. The soft shadow and sound feedback stay on their existing paths.
