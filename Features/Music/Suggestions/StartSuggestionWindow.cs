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
    private readonly MainWindow _owner;
    private readonly Grid _root = new() { FlowDirection = FlowDirection.LeftToRight };
    private readonly MusicSuggestionWidget _widget = new()
    {
        Width = MusicSuggestionPull.Side, Height = MusicSuggestionPull.Side,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
    };
    private RectInt32 _slot, _desktop, _screen;
    private bool _expanded, _closed, _invoking;
    internal bool HasInput { get; private set; }
    internal bool IsBusy => _expanded || _invoking;
    internal bool WaitingForLayout => _invoking;
    internal MusicSuggestionWidget Widget => _widget;
    internal bool Dark => _root.RequestedTheme != ElementTheme.Light;

    internal StartSuggestionWindow(MainWindow owner)
    {
        _owner = owner;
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
            SystemBackdrop = new ClearBackdrop();
            _root.RequestedTheme = (owner.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;
            _widget.Desktop = this;
            _widget.OverlayHost = _root;
            _widget.Lighting = services.GetRequiredService<RgbMusicLightingService>();
            _widget.Configure(services.GetRequiredService<MizonApi>(), services.GetRequiredService<MediaDownloader>(),
                services.GetRequiredService<MusicPageViewModel>(), services.GetRequiredService<MusicPlaylistPlaybackService>());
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

    internal bool Place(StartSuggestionAnchor anchor, StartSuggestionChannel channel)
    {
        _slot = new(anchor.X, anchor.Y, anchor.Side, anchor.Side);
        return _widget.RenderStartFrame(anchor, channel);
    }

    internal void Invoke()
    {
        if (_invoking || _closed || _expanded) return;
        _invoking = true;
        _widget.EndStartFrames();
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
                if (!_widget.OpenFromStart()) Close();
            }
            catch (Exception error)
            {
                AppLog.Error("Unable to open the desktop song suggestion.", error);
                Close();
            }
        })) Close();
    }

    internal void Expand()
    {
        if (_expanded) return;
        _screen = DisplayArea.GetFromRect(_slot, DisplayAreaFallback.Nearest).OuterBounds;
        var left = _screen.X;
        var top = _screen.Y;
        var right = left + _screen.Width;
        var bottom = top + _screen.Height;
        foreach (var display in DisplayArea.FindAll())
        {
            var area = display.OuterBounds;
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
        Activate();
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

    internal void ShowDetails()
    {
        _widget.CloseSuggestion();
        _owner.ActivateExistingWindow();
    }

    internal void DismissAfterFade()
    {
        if (_closed || !_expanded) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && !_widget.IsSuggestionOpen) Close();
        });
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) HasInput = true;
        else if (HasInput && !_closed)
        {
            HasInput = false;
            DispatcherQueue.TryEnqueue(() => { if (!_closed && !HasInput) Close(); });
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Escape or VirtualKey.GamepadB) && args.OriginalKey != VirtualKey.GamepadB) return;
        args.Handled = true;
        if (!_widget.CloseSuggestion()) Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        Activated -= OnActivated;
        _root.KeyDown -= OnKeyDown;
        _root.SizeChanged -= OnSizeChanged;
        if (_expanded && _root.XamlRoot is { } root) root.Changed -= OnRootChanged;
        _widget.Loaded -= Ready;
        _widget.EndStartFrames();
        _widget.LeavePage();
        _widget.Desktop = null;
        // The widget removes its host SizeChanged subscription on Unloaded.
        SystemBackdrop = null;
    }

    private sealed partial class ClearBackdrop : SystemBackdrop
    {
        private global::Windows.UI.Composition.Compositor? _compositor;
        private global::Windows.UI.Composition.CompositionColorBrush? _brush;
        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            _compositor = new();
            _brush = _compositor.CreateColorBrush(Colors.Transparent);
            target.SystemBackdrop = _brush;
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            target.SystemBackdrop = null;
            _brush?.Dispose();
            _brush = null;
            _compositor?.Dispose();
            _compositor = null;
            base.OnTargetDisconnected(target);
        }
    }
}
