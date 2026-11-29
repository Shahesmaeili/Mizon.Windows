# Local mood preview sheet and removal of DevWinUI

- Status: complete
- Date: 2026-11-29
- Owner: Codex
- Windows baseline: bab70d1
- Owned areas: header mood chooser, preview assets, StoreCarousel template and
  rotation, application resources and PiP backdrop.

## Behavior

The mood grid shares one local image sheet for the existing 580 Telegram
preview images. Realized cells sample their region from the sheet. A server
preview is requested only for a catalog entry absent from the sheet or if
the packaged sheet is unavailable. If neither source is available, a neutral
icon appears. The Windows emoji font is no longer used in the picker.

The API still supplies the authenticated catalog and handles saving a mood.
The flyout, search, selection, right click and controller entry continue
through their existing WinUI control paths. The deliberate hover delay is
125 ms. Art initialization runs after the header can render. The sheet is
retained for reopen and released when the header unloads. The packaged PNG
is about 1.6 MiB and the decoded sheet occupies about 5.3 MiB.

DevWinUI, DevWinUI.Shader and the merged DevWinUI dictionary were removed.
The legacy store carousel reuses local FeatureArtwork and composition lights.
A native progress ring tracks the dispatcher rotation timer. The PiP reuses
the main window's acrylic implementation. Existing MIT attribution remains
on local adaptations.

## Verification

- Actual Debug x64 WinUI controls exercised in an isolated app. The same
  32-step native scroll covered 4,176 DIPs. Previous code issued 86 preview
  requests per run and ended with two ready images in the realized window.
  The local sheet issued zero and ended with 48 ready images. In three runs,
  median Flyout.Opened was 110 ms and the first 24 images were ready in
  351 ms. The previous build against the responsive synthetic service
  measured 101 ms and 154 ms respectively.
- With a fixture configured to return 503 on every preview fetch, the local
  picker rendered the red heart and scrolled with no preview requests.
- The native carousel loaded three thumbnails, moved forward and backward,
  auto-rotated and stopped its timer on unload.
- Normal package restore graph and the runtime dependency manifest contain
  no DevWinUI packages.
- The MCP access and controller navigation suites passed 378 and 70
  assertions respectively with synthetic state.
- The test did not exercise the signed-in app under Visual Studio, a
  physical controller, Narrator speech, PiP visual transparency or a
  complete NativeAOT build of the Windows app.

## Publication

Windows main. This task does not require a server or SDK update.
