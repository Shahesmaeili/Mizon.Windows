using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Features.Authentication.Gamepad;

namespace Mizon.Windows.Taskbar;

public sealed partial class QuickChatView
{
    private AuthGamepadSession _controller = null!;
    private bool _fa;
    private bool Editing => Keyboard.Visibility == Visibility.Visible;

    private void SetupController()
    {
        _controller = new(this, Controller);
        _controller.StateChanged += InputChanged;
    }

    private void InputChanged(object? sender, AuthGamepadState state)
    {
        if (_disposed || _state is null) return;
        if (Editing && (!state.IsActive || !state.IsControllerConnected)) CloseKeyboard();
        Hints.Visibility = Show(state.IsGamepadMode);
        ShowHints();
    }

    private void ShowHints()
    {
        Hints.Text = Editing ? T("A  Type    X  Delete    LT / RT  Caret    B  Done", "A تایپ   X حذف   LT / RT مکان‌نما   B پایان") :
            T("A  Select    B  Close    RS  Scroll", "A انتخاب   B بستن   RS پیمایش") +
            (_multiple ? T("    LB / RB  Chats", "    LB / RB گفتگوها") : "");
    }

    private void Back()
    {
        if (Editing) CloseKeyboard();
        else Invoke("close");
    }

    private void CloseKeyboard()
    {
        Keyboard.Visibility = Visibility.Collapsed;
        Keyboard.Content = null;
        ShowHints();
        FocusComposer();
    }

    private void Controller(AuthGamepadAction action)
    {
        if (!_active || _disposed || !IsLoaded || _session.Selected != PeerId) return;
        _session.Interact(PeerId);
        switch (action)
        {
            case AuthGamepadAction.Back: Back(); break;
            case AuthGamepadAction.Accept:
                var focused = FocusManager.GetFocusedElement(XamlRoot);
                if (ReferenceEquals(focused, Composer) && !_session.Pending)
                {
                    _fa = !_english;
                    OpenKeyboard();
                }
                else if (focused is Button { IsEnabled: true, IsLoaded: true } button)
                {
                    var peer = FrameworkElementAutomationPeer.FromElement(button) ??
                        FrameworkElementAutomationPeer.CreatePeerForElement(button);
                    if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider provider) provider.Invoke();
                }
                else if (!Editing) FocusComposer();
                break;
            case AuthGamepadAction.PreviousSection or AuthGamepadAction.NextSection when !Editing && _multiple:
                _cycle(action == AuthGamepadAction.PreviousSection ? -1 : 1);
                break;
            case AuthGamepadAction.Clear when Editing: Edit(null); break;
            case AuthGamepadAction.PreviousField or AuthGamepadAction.NextField when Editing:
                Composer.Select(AuthGamepadTextEditing.MoveCaret(Composer.Text, Composer.SelectionStart,
                    Composer.SelectionLength, action == AuthGamepadAction.NextField), 0);
                break;
            case AuthGamepadAction.ScrollUp or AuthGamepadAction.ScrollDown when !Editing:
                History.ChangeView(null, Math.Clamp(History.VerticalOffset + (action == AuthGamepadAction.ScrollUp ? -90 : 90),
                    0, History.ScrollableHeight), null, !QuickChatMotion.Settings.AnimationsEnabled);
                break;
            case AuthGamepadAction.Up or AuthGamepadAction.Down or AuthGamepadAction.Left or AuthGamepadAction.Right:
                var direction = action switch
                {
                    AuthGamepadAction.Up => FocusNavigationDirection.Up, AuthGamepadAction.Down => FocusNavigationDirection.Down,
                    AuthGamepadAction.Left => FocusNavigationDirection.Left, _ => FocusNavigationDirection.Right
                };
                var options = new FindNextElementOptions { SearchRoot = Editing ? Keyboard : Surface };
                if (FocusManager.FindNextElement(direction, options) is Control target && target.IsEnabled)
                {
                    target.Focus(FocusState.Keyboard);
                    target.StartBringIntoView();
                }
                break;
        }
    }

    private void Edit(string? value)
    {
        if (_disposed || !Editing || Composer.IsReadOnly) return;
        var edit = value is null
            ? AuthGamepadTextEditing.Backspace(Composer.Text, Composer.SelectionStart, Composer.SelectionLength)
            : AuthGamepadTextEditing.Insert(Composer.Text, Composer.SelectionStart, Composer.SelectionLength, value, Composer.MaxLength);
        if (edit is not { } operation) return;
        Composer.Select(operation.Start, operation.Length);
        Composer.SelectedText = operation.Replacement;
        Composer.Select(operation.Caret, 0);
    }

    private void OpenKeyboard()
    {
        var keys = new Grid { ColumnSpacing = 2, RowSpacing = 2, Padding = new(4), TabFocusNavigation = KeyboardNavigationMode.Cycle };
        const int columns = 8;
        for (var i = 0; i < columns; i++) keys.ColumnDefinitions.Add(new());
        var chars = _fa ? "۱۲۳۴۵۶۷۸۹۰ضصثقفغعهخحجچشسیبلاتنمکگظطزرذدپوئژؤآء؟!" : "1234567890qwertyuiopasdfghjklzxcvbnm.,?!@'_-:;/#";
        Button? first = null;
        void Add(int index, int width, string text, Action click)
        {
            var row = index / columns;
            if (keys.RowDefinitions.Count <= row) keys.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var key = new Button { Content = text, Padding = new(0), Height = 40, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            Grid.SetRow(key, row);
            Grid.SetColumn(key, index % columns);
            Grid.SetColumnSpan(key, width);
            key.Click += (_, _) => { if (!_disposed && Editing) click(); };
            keys.Children.Add(key);
            first ??= key;
        }
        for (var i = 0; i < chars.Length; i++)
        {
            var value = chars[i].ToString();
            Add(i, 1, value, () => Edit(value));
        }
        var next = (chars.Length + columns - 1) / columns * columns;
        Add(next, 2, _fa ? "EN" : "فا", () => { _fa = !_fa; OpenKeyboard(); });
        Add(next + 2, 2, T("Space", "فاصله"), () => Edit(" "));
        Add(next + 4, 2, "⌫", () => Edit(null));
        Add(next + 6, 2, T("Done", "پایان"), CloseKeyboard);
        Keyboard.Content = keys;
        Keyboard.Visibility = Visibility.Visible;
        ShowHints();
        DispatcherQueue.TryEnqueue(() => { if (!_disposed && ReferenceEquals(Keyboard.Content, keys)) first?.Focus(FocusState.Keyboard); });
    }
}
