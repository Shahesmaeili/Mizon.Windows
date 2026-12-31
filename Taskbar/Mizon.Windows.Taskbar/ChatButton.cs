using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Mizon.Windows.Taskbar;

public sealed partial class ChatButton : Button
{
    public ChatButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
}
