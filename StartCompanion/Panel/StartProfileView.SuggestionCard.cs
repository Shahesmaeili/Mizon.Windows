using System.Globalization;
using System.Numerics;
using Windows.Foundation;
using Windows.UI.Xaml.Shapes;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Mizon.Windows.Features.Music.Suggestions;
using Windows.System;
using Windows.UI.Core;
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

    internal void VerifySuggestionMarkup() =>
        new StartSuggestionCard(isPersian, cloudSlot.ActualTheme == ElementTheme.Light).Dismiss(immediate: true);

    internal async Task<bool> VerifySuggestionRequestAsync()
    {
        var dispatcher = cloudSlot.Dispatcher;
        var card = new StartSuggestionCard(isPersian, cloudSlot.ActualTheme == ElementTheme.Light);
        var success = false;
        try
        {
            await card.ExecuteAsync(SuggestionAction.Next).ConfigureAwait(false);
            await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                success = card.HasLoadedTrack;
                if (!success) card.LogRequestTestFailure();
            });
            return success;
        }
        finally { await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => card.Dismiss(immediate: true)); }
    }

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
                launch.Dx == 0 && launch.Dy == 0,
                new Vector2((float)((launch.X + launch.Side / 2d - bounds.Left) / scale),
                    (float)((launch.Y + launch.Side / 2d - bounds.Top) / scale)),
                new Vector2(launch.Dx, launch.Dy));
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

    private sealed partial class StartSuggestionCard
    {
        private readonly Popup _popup = new()
        {
            ShouldConstrainToRootBounds = false,
            IsLightDismissEnabled = false,
            FlowDirection = FlowDirection.LeftToRight
        };
        private readonly Grid _overlay, _card, _header, _waveform;
        private readonly StackPanel _song;
        private readonly Border _scrim;
        private readonly TextBlock _title, _artist, _status, _duration, _playLabel;
        private readonly Image _cover, _playIcon;
        private readonly ProgressRing _loading;
        private readonly Slider _seek;
        private readonly Button _close, _next, _play, _details;
        private readonly Canvas _arrival;
        private readonly List<Border> _bars = [];
        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _seekDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
        private readonly CancellationTokenSource _lifetime = new();
        private readonly bool _persian, _light, _animations;
        private NamedPipeClientStream? _pipe;

        private SuggestionCardState _state = new();
        private string? _artwork;
        private bool _busy, _updatingSeek, _closing, _closed;
        private Exception? _requestFailure;

        internal event Action? Closed;

        internal bool HasLoadedTrack => _pipe is not null && _state.Id != Guid.Empty &&
            _title.Text.Length != 0 && !_loading.IsActive && !_busy;

        internal StartSuggestionCard(bool persian, bool light)
        {
            _persian = persian;
            _light = light;
            _animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            _overlay = LoadSharedCard();
            _card = Part<Grid>("ResultCard");
            _header = Part<Grid>("ResultHeader");
            _waveform = Part<Grid>("WaveformHost");
            _song = Part<StackPanel>("SongContent");
            _scrim = Part<Border>("ResultScrim");
            _title = Part<TextBlock>("TrackTitle");
            _artist = Part<TextBlock>("TrackDetails");
            _status = Part<TextBlock>("SuggestionStatus");
            _duration = Part<TextBlock>("TrackDuration");
            _playLabel = Part<TextBlock>("SuggestionPlayLabel");
            _playIcon = Part<Image>("SuggestionPlayIcon");
            _cover = Part<Image>("TrackCover");
            _loading = Part<ProgressRing>("SuggestionLoadingRing");
            _seek = Part<Slider>("WaveformSeek");
            _close = Part<Button>("CloseButton");
            _next = Part<Button>("NextButton");
            _play = Part<Button>("PlayButton");
            _details = Part<Button>("DetailsButton");
            _arrival = Part<Canvas>("ArrivalHost");
            WireSharedVisuals();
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
                        if (await Launcher.LaunchUriAsync(new Uri($"mizon://music/{_state.Id:D}")))
                            await _overlay.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Dismiss());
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
        }

        internal void Show(XamlRoot root, double x, double y, double width, double height, bool focus,
            Vector2 cloud, Vector2 pull)
        {
            _cloud = cloud;
            _pointer = cloud + pull;
            _overlay.Width = width;
            _overlay.Height = height;
            _card.Width = Math.Min(372, Math.Max(1, width - 32));
            _card.MaxHeight = Math.Max(1, height - 32);
            _popup.XamlRoot = root;
            _popup.HorizontalOffset = x;
            _popup.VerticalOffset = y;
            _popup.Child = _overlay;
            if (_animations) RevealText(0);
            _popup.IsOpen = true;
            Animate(true);
            if (focus) _close.Focus(FocusState.Keyboard);
            _ = ExecuteAsync(SuggestionAction.Next);
        }

        internal async Task ExecuteAsync(SuggestionAction action, double position = 0)
        {
            if (_busy || _closing || (action != SuggestionAction.Next && _pipe is null)) return;
            _busy = true;
            var showLoading = action == SuggestionAction.Next;
            if (showLoading)
            {
                _loading.Visibility = Visibility.Visible;
                _loading.IsActive = true;
                if (_state.Id == Guid.Empty) _song.Opacity = 0;
                _status.Visibility = Visibility.Collapsed;
            }
            var dispatcher = _overlay.Dispatcher;
            var token = _lifetime.Token;
            var pipe = _pipe;
            SuggestionCardState? state = null;
            Exception? failure = null;
            try
            {
                // The launcher supervises the host. Give it time to restart after
                // a package deployment without asking the Start UI to launch it.
                pipe ??= await SuggestionLaunchPipe.ConnectAsync(5000, token).ConfigureAwait(false);

                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                await SuggestionLaunchPipe.WriteCommandAsync(pipe, new(action, position), deadline.Token)
                    .ConfigureAwait(false);
                state = await SuggestionLaunchPipe.ReadStateAsync(pipe, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                failure = error;
                pipe?.Dispose();
                pipe = null;
            }

            try
            {
                await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_closing)
                    {
                        pipe?.Dispose();
                        return;
                    }

                    _pipe = pipe;
                    try
                    {
                        if (state is not null)
                        {
                            Update(state, action != SuggestionAction.Status || state.Error is not null);
                            if (state.Id == Guid.Empty) _poll.Stop();
                            else if (!_poll.IsEnabled) _poll.Start();
                            return;
                        }

                        if (failure is not null) ShowRequestFailure(failure);
                    }
                    catch (Exception error)
                    {
                        ShowRequestFailure(error);
                    }
                    finally
                    {
                        _busy = false;
                        _loading.IsActive = false;
                        _loading.Visibility = Visibility.Collapsed;
                    }
                });
            }
            catch (Exception error)
            {
                pipe?.Dispose();
                StartCloudDiagnostics.Error("Dispatch Start suggestion result", error);
            }
        }

        private void ShowRequestFailure(Exception error)
        {
            _requestFailure = error;
            StartCloudDiagnostics.Error("Start suggestion request", error);
            _pipe?.Dispose();
            _pipe = null;
            _poll.Stop();
            _song.Opacity = 1;
            SetStatus("unavailable");
        }

        internal void LogRequestTestFailure()
        {
            var directory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mizon", "Logs");
            Directory.CreateDirectory(directory);
            var file = System.IO.Path.Combine(directory, "StartSuggestionRequestTest.log");
            File.WriteAllText(file, $"Pipe connected: {_pipe is not null}; track: {_state.Id != Guid.Empty}; state: {_state.Error}; loading: {_loading.IsActive}\n{_requestFailure}");
        }

        private void Update(SuggestionCardState state, bool updateStatus)
        {
            var changed = _state.Id != state.Id;
            _state = state;
            _title.Text = Localize(state.Title, state.PersianTitle);
            var genre = Localize(state.Genre, state.PersianGenre);
            _artist.Text = string.IsNullOrWhiteSpace(state.Artist) ? genre :
                string.IsNullOrWhiteSpace(genre) ? state.Artist : state.Artist + " · " + genre;
            if (changed || state.Playing != _wasPlaying) SetPlayLabel(state.Playing);
            _wasPlaying = state.Playing;
            _song.Opacity = 1;
            _seek.IsEnabled = _play.IsEnabled = _details.IsEnabled = state.Id != Guid.Empty;
            if (!_seekDelay.IsEnabled)
            {
                _updatingSeek = true;
                _seek.Maximum = Math.Max(1, state.Duration);
                _seek.Value = Math.Clamp(state.Position, 0, _seek.Maximum);
                _updatingSeek = false;
            }
            _duration.Text = state.Id == Guid.Empty ? string.Empty : $"{FormatTime(state.Position)} / {FormatTime(state.Duration)}";
            if (changed)
            {
                DrawWaveform(state.Waveform);
                if (state.Id != Guid.Empty) FadeIn(ref _songTransition, _song, .35);
            }
            if (_artwork != state.CoverPath)
            {
                _artwork = state.CoverPath;
                _cover.Source = null;
                if (state.CoverPath is { } path) _ = ShowCoverAsync(path);
            }
            ColorWaveform(state.Position, state.Duration);
            if (updateStatus) SetStatus(state.Error);
        }

        private void SetStatus(string? error)
        {
            _status.Text = error switch
            {
                "signin" => Text("Sign in to Mizon for song suggestions", "برای پیشنهاد آهنگ وارد میزون شو"),
                "empty" => Text("No playable song is available yet.", "هنوز آهنگ قابل پخشی برای پیشنهاد وجود ندارد."),
                "playback" => Text("Couldn’t change playback. Try again.", "وضعیت پخش تغییر نکرد. دوباره امتحان کن."),
                "unavailable" => Text("Couldn’t load a suggestion. Try another draw.", "پیشنهاد آهنگ بارگیری نشد. دوباره امتحان کن."),
                _ => string.Empty
            };
            _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void DrawWaveform(float[]? bars)
        {
            _bars.Clear();
            _waveform.Children.Clear();
            _waveform.ColumnDefinitions.Clear();
            if (bars is not { Length: > 0 }) return;
            var width = Math.Clamp((_waveform.ActualWidth > 0 ? _waveform.ActualWidth : 240) / bars.Length * .54, .5, 3);
            for (var i = 0; i < bars.Length; i++)
            {
                _waveform.ColumnDefinitions.Add(new ColumnDefinition());
                var bar = new Border { Width = width, Height = 2 + bars[i] * 26, CornerRadius = new CornerRadius(width / 2),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, i);
                _waveform.Children.Add(bar);
                _bars.Add(bar);
            }
        }

        private void ColorWaveform(double position, double duration)
        {
            var played = duration <= 0 ? 0 : (int)(position / duration * _bars.Count);
            var playedInk = _light ? Ink(255, 0, 100, 158) : Ink(255, 88, 207, 255);
            var rest = _light ? Ink(155, 32, 54, 80) : Ink(150, 236, 243, 255);
            for (var i = 0; i < _bars.Count; i++) _bars[i].Background = i < played ? playedInk : rest;
        }

        private async Task ShowCoverAsync(string path)
        {
            // Create and attach the bitmap on the Start dispatcher before
            // awaiting its decode. No XAML object is touched after the await.
            try
            {
                using var file = File.OpenRead(path);
                using var stream = file.AsRandomAccessStream();
                var image = new BitmapImage { DecodePixelWidth = 128 };
                if (!_closing && path == _artwork) _cover.Source = image;
                await image.SetSourceAsync(stream);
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

        private void Finish()
        {
            if (_closed) return;
            _closed = _closing = true;
            StopRendering();
            _songTransition?.Stop();
            _coverTransition?.Stop();
            RemoveShadow();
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

        private string Text(string english, string persian) => _persian ? persian : english;
        private string Localize(string? english, string? persian) =>
            _persian && !string.IsNullOrWhiteSpace(persian) ? persian : english ?? string.Empty;
        private static string FormatTime(double seconds) =>
            TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }
}
