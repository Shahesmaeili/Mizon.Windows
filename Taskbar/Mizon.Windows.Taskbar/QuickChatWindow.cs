using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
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
    private const uint DwmBorderColor = 34;
    private const uint DwmColorNone = 0xFFFFFFFE;
    private readonly Window _window = new();
    private readonly Action<ChatCommand?> _send;
    private readonly Action<int> _cycle;
    private readonly nint _handle;
    private QuickChatView? _view;
    private QuickChatPlacement _placement;
    private bool _active, _visible, _animating;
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
        SuppressBorder();
        if (DesktopAcrylicController.IsSupported()) _window.SystemBackdrop = new DesktopAcrylicBackdrop();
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
            ApplyClip();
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
        SuppressBorder();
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
        _view?.SetActive(false);
        if (immediate) Finish();
        else Animate();
    }

    private void Animate()
    {
        if (!QuickChatMotion.Settings.AnimationsEnabled) { Finish(); return; }
        _start = Environment.TickCount64;
        _from = _progress;
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += Render;
    }

    private void Render(object? sender, object args)
    {
        var elapsed = (Environment.TickCount64 - _start) / (_visible ? 260d : 160d);
        if (elapsed >= 1 || !QuickChatMotion.Settings.AnimationsEnabled) { Finish(); return; }
        var eased = 1 - Math.Pow(1 - elapsed, 3);
        _progress = _from + ((_visible ? 1 : 0) - _from) * eased;
        ApplyClip();
    }

    private void ApplyClip()
    {
        var rect = _placement.Reveal(_progress);
        var diameter = 2 * _placement.Radius;
        // Clip the remaining acrylic outline at the HWND edge while retaining
        // the keyboard focus indicators on the controls inside the chat.
        const int edge = 2;
        int left = Math.Max(edge, rect.X);
        int top = Math.Max(edge, rect.Y);
        int right = Math.Min(_placement.Window.Width - edge, rect.X + rect.Width);
        int bottom = Math.Min(_placement.Window.Height - edge, rect.Y + rect.Height);
        var region = Native.CreateRoundRectRgn(left, top, Math.Max(left, right),
            Math.Max(top, bottom), diameter, diameter);
        if (region != 0 && Native.SetWindowRgn(_handle, region, true) == 0) Native.DeleteObject(region);
        if (_view is not null) _view.Opacity = Math.Clamp(_progress * 1.45 - .35, 0, 1);
    }

    private void SuppressBorder()
    {
        uint noBorder = DwmColorNone;
        _ = DwmSetWindowAttribute(_handle, DwmBorderColor, ref noBorder, sizeof(uint));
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
        ApplyClip();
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
        _window.Close();
    }
}
