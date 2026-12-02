# Music video sleeves

- Status: complete
- Owner: Codex, Windows client
- Date: 2026-12-02
- Branch: `codex/video-sleeves`, based on `1b43c6f`; publication target `main`
- Scope: the music-home video showcase, its compiled WinUI controls and title sizing.

The existing wide rail and compact thumbnail row remain at the same breakpoint
and dimensions. Neon Run uses offset ink trails, Afterglow uses a solar print
and Blue Hour uses tidal contours. Titles occupy the photographic negative
space on the left in both languages. The posters share their decoded images
with the rail. Art, typography and color change together on selection. During
inline playback the poster gives way to footage, a small title and the native
transport. The thumbnail's crop animates within a fixed focus target. Selection
also has a check mark. Motion respects the Windows animation setting.

## Verification

- Visual Studio MSBuild, Debug x64, .NET 11, nullable warnings treated as
  errors. The pre-existing experimental WrapPanel diagnostics remain.
- An isolated WinUI render host loaded the production showcase, artwork and
  fonts at 300, 640, 930 and 1120 DIPs. Six English/Persian snapshots covered
  light and dark surfaces. The 300-DIP stage retained a 79-DIP seek track and
  kept the subject in frame. The host exercised thumbnail emphasis and reset
  and confirmed offscreen selections leave no transition running.
- Music Home localization passed 828 checks. The MCP access suite passed
  412 assertions. Existing native actions, permission scopes and contracts apply.
- Render fixtures exclude live media playback. Physical Xbox input, Narrator
  speech, frame cadence in the running app and a full app NativeAOT publish
  were outside this check.
