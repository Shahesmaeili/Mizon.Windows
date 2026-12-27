using System.Runtime.InteropServices;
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
    private static long nextBrushCheck;
    private static long retryAfter;
    private static int failedUpdates;
    private static nint startWindow;
    internal static nint PanelModule { get; private set; }
    private const string Attached = "Mizon.StartCompanion.Attached.v1";

    [UnmanagedCallersOnly(EntryPoint = "MizonStartHook")]
    public static unsafe nint Hook(int code, nuint wParam, nint lParam)
    {
        if (code >= 0 && lParam != 0)
        {
            var message = Marshal.PtrToStructure<CallWindowMessage>(lParam);
            if (message.Message == RegisterWindowMessage("Mizon.StartCompanion.Control.v1"))
            {
                try
                {
                    if (message.WParam == 1 && timer is null)
                    {
                        // Native AOT libraries remain mapped for the lifetime of the host.
                        var address = (nint)(delegate* unmanaged<int, nuint, nint, nint>)&Hook;
                        if (!GetModuleHandleEx(5, address, out var module))
                            throw new InvalidOperationException("Could not pin the Native AOT module.");
                        PanelModule = module;
                        retryAfter = 0;
                        failedUpdates = 0;
                        startWindow = message.Window;
                        RemoveProp(startWindow, "Mizon.StartCompanion.Error.v1");
                        SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 1);
                        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                        timer.Tick += Tick;
                        timer.Start();
                    }
                    else if (message.WParam == 0)
                    {
                        if (timer is not null)
                        {
                            timer.Stop();
                            timer.Tick -= Tick;
                            timer = null;
                        }
                        Detach();
                    }
                }
                catch (Exception error)
                {
                    OutputDebugString($"Mizon Start Companion: {error}");
                }
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static void Tick(object? sender, object args)
    {
        if (Environment.TickCount64 < retryAfter) return;
        try
        {
            Update();
        }
        catch (Exception error)
        {
            retryAfter = Environment.TickCount64 + 750;
            if (++failedUpdates >= 3)
                timer?.Stop();
            if (startWindow != 0) SetProp(startWindow, "Mizon.StartCompanion.Error.v1", error.HResult);
            OutputDebugString($"Mizon Start Companion: {error}");
            try { Detach(); }
            catch (Exception cleanupError)
            {
                timer?.Stop();
                OutputDebugString(cleanupError.ToString());
            }
        }
    }

    private static void Update()
    {
        var content = Window.Current?.Content;
        if (content?.XamlRoot is not { } root) return;
        SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 2);
        if (overlay is not null && (overlay.XamlRoot != root || menu?.IsLoaded != true)) Detach();
        if (overlay is null)
        {
            var animationNode = Find(content, "AnimationRoot");
            if (animationNode is null) return;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x21);
            var main = Find(animationNode, "MainMenu");
            if (main is null) return;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x22);
            var frameRoot = AsGrid(VisualTreeHelper.GetParent(animationNode));
            if (frameRoot is null) return;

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
            originalPadding = frameRoot.Padding;
            frame = frameRoot;
            animation = animationNode;
            menu = main;
            panel = border;
            panelTint = tint;
            overlay = canvas;
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x34);
            frameRoot.Children.Add(canvas);
            SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 0x35);
        }

        SetProp(startWindow, "Mizon.StartCompanion.Status.v1", 4);
        if (!reserved)
        {
            if (frame!.ActualWidth <= 0 || frame.ActualWidth + Width + Gap > root.Size.Width)
                return;
            var padding = originalPadding;
            padding.Left += Width + Gap;
            frame.Padding = padding;
            reserved = true;
            return;
        }

        if (menu!.ActualHeight <= 0 || menu.Visibility != Visibility.Visible)
        {
            overlay.Visibility = Visibility.Collapsed;
            profileView?.SetPanelVisible(false);
            return;
        }

        var origin = menu.TransformToVisual(overlay).TransformPoint(new Point());
        var left = origin.X - Width - Gap;
        if (Canvas.GetLeft(panel) != left) Canvas.SetLeft(panel, left);
        if (Canvas.GetTop(panel) != origin.Y) Canvas.SetTop(panel, origin.Y);
        if (panel!.Height != menu.ActualHeight) panel.Height = menu.ActualHeight;
        if (Environment.TickCount64 >= nextBrushCheck)
        {
            nextBrushCheck = Environment.TickCount64 + 500;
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
        failedUpdates = 0;
        overlay.Visibility = Visibility.Visible;
        profileView?.SetPanelVisible(true);
        RemoveProp(startWindow, "Mizon.StartCompanion.Error.v1");
        if (GetProp(startWindow, Attached) == 0) SetProp(startWindow, Attached, 1);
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

    private static void Detach()
    {
        if (frame is not null)
        {
            if (overlay is not null) frame.Children.Remove(overlay);
            if (reserved) frame.Padding = originalPadding;
        }
        if (startWindow != 0)
        {
            RemoveProp(startWindow, Attached);
            RemoveProp(startWindow, "Mizon.StartCompanion.Acrylic.v1");
        }
        reserved = false;
        overlay = null;
        panel = null;
        panelTint = null;
        profileView = null;
        frame = null;
        menu = null;
        animation = null;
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

    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)]
    private static extern nint GetProp(nint window, string name);

    [DllImport("user32.dll", EntryPoint = "SetPropW", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(nint window, string name, nint data);

    [DllImport("user32.dll", EntryPoint = "RemovePropW", CharSet = CharSet.Unicode)]
    private static extern nint RemoveProp(nint window, string name);

    [DllImport("kernel32.dll", EntryPoint = "OutputDebugStringW", CharSet = CharSet.Unicode)]
    private static extern void OutputDebugString(string value);
}
