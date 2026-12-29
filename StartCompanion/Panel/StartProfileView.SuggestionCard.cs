using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Mizon.Windows.Features.Music.Suggestions;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;

internal sealed partial class StartProfileView
{
    private StartSuggestionCard? suggestionCard;

    private void OpenStartSuggestion(SuggestionLaunch launch)
    {
        if (suggestionCard is not null || cloudSlot.XamlRoot is not { IsHostVisible: true } xamlRoot ||
            !TryGetStartOrigin(out var origin) || !TryGetMonitorBounds(Companion.StartWindow, out var bounds)) return;

        var card = new StartSuggestionCard(isPersian, cloudSlot.ActualTheme == ElementTheme.Light);
        var scale = xamlRoot.RasterizationScale;
        card.Closed += () =>
        {
            if (!ReferenceEquals(suggestionCard, card)) return;
            suggestionCard = null;
            if (cloudOpen.IsLoaded && launch.Dx == 0 && launch.Dy == 0)
                cloudOpen.Focus(FocusState.Keyboard);
        };
        suggestionCard = card;
        try
        {
            card.Show(xamlRoot, (bounds.Left - origin.X) / scale, (bounds.Top - origin.Y) / scale,
                (bounds.Right - bounds.Left) / scale, (bounds.Bottom - bounds.Top) / scale,
                launch.Dx == 0 && launch.Dy == 0);
        }
        catch (Exception error)
        {
            StartCloudDiagnostics.Error("Open Start suggestion card", error);
            card.Dismiss(immediate: true);
            if (ReferenceEquals(suggestionCard, card)) suggestionCard = null;
        }
    }

