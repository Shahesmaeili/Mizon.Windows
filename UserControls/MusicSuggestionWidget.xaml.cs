using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Common;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget : UserControl
{
    private readonly UISettings _settings = new();
    private readonly DispatcherQueueTimer _clock;
    private readonly DispatcherQueueTimer _reveal;
    private CanvasControl? _canvas;
    private MusicSuggestionSignal? _signal;
    private Window? _window;
    private XamlRoot? _root;
    private Pointer? _pointer;
    private Point _origin;
    private MusicSuggestionPull _pull, _releaseFrom;
    private long _releaseTime;
    private bool _loaded, _inViewport, _windowActive = true;
    private DiscoveryMusicItemViewModel? _previous;

    public MusicSuggestionWidget()
    {
        InitializeComponent();
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1d / 30);
        _clock.Tick += Tick;
        _reveal = DispatcherQueue.CreateTimer();
        _reveal.Interval = TimeSpan.FromMilliseconds(MusicSuggestionPull.ReleaseDelayMilliseconds);
        _reveal.IsRepeating = false;
        _reveal.Tick += Reveal_Tick;
    }

    public LocalizationService Localization => LocalizationService.Current;
    public MusicDiscoveryViewModel? Discovery { get; set; }
    internal DiscoveryMusicItemViewModel? ActiveSuggestion { get; private set; }
    internal bool MatchesGenre { get; private set; }

    private bool CanInteract => _loaded && _windowActive && _root?.IsHostVisible == true;

    private void Widget_Loaded(object sender, RoutedEventArgs args)
    {
        if (_loaded || !IsLoaded) return;
        _loaded = true;
        _windowActive = true;
        _root = XamlRoot;
        _window = App.MainMizonWindow;
        if (_root is not null) _root.Changed += Root_Changed;
        if (_window is not null) _window.Activated += Window_Activated;
        _settings.AnimationsEnabledChanged += Animations_Changed;
        Localization.PropertyChanged += Localization_Changed;
        UpdateClock();
    }

    private void Widget_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!_loaded || IsLoaded) return;
        _loaded = false;
        _inViewport = false;
        if (_root is not null) _root.Changed -= Root_Changed;
        if (_window is not null) _window.Activated -= Window_Activated;
        _root = null;
        _window = null;
        _settings.AnimationsEnabledChanged -= Animations_Changed;
        Localization.PropertyChanged -= Localization_Changed;
        Dismiss();
        UpdateClock();
    }

    private void Widget_ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        var view = args.EffectiveViewport;
        var x = ActualWidth / 2;
        var y = ActualHeight / 2;
        var visible = view.Width > 0 && view.Height > 0 && view.Left <= x && view.Right >= x
            && view.Top <= y && view.Bottom >= y;
        if (_inViewport == visible) return;
        _inViewport = visible;
        if (!visible) Dismiss();
        UpdateClock();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!_windowActive) ResetPull();
        UpdateClock();
    }

    private void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!sender.IsHostVisible) Dismiss();
        UpdateClock();
    }

    private void Animations_Changed(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_loaded) return;
        if (!_settings.AnimationsEnabled && _releaseTime != 0)
        {
            var show = _reveal.IsRunning;
            ResetPull();
            if (show) TryOpen();
        }
        UpdateClock();
    });

    private void UpdateClock()
    {
        if (_loaded && _inViewport)
        {
            if (_canvas is null)
            {
                _canvas = new CanvasControl { IsHitTestVisible = false };
                _canvas.CreateResources += Canvas_CreateResources;
                _canvas.Draw += Canvas_Draw;
                SignalHost.Children.Add(_canvas);
            }
            _canvas.Invalidate();
        }
        else if (_canvas is { } canvas)
        {
            canvas.CreateResources -= Canvas_CreateResources;
            canvas.Draw -= Canvas_Draw;
            canvas.RemoveFromVisualTree();
            SignalHost.Children.Clear();
            _canvas = null;
            _signal?.Dispose();
            _signal = null;
        }

        var shouldRun = CanInteract && _inViewport && _settings.AnimationsEnabled;
        if (shouldRun == _clock.IsRunning) return;
        if (shouldRun) _clock.Start();
        else _clock.Stop();
    }

    private void Canvas_CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        _signal?.Dispose();
        _signal = new(sender);
    }

    private void Canvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var reduced = !_settings.AnimationsEnabled;
        var time = reduced ? 0 : (DateTime.UtcNow.Ticks % TimeSpan.TicksPerMinute) / (double)TimeSpan.TicksPerSecond;
        var state = reduced ? new MusicSuggestionPull(Vector2.Zero, _pull.Strength) : _pull;
        _signal?.Draw(args.DrawingSession, new((float)sender.ActualWidth / 2, (float)sender.ActualHeight / 2), state, time);
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_releaseTime != 0)
        {
            var elapsed = Stopwatch.GetElapsedTime(_releaseTime);
            _pull = _releaseFrom.SettledAt(elapsed.TotalSeconds);
            if (elapsed.TotalSeconds >= 0.85)
            {
                _releaseTime = 0;
                _pull = default;
            }
        }
        _canvas?.Invalidate();
    }

    private void Reveal_Tick(DispatcherQueueTimer sender, object args) => TryOpen();

    private void Pull_Pressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(this);
        if (!CanInteract || ActiveSuggestion is not null || _pointer is not null ||
            !point.Properties.IsLeftButtonPressed || !PullTarget.CapturePointer(args.Pointer)) return;

        _pointer = args.Pointer;
        _origin = point.Position;
        _releaseTime = 0;
        _reveal.Stop();
        _pull = default;
        OpenButton.Focus(FocusState.Pointer);
        args.Handled = true;
    }

    private void Pull_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        var point = args.GetCurrentPoint(this).Position;
        var x = point.X - _origin.X;
        var y = point.Y - _origin.Y;
        _pull = double.Hypot(x, y) >= 4 ? MusicSuggestionPull.FromTranslation(x, y) : default;
        if (!_settings.AnimationsEnabled) _canvas?.Invalidate();
        args.Handled = true;
    }

    private void Pull_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        var point = args.GetCurrentPoint(this).Position;
        var finalPull = MusicSuggestionPull.FromTranslation(point.X - _origin.X, point.Y - _origin.Y);
        ReleaseCapture();
        Settle(finalPull.IsArmed && CanInteract);
        args.Handled = true;
    }

    private void Pull_Canceled(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        ReleaseCapture();
        Settle(false);
    }

    private void Settle(bool show)
    {
        if (_settings.AnimationsEnabled && _inViewport)
        {
            _releaseFrom = _pull;
            _releaseTime = Stopwatch.GetTimestamp();
            if (show) _reveal.Start();
        }
        else
        {
            ResetPull();
            if (show) TryOpen();
        }
    }

    private void ReleaseCapture()
    {
        var pointer = _pointer;
        _pointer = null;
        if (pointer is not null) PullTarget.ReleasePointerCapture(pointer);
    }

    private void ResetPull()
    {
        ReleaseCapture();
        _releaseTime = 0;
        _reveal.Stop();
        _pull = default;
        _canvas?.Invalidate();
    }

    private void Open_Click(object sender, RoutedEventArgs args) => TryOpen();

    internal async Task<bool> RevealAndOpenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CanInteract) return false;
        if (!_inViewport)
        {
            var visible = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EffectiveViewportChanged += OnViewport;
            try
            {
                OpenButton.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                if (!_inViewport) await visible.Task.WaitAsync(TimeSpan.FromMilliseconds(750), token);
            }
            catch (TimeoutException) { return false; }
            finally { EffectiveViewportChanged -= OnViewport; }

            void OnViewport(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
            {
                if (_inViewport) visible.TrySetResult();
            }
        }

        token.ThrowIfCancellationRequested();
        return TryOpen();
    }

    private bool TryOpen()
    {
        if (!CanInteract || Discovery is not { } discovery) return false;
        if (ResultFlyout.IsOpen) return ActiveSuggestion is not null;

        _reveal.Stop();
        var next = discovery.NextSuggestion(_previous);
        _previous = ActiveSuggestion = next.Item;
        MatchesGenre = next.MatchesGenre;
        Cover.Source = ImageSourceFactory.Create(next.Item.CoverImagePath, 112);
        UpdateResultText();
        ResultFlyout.ShowAt(OpenButton);
        return true;
    }

    internal void Dismiss()
    {
        ResetPull();
        ActiveSuggestion = null;
        ResultFlyout.Hide();
    }

    private void Close_Click(object sender, RoutedEventArgs args) => Dismiss();

    private void Result_Opened(object sender, object args) => CloseButton.Focus(FocusState.Programmatic);

    private void Result_Closed(object sender, object args)
    {
        ActiveSuggestion = null;
        Cover.Source = null;
        if (CanInteract && _inViewport) OpenButton.Focus(FocusState.Programmatic);
    }

    private void Result_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.GamepadB or VirtualKey.Escape) && args.OriginalKey != VirtualKey.GamepadB) return;
        Dismiss();
        args.Handled = true;
    }

    private void Localization_Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) UpdateResultText();
    }

    private void UpdateResultText()
    {
        if (ActiveSuggestion is not { } item) return;
        TrackTitle.Text = item.DisplayTitle;
        TrackSubtitle.Text = item.Artist + " · " + item.DisplayGenre;
        Reason.Text = Localization.GetString(MatchesGenre ? "MusicHome/ShellSuggestionGenreReason" : "MusicHome/ShellSuggestionSampleReason");
    }
}
