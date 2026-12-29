using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Shell;
using Mizon.Windows.Infrastructure.Diagnostics;
using Windows.Graphics;
using Windows.System;

namespace Mizon.Windows.Features.Music.Suggestions;

internal sealed partial class StartSuggestionWindow : Window
{
    private System.Numerics.Vector2 _offset;
    private readonly Grid _root = new() { FlowDirection = FlowDirection.LeftToRight };
    private readonly MusicSuggestionWidget _widget = new()
    {
        Width = MusicSuggestionPull.Side, Height = MusicSuggestionPull.Side,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
    };
    private RectInt32 _slot, _desktop, _screen;
    private bool _expanded, _closed, _invoking, _showWithoutActivation;
    internal bool HasInput { get; private set; }
    internal bool WaitingForLayout => _invoking;
    internal event Action? Dismissed;

    internal StartSuggestionWindow(Task prepareRequest)
    {
        Closed += OnClosed;
        try
        {
            var services = ((App)Application.Current).Services;
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsMinimizable = presenter.IsMaximizable = presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
            AppWindow.SetPresenter(presenter);
            AppWindow.IsShownInSwitchers = false;
            AppWindow.Closing += OnWindowClosing;
            SystemBackdrop = new ClearBackdrop(WinRT.Interop.WindowNative.GetWindowHandle(this),
                () => _showWithoutActivation);
            _widget.Desktop = this;
            _widget.OverlayHost = _root;
            _widget.Lighting = services.GetRequiredService<RgbMusicLightingService>();
            _widget.Configure(services.GetRequiredService<MizonApi>(), services.GetRequiredService<MediaDownloader>(),
                services.GetRequiredService<MusicPageViewModel>(), services.GetRequiredService<MusicPlaylistPlaybackService>(), prepareRequest);
            _root.Children.Add(_widget);
            _root.KeyDown += OnKeyDown;
            Activated += OnActivated;
        }
        catch
        {
            Close();
            throw;
        }
    }

    internal void Invoke(SuggestionLaunch request)
    {
        if (_invoking || _closed || _expanded) return;
        _slot = new(request.X, request.Y, request.Side, request.Side);
        _offset = new(request.Dx, request.Dy);
        _showWithoutActivation = _offset != default;
        App.MainMizonWindow = this;
        _invoking = true;
        _widget.Loaded += Ready;
        Content = _root;
        Expand();
    }

