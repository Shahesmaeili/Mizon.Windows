using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Features.Authentication.Gamepad;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Controls;
using Windows.Graphics;
using VirtualKey = global::Windows.System.VirtualKey;

namespace Mizon.Windows.Features.Messenger.Media;

/// <summary>One accepted call. Construct, start, mute and dispose on its UI dispatcher.</summary>
internal sealed partial class MessengerCallWindow : Window, IAsyncDisposable
{
    private readonly LocalizationService _language = LocalizationService.Current;
    private readonly Grid _root = new() { Padding = new Thickness(16), RowSpacing = 12 };
    private readonly Grid _waiting = new();
    private readonly Image _picture = new() { Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight };
    private readonly ToggleButton _mute = new() { MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _hangUp = new() { MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly FontIcon _microphone = new() { FontSize = 19 };
    private readonly TextBlock _muteLabel = Label(14);
    private readonly TextBlock _hangUpLabel = Label(14);
    private readonly TextBlock _name = Label(21);
    private readonly TextBlock _duration = Label(14);
    private readonly TextBlock _hint = Label(12);
    private readonly TextBlock _status = Label(15);
    private readonly Stopwatch _elapsed = new();
    private readonly DispatcherQueueTimer _clock;
    private readonly DispatcherQueue _dispatcher;
    private readonly AuthGamepadSession _controller;
    private readonly CallMediaSession _session;
    private readonly Action<bool> _endCall;
    private readonly bool _video;
    private bool _active;
    private volatile bool _visible;
    private volatile bool _closed;
    private int _painting;
    private byte[]? _pixels;
    private WriteableBitmap? _bitmap;
    private Task? _shutdown;

    internal MessengerCallWindow(string peerName, bool video, Func<byte[], CancellationToken, Task> send, Action<bool> endCall)
    {
        _video = video;
        _endCall = endCall;
        _dispatcher = DispatcherQueue;
        _session = new CallMediaSession(video, send, Render, MediaFailed);
        _clock = _dispatcher.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += Tick;

        SystemBackdrop = new MicaBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "Mizon.ico"));
        AppWindow.ResizeClient(video ? new SizeInt32(880, 660) : new SizeInt32(450, 460));
        _name.Text = peerName;
        _name.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _duration.FlowDirection = FlowDirection.LeftToRight;
        _duration.Text = "00:00";
        _hint.TextWrapping = TextWrapping.Wrap;
        _status.TextWrapping = TextWrapping.Wrap;

        var header = new StackPanel { Spacing = 3, Children = { _name, _duration } };
        var avatar = new PersonPicture { DisplayName = peerName, Width = 100, Height = 100 };
        _waiting.Children.Add(new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 16, Children = { avatar, _status }
        });
        var stage = new Grid { CornerRadius = new CornerRadius(14), Children = { _waiting } };
        if (video) stage.Children.Add(_picture);

        _mute.Content = ButtonFace(_microphone, _muteLabel);
        _hangUp.Content = ButtonFace(new FontIcon { Glyph = "\uE778", FontSize = 19 }, _hangUpLabel);
        _hangUp.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        var actions = new Grid
        {
            MaxWidth = 364, ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
            Children = { _mute, _hangUp }
        };
        Grid.SetColumn(_hangUp, 1);
        var footer = new StackPanel { Spacing = 10, Children = { actions, _hint } };
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(stage, 1);
        Grid.SetRow(footer, 2);
        _root.Children.Add(header);
        _root.Children.Add(stage);
        _root.Children.Add(footer);
        Content = _root;