    private static bool TryGetMonitorBounds(nint window, out MonitorRect bounds)
    {
        var monitor = MonitorFromWindow(window, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var success = monitor != 0 && GetMonitorInfo(monitor, ref info);
        bounds = info.Monitor;
        return success;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRect
    {
        internal int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal MonitorRect Monitor, Work;
        internal uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    private sealed class StartSuggestionCard
    {
        private readonly Popup _popup = new()
        {
            ShouldConstrainToRootBounds = false,
            IsLightDismissEnabled = false,
            FlowDirection = FlowDirection.LeftToRight
        };
        private readonly Grid _overlay = new();
        private readonly Border _scrim = new() { Background = Ink(0x53, 0, 0, 0), Opacity = 0 };
        private readonly Border _card = new() { CornerRadius = new CornerRadius(20), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _title = new() { FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _duration = new() { FontSize = 11, TextAlignment = TextAlignment.Right };
        private readonly Image _cover = new() { Width = 52, Height = 52, Stretch = Stretch.UniformToFill };
        private readonly ProgressRing _loading = new() { Width = 18, Height = 18, Visibility = Visibility.Collapsed };
        private readonly Slider _seek = new() { Minimum = 0, Maximum = 1, IsEnabled = false, MinWidth = 0 };
        private readonly Grid _waveform = new() { Height = 20, IsHitTestVisible = false };
        private readonly Button _close, _next, _play, _details;
        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _seekDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
        private readonly CancellationTokenSource _lifetime = new();
        private readonly bool _persian, _light, _animations;
        private NamedPipeClientStream? _pipe;
        private Storyboard? _transition;
        private SuggestionCardState _state = new();
        private string? _artwork;
        private bool _busy, _updatingSeek, _closing, _closed;

        internal event Action? Closed;

        internal StartSuggestionCard(bool persian, bool light)
        {
            _persian = persian;
            _light = light;
            _animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            _close = CreateButton("×", Text("Close suggestion", "بستن پیشنهاد"));
            _next = CreateButton(Text("Next", "بعدی"));
            _play = CreateButton(Text("Play", "پخش"));
            _details = CreateButton(Text("Details", "جزئیات"));
            _play.IsEnabled = _details.IsEnabled = false;
            _close.Click += (_, _) => Dismiss();
            _next.Click += async (_, _) => await ExecuteAsync(SuggestionAction.Next);
            _play.Click += async (_, _) => await ExecuteAsync(SuggestionAction.TogglePlayback);
            _details.Click += async (_, _) =>
            {
                if (_state.Id != Guid.Empty)
                {
                    try
                    {
                        if (await Launcher.LaunchUriAsync(new Uri($"mizon://music/{_state.Id:D}"))) Dismiss();
                    }
                    catch (Exception error) { StartCloudDiagnostics.Error("Open suggestion details", error); }
                }
            };
            _scrim.Tapped += (_, _) => Dismiss();
            _overlay.PreviewKeyDown += OnKeyDown;
            _popup.Closed += (_, _) => Finish();
            _poll.Tick += async (_, _) =>
            {
                if (!_seekDelay.IsEnabled) await ExecuteAsync(SuggestionAction.Status);
            };
            _seekDelay.Tick += async (_, _) =>
            {
                if (_busy) return;
                _seekDelay.Stop();
                await ExecuteAsync(SuggestionAction.Seek, _seek.Value);
            };
            _seek.ValueChanged += (_, _) =>
            {
                if (_updatingSeek || !_seek.IsEnabled) return;
                _seekDelay.Stop();
                _seekDelay.Start();
            };
            BuildCard();
        }

        private void BuildCard()
        {
            var primary = _light ? Ink(255, 25, 27, 33) : Ink(255, 245, 246, 251);
            var secondary = _light ? Ink(220, 68, 73, 83) : Ink(220, 189, 199, 217);
            _title.Foreground = primary;
            _artist.Foreground = _status.Foreground = _duration.Foreground = secondary;
            AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            AutomationProperties.SetName(_seek, Text("Playback position", "موقعیت پخش"));
            _card.Background = _light ? Ink(255, 247, 248, 251) : Ink(255, 33, 36, 44);
            _card.BorderBrush = _light ? Ink(56, 34, 42, 61) : Ink(45, 232, 240, 255);
            _card.BorderThickness = new Thickness(1);
            var content = new StackPanel
            {
                Padding = new Thickness(16), Spacing = 8,
                FlowDirection = _persian ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled
            };
            var header = new Grid { ColumnSpacing = 8 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var heading = new TextBlock { Text = Text("Song suggestion", "پیشنهاد آهنگ"), FontSize = 13,
                Foreground = primary, VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(StartPanelFonts.Render(heading));
            Grid.SetColumn(_close, 1);
            header.Children.Add(_close);
            content.Children.Add(header);

            var track = new Grid { ColumnSpacing = 10 };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var artwork = new Border { CornerRadius = new CornerRadius(8), Background = Ink(55, 120, 139, 172), Child = _cover };
            track.Children.Add(artwork);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
            labels.Children.Add(StartPanelFonts.Render(_title));
            labels.Children.Add(StartPanelFonts.Render(_artist));
            Grid.SetColumn(labels, 1);
            track.Children.Add(labels);
            content.Children.Add(track);
            content.Children.Add(_waveform);
            content.Children.Add(_seek);
            content.Children.Add(_duration);
            content.Children.Add(StartPanelFonts.Render(_status));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            actions.Children.Add(_play);
            actions.Children.Add(_next);
            actions.Children.Add(_details);
            actions.Children.Add(_loading);
            content.Children.Add(actions);
            _card.Child = content;
            _overlay.Children.Add(_scrim);
            _overlay.Children.Add(_card);
        }

        internal void Show(XamlRoot root, double x, double y, double width, double height, bool focus)
        {
            _overlay.Width = width;
            _overlay.Height = height;
            _card.Width = Math.Min(372, Math.Max(1, width - 32));
            _card.MaxHeight = Math.Max(1, height - 32);
            _popup.XamlRoot = root;
            _popup.HorizontalOffset = x;
            _popup.VerticalOffset = y;
            _popup.Child = _overlay;
            _popup.IsOpen = true;
            Animate(true);
            if (focus) _close.Focus(FocusState.Keyboard);
            _ = ExecuteAsync(SuggestionAction.Next);
        }

        private async Task ExecuteAsync(SuggestionAction action, double position = 0)
        {
            if (_busy || _closing || (action != SuggestionAction.Next && _pipe is null)) return;
            _busy = true;
            var showLoading = action == SuggestionAction.Next;
            if (showLoading)
            {
                _loading.Visibility = Visibility.Visible;
                _loading.IsActive = true;
                _status.Text = Text("Finding a song…", "در حال پیدا کردن آهنگ…");
            }
            try
            {
                var token = _lifetime.Token;
                if (_pipe is null)
                {
                    try { _pipe = await SuggestionLaunchPipe.ConnectAsync(120, token); }
                    catch (TimeoutException)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!await Launcher.LaunchUriAsync(new Uri(SuggestionLaunch.WarmupUri)))
                            throw new InvalidOperationException("The suggestion host could not start.");
                        _pipe = await SuggestionLaunchPipe.ConnectAsync(4500, token);
                    }
                    if (token.IsCancellationRequested)
                    {
                        _pipe.Dispose();
                        _pipe = null;
                        return;
                    }
                }

                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var pipe = _pipe;
                await SuggestionLaunchPipe.WriteCommandAsync(pipe, new(action, position), deadline.Token);
                var state = await SuggestionLaunchPipe.ReadStateAsync(pipe, deadline.Token);
                if (!token.IsCancellationRequested)
                {
                    Update(state, action != SuggestionAction.Status || state.Error is not null);
                    if (state.Id == Guid.Empty) _poll.Stop();
                    else if (!_poll.IsEnabled) _poll.Start();
                }
            }
            catch (OperationCanceledException) when (_closing) { }
            catch (Exception error)
            {
                StartCloudDiagnostics.Error("Start suggestion request", error);
                _pipe?.Dispose();
                _pipe = null;
                _poll.Stop();
                _status.Text = Text("Song suggestions unavailable", "پیشنهاد آهنگ در دسترس نیست");
            }
            finally
            {
                _busy = false;
                _loading.IsActive = false;
                _loading.Visibility = Visibility.Collapsed;
            }
        }

        private void Update(SuggestionCardState state, bool updateStatus)
        {
            var changed = _state.Id != state.Id;
            _state = state;
            _title.Text = Localize(state.Title, state.PersianTitle);
            var genre = Localize(state.Genre, state.PersianGenre);
            _artist.Text = string.IsNullOrWhiteSpace(state.Artist) ? genre :
                string.IsNullOrWhiteSpace(genre) ? state.Artist : state.Artist + " · " + genre;
            _play.Content = state.Playing ? Text("Pause", "مکث") : Text("Play", "پخش");
            AutomationProperties.SetName(_play, (string)_play.Content);
            _seek.IsEnabled = _play.IsEnabled = _details.IsEnabled = state.Id != Guid.Empty;
            if (!_seekDelay.IsEnabled)
            {
                _updatingSeek = true;
                _seek.Maximum = Math.Max(1, state.Duration);
                _seek.Value = Math.Clamp(state.Position, 0, _seek.Maximum);
                _updatingSeek = false;
            }
            _duration.Text = state.Id == Guid.Empty ? string.Empty : $"{FormatTime(state.Position)} / {FormatTime(state.Duration)}";
            if (changed) DrawWaveform(state.Waveform);
            if (_artwork != state.CoverPath)
            {
                _artwork = state.CoverPath;
                _cover.Source = null;
                if (state.CoverPath is { } path) _ = ShowCoverAsync(path);
            }
            if (!updateStatus) return;
            _status.Text = state.Error switch
            {
                "signin" => Text("Sign in to Mizon for song suggestions", "برای پیشنهاد آهنگ وارد میزون شو"),
                "empty" => Text("No song suggestion found", "آهنگی برای پیشنهاد پیدا نشد"),
                "playback" => Text("Could not control playback", "کنترل پخش ممکن نیست"),
                "unavailable" => Text("Song suggestions unavailable", "پیشنهاد آهنگ در دسترس نیست"),
                _ => string.Empty
            };
        }

        private void DrawWaveform(float[]? bars)
        {
            _waveform.Children.Clear();
            _waveform.ColumnDefinitions.Clear();
            if (bars is not { Length: > 0 }) return;
            var ink = _light ? Ink(155, 32, 54, 80) : Ink(150, 236, 243, 255);
            for (var i = 0; i < bars.Length; i++)
            {
                _waveform.ColumnDefinitions.Add(new ColumnDefinition());
                var bar = new Border { Width = 3, Height = 2 + bars[i] * 15, Background = ink,
                    CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, i);
                _waveform.Children.Add(bar);
            }
        }

        private async Task ShowCoverAsync(string path)
        {
            try
            {
                using var file = File.OpenRead(path);
                using var stream = file.AsRandomAccessStream();
                var image = new BitmapImage { DecodePixelWidth = 128 };
                await image.SetSourceAsync(stream);
                if (!_closing && path == _artwork) _cover.Source = image;
            }
            catch (Exception error) { StartCloudDiagnostics.Error("Read suggestion artwork", error); }
        }

        private void OnKeyDown(object sender, KeyRoutedEventArgs args)
        {
            if (args.Key is not (VirtualKey.Escape or VirtualKey.GamepadB) && args.OriginalKey != VirtualKey.GamepadB) return;
            args.Handled = true;
            Dismiss();
        }

        internal void Dismiss(bool immediate = false)
        {
            if (_closed) return;
            if (!_closing)
            {
                _closing = true;
                _lifetime.Cancel();
                _pipe?.Dispose();
                _pipe = null;
                _poll.Stop();
                _seekDelay.Stop();
                _overlay.IsHitTestVisible = false;
            }
            if (immediate || !_animations || !_popup.IsOpen) Finish();
            else Animate(false);
        }

        private void Animate(bool show)
        {
            _transition?.Stop();
            if (!_animations)
            {
                _scrim.Opacity = _card.Opacity = show ? 1 : 0;
                if (!show) Finish();
                return;
            }
            var storyboard = _transition = new Storyboard();
            foreach (var target in new UIElement[] { _scrim, _card })
            {
                var fade = new DoubleAnimation { To = show ? 1 : 0, Duration = TimeSpan.FromMilliseconds(160),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    EnableDependentAnimation = true };
                Storyboard.SetTarget(fade, target);
                Storyboard.SetTargetProperty(fade, "Opacity");
                storyboard.Children.Add(fade);
            }
            if (!show) storyboard.Completed += (_, _) => Finish();
            storyboard.Begin();
        }

        private void Finish()
        {
            if (_closed) return;
            _closed = _closing = true;
            _transition?.Stop();
            _transition = null;
            _poll.Stop();
            _seekDelay.Stop();
            _lifetime.Cancel();
            _pipe?.Dispose();
            _pipe = null;
            _lifetime.Dispose();
            _popup.IsOpen = false;
            _popup.Child = null;
            Closed?.Invoke();
        }

        private Button CreateButton(string label, string? name = null)
        {
            var button = new Button { Content = label, FontFamily = StartPanelFonts.Persian, MinHeight = 32 };
            AutomationProperties.SetName(button, name ?? label);
            return button;
        }

        private string Text(string english, string persian) => _persian ? persian : english;
        private string Localize(string? english, string? persian) =>
            _persian && !string.IsNullOrWhiteSpace(persian) ? persian : english ?? string.Empty;
        private static string FormatTime(double seconds) =>
            TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }
}
