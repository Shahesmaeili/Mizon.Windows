using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Features.Settings;
using Mizon.Windows.Messenger;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Taskbar;

internal static class QuickChatMotion
{
    internal static readonly UISettings Settings = new();

    internal static void Reveal(FrameworkElement element)
    {
        if (!Settings.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(165);
        fade.InsertKeyFrame(0, .12f);
        fade.InsertKeyFrame(1, 1);
        visual.StartAnimation("Opacity", fade);
    }
}

// A focusable companion-owned window. The avatar island itself never activates Explorer.
internal sealed class QuickChatWindow : IDisposable
{
    private const uint DwmCornerPreference = 33;
    private const uint DwmRound = 2;
    private const uint DwmBorderColor = 34;
    private const uint DwmColorNone = 0xFFFFFFFE;
    private readonly Window _window = new();
    private readonly Action<ChatCommand?> _send;
    private readonly Action<int> _cycle;
    private readonly nint _handle;
    private QuickChatView? _view;
    private QuickChatPlacement _placement;
    private bool _active, _visible, _animating, _hasRevealRegion, _reportedFrameFailure;
    private double _progress, _from;
    private long _start;

    internal QuickChatWindow(Action<ChatCommand?> send, Action<int> cycle)
    {
        _send = send;
        _cycle = cycle;
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        _window.AppWindow.IsShownInSwitchers = false;
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        _window.AppWindow.SetPresenter(presenter);
        QuickChatFrame.Attach(_handle);
        if (DesktopAcrylicController.IsSupported())
            _window.SystemBackdrop = new AppearanceAcrylicBackdrop(DesktopAcrylicKind.Default, keepInputActive: true);
        ApplyFrame();
        _window.Activated += Activated;
        _window.AppWindow.Closing += Closing;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);

    internal void Show(QuickChatPlacement placement, QuickChatSession session, ChatState state, TaskbarContact contact,
        bool english, bool multiple)
    {
        var opening = !_visible;
        var changed = _view?.PeerId != session.Selected;
        if (_placement != placement)
        {
            _placement = placement;
            _window.AppWindow.MoveAndResize(placement.Window);
            if (_animating && !opening) ApplyReveal();
        }
        if (changed || opening)
        {
            ClearView();
            _view = new QuickChatView(session, _send, _cycle);
            _window.Content = _view;
        }
        _window.Title = contact.Peer!.DisplayName;
        _view!.Update(state, contact, english, multiple);
        if (!opening && !changed) return;
        _visible = true;
        if (opening)
        {
            if (QuickChatMotion.Settings.AnimationsEnabled)
            {
                SetFrameRendering(false);
                ApplyReveal();
            }
            _send(new("visibility", contact.Id, Enabled: true));
        }
        if (state.Call is { State: "incoming" })
        {
            if (opening) _window.AppWindow.Show(false);
        }
        else Activate();
        _view.SetActive(_active);
        if (opening) Animate();
        else QuickChatMotion.Reveal(_view);
    }

    internal void Activate()
    {
        if (!_visible) return;
        _window.Activate();
        _view?.FocusComposer();
    }

    private void Activated(object sender, WindowActivatedEventArgs args)
    {
        ApplyFrame();
        _active = args.WindowActivationState != WindowActivationState.Deactivated;
        _view?.SetActive(_visible && _active);
    }

    private void Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        if (_visible && _view is { } view) _send(new("close", view.PeerId));
    }

    internal void Hide(bool immediate = false)
    {
        if (!_visible && (!immediate || !_animating)) return;
        _visible = false;
        if (_view is { } view) _send(new("visibility", view.PeerId, Enabled: false));
        _view?.SetActive(false);
        if (immediate) Finish();
        else Animate();
    }

    private void SetFrameRendering(bool enabled)
    {
        uint policy = enabled ? 0u : 1u; // DWMWA_NCRENDERING_POLICY: use window style / disabled
        _ = DwmSetWindowAttribute(_handle, 2, ref policy, sizeof(uint));
    }

