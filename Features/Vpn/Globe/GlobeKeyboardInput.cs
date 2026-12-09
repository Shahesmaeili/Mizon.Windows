using Windows.System;

namespace Mizon.Windows.Features.Vpn.Globe;

internal readonly record struct GlobeKeyboardInput(float Yaw, float Pitch, float Zoom = 1, bool Select = false)
{
    internal static GlobeKeyboardInput Resolve(VirtualKey key, bool gamepadEngaged) => key switch
    {
        VirtualKey.Left => new(-0.09f, 0),
        VirtualKey.Right => new(0.09f, 0),
        VirtualKey.Up => new(0, -0.07f),
        VirtualKey.Down => new(0, 0.07f),
        VirtualKey.PageUp => new(0, 0, 1.12f),
        VirtualKey.PageDown => new(0, 0, 1 / 1.12f),
        VirtualKey.Enter => new(0, 0, Select: true),
        _ when !gamepadEngaged => default,
        VirtualKey.GamepadDPadLeft or VirtualKey.GamepadLeftThumbstickLeft => new(-0.09f, 0),
        VirtualKey.GamepadDPadRight or VirtualKey.GamepadLeftThumbstickRight => new(0.09f, 0),
        VirtualKey.GamepadDPadUp or VirtualKey.GamepadLeftThumbstickUp => new(0, -0.07f),
        VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown => new(0, 0.07f),
        VirtualKey.GamepadRightTrigger => new(0, 0, 1.12f),
        VirtualKey.GamepadLeftTrigger => new(0, 0, 1 / 1.12f),
        VirtualKey.GamepadX => new(0, 0, Select: true),
        _ => default
    };
}
