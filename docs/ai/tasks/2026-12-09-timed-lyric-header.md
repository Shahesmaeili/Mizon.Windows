# Interactive lyric header

Owner: Windows client.

Scope: the centered lyric preview in the track details expander header.
The existing timed lyric payload supplies line and word boundaries. Display
one shaped WinUI text line. Native caret geometry places the playback
highlights and letter buttons over the displayed graphemes, including RTL
text and combining marks. The playback highlights use native WinUI
storyboards with separate ease-out curves for the word and letter. A new
target can continue from the current eased position, and brief gaps fade the
background while retaining its location. The colored backgrounds have visual
padding on all sides. Letter hit targets use the unpadded glyph bounds. The
animation honors the system motion preference, and the pointer uses an amber
outline and a hand cursor over actionable letters.

Match stored words in display order. Divide a word interval across its Unicode
graphemes to derive estimated seek times. Lines with line timing only display
plain text and have no letter highlights or targets. An unmatched token within
a partially timed line also stays plain. All input paths use the existing
track playback action with the selected position. Native buttons support
pointer, touch, pen, keyboard, controller focus, and Narrator.

MCP retains the Track Details read/control grants. Read exposes the current
line and up to 128 timed letters. Control accepts its track ID, line order,
and letter index. The active page and selection are checked before playback.
Expanded lyrics and the server/SDK/DB contracts are unchanged.

Verification: x64 Debug build, scoped MCP access and companion catalog suites.
Headless checks cover Persian and mixed-direction text timing, pauses, line-only
fallback, stale selections, read/control isolation, and page deactivation.
Visual playback, actual input hardware and Narrator were not exercised.
