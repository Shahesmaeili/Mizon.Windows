using Mizon.Windows.Features.Settings;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.ViewManagement;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

public sealed partial class PictureInPictureWindow : Window
{
    private IPictureInPictureSession? _session;
    private readonly DispatcherQueueTimer _refresh;
    private readonly DispatcherQueueTimer _seekDebounce;
    private readonly UISettings _settings = new();
    private bool _closed, _updating, _commandBusy;
    private uint? _seekPointer;
    private bool _seekPointerOver;
    private bool _seekRailExpanded;
    private double _seekFraction = -1;
    private bool _presented;
    private string? _statusKey;
    private long _positionSecond = -1;
    private double _displayedDuration = -1;
    private static readonly TimeSpan ActiveRefresh = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan IdleRefresh = TimeSpan.FromMilliseconds(500);
    private object? _seekIdentity;
    private string? _artworkPath;
    private float _lastPulse;
    private SpringVector3NaturalMotionAnimation? _coverSpring;
    private readonly DispatcherQueueTimer _coverRefresh;
    private readonly PointerEventHandler _pointerActivity;
    private readonly KeyEventHandler _keyActivity;
    private long _lastInteraction = Environment.TickCount64;
    private int _openFlyouts;
    private bool _controlsHidden;
    private Task _pendingCommand = Task.CompletedTask;
    private CompactOverlaySize? _size;
    private SpriteVisual? _artworkGlow;
    private DropShadow? _artworkShadow;
    private string? _accentText;
    private bool _accentInitialized;
    private global::Windows.UI.Color _accent = global::Windows.UI.Color.FromArgb(255, 145, 222, 197);
    private bool? _wasPlaying;
    private float _lastLevel = -1;

