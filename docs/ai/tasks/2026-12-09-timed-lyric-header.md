# Interactive lyric header

Owner: Windows client.

Scope: the centered lyric preview in the track details expander header.
The existing timed lyric payload supplies line and word boundaries. A single
shaped WinUI text line preserves right-to-left and mixed text. Native caret
geometry positions separate word and letter playback highlights. Both use
the same eased Composition indicator as the daily, monthly, and yearly view
tabs. The indicators retain their current position between words in a line
and respect the system animation preference. Padding affects only their
painted bounds.

A native button covers the visible glyph bounds of each timed word. Pointer
hover frames the whole word in amber and shows the hand cursor. Choosing a
word with pointer, touch, pen, keyboard, controller, or Narrator seeks to its
exact stored onset. The active letter still follows estimated grapheme timing
within the word. Line-only lyrics and unmatched tokens stay plain.

MCP retains Track Details read/control grants. Read exposes current word and
letter indices and time positions. Control accepts `playLyricWord` for word
starts and the existing `playLyricLetter` for estimated letter positions.
Both validate the active track, line, and selection before playback.

Verification: x64 Debug build, scoped MCP access and companion catalog suites.
Headless checks cover Persian and mixed-direction text timing, pauses, line-only
fallback, stale selections, read/control isolation, and page deactivation.
Visual playback, actual input hardware and Narrator were not exercised.