    private void Ready(object sender, RoutedEventArgs args)
    {
        _widget.Loaded -= Ready;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _invoking = false;
            if (_closed) return;
            try
            {
                PositionCloud();
                if (!_widget.OpenFromStart(_offset, focusCard: !_showWithoutActivation))
                {
                    AppLog.Information("Start suggestion card could not open after layout.");
                    Dismiss();
                }
            }
            catch (Exception error)
            {
                AppLog.Error("Unable to open the desktop song suggestion.", error);
                Dismiss();
            }
        })) Dismiss();
    }

    internal void Expand()
    {
        if (_expanded) return;
        _screen = DisplayArea.GetFromRect(_slot, DisplayAreaFallback.Nearest).OuterBounds;
        var left = _screen.X;
        var top = _screen.Y;
        var right = left + _screen.Width;
        var bottom = top + _screen.Height;
        // Index the WinRT vector directly to avoid querying its iterable projection.
        var displays = DisplayArea.FindAll();
        for (var index = 0; index < displays.Count; index++)
        {
            var area = displays[index].OuterBounds;
            left = Math.Min(left, area.X);
            top = Math.Min(top, area.Y);
            right = Math.Max(right, area.X + area.Width);
            bottom = Math.Max(bottom, area.Y + area.Height);
        }
        _desktop = new(left, top, right - left, bottom - top);
        _expanded = true;
        _root.Background = new SolidColorBrush(Colors.Transparent);
        _root.SizeChanged += OnSizeChanged;
        if (_root.XamlRoot is { } root) root.Changed += OnRootChanged;
        AppWindow.MoveAndResize(_desktop);
        PositionCloud();
        if (_showWithoutActivation)
        {
            AppWindow.Show(false);
            ClearBackdrop.ShowAboveStart(WinRT.Interop.WindowNative.GetWindowHandle(this));
        }
        else
        {
            Activate();
        }
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => PositionCloud();
    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => PositionCloud();

    private void PositionCloud()
    {
        if (_closed || !_expanded || _root.XamlRoot is not { } root) return;
        var scale = root.RasterizationScale;
        var x = (_slot.X + _slot.Width / 2d - _desktop.X) / scale - MusicSuggestionPull.Side / 2;
        var y = (_slot.Y + _slot.Height / 2d - _desktop.Y) / scale - MusicSuggestionPull.Side / 2;
        var margin = new Thickness(x, y, 0, 0);
        if (!_widget.Margin.Equals(margin)) _widget.Margin = margin;
    }

    internal void PositionCard(Grid card)
    {
        var scale = _root.XamlRoot.RasterizationScale;
        card.Width = Math.Clamp(_screen.Width / scale - 32, 0, 372);
        card.Margin = new Thickness((_screen.X - _desktop.X) / scale + 16,
            (_screen.Y - _desktop.Y) / scale + 16,
            (_desktop.X + _desktop.Width - _screen.X - _screen.Width) / scale + 16,
            (_desktop.Y + _desktop.Height - _screen.Y - _screen.Height) / scale + 16);
    }

    internal async void ShowDetails(Guid id)
    {
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri($"mizon://music/{id:D}")) && !_closed)
                _widget.CloseSuggestion();
        }
        catch (Exception error) { AppLog.Error("Could not open music details.", error); }
    }

    internal void DismissAfterFade()
    {
        if (_closed || !_expanded) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_expanded && !_closed && !_widget.IsSuggestionOpen) Dismiss();
        });
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) HasInput = true;
        else if (HasInput && !_closed)
        {
            HasInput = false;
            DispatcherQueue.TryEnqueue(() => { if (_expanded && !_closed && !HasInput) Dismiss(); });
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Escape or VirtualKey.GamepadB) && args.OriginalKey != VirtualKey.GamepadB) return;
        args.Handled = true;
        if (!_widget.CloseSuggestion()) Dismiss();
    }

    internal void CloseHostWindow()
    {
        AppWindow.Closing -= OnWindowClosing;
        Close();
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        Dismiss();
    }

    internal void Dismiss()
    {
        if (_closed || !_expanded) return;
        _expanded = false;
        _invoking = false;
        HasInput = false;
        _root.SizeChanged -= OnSizeChanged;
        if (_root.XamlRoot is { } root) root.Changed -= OnRootChanged;
        _widget.Loaded -= Ready;
        _widget.LeavePage();
        AppWindow.Hide();
        Content = null;
        Dismissed?.Invoke();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        AppWindow.Closing -= OnWindowClosing;
        Activated -= OnActivated;
        _root.KeyDown -= OnKeyDown;
        _root.SizeChanged -= OnSizeChanged;
        if (_expanded && _root.XamlRoot is { } root) root.Changed -= OnRootChanged;
        _widget.Loaded -= Ready;
        _widget.LeavePage();
        _widget.Desktop = null;
        // The widget removes its host SizeChanged subscription on Unloaded.
        SystemBackdrop = null;
    }

    private sealed partial class ClearBackdrop(nint hwnd, Func<bool> keepStartFocused) : SystemBackdrop
    {
        private const uint EraseBackground = 0x0014;
        private const uint DwmCompositionChanged = 0x031E;
        private const uint CalculateNonClientSize = 0x0083;
        private const uint PaintNonClient = 0x0085;
        private const uint MouseActivate = 0x0021;
        private const uint ActivateNonClient = 0x0086;
        private const nuint SubclassId = 1;

        private WindowSubclass? _subclass;
        private global::Windows.UI.Composition.Compositor? _compositor;
        private global::Windows.UI.Composition.CompositionColorBrush? _brush;
        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            ConfigureTransparency(hwnd);
            WindowSubclass callback = OnWindowMessage;
            if (SetWindowSubclass(hwnd, callback, SubclassId, 0))
            {
                _subclass = callback;
                // Refresh the frame after making the entire window its client area.
                _ = SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37);
            }
            _compositor = new();
            _brush = _compositor.CreateColorBrush(Colors.Transparent);
            target.SystemBackdrop = _brush;
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            if (_subclass is { } callback)
            {
                RemoveWindowSubclass(hwnd, callback, SubclassId);
                _subclass = null;
            }
            target.SystemBackdrop = null;
            _brush?.Dispose();
            _brush = null;
            _compositor?.Dispose();
            _compositor = null;
            base.OnTargetDisconnected(target);
        }

        internal static void ShowAboveStart(nint window) =>
            _ = SetWindowPos(window, -1, 0, 0, 0, 0, 0x13); // TOPMOST, no move, resize or activation.

        private nint OnWindowMessage(nint window, uint message, nint wParam,
            nint lParam, nuint id, nuint data)
        {
            if (message == MouseActivate && keepStartFocused()) return 3; // MA_NOACTIVATE
            if (message is CalculateNonClientSize or PaintNonClient) return 0;
            if (message == ActivateNonClient)
            {
                RemoveFrameDecoration(window);
                // Keep activation state while asking Windows to skip repainting its frame.
                return DefSubclassProc(window, message, wParam, -1);
            }
            if (message == EraseBackground && GetClientRect(window, out var rect) &&
                FillRect(wParam, in rect, GetStockObject(4)) != 0) return 1;
            if (message == DwmCompositionChanged) ConfigureTransparency(window);
            return DefSubclassProc(window, message, wParam, lParam);
        }

        private static void ConfigureTransparency(nint window)
        {
            RemoveFrameDecoration(window);
            // Enable DWM alpha composition while keeping blur outside the client area.
            _ = DwmExtendFrameIntoClientArea(window, in ZeroMargins);
            var region = CreateRectRgn(-2, -2, -1, -1);
            if (region == 0) return;
            try
            {
                var blur = new BlurBehind { Flags = 3, Enable = 1, Region = region };
                _ = DwmEnableBlurBehindWindow(window, in blur);
            }
            finally
            {
                _ = DeleteObject(region);
            }
        }

        private static void RemoveFrameDecoration(nint window)
        {
            const int borderColor = 34;
            const int cornerPreference = 33;
            uint noBorderColor = 0xFFFFFFFE;
            uint doNotRound = 1;
            _ = DwmSetWindowAttribute(window, borderColor, in noBorderColor, sizeof(uint));
            _ = DwmSetWindowAttribute(window, cornerPreference, in doNotRound, sizeof(uint));
        }

        private static readonly NativeRect ZeroMargins;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlurBehind
        {
            public uint Flags;
            public int Enable;
            public nint Region;
            public int TransitionOnMaximized;
        }

        private delegate nint WindowSubclass(nint window, uint message, nint wParam,
            nint lParam, nuint id, nuint data);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmExtendFrameIntoClientArea(nint window, in NativeRect margins);
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmSetWindowAttribute(nint window, int attribute, in uint value, uint size);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmEnableBlurBehindWindow(nint window, in BlurBehind blur);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern nint GetStockObject(int index);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int DeleteObject(nint handle);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool GetClientRect(nint window, out NativeRect rect);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int FillRect(nint dc, in NativeRect rect, nint brush);
        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern bool SetWindowSubclass(nint window, WindowSubclass callback, nuint id, nuint data);
        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern bool RemoveWindowSubclass(nint window, WindowSubclass callback, nuint id);
        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);
    }
}
