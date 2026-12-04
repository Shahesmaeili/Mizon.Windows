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

[WinUI Popup placement and window bounds](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/dialogs-and-flyouts/popup)
