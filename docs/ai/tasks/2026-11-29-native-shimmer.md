# Replace the Toolkit Shimmer dependency with a native skeleton effect

- Status: complete
- Owner: Codex
- Date: 2026-11-29
- Windows baseline: 2f49b1d
- Owned areas: project dependency, skeleton resources and the track waveform.

## Implementation

The previous package reference only supported an inactive XAML example.
Remove the package and the obsolete namespace imports. The app-owned
SkeletonShimmer attachment is enabled by the shared skeleton style and on
the waveform path. Borders retain their existing theme fills and corners.
The waveform uses its native alpha mask to retain the original geometry.

The angled gradient, relative positions, Light/Dark alpha stops and 1.6-second
loop match the pinned Toolkit source. The application packages the upstream
MIT notice. Layers share one sweep per active theme and compositor. A scope
releases its layer when it leaves the viewport, collapses or unloads; a
compositor releases the sweep when its last layer leaves. Existing skeleton
layout and accessibility announcements remain on the original controls.

## Verification

- Built Debug x64 as an isolated unpackaged WinUI application.
- Confirmed zero Shimmer Labs entries in both the NuGet restore graph and the
  application runtime dependency manifest.
- Exercised the production style and effect in WinUI. Two rounded borders and
  a masked waveform shared an active native sweep. Resize preserved the
  sweep, Light and Dark used the matching colors, and hidden, scrolled-out
  and removed elements released their overlay. Two independent runs also
  covered reparenting, disabling and re-enabling the effect on an existing
  element.
- The existing MCP access suite passed 378 assertions. The controller
  navigation suite passed 70 assertions.
- The source-linked NativeAOT probe published for win-x64. An isolated native
  launcher failed before its window opened, so the runtime checks above use
  the managed WinUI build.
- The installed Visual Studio session, Narrator speech, physical controller
  and live system high-contrast or reduced-motion switches were not tested.
