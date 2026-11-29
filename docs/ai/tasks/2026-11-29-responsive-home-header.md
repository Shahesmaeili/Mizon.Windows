# Responsive signed-in Windows header

- Status: verified
- Owner: Codex
- Date: 2026-11-29
- Baseline: Mizon.Windows 34c0ce9585c81d0b2585dc96e2f099aba36bedaa
- Owned files: HomePage view and code-behind, HomeHeaderPanel, MainSearchBox and MainSearchResources

## Implementation

The layout measures the native left and right caption insets and caption
height in XAML units using the current window scale. Profile, mood and
nearby devices share the top row. At compact widths, section navigation and
search move to a second row. NavigationView handles overflow and Back.
The search field omits its decorative microphone preview when space is
tight. The existing frame, profile connected-animation target, search
actions and flyouts remain in use.

The title-bar passthrough regions cover first-row controls only. The lower
row receives regular client input. Insets are recalculated for presenter,
window and scale changes. The current Xbox focus and native automation
semantics remain on the original controls.

## Verification

- Built Debug x64 in an isolated unpackaged WinUI application.
- Exercised resizing down to 340 DIPs and back to one row in a native WinUI
  window at 125% scaling and the existing 350-DIP minimum height. Checked
  caption insets, account control bounds, navigation Back and overflow,
  search separation, content frame placement and native pointer regions.
  At 1200 DIPs all four destinations were visible inline again.
- The existing MCP access suite passed 378 assertions. The controller
  navigation suite passed 70 assertions. The layout adds no MCP action
  or permission scope.
- Physical Xbox hardware, Narrator speech, DPI changes across monitors,
  and the installed Visual Studio session were outside these checks.
