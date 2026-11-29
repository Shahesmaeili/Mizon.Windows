# Give header search the width left by section navigation

- Owner: Codex
- Date: 2026-11-29
- Repository and baseline: Mizon.Windows 0c135103d730fcdf5d99f9ce114fbebaef469e3c
- Owned files: HomeHeaderPanel and HomePage.xaml

The header uses the measured navigation width in place of the old preferred
560-DIP allocation. The signed-in NavigationView overrides its template's
48-DIP minimum for empty PaneCustomContent. The sibling search control fills
the remaining space. Compact navigation has enough room for Back, the first
visible item and overflow, with a separate search space below the caption.

At the reported width of about 1013 DIPs at 125% scaling, the native WinUI
fixture measured 11.2 DIPs between VPN and the search box, including the
header gap and native margin. All four destination items were visible. The
fixture resized from 1200 to 340 DIPs and back, checking account and caption
bounds, native pointer regions, Back and overflow, and search separation.
The existing MCP access and controller navigation suites passed 378 and 70
assertions respectively. No physical controller or Narrator run was used.
