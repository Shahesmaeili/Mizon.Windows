using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Messenger;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.Core;
using WinRT;

namespace Mizon.Windows.Taskbar;

public sealed partial class QuickChatView : UserControl, IDisposable
{
    private readonly Action<ChatCommand?> _dispatch;
    private readonly Action<int> _cycle;
    private readonly QuickChatSession _session;
    private readonly DispatcherQueueTimer _timer;
    private readonly DispatcherQueueTimer _timelineTimer;
    private readonly List<(Guid Track, Slider Bar, TextBlock Clock)> _timelines = [];
    private bool _settingTimeline;
    private ChatCommand? _pendingSeek;
    private long _seekDue;
    private QuickChatHeaderBlur? _headerGlass;
    private ChatState _state = null!;
    private ChatPeer _peer = null!;
    private bool _english, _multiple, _active, _disposed;
    private bool _pendingLayout, _jumpToLatest;
    private int _layoutVersion;
    private ChatLine[] _lines = [];
    private readonly List<(string Link, Image Image)> _artwork = [];
    private readonly List<(MessengerMediaLink Media, ChatButton Button)> _playbackButtons = [];
    private readonly List<(long Sequence, TextBlock Label, string LocalTime)> _receipts = [];
    private long _seen;
    internal Guid PeerId { get; }

    internal QuickChatView(QuickChatSession session, Action<ChatCommand?> dispatch, Action<int> cycle)
    {
        _session = session;
        _dispatch = dispatch;
        _cycle = cycle;
        PeerId = session.Selected;
        InitializeComponent();
        Header.SizeChanged += (_, args) =>
        {
            HistoryContent.Padding = new Thickness(13, args.NewSize.Height + 10, 13, 8);
            UpdateHistoryViewport();
        };
        HistoryViewport.SizeChanged += (_, _) => UpdateHistoryViewport();
        SetupController();
        Dismiss.Click += (_, _) => Invoke("close");
        Pin.Click += (_, _) => Invoke("pin", !_peer.Pinned);
        Audio.Click += (_, _) => Invoke("audio");
        Video.Click += (_, _) => Invoke("video");
        Answer.Click += (_, _) => Invoke("accept");
        HangUp.Click += (_, _) => Invoke(Incoming ? "decline" : "end");
        Older.Click += (_, _) => Invoke("older");
        Send.Click += (_, _) => Submit();
        Retry.Click += (_, _) => { if (_session.Failed) Submit(); else Invoke("refresh"); };
        Latest.Click += (_, _) =>
        {
            if (!QuickChatSession.BehindLatest(_peer, _lines)) { Bottom(); return; }
            _jumpToLatest = true;
            Invoke("refresh");
        };
        Composer.TextChanged += ComposerChanged;
        AddHandler(PointerPressedEvent, new PointerEventHandler(Interacted), true);
        PreviewKeyDown += KeyPressed;
        History.ViewChanged += (_, e) => { if (!e.IsIntermediate) CheckRead(); };
        _timelineTimer = DispatcherQueue.CreateTimer();
        _timelineTimer.Interval = TimeSpan.FromMilliseconds(50);
        _timelineTimer.Tick += TimelineTick;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += Tick;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        if (_state is not null) RefreshTimelines();
        _headerGlass ??= new(HeaderBlur, HeaderFallback, History);
        UpdateHistoryViewport();
        if (_active) FocusComposer();
        Bottom();
    }

