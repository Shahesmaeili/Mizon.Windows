using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Foundation;
using WinRT;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.ViewManagement;

using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

internal static class Companion
{
    private const double Width = 280;
    private const double Gap = 8;
    private static Grid? frame;
    private static Grid? overlayParent;
    private static FrameworkElement? menu;
    private static DependencyObject? animation;
    private static Canvas? overlay;
    private static Border? panel;
    private static Border? panelTint;
    private static SolidColorBrush? darkAcrylicLift;
    private static AccessibilitySettings? accessibility;
    private static StartProfileView? profileView;
    private static Thickness originalPadding;
    private static bool reserved;
    private static DispatcherTimer? timer;
    private static SafeWaitHandle? launcher;
    private static nint launcherId;
    private static long nextBrushCheck;
    private static bool observedWindowVisible;
    private static nint startWindow;
    internal static nint StartWindow => startWindow;
    internal static nint PanelModule { get; private set; }

    [UnmanagedCallersOnly(EntryPoint = "MizonStartHook")]
    public static unsafe nint Hook(int code, nuint wParam, nint lParam)
    {
        if (code >= 0 && lParam != 0)
        {
            var message = Marshal.PtrToStructure<CallWindowMessage>(lParam);
            if (message.Message == RegisterWindowMessage(StartPanelSession.Control))
            {
                try
                {
                    if (message.WParam == 1 && timer is null && message.LParam > 0 &&
                        GetProp(message.Window, StartPanelSession.Owner) == 0 &&
                        GetProp(message.Window, StartPanelSession.Attached) == 0)
                    {
                        const uint synchronize = 0x00100000;
                        launcher = OpenProcess(synchronize, false, (uint)message.LParam);
                        if (launcher.IsInvalid)
                            throw new InvalidOperationException("The Start companion could not monitor its launcher.");
                        observedWindowVisible = false;
                        startWindow = message.Window;
                        launcherId = message.LParam;
                        if (!SetProp(startWindow, StartPanelSession.Owner, launcherId))
                            throw new InvalidOperationException("Could not register the Start companion session.");

                        // Native AOT libraries remain mapped for the lifetime of the host.
                        var address = (nint)(delegate* unmanaged<int, nuint, nint, nint>)&Hook;
                        if (!GetModuleHandleEx(5, address, out var module))
                            throw new InvalidOperationException("Could not pin the Native AOT module.");
                        PanelModule = module;
                        RemoveProp(startWindow, "Mizon.StartCompanion.Error.v1");
                        SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 1);
                        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
                        timer.Tick += Tick;
                        timer.Start();
                    }
                    else if (message.WParam == 2 && message.Window == startWindow && message.LParam == launcherId &&
                             profileView is { } view)
                    {
                        nint result;
                        try
                        {
                            view.VerifySuggestionMarkup();
                            result = 1;
                        }
                        catch (Exception error)
                        {
                            OutputDebugString($"Mizon suggestion markup: {error}");
                            try
                            {
                                var log = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "Mizon", "Logs", "StartSuggestionMarkup.log");
                                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log)!);
                                File.WriteAllText(log, error.ToString());
                            }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            result = error.HResult;
                        }
                        SetProp(startWindow, StartPanelSession.SuggestionMarkupTest, result);
                    }
                    else if (message.WParam == 3 && message.Window == startWindow && message.LParam == launcherId &&
                             profileView is { } testView)
                    {
                        _ = VerifySuggestionRequestAsync(testView, message.Window, launcherId);
                    }
                    else if (message.WParam == 0 && message.LParam == launcherId && launcherId != 0)
                    {
                        StopSession();
                    }
                }
                catch (Exception error)
                {
                    OutputDebugString($"Mizon Start Companion: {error}");
                    TryStopSession();
                }
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static async Task VerifySuggestionRequestAsync(StartProfileView view, nint window, nint owner)
    {
        nint result = -1;
        try
        {
            if (await view.VerifySuggestionRequestAsync().ConfigureAwait(false)) result = 1;
        }
        catch (Exception error) { OutputDebugString($"Mizon suggestion request test: {error}"); }

        if (GetProp(window, StartPanelSession.Owner) == owner)
            SetProp(window, StartPanelSession.SuggestionRequestTest, result);
    }

    private static void Tick(object? sender, object args)
    {
        try
        {
            const uint waitTimeout = 258;
            if (launcher is null || WaitForSingleObject(launcher, 0) != waitTimeout)
            {
                StopSession();
                return;
            }
            Update();
        }
        catch (Exception error)
        {
            if (startWindow != 0) SetProp(startWindow, "Mizon.StartCompanion.Error.v1", error.HResult);
            OutputDebugString($"Mizon Start Companion: {error}");
            TryStopSession();
        }
    }

    private static void Update()
    {
        var window = Window.Current;
        // The shell can host a live MainMenu while the projected Window reports false.
        // Treat Window.Visible as a close signal only after observing it report true.
        if (window?.Visible == true) observedWindowVisible = true;
        if (window?.Content is not { XamlRoot: { } root } content)
        {
            if (overlay is not null) Detach();
            return;
        }
        if (observedWindowVisible && !window.Visible)
        {
            profileView?.SetPanelVisible(false);
            return;
        }
        if (overlay is not null && (overlay.XamlRoot != root || menu?.IsLoaded != true)) Detach();
        if (overlay is null)
        {
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 2);
            var animationNode = Find(content, "AnimationRoot");
            if (animationNode is null) return;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x21);
            var main = Find(animationNode, "MainMenu");
            if (main is not { Visibility: Visibility.Visible, ActualHeight: > 0 }) return;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x22);
            var frameRoot = AsGrid(VisualTreeHelper.GetParent(animationNode));
            if (frameRoot is null || frameRoot.ActualWidth <= 0 ||
                frameRoot.ActualWidth + Width + Gap > root.Size.Width) return;

            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 3);
            profileView = StartProfileView.Create();
            var tint = new Border
            {
                Child = profileView.Element,
                CornerRadius = new CornerRadius(12),
            };
            var border = new Border
            {
                Width = Width,
                Child = tint,
                CornerRadius = new CornerRadius(12),
            };
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x31);
            var canvas = new Canvas { Visibility = Visibility.Collapsed };
            Grid.SetRowSpan(canvas, 99);
            Grid.SetColumnSpan(canvas, 99);
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x32);
            canvas.Children.Add(border);
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x33);
            frame = frameRoot;
            overlayParent = AsGrid(animationNode) ?? frameRoot;
            animation = animationNode;
            menu = main;
            panel = border;
            panelTint = tint;
            overlay = canvas;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x34);
            overlayParent.Children.Add(canvas);
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x35);
        }

        if (menu!.ActualHeight <= 0 || menu.Visibility != Visibility.Visible)
        {
            profileView?.SetPanelVisible(false);
            return;
        }

        if (!reserved)
        {
            if (frame!.ActualWidth <= 0 || frame.ActualWidth + Width + Gap > root.Size.Width)
            {
                Detach();
                return;
            }
            originalPadding = frame.Padding;
            var padding = originalPadding;
            padding.Left += Width + Gap;
            reserved = true;
            frame.LayoutUpdated += PlacePanelAfterLayout;
            frame.Padding = padding;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 4);
            return;
        }

        var origin = PlacePanel(menu, overlay, panel!);
        if (origin.X < Width + Gap && ReferenceEquals(overlayParent, frame)) return;
        if (Environment.TickCount64 >= nextBrushCheck)
        {
            nextBrushCheck = Environment.TickCount64 + 1200;
            var phone = Find(animation!, "RightCompanion");
            if (phone is not null && Find(phone, "ActionsBar") is { ActualHeight: > 0 } actions)
            {
                var footerTop = actions.TransformToVisual(overlay).TransformPoint(new Point()).Y;
                profileView?.SetFooterHeight(origin.Y + menu.ActualHeight - footerTop);
            }

            // Use the full-height Phone Link surface, outside its MainContent.
            // MainMenu's AcrylicBorder can refer to the search chrome.
            var phoneRoot = phone is null ? null : Find(phone, "CompanionRoot");
            if (phoneRoot is not null && TryMatchAcrylic(FindDirectChild(phoneRoot, "AcrylicBorder"), panel))
                SetProp(startWindow, "Mizon.StartCompanion.Acrylic.v1", 1);
            UpdatePanelTint(panel, panelTint!);
        }
        profileView?.SetPanelVisible(true);
        if (overlay.Visibility != Visibility.Visible)
        {
            overlay.Visibility = Visibility.Visible;
            RemoveProp(startWindow, "Mizon.StartCompanion.Error.v1");
            SetProp(startWindow, StartPanelSession.Attached, 1);
        }
    }

    private static Point PlacePanel(FrameworkElement main, Canvas canvas, Border companion)
    {
        var origin = main.TransformToVisual(canvas).TransformPoint(new Point());
        var left = origin.X - Width - Gap;
        if (Canvas.GetLeft(companion) != left) Canvas.SetLeft(companion, left);
        if (Canvas.GetTop(companion) != origin.Y) Canvas.SetTop(companion, origin.Y);
        if (companion.Height != main.ActualHeight) companion.Height = main.ActualHeight;
        return origin;
    }

    private static void PlacePanelAfterLayout(object? sender, object args)
    {
        try
        {
            if (reserved && menu is { IsLoaded: true } main && overlay is { IsLoaded: true } canvas &&
                panel is { } companion && main.XamlRoot == canvas.XamlRoot)
                PlacePanel(main, canvas, companion);
        }
        catch (Exception error)
        {
            if (startWindow != 0) SetProp(startWindow, "Mizon.StartCompanion.Error.v1", error.HResult);
            TryStopSession();
        }
    }

    private static void UpdatePanelTint(Border backdrop, Border tint)
    {
        tint.CornerRadius = backdrop.CornerRadius;
        // The captured dark Start body was seven levels brighter than the old
        // panel. A 3% wash lifts the live material without replacing its backdrop.
        // Respect OS solid fallbacks, light themes and high contrast.
        var lift = backdrop.Background is not (null or SolidColorBrush)
            && backdrop.ActualTheme == ElementTheme.Dark
            && !(accessibility ??= new AccessibilitySettings()).HighContrast
            ? darkAcrylicLift ??= new SolidColorBrush(Windows.UI.Color.FromArgb(8, 255, 255, 255))
            : null;
        if (!ReferenceEquals(tint.Background, lift)) tint.Background = lift;
    }

    private static FrameworkElement? FindDirectChild(DependencyObject node, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            if (AsFrameworkElement(VisualTreeHelper.GetChild(node, i)) is { } child && child.Name == name)
                return child;
        }
        return null;
    }

    private static FrameworkElement? Find(DependencyObject node, string name)
    {
        if (AsFrameworkElement(node) is { } element && element.Name == name) return element;
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            if (Find(VisualTreeHelper.GetChild(node, i), name) is { } found) return found;
        return null;
    }

    // Children of private Start controls can arrive as base DependencyObject
    // projections. Query the native interface instead of relying on CLR type tests.
    private static FrameworkElement? AsFrameworkElement(DependencyObject? node)
    {
        if (node is FrameworkElement element) return element;
        if (node is null) return null;
        try { return new FrameworkProjection(((IWinRTObject)node).NativeObject); }
        catch (Exception error) when (error.HResult == unchecked((int)0x80004002)) { return null; }
    }

    private static Grid? AsGrid(DependencyObject? node)
    {
        if (node is Grid grid) return grid;
        if (node is null) return null;
        try { return new GridProjection(((IWinRTObject)node).NativeObject); }
        catch (Exception error) when (error.HResult == unchecked((int)0x80004002)) { return null; }
    }

    private static bool TryMatchAcrylic(DependencyObject? node, Border target)
    {
        if (node is null) return false;
        if (MatchBorder(node, target)) return true;
        if (AsShape(node) is not { Fill: { } fill }) return false;
        target.Background = fill;
        return true;
    }

    private static bool MatchBorder(DependencyObject node, Border target)
    {
        try
        {
            using var border = ((IWinRTObject)node).NativeObject.As(
                ABI.Windows.UI.Xaml.Controls.IBorderMethods.IID);
            var background = ABI.Windows.UI.Xaml.Controls.IBorderMethods.get_Background(border);
            if (background is null) return false;
            target.Background = background;
            target.BorderBrush = ABI.Windows.UI.Xaml.Controls.IBorderMethods.get_BorderBrush(border);
            target.BorderThickness = ABI.Windows.UI.Xaml.Controls.IBorderMethods.get_BorderThickness(border);
            target.CornerRadius = ABI.Windows.UI.Xaml.Controls.IBorderMethods.get_CornerRadius(border);
            return true;
        }
        catch (Exception error) when (error.HResult == unchecked((int)0x80004002))
        {
            return false;
        }
    }

    private static Shape? AsShape(DependencyObject node)
    {
        if (node is Shape shape) return shape;
        try { return new ShapeProjection(((IWinRTObject)node).NativeObject); }
        catch (Exception error) when (error.HResult == unchecked((int)0x80004002)) { return null; }
    }

    private sealed class ShapeProjection(IObjectReference reference) : Shape(reference);
    private sealed class FrameworkProjection(IObjectReference reference) : FrameworkElement(reference);
    private sealed class GridProjection(IObjectReference reference) : Grid(reference);

    private static void TryStopSession()
    {
        try { StopSession(); }
        catch (Exception error) { OutputDebugString($"Mizon Start Companion cleanup: {error}"); }
    }

    private static void StopSession()
    {
        try
        {
            if (timer is { } activeTimer)
            {
                timer = null;
                activeTimer.Tick -= Tick;
                activeTimer.Stop();
            }
        }
        finally
        {
            try { Detach(); }
            finally
            {
                launcher?.Dispose();
                launcher = null;
                if (startWindow != 0 && GetProp(startWindow, StartPanelSession.Owner) == launcherId)
                    RemoveProp(startWindow, StartPanelSession.Owner);
                launcherId = 0;
                startWindow = 0;
            }
        }
    }

    private static void Detach()
    {
        var oldFrame = frame;
        var oldParent = overlayParent;
        var oldOverlay = overlay;
        var oldProfile = profileView;
        var restorePadding = reserved;
        reserved = false;
        nextBrushCheck = 0;
        overlay = null;
        panel = null;
        panelTint = null;
        profileView = null;
        frame = null;
        overlayParent = null;
        menu = null;
        animation = null;

        if (startWindow != 0)
        {
            RemoveProp(startWindow, StartPanelSession.Attached);
            RemoveProp(startWindow, "Mizon.StartCompanion.Acrylic.v1");
        }

        try
        {
            if (restorePadding && oldFrame is not null)
            {
                oldFrame.LayoutUpdated -= PlacePanelAfterLayout;
                var padding = oldFrame.Padding;
                // Only undo the left inset we own. Preserve other changes Start made.
                if (Math.Abs(padding.Left - (originalPadding.Left + Width + Gap)) < .01)
                {
                    padding.Left = originalPadding.Left;
                    oldFrame.Padding = padding;
                }
            }
        }
        finally
        {
            try { oldProfile?.SetPanelVisible(false); }
            finally
            {
                if (oldParent is not null && oldOverlay is not null)
                    oldParent.Children.Remove(oldOverlay);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CallWindowMessage
    {
        public nint LParam;
        public nuint WParam;
        public uint Message;
        public nint Window;
    }

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleExW")]
    private static extern bool GetModuleHandleEx(uint flags, nint address, out nint module);

    [DllImport("kernel32.dll")]
    private static extern SafeWaitHandle OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)]
    private static extern nint GetProp(nint window, string name);

    [DllImport("user32.dll", EntryPoint = "SetPropW", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(nint window, string name, nint data);

    [DllImport("user32.dll", EntryPoint = "RemovePropW", CharSet = CharSet.Unicode)]
    private static extern nint RemoveProp(nint window, string name);

    [DllImport("kernel32.dll", EntryPoint = "OutputDebugStringW", CharSet = CharSet.Unicode)]
    private static extern void OutputDebugString(string value);
}