    private void Animate()
    {
        if (!QuickChatMotion.Settings.AnimationsEnabled) { Finish(); return; }
        _start = Environment.TickCount64;
        _from = _progress;
        if (_animating) return;
        if (!_visible) SetFrameRendering(false);
        _animating = true;
        CompositionTarget.Rendering += Render;
    }

    private void Render(object? sender, object args)
    {
        var elapsed = (Environment.TickCount64 - _start) / (_visible ? 260d : 160d);
        if (elapsed >= 1 || !QuickChatMotion.Settings.AnimationsEnabled) { Finish(); return; }
        var eased = 1 - Math.Pow(1 - elapsed, 3);
        _progress = _from + ((_visible ? 1 : 0) - _from) * eased;
        ApplyReveal();
    }

    private void ApplyReveal()
    {
        var rect = _placement.Reveal(_progress);
        var diameter = 2 * _placement.Radius;
        var region = Native.CreateRoundRectRgn(rect.X, rect.Y, rect.X + rect.Width + 1,
            rect.Y + rect.Height + 1, diameter, diameter);
        if (region != 0)
        {
            if (Native.SetWindowRgn(_handle, region, true) == 0) Native.DeleteObject(region);
            else _hasRevealRegion = true;
        }
        if (_view is not null) _view.Opacity = Math.Clamp(_progress * 1.45 - .35, 0, 1);
    }

    private void ApplyFrame()
    {
        // The presenter can leave a classic non-client edge. DWM's border color
        // only controls the compositor outline, not those Win32 styles.
        const int style = -16, extended = -20;
        const int frame = 0x00C00000 | 0x00040000; // WS_CAPTION (includes WS_BORDER), WS_THICKFRAME
        const int edges = 0x00000001 | 0x00000100 | 0x00000200 | 0x00020000; // dialog, window, client, static
        var previousStyle = Native.GetWindowLongPtr(_handle, style);
        var previousExtended = Native.GetWindowLongPtr(_handle, extended);
        if ((previousStyle & frame) != 0 || (previousExtended & edges) != 0)
        {
            Native.SetWindowLongPtr(_handle, style, previousStyle & ~frame);
            Native.SetWindowLongPtr(_handle, extended, previousExtended & ~edges);
            const uint refreshFrame = 0x0020 | 0x0010 | 0x0004 | 0x0002 | 0x0001; // no move, size, activation or Z change
            Native.SetWindowPos(_handle, 0, 0, 0, 0, 0, refreshFrame);
        }
        uint round = DwmRound;
        uint noBorder = DwmColorNone;
        var cornerResult = DwmSetWindowAttribute(_handle, DwmCornerPreference, ref round, sizeof(uint));
        var borderResult = DwmSetWindowAttribute(_handle, DwmBorderColor, ref noBorder, sizeof(uint));
        if (!_reportedFrameFailure && (cornerResult < 0 || borderResult < 0))
        {
            _reportedFrameFailure = true;
            TaskbarPaths.Log($"Chat frame unavailable (corner {cornerResult:X8}, border {borderResult:X8}).");
        }
    }

    private void Finish()
    {
        if (_animating) CompositionTarget.Rendering -= Render;
        _animating = false;
        _progress = _visible ? 1 : 0;
        if (!_visible)
        {
            _window.AppWindow.Hide();
            ClearView();
            _window.Title = "Mizon";
        }
        // A persistent GDI window region disables native Windows 11 corners.
        // Leave no region, inset or second XAML outline on the resting window.
        if (_hasRevealRegion && Native.SetWindowRgn(_handle, 0, true) != 0) _hasRevealRegion = false;
        if (_view is not null) _view.Opacity = 1;
        if (_visible)
        {
            SetFrameRendering(true);
            ApplyFrame();
        }
    }

    private void ClearView()
    {
        _view?.Dispose();
        _window.Content = null;
        _view = null;
    }

    public void Dispose()
    {
        _window.Activated -= Activated;
        _window.AppWindow.Closing -= Closing;
        Hide(immediate: true);
        _window.SystemBackdrop = null;
        QuickChatFrame.Detach(_handle);
        _window.Close();
    }
}
