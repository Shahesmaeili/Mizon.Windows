using Microsoft.UI.Input;

namespace Mizon.Windows.Shared.Input;

internal static class PointerContact
{
    internal static bool IsPrimaryContact(PointerPoint point) => point.PointerDeviceType switch
    {
        PointerDeviceType.Mouse => point.Properties.IsLeftButtonPressed,
        PointerDeviceType.Touch => point.IsInContact,
        PointerDeviceType.Pen => point.IsInContact && !point.Properties.IsBarrelButtonPressed && !point.Properties.IsEraser,
        _ => false,
    };
}