        _controller = new AuthGamepadSession(_root, HandleController);
        _controller.StateChanged += ControllerStateChanged;
        _root.Loaded += Loaded;
        _root.PreviewKeyDown += KeyPressed;
        _mute.Click += MuteClicked;
        _hangUp.Click += HangUpClicked;
        Activated += ActivationChanged;
        AppWindow.Changed += PresentationChanged;
        Closed += WindowClosed;
        _language.PropertyChanged += LanguageChanged;
        Localize();
    }

    private static TextBlock Label(double size) => new()
    {
        FontSize = size, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel ButtonFace(FontIcon icon, TextBlock label) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 9, Children = { icon, label }
    };

    internal bool IsMuted => _session.IsMuted;

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_elapsed.IsRunning) return;
        _elapsed.Start();
        Activate();
        _session.Start();
    }

    internal void Receive(byte[] packet) => _session.Receive(packet);

    internal void SetMuted(bool muted)
    {
        if (_closed) return;
        _session.SetMuted(muted);
        _mute.IsChecked = muted;
        _microphone.Glyph = muted ? "\uEC54" : "\uE720";
        _muteLabel.Text = muted ? Text("Unmute", "وصل صدا") : Text("Mute", "قطع صدا");
        AutomationProperties.SetName(_mute, _muteLabel.Text);
        UpdateHint();
    }

    private string Text(string english, string persian) => _language.IsPersian ? persian : english;

    private void Localize()
    {
        _root.FlowDirection = _language.FlowDirection;
        _root.Language = _language.LanguageTag;
        _name.FontFamily = _hint.FontFamily = _status.FontFamily =
            _muteLabel.FontFamily = _hangUpLabel.FontFamily = _language.TextFontFamily;
        string kind = _video ? Text("Video call", "تماس تصویری") : Text("Voice call", "تماس صوتی");
        Title = $"Mizon · {kind}";
        _status.Text = _video ? Text("Waiting for video…", "در انتظار تصویر…") : kind;
        _hangUpLabel.Text = Text("End call", "پایان تماس");
        AutomationProperties.SetName(_hangUp, _hangUpLabel.Text);
        AutomationProperties.SetName(_picture, Text("Incoming video", "تصویر مخاطب"));
        SetMuted(IsMuted);
    }

    private void UpdateHint()
    {
        _hint.Text = _controller.State.IsGamepadMode
            ? Text("A  Select    X  Toggle microphone    B  End call", "A  انتخاب    X  میکروفون    B  پایان تماس")
            : Text("M  Toggle microphone    Esc  End call", "M  میکروفون    Esc  پایان تماس");
        AutomationProperties.SetHelpText(_root, _hint.Text);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_closed && args.PropertyName == nameof(LocalizationService.Revision)) Localize();
    }

    private void Loaded(object sender, RoutedEventArgs args)
    {
        if (_closed) return;
        _active = AuthGamepadNavigation.IsForeground(this);
        UpdateActivity();
        _mute.Focus(FocusState.Programmatic);
        SkeletonFade.SetVisible(_waiting, true);
    }

    private void ActivationChanged(object sender, WindowActivatedEventArgs args)
    {
        _active = args.WindowActivationState != WindowActivationState.Deactivated;
        UpdateActivity();
    }

    private void PresentationChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidVisibilityChange || args.DidPresenterChange || args.DidSizeChange) UpdateActivity();
    }

    private void UpdateActivity()
    {
        if (_closed) return;
        _visible = AppWindow.IsVisible &&
            AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        if (_visible && !_clock.IsRunning) _clock.Start();
        else if (!_visible) _clock.Stop();
        _controller.SetActive(_active && _visible);
        if (_root.ActualWidth > 0)
            _muteLabel.Visibility = _hangUpLabel.Visibility =
                _root.ActualWidth < 285 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_closed) return;
        var time = _elapsed.Elapsed;
        _duration.Text = time.ToString(time.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss");
    }

    private void ControllerStateChanged(object? sender, AuthGamepadState state)
    {
        if (!_closed) UpdateHint();
    }

    private void HandleController(AuthGamepadAction action)
    {
        bool? hangUpFocused = _hangUp.FocusState != FocusState.Unfocused ? true :
            _mute.FocusState != FocusState.Unfocused ? false : null;
        switch (CallNavigation.Resolve(action, _visible && _active && !_closed && _root.IsLoaded,
                    _language.IsPersian, hangUpFocused))
        {
            case CallCommand.FocusMute: _mute.Focus(FocusState.Keyboard); break;
            case CallCommand.FocusHangUp: _hangUp.Focus(FocusState.Keyboard); break;
            case CallCommand.ToggleMute: SetMuted(!IsMuted); break;
            case CallCommand.HangUp: End(false); break;
        }
    }

    private void KeyPressed(object sender, KeyRoutedEventArgs args)
    {
        if (args.Handled || _closed || !_visible || !_active) return;
        if (args.KeyStatus.WasKeyDown && args.Key is VirtualKey.Space or VirtualKey.Enter)
        {
            args.Handled = true;
            return;
        }
        var action = args.Key switch
        {
            VirtualKey.Escape => AuthGamepadAction.Back,
            VirtualKey.M => AuthGamepadAction.Clear,
            VirtualKey.Left => AuthGamepadAction.Left,
            VirtualKey.Right => AuthGamepadAction.Right,
            _ => (AuthGamepadAction?)null
        };
        if (action is null) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) HandleController(action.Value);
    }

    private void MuteClicked(object sender, RoutedEventArgs args) => SetMuted(!IsMuted);
    private void HangUpClicked(object sender, RoutedEventArgs args) => End(false);
    private void WindowClosed(object sender, WindowEventArgs args) => End(false, alreadyClosed: true);

    // One reusable BGRA buffer. A delayed dispatcher drops pictures instead of
    // allocating one large managed array or queuing a UI operation per frame.
    private void Render(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (!_visible || _closed || Interlocked.Exchange(ref _painting, 1) != 0) return;
        if (_pixels?.Length != pixels.Length) _pixels = new byte[pixels.Length];
        pixels.CopyTo(_pixels);
        if (!_dispatcher.TryEnqueue(() => Paint(width, height)))
            Interlocked.Exchange(ref _painting, 0);
    }

    private void Paint(int width, int height)
    {
        try
        {
            if (_closed || !_visible) return;
            if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
            {
                _picture.Source = _bitmap = new WriteableBitmap(width, height);
                SkeletonFade.SetVisible(_waiting, false);
            }
            using var stream = _bitmap.PixelBuffer.AsStream();
            stream.Write(_pixels!);
            _bitmap.Invalidate();
        }
        catch (Exception) { End(true); }
        finally { Interlocked.Exchange(ref _painting, 0); }
    }

    private void MediaFailed() => _dispatcher.TryEnqueue(() => End(true));

    private void End(bool failed, bool alreadyClosed = false)
    {
        if (_closed) return;
        Shutdown(alreadyClosed);
        _endCall(failed);
    }

    private void Shutdown(bool alreadyClosed)
    {
        if (_closed) return;
        _closed = true;
        _shutdown = _session.DisposeAsync().AsTask();
        _clock.Stop();
        _clock.Tick -= Tick;
        _controller.StateChanged -= ControllerStateChanged;
        _controller.Dispose();
        _root.Loaded -= Loaded;
        _root.PreviewKeyDown -= KeyPressed;
        _mute.Click -= MuteClicked;
        _hangUp.Click -= HangUpClicked;
        Activated -= ActivationChanged;
        AppWindow.Changed -= PresentationChanged;
        Closed -= WindowClosed;
        _language.PropertyChanged -= LanguageChanged;
        _picture.Source = _bitmap = null;
        if (!alreadyClosed) Close();
    }

    public ValueTask DisposeAsync()
    {
        Shutdown(false);
        return new ValueTask(_shutdown!);
    }
}
