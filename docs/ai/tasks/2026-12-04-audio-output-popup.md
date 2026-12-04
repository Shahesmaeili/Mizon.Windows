# Keep the playback device picker below its button

Windows track details, based on `5e8d093`. The output picker opens a native
windowed Popup with the existing MenuFlyoutPresenter and device controls.
Its top is four root DIPs below the button. Changes to layout, scroll,
root scale and panel size update the anchor while it is open. The list
and accessory details take their natural height. The menu can cross the
app-window boundary. At the physical display edge there may be too little
visible desktop to show its entire height.

The dropdown exposes its real expanded state to UI Automation. Light
dismiss, Escape and controller B close the popup. Keyboard and controller
dismissal return focus to the trigger. Window hiding and page unload release
the picker subscriptions. The existing music-details MCP scopes and actions
still operate on the selected device.

Release OutputVolume tests check bottom placement in short windows, horizontal
edge alignment, fractional coordinates and scroll or size changes. Physical
multi-monitor behavior, Narrator and controller focus were not exercised.

## Layout cycle on opening the picker

The packaged app at `7167b18` logged a UI-thread layout cycle on December 4.
The user identified opening the output picker as the trigger. At 125% scale
the native popup can return a slightly different DIP value for the same
physical pixel. The former layout handler compared those values exactly and
could write the same offset on successive passes. It could also measure the
presenter or a title again during layout.

WinUI now measures the content at its natural width within the picker limits.
A per-opening dispatcher callback applies position changes after layout. It
compares physical pixels and ignores callbacks from a closed picker. The
Release and win-x64 NativeAOT `--popup-layout` checks exercise fractional
scaling, repeated layout notifications, closing and reopening, and rejection
of an enqueue during shutdown.

[WinUI Popup placement and window bounds](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/dialogs-and-flyouts/popup)