    private void UpdateHistoryViewport()
    {
        // Clip the parent only. The live history visual still contains the header slice.
        var top = Header.ActualHeight;
        HistoryViewport.Clip = new RectangleGeometry
        {
            Rect = new global::Windows.Foundation.Rect(0, top, HistoryViewport.ActualWidth,
                Math.Max(0, HistoryViewport.ActualHeight - top))
        };
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || !_active || _session.Selected != PeerId) return;
        var pending = _session.Pending;
        _dispatch(_session.Tick(Environment.TickCount64));
        if (pending != _session.Pending) UpdateComposer();
        CheckRead();
    }

    private bool Incoming => _state.Call is { State: "incoming" } call && call.PeerId == PeerId;
    private string T(string english, string persian) => _english ? english : persian;
    private static Visibility Show(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private static void Label(Button button, string text)
    {
        ToolTipService.SetToolTip(button, text);
        AutomationProperties.SetName(button, text);
    }

    internal void Update(ChatState state, TaskbarContact contact, bool english, bool multiple)
    {
        if (_disposed || _session.Selected != PeerId || contact.Peer is not { } peer) return;
        var localize = _state is null || english != _english;
        var pinChanged = localize || _peer.Pinned != peer.Pinned;
        if (_state?.Timeline?.Track != state.Timeline?.Track) _pendingSeek = null;
        _state = state;
        _peer = peer;
        _english = english;
        _multiple = multiple;
        if (localize)
        {
            Language = T("en-US", "fa-IR");
            FontFamily = new FontFamily(T("Segoe UI Variable", "ms-appx:///Assets/Fonts/IRANSANS.TTF#IRANSans"));
            Composer.FlowDirection = Info.FlowDirection = Hints.FlowDirection =
                english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            Label(Dismiss, T("Close chat", "بستن گفتگو"));
            Label(Video, T("Video call", "تماس تصویری"));
            Label(Audio, T("Voice call", "تماس صوتی"));
            Label(Send, T("Send message", "ارسال پیام"));
            Composer.PlaceholderText = T("Write a message…", "پیامی بنویسید…");
            AutomationProperties.SetName(Composer, Composer.PlaceholderText);
            AutomationProperties.SetName(History, T("Conversation", "گفتگو"));
            AutomationProperties.SetName(Busy, T("Loading messages", "در حال دریافت پیام‌ها"));
            Older.Content = T("Earlier messages", "پیام‌های قبلی");
            Answer.Content = T("Answer", "پاسخ");
            Retry.Content = T("Retry", "تلاش دوباره");
            Latest.Content = T("↓  Latest", "↓  آخرین پیام");
        }
        if (pinChanged)
        {
            PinIcon.Symbol = peer.Pinned ? FluentIcons.Common.Symbol.PinOff : FluentIcons.Common.Symbol.Pin;
            Label(Pin, peer.Pinned ? T("Unpin from taskbar", "برداشتن از نوار وظیفه") : T("Pin to taskbar", "سنجاق به نوار وظیفه"));
        }
        PeerName.Text = Avatar.DisplayName = peer.DisplayName;
        Avatar.Source = contact.Source;
        Avatar.IsOnline = peer.Online;
        Avatar.StatusText = peer.Presence(english);
        var status = state.Typing ? T("Typing…", "در حال نوشتن…") : Avatar.StatusText;
        if (Status.Text != status)
        {
            Status.Text = status;
            if (IsLoaded) QuickChatMotion.Reveal(Status);
        }
        Audio.IsEnabled = Video.IsEnabled = state.Connected && state.Call is null;
        Pin.IsEnabled = state.Connected;
        Older.Visibility = Show(state.HasOlder);
        Older.IsEnabled = state.Connected && !state.Loading;
        Busy.IsActive = state.Loading && state.Messages.Length == 0;
        Empty.Text = !state.Loading && state.Messages.Length == 0 && state.Error is null ?
            T("Start the conversation", "گفتگو را آغاز کنید") : "";
        UpdateComposer();
        UpdateLines(localize);
        RefreshTimelines();
        foreach (var (media, button) in _playbackButtons)
        {
            bool playing = media.IsPlaying(state);
            if (button.Tag is bool old && old == playing && !localize) continue;
            button.Tag = playing;
            ((FluentIcons.WinUI.SymbolIcon)button.Content).Symbol = playing
                ? FluentIcons.Common.Symbol.Pause : FluentIcons.Common.Symbol.Play;
            Label(button, playing ? T("Pause", "مکث") : media.IsTrack ? T("Play", "پخش") : T("Play playlist", "پخش پلی‌لیست"));
        }
        if (state.MediaCovers is { } covers)
            foreach (var (id, image) in _artwork)
                if (image.Source is null && covers.TryGetValue(id, out var path) &&
                    Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile)
                {
                    var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 320 };
                    image.ImageOpened += ArtworkOpened;
                    image.Source = bitmap;
                    bitmap.UriSource = uri;
                }
        CheckRead();
    }

    private void AddTimeline(StackPanel content, Guid track, ChatLine line)
    {
        var bar = new Slider { Minimum = 0, Maximum = 1000, StepFrequency = 1, SmallChange = 10,
            LargeChange = 50, Width = 176, Height = 34, IsThumbToolTipEnabled = false,
            FlowDirection = FlowDirection.LeftToRight };
        var clock = new TextBlock { FontSize = 11, Opacity = .84, FlowDirection = FlowDirection.LeftToRight };
        if (line.SenderId == _state.AccountId) clock.Style = Resources["SentText"].As<Style>();
        AutomationProperties.SetName(bar, T("Seek in song", "جابه‌جایی در آهنگ"));
        bar.ValueChanged += (_, args) =>
        {
            if (_settingTimeline || _disposed || _session.Selected != PeerId ||
                _state.Timeline is not { } timeline || timeline.Track != track) return;
            long position = (long)Math.Round(args.NewValue * timeline.DurationMs / bar.Maximum);
            _pendingSeek = new("seekMedia", PeerId, MessageId: line.MessageId, Sequence: line.Sequence, PositionMs: position);
            _seekDue = Environment.TickCount64 + 100;
            clock.Text = FormatTime(position, timeline.DurationMs);
            _timelineTimer.Start();
        };
        _timelines.Add((track, bar, clock));
        content.Children.Add(bar);
        content.Children.Add(clock);
    }

    private static string FormatTime(long position, long duration) =>
        $"{position / 60000}:{position / 1000 % 60:00} / {duration / 60000}:{duration / 1000 % 60:00}";

    private void TimelineTick(DispatcherQueueTimer sender, object args) => RefreshTimelines();

    private void RefreshTimelines()
    {
        var sample = _state.Timeline;
        long now = Environment.TickCount64;
        bool running = sample != null && _state.PlayingTrack == sample.Track;
        bool visible = false;
        _settingTimeline = true;
        try
        {
            foreach (var (track, bar, clock) in _timelines)
            {
                if (sample == null || sample.Track != track || sample.DurationMs <= 0)
                {
                    if (bar.IsEnabled || bar.Value != 0) { bar.IsEnabled = false; bar.Value = 0; }
                    if (clock.Tag != null) { clock.Text = ""; clock.Tag = null; }
                    clock.Visibility = Visibility.Collapsed;
                    continue;
                }
                visible = true;
                bar.IsEnabled = true;
                clock.Visibility = Visibility.Visible;
                var position = _pendingSeek?.PositionMs ?? sample.At(now, running);
                if (_pendingSeek == null) bar.Value = position * bar.Maximum / sample.DurationMs;
                if (clock.Tag is not long second || second != position / 1000)
                {
                    clock.Tag = position / 1000;
                    clock.Text = FormatTime(position, sample.DurationMs);
                }
            }
        }
        finally { _settingTimeline = false; }
        if (!visible) _pendingSeek = null;
        if (_pendingSeek is { } command && now >= _seekDue)
        {
            _pendingSeek = null;
            if (!_disposed && _session.Selected == command.PeerId) _dispatch(command);
        }
        if (visible && (running || _pendingSeek != null) && IsLoaded && !_disposed)
        {
            if (!_timelineTimer.IsRunning) _timelineTimer.Start();
        }
        else _timelineTimer.Stop();
    }

    private static void ArtworkOpened(object sender, RoutedEventArgs args)
    {
        if (sender is not Image image) return;
        image.ImageOpened -= ArtworkOpened;
        if (image.IsLoaded) QuickChatMotion.Reveal(image);
    }

    private void UpdateComposer()
    {
        if (Composer.Text != _session.Text)
        {
            Composer.Text = _session.Text;
            Composer.SelectionStart = Composer.Text.Length;
        }
        Composer.IsReadOnly = _session.Pending;
        Send.IsEnabled = _session.CanSend(_state.Connected);
        var call = _state.Call?.PeerId == PeerId ? _state.Call : null;
        var error = _session.Failed ? "send" : _state.Connected ? _state.Error : "offline";
        var callIssue = _state.CallIssue is { } issue && issue.PeerId == PeerId ? issue.State : null;
        Info.Text = call?.State switch
        {
            "incoming" => call.Video ? T("Incoming video call", "تماس تصویری ورودی") : T("Incoming voice call", "تماس صوتی ورودی"),
            "outgoing" => T("Calling…", "در حال تماس…"),
            "accepted" => T("In call", "در حال مکالمه"),
            _ when _session.Pending => T("Sending…", "در حال ارسال…"),
            _ => error switch
            {
                "offline" => T("Disconnected", "اتصال قطع شد"),
                "send" when _session.Failed => T("Message not sent", "پیام ارسال نشد"),
                "failed" => T("Couldn’t load messages", "دریافت پیام‌ها ناموفق بود"),
                _ when _state.PlaylistFailed => T("Playlist unavailable or empty", "پلی‌لیست خالی است یا در دسترس نیست"),
                _ => callIssue switch
                {
                    "unavailable" => T("This contact is unavailable for calls right now.", "مخاطب فعلاً برای تماس در دسترس نیست."),
                    "expired" => T("This call is no longer available.", "فرصت پاسخ به این تماس تمام شده است."),
                    "failed" => T("Couldn’t connect the call.", "برقراری تماس ناموفق بود."),
                    "declined" => T("Call declined", "تماس رد شد"),
                    "busy" => T("Line busy", "خط مشغول است"),
                    "missed" => T("Missed call", "تماس بی‌پاسخ"),
                    "media" => T("Audio or video unavailable", "صدا یا تصویر در دسترس نیست"),
                    _ => ""
                }
            }
        };
        Notice.Visibility = Show(Info.Text.Length > 0);
        Answer.Visibility = Show(Incoming);
        HangUp.Visibility = Show(call is not null);
        HangUp.Content = Incoming ? T("Decline", "رد تماس") : T("Hang up", "پایان تماس");
        Retry.Visibility = Show(call is null && !_session.Pending && (error is "failed" or "offline" || _session.Failed));
        Retry.IsEnabled = !_session.Failed || _state.Connected;
    }

    private void UpdateLines(bool force)
    {
        // Preserve message selection and scroll position when only receipts change.
        if (!force && _seen != _peer.PeerReadThrough)
        {
            foreach (var (sequence, label, time) in _receipts)
                if ((sequence <= _seen) != (sequence <= _peer.PeerReadThrough))
                    label.Text = time + (sequence <= _peer.PeerReadThrough ? "  ✓✓" : "  ✓");
            _seen = _peer.PeerReadThrough;
        }
        if (!force && _lines.SequenceEqual(_state.Messages)) return;
        var addedEarlier = _lines.Length > 0 && _state.Messages.Length > 0 && _state.Messages[0].Sequence < _lines[0].Sequence;
        var follow = _lines.Length == 0 || AtBottom || (_state.Messages.Length > 0 &&
            _state.Messages[^1].SenderId == _state.AccountId && _state.Messages[^1].Sequence > _lines[^1].Sequence);
        var firstId = addedEarlier ? _lines[0].MessageId : Guid.Empty;
        var oldTop = addedEarlier ? BubbleTop(firstId) : null;
        var oldOffset = History.VerticalOffset;
        var append = !force && _seen == _peer.PeerReadThrough && _state.Messages.AsSpan().StartsWith(_lines);
        var start = append ? _lines.Length : 0;
        if (!append) { Lines.Children.Clear(); _artwork.Clear(); _playbackButtons.Clear(); _timelines.Clear(); _pendingSeek = null; _receipts.Clear(); }
        _lines = _state.Messages;
        _seen = _peer.PeerReadThrough;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(Language);
        for (var index = start; index < _lines.Length; index++)
        {
            var line = _lines[index];
            var outgoing = line.SenderId == _state.AccountId && line.RecipientId == PeerId;
            if (!outgoing && (line.SenderId != PeerId || line.RecipientId != _state.AccountId)) continue;
            var date = line.SentAt.LocalDateTime;
            if (index == 0 || date.Date != _lines[index - 1].SentAt.LocalDateTime.Date)
                Lines.Children.Add(new TextBlock
                {
                    Text = date.Date == DateTime.Today ? T("Today", "امروز") : date.ToString("d", culture),
                    TextAlignment = TextAlignment.Center, FontSize = 11, Opacity = .72, Margin = new(0, 5, 0, 4)
                });
            var body = new TextBlock
            {
                Text = line.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                TextReadingOrder = TextReadingOrder.DetectFromContent, TextAlignment = TextAlignment.DetectFromContent
            };
            var localTime = date.ToString("t", culture);
            var stamp = new TextBlock
            {
                FontSize = 11, Opacity = .8, HorizontalAlignment = HorizontalAlignment.Right,
                Text = localTime + (outgoing ? line.Sequence <= _seen ? "  ✓✓" : "  ✓" : "")
            };
            if (outgoing) _receipts.Add((line.Sequence, stamp, localTime));
            if (outgoing) body.Style = stamp.Style = Resources["SentText"].As<Style>();
            AutomationProperties.SetName(body, (outgoing ? T("You", "شما") : _peer.DisplayName) + ", " + line.Text);
            var content = new StackPanel { Spacing = 5 };
            if (MessengerMediaLink.Parse(line.Text) is { } media)
            {
                if (media.Playlist.HasValue || media.IsTrack)
                {
                    var artwork = new Image { Stretch = Stretch.UniformToFill };
                    _artwork.Add((media.Link, artwork));
                    content.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10), Width = 132, Height = 132,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new Grid { Children = {
                            new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.MusicNote1,
                                FontSize = 34, Opacity = .6, HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center },
                            artwork
                        } }
                    });
                }
                body.Text = media.Title;
                body.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                content.Children.Add(body);
                var caption = new TextBlock { Text = media.Caption, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .86 };
                if (outgoing) caption.Style = Resources["SentText"].As<Style>();
                content.Children.Add(caption);
                if (media.Track is Guid track) AddTimeline(content, track, line);
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                void ActionButton(string action, string label, FluentIcons.Common.Symbol icon)
                {
                    var button = new ChatButton { Content = new FluentIcons.WinUI.SymbolIcon { Symbol = icon, FontSize = 16 },
                        Width = 40, Height = 40, Padding = new Thickness(0) };
                    if (action == "playMedia") _playbackButtons.Add((media, button));
                    Label(button, label);
                    button.Click += (_, _) =>
                    {
                        if (!_disposed && _session.Selected == PeerId)
                            _dispatch(new(action == "playMedia" && media.IsPlaying(_state) ? "pauseMedia" : action, PeerId, MessageId: line.MessageId, Sequence: line.Sequence));
                    };
                    actions.Children.Add(button);
                }
                if (media.IsTrack || media.Playlist.HasValue) ActionButton("playMedia", media.IsTrack ? T("Play", "پخش") : T("Play playlist", "پخش پلی‌لیست"), FluentIcons.Common.Symbol.Play);
                ActionButton("openMedia", T("Details", "جزئیات"), FluentIcons.Common.Symbol.Open);
                content.Children.Add(actions);
            }
            else content.Children.Add(body);
            content.Children.Add(stamp);
            var bubble = new Border
            {
                Tag = line.MessageId, Padding = new(12, 7, 12, 6), Style = Resources[outgoing ? "Sent" : "Received"].As<Style>(),
                Margin = outgoing ? new(42, 0, 0, 0) : new(0, 0, 42, 0),
                Child = content
            };
            Lines.Children.Add(bubble);
            if (append && index == _lines.Length - 1) QuickChatMotion.Reveal(bubble);
        }
        _pendingLayout = true;
        var revision = ++_layoutVersion;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_disposed || revision != _layoutVersion) return;
            History.UpdateLayout();
            _pendingLayout = false;
            if (addedEarlier && oldTop is double before && BubbleTop(firstId) is double after)
                History.ChangeView(null, oldOffset + after - before, null, true);
            else if (_jumpToLatest || follow) Bottom();
            _jumpToLatest = false;
            CheckRead();
        });
    }

    // A full history window can lose rows at the other end. Its total height
    // does not tell us how far the same message moved in the conversation.
    private double? BubbleTop(Guid id) => Lines.Children.OfType<Border>()
        .FirstOrDefault(b => b.Tag is Guid tag && tag == id)?.TransformToVisual(Lines).TransformPoint(default).Y;

    private bool AtBottom => History.ScrollableHeight - History.VerticalOffset <= 6;
    private void Bottom() => History.ChangeView(null, History.ScrollableHeight, null, true);
    private void CheckRead()
    {
        if (_disposed || _pendingLayout || !IsLoaded || _state is null || _session.Selected != PeerId) return;
        var behind = QuickChatSession.BehindLatest(_peer, _lines);
        const double LatestButtonThreshold = 96;
        Latest.Visibility = Show(behind || History.ScrollableHeight - History.VerticalOffset >= LatestButtonThreshold);
        Latest.IsEnabled = !behind || _state.Connected && !_state.Loading;
        _dispatch(_session.Read(_state, _active && History.ViewportHeight > 0 && Keyboard.Visibility != Visibility.Visible,
            AtBottom, Environment.TickCount64));
    }

    private void ComposerChanged(object sender, TextChangedEventArgs args)
    {
        if (_disposed || PeerId != _session.Selected || Composer.Text == _session.Text) return;
        _dispatch(_session.Edit(Composer.Text, _active && _state.Connected, Environment.TickCount64));
        UpdateComposer();
    }

    private void Submit()
    {
        if (_disposed || !_active || PeerId != _session.Selected) return;
        _dispatch(_session.StopTyping());
        _dispatch(_session.Send(_state.Connected, Environment.TickCount64));
        UpdateComposer();
        FocusComposer();
    }

    private void Interacted(object sender, PointerRoutedEventArgs args)
    {
        if (!_disposed && _active) _session.Interact(PeerId);
    }

    private void Invoke(string action, bool enabled = false)
    {
        if (_disposed || !_active || _session.Selected != PeerId) return;
        _session.Interact(PeerId);
        _dispatch(action is "accept" or "decline" or "end"
            ? _session.CallAction(_state, action) : new(action, PeerId, Enabled: enabled));
    }

    private void KeyPressed(object sender, KeyRoutedEventArgs args)
    {
        if (_disposed || args.Handled || !_active) return;
        _session.Interact(PeerId);
        static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        if (args.Key is VirtualKey.Escape or VirtualKey.GamepadB)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown) Back();
        }
        else if (args.Key == VirtualKey.Enter && Composer.FocusState != FocusState.Unfocused && !Down(VirtualKey.Shift))
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown) Submit();
        }
        else if (args.Key == VirtualKey.Tab && Down(VirtualKey.Control) && _multiple)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown) _cycle(Down(VirtualKey.Shift) ? -1 : 1);
        }
    }

    internal void FocusComposer()
    {
        if (!_disposed && _active && IsLoaded) Composer.Focus(FocusState.Programmatic);
    }

    internal void SetActive(bool active)
    {
        if (_disposed || _active == active) return;
        _active = active;
        _controller.SetActive(active);
        if (active) { _timer.Start(); CheckRead(); }
        else
        {
            if (PeerId == _session.Selected) _dispatch(_session.StopTyping());
            _timer.Stop();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        SetActive(false);
        _disposed = true;
        _controller.StateChanged -= InputChanged;
        _controller.Dispose();
        Loaded -= OnLoaded;
        PreviewKeyDown -= KeyPressed;
        RemoveHandler(PointerPressedEvent, new PointerEventHandler(Interacted));
        Composer.TextChanged -= ComposerChanged;
        _timelineTimer.Stop();
        _timelineTimer.Tick -= TimelineTick;
        _timer.Tick -= Tick;
        _headerGlass?.Dispose();
        _headerGlass = null;
        Busy.IsActive = false;
        Avatar.Source = null;
        Lines.Children.Clear(); _artwork.Clear(); _playbackButtons.Clear(); _timelines.Clear(); _pendingSeek = null;
    }
}
