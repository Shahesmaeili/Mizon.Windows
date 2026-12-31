using Mizon.Windows.Features.Authentication.Gamepad;

namespace Mizon.Windows.Features.Messenger.Media;

internal enum CallCommand { None, FocusMute, FocusHangUp, ToggleMute, HangUp }

internal static class CallNavigation
{
    // The native two-button row mirrors with FlowDirection. "A" must never
    // commit a command when a focus change has left the row.
    internal static CallCommand Resolve(AuthGamepadAction action, bool active, bool rtl, bool? hangUpFocused)
    {
        if (!active) return CallCommand.None;
        return action switch
        {
            AuthGamepadAction.Accept when hangUpFocused is true => CallCommand.HangUp,
            AuthGamepadAction.Accept when hangUpFocused is false => CallCommand.ToggleMute,
            AuthGamepadAction.Accept or AuthGamepadAction.Up => CallCommand.FocusMute,
            AuthGamepadAction.Down => CallCommand.FocusHangUp,
            AuthGamepadAction.Left => rtl ? CallCommand.FocusHangUp : CallCommand.FocusMute,
            AuthGamepadAction.Right => rtl ? CallCommand.FocusMute : CallCommand.FocusHangUp,
            AuthGamepadAction.Back => CallCommand.HangUp,
            AuthGamepadAction.Clear => CallCommand.ToggleMute,
            _ => CallCommand.None
        };
    }
}
