# Track cover pointer geometry

The art and input now share one responsive two-dimensional layout slot.
The native cover button owns the pointer cursor, focus and click. The drawing
layer retains compositor playback scaling, a rounded composition shadow,
pointer lighting and ripple without participating in hit testing.
The preview uses the button's measured rectangle as its thumbnail endpoint.

Debug x64 WinUI build succeeded. The existing MCP action and consent scope
are unchanged. Physical pointer and controller testing still require the app.