    public PictureInPictureWindow(IPictureInPictureSession session)
    {
        InitializeComponent();
        _refresh = DispatcherQueue.CreateTimer();
        _refresh.Interval = IdleRefresh;
        _refresh.Tick += Refresh_Tick;
        _seekDebounce = DispatcherQueue.CreateTimer();
        _seekDebounce.Interval = TimeSpan.FromMilliseconds(180);
        _seekDebounce.IsRepeating = false;
        _seekDebounce.Tick += Seek_Tick;
        _coverRefresh = DispatcherQueue.CreateTimer();
        _coverRefresh.Interval = TimeSpan.FromMilliseconds(33);
        _coverRefresh.Tick += CoverRefresh_Tick;
        _pointerActivity = (_, _) => ShowControls();
        _keyActivity = (_, args) =>
        {
            ShowControls();
            if (!args.Handled && args.OriginalKey == VirtualKey.GamepadB && _openFlyouts == 0)
            {
                args.Handled = true;
                Close();
            }
        };
        Root.AddHandler(UIElement.PointerMovedEvent, _pointerActivity, true);
        Root.AddHandler(UIElement.PointerPressedEvent, _pointerActivity, true);
        Root.AddHandler(UIElement.KeyDownEvent, _keyActivity, true);
        AddShortcut(VirtualKey.Space, VirtualKeyModifiers.None, () => RunAsync(s => s.ToggleAsync()));
        AddShortcut(VirtualKey.Left, VirtualKeyModifiers.Control, () => RunAsync(s => s.SeekAsync(s.Position - TimeSpan.FromSeconds(10))));
        AddShortcut(VirtualKey.Right, VirtualKeyModifiers.Control, () => RunAsync(s => s.SeekAsync(s.Position + TimeSpan.FromSeconds(10))));
        AddShortcut(VirtualKey.Escape, VirtualKeyModifiers.None, () => { Close(); return Task.CompletedTask; });
        Closed += Window_Closed;
        LocalizationService.Current.PropertyChanged += LanguageChanged;
        AppWindow.Changed += AppWindow_Changed;
        try
        {
            AppWindow.IsShownInSwitchers = false;
            if (DesktopAcrylicController.IsSupported())
                SystemBackdrop = new AppearanceAcrylicBackdrop(DesktopAcrylicKind.Default, keepInputActive: true);
            else
                Root.Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 24, 31, 40));
            ApplyLanguage();
            SetSize(CompactOverlaySize.Large);
            SetSession(session);
        }
        catch
        {
            // A failed native presenter or surface must not leave a hidden HWND
            // or live dispatcher timer behind after the constructor throws.
            Close();
            throw;
        }
    }

    internal void SetSession(IPictureInPictureSession session)
    {
        _refresh.Stop();
        _seekDebounce.Stop();
        _seekPointer = null;
        SeekPointerSurface.ReleasePointerCaptures();
        _seekIdentity = null;
        UpdateCoverPulse(false);
        _session?.Dispose();
        _session = session;
        _artworkPath = null;
        _displayedDuration = -1;
        _positionSecond = -1;
        ShowControls();
        Artwork.Source = null;
        try
        {
            session.AttachVideo(VideoSurface);
            VideoSurface.Visibility = session.IsVideo ? Visibility.Visible : Visibility.Collapsed;
            VideoScrim.Visibility = session.IsVideo ? Visibility.Visible : Visibility.Collapsed;
            MusicHero.Visibility = session.IsVideo ? Visibility.Collapsed : Visibility.Visible;
            ControlColumn.VerticalAlignment = session.IsVideo ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            UpdateSeekRailState();
            Refresh();
            _refresh.Start();
        }
        catch { _session = null; session.Dispose(); throw; }
    }

    internal Task PauseVideoAsync() => _session is { IsVideo: true, IsPlaying: true } session
        ? session.ToggleAsync() : Task.CompletedTask;

    internal Task WaitForPendingCommandAsync() => _pendingCommand;

    internal void UpdateVideoMetadata(string title, string? subtitle, string? artworkPath)
    {
        if (_session is VideoPictureInPictureSession video) video.UpdateMetadata(title, subtitle, artworkPath);
    }

    private void Seek_ValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (_closed) return;
        SyncSeekRail();
        if (_updating || _session is null) return;
        SetPositionText(args.NewValue);
        if (_seekPointer.HasValue) return;
        _seekIdentity = _session.MediaIdentity;
        _seekDebounce.Stop(); _seekDebounce.Start();
    }
    private void SeekPointer_Pressed(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer.HasValue || !SeekSlider.IsEnabled || _session is not { CanSeek: true } session ||
            !args.GetCurrentPoint(SeekPointerSurface).Properties.IsLeftButtonPressed ||
            !SeekPointerSurface.CapturePointer(args.Pointer)) return;

        _seekPointer = args.Pointer.PointerId;
        _seekDebounce.Stop();
        _seekIdentity = session.MediaIdentity;
        SeekSlider.Focus(FocusState.Pointer);
        SetSeekFromPointer(args);
        UpdateSeekRailState();
        args.Handled = true;
    }

    private void SeekPointer_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer != args.Pointer.PointerId) return;
        SetSeekFromPointer(args);
        args.Handled = true;
    }

    private void SeekPointer_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer != args.Pointer.PointerId) return;
        SetSeekFromPointer(args);
        FinishPointerSeek(args.Pointer.PointerId, commit: true);
        SeekPointerSurface.ReleasePointerCapture(args.Pointer);
        args.Handled = true;
    }

    private void SeekPointer_Canceled(object sender, PointerRoutedEventArgs args) =>
        FinishPointerSeek(args.Pointer.PointerId, commit: false);

    private void SetSeekFromPointer(PointerRoutedEventArgs args)
    {
        var width = SeekPointerSurface.ActualWidth;
        if (width <= 0) return;
        var x = args.GetCurrentPoint(SeekPointerSurface).Position.X;
        SeekSlider.Value = Math.Clamp(x / width, 0, 1) * SeekSlider.Maximum;
    }

    private void FinishPointerSeek(uint pointerId, bool commit)
    {
        if (_seekPointer != pointerId) return;
        _seekPointer = null;
        UpdateSeekRailState();
        if (commit) CommitSeek();
        else { _seekIdentity = null; Refresh(); }
    }

    private void SetPositionText(double value)
    {
        var second = (long)Math.Max(0, value);
        if (_positionSecond == second) return;
        _positionSecond = second;
        PositionText.Text = Format(TimeSpan.FromSeconds(second));
    }

    private void Seek_Tick(DispatcherQueueTimer sender, object args) => CommitSeek();
    private void CommitSeek()
    {
        _seekDebounce.Stop();
        try
        {
            if (_closed) return;
            if (_session is null || !Equals(_seekIdentity, _session.MediaIdentity)) { Refresh(); return; }
            var position = TimeSpan.FromSeconds(SeekSlider.Value);
            _ = RunAsync(session => session.SeekAsync(position));
        }
        catch (Exception error) { ShowError(error); }
    }
    private void Volume_ValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (_updating || _closed || _session is null) return;
        try { _session.Volume = args.NewValue / 100; }
        catch (Exception error) { ShowError(error); }
    }
    private Task RunAsync(Func<IPictureInPictureSession, Task> action)
    {
        if (_closed || _commandBusy || _session is not { } session) return Task.CompletedTask;
        _commandBusy = true; ErrorPanel.Visibility = Visibility.Collapsed;
        return _pendingCommand = RunCommandAsync(session, action);
    }
    private async Task RunCommandAsync(IPictureInPictureSession session, Func<IPictureInPictureSession, Task> action)
    {
        try { Refresh(); await action(session); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally
        {
            _commandBusy = false;
            if (!_closed)
            {
                try { Refresh(); }
                catch (Exception error) { ShowError(error); }
            }
        }
    }
    private void ShowError(Exception error)
    {
        AppLog.Error("PiP operation failed.", error);
        if (!_closed) { ShowControls(); ErrorPanel.Visibility = Visibility.Visible; }
    }
    private async void Play_Click(object sender, RoutedEventArgs args) => await RunAsync(s => s.ToggleAsync());
    private async void Next_Click(object sender, RoutedEventArgs args) => await RunAsync(s => s.NextAsync());
    private async void Previous_Click(object sender, RoutedEventArgs args) => await RunAsync(s => s.PreviousAsync());
    private void Return_Click(object sender, RoutedEventArgs args)
    {
        try { _session?.ReturnToApp(); Close(); }
        catch (Exception error) { ShowError(error); }
    }
    private void Size_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not MenuFlyoutItem { Tag: string value } ||
            !Enum.TryParse<CompactOverlaySize>(value, out var size)) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            try { SetSize(size); }
            catch (Exception error) { ShowError(error); }
        });
    }

    private void SetSize(CompactOverlaySize size)
    {
        if (_size == size) return;
        // Size is controlled by the OS, in monitor-aware logical units.
        var presenter = CompactOverlayPresenter.Create();
        presenter.InitialSize = size;
        AppWindow.SetPresenter(presenter);
        _size = size;
        // Keep content beneath the native caption area; Windows owns its close
        // button. The AppWindow property also repairs a prior ResetToDefault.
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        UpdateCaptionInset();
        if (_accentInitialized) WindowNativeInterop.SetWindowBorderColor(this, _accent);
    }
    private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers, Func<Task> action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += async (_, args) => { args.Handled = true; await action(); };
        Root.KeyboardAccelerators.Add(accelerator);
    }
    private void Window_Closed(object sender, WindowEventArgs args)
    {
        _closed = true;
        AppWindow.Changed -= AppWindow_Changed;
        LocalizationService.Current.PropertyChanged -= LanguageChanged;
        // Disconnect the backdrop target and release the window's reference.
        SystemBackdrop = null;
        _refresh.Stop(); _refresh.Tick -= Refresh_Tick;
        _seekDebounce.Stop(); _seekDebounce.Tick -= Seek_Tick;
        _coverRefresh.Stop(); _coverRefresh.Tick -= CoverRefresh_Tick;
        _seekPointer = null;
        SeekPointerSurface.ReleasePointerCaptures();
        Root.RemoveHandler(UIElement.PointerMovedEvent, _pointerActivity);
        Root.RemoveHandler(UIElement.PointerPressedEvent, _pointerActivity);
        Root.RemoveHandler(UIElement.KeyDownEvent, _keyActivity);
        Root.KeyboardAccelerators.Clear();
        ElementCompositionPreview.GetElementVisual(ArtworkHost).StopAnimation("Scale");
        _coverSpring?.Dispose();
        ElementCompositionPreview.GetElementVisual(LayoutRoot).StopAnimation("Opacity");
        ElementCompositionPreview.GetElementVisual(VideoScrim).StopAnimation("Opacity");
        ElementCompositionPreview.GetElementVisual(SeekRail).StopAnimation("Scale.Y");
        ElementCompositionPreview.GetElementVisual(LevelOne).StopAnimation("Scale");
        ElementCompositionPreview.GetElementVisual(LevelTwo).StopAnimation("Scale");
        ElementCompositionPreview.GetElementVisual(LevelThree).StopAnimation("Scale");
        ElementCompositionPreview.SetElementChildVisual(ArtworkGlowHost, null);
        _artworkGlow?.Dispose(); _artworkGlow = null;
        _artworkShadow?.Dispose(); _artworkShadow = null;
        _session?.Dispose(); _session = null;
        Artwork.Source = null;
        Closed -= Window_Closed;
    }
}
