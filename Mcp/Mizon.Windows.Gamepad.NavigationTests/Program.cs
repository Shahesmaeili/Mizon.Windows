using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Authentication.Gamepad;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Mcp.Contracts;

internal static class Program
{
    private static int _checks;
    private static async Task Main()
    {
        await FocusAndKeyboard();
        await HelpScope();
        await FixedLanguagePicker(welcome: false);
        await FixedLanguagePicker(welcome: true);
        await NativeWindowSelection();
        await OtherSurfaces();
        RejectedSubmissionFocus();
        await WrongPasswordFocus();
        await FeedbackPreference();
        await FeedbackOutcomeReadback();
        await Lifecycle();
        Console.WriteLine($"PASS {_checks} source-linked production navigator assertions. Synthetic visual tree only; no Windows UI or controller.");
    }
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _checks++; Console.WriteLine("PASS " + description);
    }

    private static async Task FocusAndKeyboard()
    {
        using var page = new Fixture();
        page.First.Focus(FocusState.Keyboard);
        Check(await page.Apply(McpAuthGamepadAction.Next) && FocusManager.Current == page.Last,
            "Next skips a collapsed ancestor, disabled input and TextBox template buttons");
        Check(await page.Apply(McpAuthGamepadAction.Previous) && FocusManager.Current == page.First,
            "Previous follows only visible enabled page controls");
        page.Submit.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.PreviousField);
        Check(FocusManager.Current == page.Last, "Previous field from a non-field starts at the last field");
        page.First.Focus(FocusState.Keyboard);
        Check(await page.Apply(McpAuthGamepadAction.OpenKeyboard), "MCP opens the page keyboard only for an eligible field");
        Check(page.Keyboard.AcceptText is { } accepts && accepts("Name+tag@example.com") && !accepts("علی")
            && !accepts("bad value"), "Controller keyboard gets the same English identifier filter on the login field");
        Check(await page.Apply(McpAuthGamepadAction.Next) && page.Keyboard.Children.Contains((UIElement)FocusManager.Current!),
            "MCP focus moves inside an open keyboard without escaping to form controls");
        Check(page.Navigator.GetState() is { IsKeyboardVisible: true, FocusedFieldId: "identifier" }
            && page.Keyboard.HandledActions == 0 && page.Submit.Invocations == 0 && page.PageActions == 0,
            "Keyboard state identifies its editing field while MCP never activates a key or submits");
        Check(await page.Apply(McpAuthGamepadAction.CloseKeyboard) && !page.Navigator.GetState().IsKeyboardVisible,
            "Keyboard close restores page state without form submission");
        await page.Apply(McpAuthGamepadAction.OpenKeyboard);
        await page.Apply(McpAuthGamepadAction.Next);
        await page.Apply(McpAuthGamepadAction.ShowHelp);
        await page.Apply(McpAuthGamepadAction.HideHelp);
        Check(FocusManager.Current == page.First, "Help opened from keyboard restores the editing field after both overlays close");
        await page.Apply(McpAuthGamepadAction.OpenKeyboard);
        page.Last.Focus(FocusState.Keyboard);
        Check(!page.Keyboard.IsOpen && page.Keyboard.EditingTarget is null && FocusManager.Current == page.Last,
            "Focusing another form field closes the keyboard before it can edit a stale target");
        page.First.Focus(FocusState.Keyboard);
        page.First.Visibility = Visibility.Collapsed;
        Check(!await page.Apply(McpAuthGamepadAction.OpenKeyboard), "Stale focus on a collapsed field cannot reopen its keyboard");
        page.First.Visibility = Visibility.Visible;
        var outsideField = new TextBox(); page.Root.Children.Add(outsideField); outsideField.Focus(FocusState.Keyboard);
        Check(!await page.Apply(McpAuthGamepadAction.OpenKeyboard), "Unlisted input inside the page is not eligible for the auth keyboard");
    }

    private static async Task HelpScope()
    {
        using var page = new Fixture();
        page.First.Focus(FocusState.Keyboard);
        await page.Apply(McpAuthGamepadAction.ShowHelp);
        var helpFocus = FocusManager.Current;
        Check(helpFocus is CheckBox && page.Navigator.GetState().IsHelpVisible, "Opening help moves focus into its own controls");
        await page.Apply(McpAuthGamepadAction.ShowHelp);
        await page.Apply(McpAuthGamepadAction.HideHelp);
        Check(FocusManager.Current == page.First, "Repeated ShowHelp preserves the original return focus");
        page.Last.Focus(FocusState.Keyboard);
        await page.Apply(McpAuthGamepadAction.HideHelp);
        Check(FocusManager.Current == page.Last, "Repeated HideHelp does not replay a stale focus restore");
        await page.Apply(McpAuthGamepadAction.ShowHelp);
        page.Submit.Focus(FocusState.Keyboard); // Pointer focus can leave a visual overlay.
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(page.Submit.Invocations == 0 && FocusManager.Current is CheckBox,
            "Accept while help is visible cannot activate a form button behind the overlay");
        page.Session.Emit(AuthGamepadAction.NextField);
        page.Session.Emit(AuthGamepadAction.Submit);
        Check(FocusManager.Current is CheckBox && page.PageActions == 0, "Help traps field navigation and blocks physical submission");
        page.First.Focus(FocusState.Keyboard);
        Check(!await page.Apply(McpAuthGamepadAction.OpenKeyboard), "Help visibility blocks keyboard opening after pointer focus escapes");
    }

    private static async Task FixedLanguagePicker(bool welcome)
    {
        using var page = new Fixture(welcome: welcome);
        var picker = new ComboBox();
        page.Root.Children.Add(picker);
        page.Root.Children.Add(page.Scroller);
        var form = new Grid();
        new ElementCollection(page.Scroller).Add(form);
        foreach (var control in new Control[] { page.First, page.Last, page.Submit })
        {
            page.Root.Children.Remove(control);
            form.Children.Add(control);
        }
        page.First.Top = 100;
        page.Last.Top = 170;
        page.Submit.Top = 230;
        page.First.Focus(FocusState.Keyboard);
        page.Scroller.VerticalOffset = 40;

        Check(await page.Apply(McpAuthGamepadAction.Up) && FocusManager.Current == picker,
            "Scoped D-pad navigation reaches the stationary language selector from the form");
        page.Session.Emit(AuthGamepadAction.Accept);
        page.Session.Emit(AuthGamepadAction.Down);
        Check(picker.IsDropDownOpen && picker.SelectedIndex == 1 && page.Scroller.VerticalOffset == 40,
            "Physical controller changes language selection without scrolling the form");
        page.Session.Emit(AuthGamepadAction.Back);
        Check(!picker.IsDropDownOpen && FocusManager.Current == picker && page.PageActions == 0,
            "Back dismisses the selector and restores its focus without acting on the form");
        page.Session.Emit(AuthGamepadAction.Down);
        Check(FocusManager.Current == page.First && page.First.BringIntoViewCount > 0,
            "D-pad Down returns to the form and requests that the focused field scroll into view");
    }

    private static async Task OtherSurfaces()
    {
        using var page = new Fixture();
        var external = new AuthActionButton(); external.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.Accept); page.Session.Emit(AuthGamepadAction.Submit);
        Check(external.Invocations == 0 && page.PageActions == 0 && !await page.Apply(McpAuthGamepadAction.Next),
            "Header or another page's focus cannot be activated, submitted through or stolen");
        page.First.Focus(FocusState.Keyboard);
        VisualTreeHelper.OpenPopups.Add(new Popup { Child = new ContentDialog() });
        page.Session.Emit(AuthGamepadAction.Submit);
        Check(page.PageActions == 0 && !await page.Apply(McpAuthGamepadAction.Next),
            "An unrelated modal blocks input even while an auth field retains focus");
        FocusManager.Current = null;
        Check(!await page.Apply(McpAuthGamepadAction.ShowHelp), "A modal with no focused element cannot be displaced by auth help");
        VisualTreeHelper.OpenPopups.Clear();
        var combo = new ComboBox(); page.Root.Children.Add(combo); combo.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(combo.IsDropDownOpen, "Physical activation opens the page-owned selector");
        var selection = combo.SelectedIndex;
        Check(!await page.Apply((McpAuthGamepadAction)999) && combo.IsDropDownOpen,
            "Undefined MCP enum has no focus or popup side effects");
        var comboItem = new ComboBoxItem { Owner = combo };
        VisualTreeHelper.OpenPopups.Add(new Popup { Child = comboItem });
        comboItem.Focus(FocusState.Keyboard);
        Check(await page.Apply(McpAuthGamepadAction.Next) && !combo.IsDropDownOpen && combo.SelectedIndex == selection,
            "MCP navigation recognizes the owned selector popup and closes it without changing selection or activating controls");
        VisualTreeHelper.OpenPopups.Clear();
        var dialog = new ContentDialog(); var dialogButton = new ButtonBase();
        dialog.Nodes.Add(dialogButton); dialogButton.Parent = dialog; page.Root.Children.Add(dialog); dialogButton.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.Accept); page.Session.Emit(AuthGamepadAction.Submit);
        Check(dialogButton.Invocations == 0 && page.PageActions == 0 && !await page.Apply(McpAuthGamepadAction.ShowHelp),
            "A dialog nested in the page still owns input and cannot be operated by auth tools");
    }

    private static async Task Lifecycle()
    {
        var page = new Fixture();
        page.First.Focus(FocusState.Keyboard);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        try { await page.Navigator.ApplyAsync(McpAuthGamepadAction.ShowHelp, cancellation.Token); throw new InvalidOperationException("Expected cancellation."); }
        catch (OperationCanceledException) { Check(!page.Navigator.GetState().IsHelpVisible, "Pre-cancelled MCP input makes no UI state change"); }
        await page.Apply(McpAuthGamepadAction.OpenKeyboard);
        page.Navigator.SetActive(false);
        Check(!page.Navigator.GetState().IsKeyboardVisible && !await page.Apply(McpAuthGamepadAction.Next),
            "Deactivation dismisses keyboard and rejects subsequent actions");
        page.Navigator.SetActive(true); page.First.Focus(FocusState.Keyboard);
        await page.Apply(McpAuthGamepadAction.ShowHelp);
        page.Session.Disconnect();
        Check(!page.Navigator.GetState().IsHelpVisible, "Controller disconnect dismisses the scoped help surface");
        page.Dispose(); page.Dispose();
        Check(page.Session.Disposed && page.Root.InputSubscribers == 0 && page.Root.LayoutSubscribers == 0
            && LocalizationService.Current.Subscribers == 0 && page.Root.Children.Count == page.InitialChildren
            && page.Scroller.Padding == new Thickness(3), "Dispose releases subscriptions, overlay, controller ownership and scroller reservation");
        Check(!await page.Apply(McpAuthGamepadAction.Next), "Disposed navigator cannot mutate page focus");
    }

    private static async Task FeedbackPreference()
    {
        using var page = new Fixture();
        page.First.Focus(FocusState.Keyboard);
        Check(page.Navigator.GetState().IsFeedbackEnabled && page.Session.FeedbackEnabled,
            "The auth page enables controller feedback without requiring the help checkbox first");
        await page.Apply(McpAuthGamepadAction.EnableFeedback);
        await page.Apply(McpAuthGamepadAction.EnableFeedback);
        Check(page.Navigator.GetState().IsFeedbackEnabled && page.Session.FeedbackEnabled
            && FocusManager.Current == page.First && page.PageActions == 0 && page.Submit.Invocations == 0,
            "Repeated feedback enable sets the shared session preference without focus changes or activation");
        await page.Apply(McpAuthGamepadAction.DisableFeedback);
        Check(!page.Navigator.GetState().IsFeedbackEnabled && !page.Session.FeedbackEnabled,
            "Explicit feedback disable is reflected by the same production state snapshot");
    }

    private static async Task NativeWindowSelection()
    {
        using var page = new Fixture(withCaption: true);
        page.First.Focus(FocusState.Keyboard);
        Check(!await page.Apply(McpAuthGamepadAction.Up) && page.Caption.Selected is null,
            "Remote Up cannot enter native caption navigation");
        page.Session.Emit(AuthGamepadAction.Up);
        Check(page.Navigator.GetState().FocusedFieldId == "windowMinimize" && FocusManager.Current == page.First,
            "Physical Up from the highest form control selects the caption while retaining WinUI focus");
        page.Session.Emit(AuthGamepadAction.Right);
        Check(page.Navigator.GetState().FocusedFieldId == "windowMaximizeRestore" &&
            !await page.Apply(McpAuthGamepadAction.Right), "Physical Right selects the next window control and MCP cannot change caption selection");
        page.Session.Emit(AuthGamepadAction.Submit);
        Check(page.PageActions == 0 && page.Caption.Invoked.Count == 0, "Menu cannot operate a selected caption or submit the form");
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(page.Caption.Invoked.SequenceEqual([AuthWindowAction.MaximizeOrRestore]) && page.Caption.Selected is null,
            "Physical A dispatches the single selected native action");
        page.Session.Emit(AuthGamepadAction.Up);
        page.Session.Emit(AuthGamepadAction.Right);
        page.Session.Emit(AuthGamepadAction.Right);
        Check(page.Navigator.GetState().FocusedFieldId == "windowClose", "Focus readback can identify the actual Close selection");
        page.Session.Emit(AuthGamepadAction.Back);
        Check(page.Caption.Selected is null && FocusManager.Current == page.First && page.Caption.Invoked.Count == 1,
            "Physical B leaves the title bar without a window action");
        page.Session.Emit(AuthGamepadAction.Up);
        page.Caption.SelectionAvailable = false;
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(page.Caption.Invoked.Count == 1 && page.Caption.Selected is null && page.Submit.Invocations == 0,
            "Unavailable caption selection cannot activate a window action or the focused form");
        page.Caption.SelectionAvailable = true;
        page.Session.Emit(AuthGamepadAction.Up);
        VisualTreeHelper.OpenPopups.Add(new Popup { Child = new ContentDialog() });
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(page.Caption.Invoked.Count == 1 && page.Caption.Selected is null,
            "A modal that opens after native title-bar selection takes ownership before activation");
        VisualTreeHelper.OpenPopups.Clear();
        page.Session.Emit(AuthGamepadAction.Up);
        page.Navigator.SetActive(false);
        Check(page.Caption.Selected is null, "Deactivation releases native selection");
    }

    private static void RejectedSubmissionFocus()
    {
        var noticeButton = new Button();
        var otherButton = new Button();
        bool IsNotice(DependencyObject element) => ReferenceEquals(element, noticeButton);
        using var page = new Fixture(isNoticeFocus: IsNotice);
        noticeButton.Focus(FocusState.Keyboard);
        Check(page.Navigator.PlayFeedback(AuthGamepadFeedback.Error)
            && page.Navigator.RestoreFocusAfterError(true) && FocusManager.Current == page.Last,
            "Login error plays enabled feedback and recovers password focus from the inline AI notice");
        otherButton.Focus(FocusState.Keyboard);
        Check(!page.Navigator.RestoreFocusAfterError(true) && FocusManager.Current == otherButton,
            "Rejection preserves deliberate focus outside the auth form");
        noticeButton.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.Accept);
        Check(FocusManager.Current == noticeButton && noticeButton.Invocations == 0,
            "An Accept edge cannot operate the unrelated notice or submit while it owns focus");
        page.Session.Emit(AuthGamepadAction.Up);
        Check(FocusManager.Current == page.First && page.PageActions == 0,
            "A direction can return the controller from the inline notice without invoking anything");
        noticeButton.Focus(FocusState.Keyboard);
        VisualTreeHelper.OpenPopups.Add(new Popup { Child = new ContentDialog() });
        page.Session.Emit(AuthGamepadAction.Up);
        Check(!page.Navigator.RestoreFocusAfterError(true) && FocusManager.Current == noticeButton,
            "Rejection does not pull focus away from an open consent dialog");
    }

    private static async Task WrongPasswordFocus()
    {
        using var page = new Fixture();
        var languagePicker = new ComboBox();
        page.Root.Children.Add(languagePicker);
        page.Last.Focus(FocusState.Keyboard);
        page.Session.Emit(AuthGamepadAction.Submit);
        languagePicker.Focus(FocusState.Keyboard); // WinUI fallback while the form was disabled.
        Check(!page.Navigator.RestoreFocusAfterError(preferPassword: true)
            && FocusManager.Current == languagePicker, "An unrelated login failure does not take in-page focus");
        Check(page.Navigator.RestoreFocusAfterError(preferPassword: true, invalidCredentials: true)
            && FocusManager.Current == page.Last && page.Navigator.GetState().FocusedFieldId == "password",
            "Rejected controller sign-in recovers password focus from the language picker");

        languagePicker.Focus(FocusState.Keyboard);
        page.Session.NotifyPointerOrKeyboardInput();
        Check(!page.Navigator.RestoreFocusAfterError(preferPassword: true, invalidCredentials: true)
            && FocusManager.Current == languagePicker, "A mouse or keyboard change keeps its chosen control");

        page.Session.Emit(AuthGamepadAction.ToggleHelp);
        Check(!page.Navigator.RestoreFocusAfterError(preferPassword: true, invalidCredentials: true)
            && page.Navigator.GetState().IsHelpVisible && FocusManager.Current is CheckBox,
            "A pending rejection cannot steal focus from controller help");
        await page.Apply(McpAuthGamepadAction.HideHelp);
    }

    private static async Task FeedbackOutcomeReadback()
    {
        using var page = new Fixture();
        Check(page.Navigator.GetState() is { LastFeedback: null, IsFeedbackPlaying: false },
            "A new auth navigator has no invented feedback outcome");
        await page.Apply(McpAuthGamepadAction.EnableFeedback);
        Check(page.Session.FeedbackCalls == 0, "Enabling feedback is a preference and never requests motor playback");
        foreach (var (outcome, code) in new[] { (AuthGamepadFeedback.Success, "success"),
            (AuthGamepadFeedback.Error, "error"), (AuthGamepadFeedback.Validation, "validation") })
        {
            Check(page.Navigator.PlayFeedback(outcome) && page.Navigator.GetState() is { IsFeedbackPlaying: true } state
                && state.LastFeedback == code, "Production navigator maps accepted session outcomes to stable MCP codes");
        }
        var calls = page.Session.FeedbackCalls;
        _ = page.Navigator.GetState(); _ = page.Navigator.GetState();
        Check(page.Session.FeedbackCalls == calls, "Reading an auth snapshot never replays feedback");
        VisualTreeHelper.OpenPopups.Add(new Popup());
        Check(!page.Navigator.PlayFeedback(AuthGamepadFeedback.Error) && page.Session.FeedbackCalls == calls,
            "An external popup prevents auth feedback from taking over its surface");
        VisualTreeHelper.OpenPopups.Clear();
        page.Navigator.SetActive(false);
        Check(!page.Navigator.PlayFeedback(AuthGamepadFeedback.Error) && page.Session.FeedbackCalls == calls
            && !page.Navigator.GetState().IsFeedbackPlaying, "Inactive auth surface cannot start feedback and reads stopped state");
        page.Navigator.SetActive(true);
        var owner = new object();
        var ticket = page.Navigator.CreateSuccessFeedback(owner);
        Check(ticket is not null && page.Navigator.ConsumeSuccessFeedback(ticket, owner)
            && !page.Navigator.ConsumeSuccessFeedback(ticket, owner) && page.Navigator.GetState().LastFeedback == "success",
            "Navigator passes the scoped success handoff once and exposes the accepted outcome");
        page.Dispose();
        Check(!page.Navigator.PlayFeedback(AuthGamepadFeedback.Error), "Disposed navigator rejects later feedback callbacks");
    }

    private sealed class CaptionStub : IAuthCaptionNavigation
    {
        public AuthWindowAction? Selected { get; private set; }
        public bool SelectionAvailable { get; set; } = true;
        public bool IsCurrent => Selected.HasValue && SelectionAvailable;
        public bool IsMaximized => false;
        public List<AuthWindowAction> Invoked { get; } = [];

        public bool Select(int direction)
        {
            var next = Selected is null ? 0 : (int)Selected.Value + direction;
            if (next is < 0 or > 2) return false;
            Selected = (AuthWindowAction)next;
            return true;
        }

        public void Invoke()
        {
            if (Selected is { } action) Invoked.Add(action);
            Clear();
        }

        public void Clear() => Selected = null;
    }

    private sealed class Fixture : IDisposable
    {
        public Grid Root { get; } = new();
        public ScrollViewer Scroller { get; } = new() { Padding = new Thickness(3) };
        public TextBox First { get; } = new() { Name = "identifier" };
        public PasswordBox Last { get; } = new() { Name = "password", Top = 80 };
        public AuthActionButton Submit { get; } = new() { Top = 140 };
        public int PageActions { get; private set; }
        public CaptionStub Caption { get; } = new();
        public int InitialChildren { get; }
        public AuthGamepadNavigation Navigator { get; }
        public AuthGamepadSession Session { get; }
        public AuthGamepadKeyboard Keyboard { get; }
        public Fixture(bool withCaption = false, Func<DependencyObject, bool>? isNoticeFocus = null, bool welcome = false)
        {
            FocusManager.Current = null; VisualTreeHelper.OpenPopups.Clear();
            Root.Children.Add(First);
            var templateButton = new ButtonBase(); First.Nodes.Add(templateButton); templateButton.Parent = First;
            var hidden = new Grid { Visibility = Visibility.Collapsed }; hidden.Children.Add(new TextBox()); Root.Children.Add(hidden);
            Root.Children.Add(new TextBox { IsEnabled = false }); Root.Children.Add(Last); Root.Children.Add(Submit);
            InitialChildren = Root.Children.Count;
            Navigator = new(Root, Scroller, _ => { PageActions++; return Task.CompletedTask; }, () => [First, Last], control => control == First ? "identifier" : control == Last ? "password" : null, () => { },
                welcome: welcome, caption: withCaption ? Caption : null, isExternalNoticeFocus: isNoticeFocus);
            Session = AuthGamepadSession.Latest; Keyboard = AuthGamepadKeyboard.Latest;
            Navigator.SetActive(true);
        }
        public Task<bool> Apply(McpAuthGamepadAction action) => Navigator.ApplyAsync(action, CancellationToken.None);
        public void Dispose() { Navigator.Dispose(); VisualTreeHelper.OpenPopups.Clear(); FocusManager.Current = null; }
    }
}
