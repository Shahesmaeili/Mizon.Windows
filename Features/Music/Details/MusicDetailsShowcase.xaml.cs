using Mizon.Windows.Shared.Threading;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mizon.API.Client.Responses.Musics;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicDetailsShowcase : UserControl
{
    private Guid _track;
    private MusicPageViewModel? _viewModel;
    private Flyout? _details;
    private StackPanel? _detailContent;
    private Button? _close, _popupPlaylist;
    private ListView? _buckets;
    private TextBlock? _popupTitle, _popupSummary;
    private string? _panel;

    public MusicDetailsShowcase()
    {
        InitializeComponent();
        ViewPeriodSelection.SelectedElement = MonthlyViewsButton;
    }

    public LocalizationService Localization => LocalizationService.Current;

    internal void SetFullScreenLayout(bool enabled) => InsightCards.PreferSingleRow = enabled;

    private string Text(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);
    private string Text(string key) => Localization.GetString("MusicDetails/" + key);
    private string MoreLabel(string key, int revision) => Localization.Format("MusicDetails/InsightMore", Text(key, revision));

    internal string? OpenPanel => _panel;
    internal string Period { get; private set; } = "monthly";
    internal TrackInsightLoad<MusicViewHistoryResponse> Views { get; } = new();
    internal TrackInsightLoad<MusicCommentInsightsResponse> Comments { get; } = new();
    internal TrackInsightLoad<MusicPlaylistInsightsResponse> Playlists { get; } = new();
    internal TrackInsightLoad<MusicPulseInsightsResponse> Pulse { get; } = new();

    internal void Attach(Guid track, MusicPageViewModel viewModel)
    {
        Detach();
        if (track == Guid.Empty) return;
        _track = track;
        _viewModel = viewModel;
        Localization.PropertyChanged += LanguageChanged;
        _ = RefreshViewsAsync();
        _ = RefreshCommentsAsync();
        _ = RefreshPlaylistsAsync();
        _ = RefreshPulseAsync();
    }

    internal void Detach()
    {
        Localization.PropertyChanged -= LanguageChanged;
        _viewModel = null;
        _track = Guid.Empty;
        Views.Reset();
        ResetViewSeries();
        Comments.Reset();
        Playlists.Reset();
        LatestPlaylistButton.Visibility = Visibility.Collapsed;
        Pulse.Reset();
        _panel = null;
        _details?.Hide();
    }

    internal bool SetPeriod(string period)
    {
        if (_viewModel is null || PeriodButton(period) is not { } button) return false;
        if (Period == period)
        {
            if (Views.HasFailed) _ = RefreshViewsAsync();
            return true;
        }

        if (PeriodButton(Period) is { } previous) AutomationProperties.SetItemStatus(previous, string.Empty);
        Period = period;
        button.IsChecked = true;
        ViewPeriodSelection.SelectedElement = button;
        _ = RefreshViewsAsync();
        return true;
    }

    private RadioButton? PeriodButton(string period) => period switch
    {
        "daily" => DailyViewsButton,
        "monthly" => MonthlyViewsButton,
        "yearly" => YearlyViewsButton,
        _ => null
    };

    private void Period_Checked(object sender, RoutedEventArgs args)
    {
        if (sender is RadioButton { Tag: string period } && period != Period) SetPeriod(period);
    }

    private void PeriodButton_SizeChanged(object sender, SizeChangedEventArgs args) =>
        ViewPeriodSelection?.InvalidatePlacement();

    private Task RefreshViewsAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        var period = Period;
        return Views.ReadAsync(token => model.ReadViewHistoryAsync(track, period, token), RenderViews, WriteError,
            beforeRead: DispatcherQueue.YieldForLayoutAsync);
    }

    private Task RefreshCommentsAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        return Comments.ReadAsync(token => model.ReadCommentInsightsAsync(track, token), RenderComments, WriteError);
    }

    private Task RefreshPlaylistsAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        return Playlists.ReadAsync(token => model.ReadPlaylistInsightsAsync(track, token), RenderPlaylists, WriteError);
    }

    private Task RefreshPulseAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        return Pulse.ReadAsync(token => model.ReadPulseInsightsAsync(track, token), RenderPulse, WriteError);
    }

    private static void WriteError(Exception error) => AppLog.Error("Track insight could not be loaded.", error);

    internal bool ShowPanel(string panel)
    {
        if (_viewModel is null || !IsLoaded) return false;
        if (panel == "closed")
        {
            _details?.Hide();
            return true;
        }
        if (panel == "open_latest_playlist") return OpenLatestPlaylist();
        if (panel == "listening") panel = "playlists";

        var anchor = panel switch
        {
            "pulse" => PulseMore, "comments" => CommentsMore, "views" => ViewsMore, "playlists" => PlaylistMore, _ => null
        };
        if (anchor is null || !anchor.IsLoaded) return false;
        if (_panel == panel) return true;
        var alreadyOpen = _panel is not null;
        EnsureFlyout();
        _panel = panel;
        _ = panel switch
        {
            "views" when Views.HasFailed => RefreshViewsAsync(),
            "comments" when Comments.HasFailed => RefreshCommentsAsync(),
            "playlists" when Playlists.HasFailed => RefreshPlaylistsAsync(),
            "pulse" when Pulse.HasFailed => RefreshPulseAsync(),
            _ => Task.CompletedTask
        };
        RenderPanel();
        if (!alreadyOpen) _details!.ShowAt(anchor);
        return true;
    }

    private void More_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string panel }) ShowPanel(panel);
    }

    private void LatestPlaylist_Click(object sender, RoutedEventArgs args) => OpenLatestPlaylist();

    private bool OpenLatestPlaylist()
    {
        if (_viewModel is not { } model || !IsLoaded || Playlists.Result?.Latest is not { } latest)
            return false;

        var opened = model.OpenInsightPlaylist(_track, latest.PublicId);
        if (opened) _details?.Hide();
        return opened;
    }

    private void EnsureFlyout()
    {
        if (_details is not null) return;
        _popupTitle = new() { FontSize = 17, TextWrapping = TextWrapping.Wrap };
        _popupSummary = new() { TextWrapping = TextWrapping.Wrap };
        _close = new() { UseSystemFocusVisuals = true };
        _close.Click += (_, _) => _details?.Hide();
        _buckets = new() { MaxHeight = 216, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
        _detailContent = new() { Width = 252, Spacing = 9, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        _detailContent.Children.Add(_popupTitle);
        _detailContent.Children.Add(_popupSummary);
        _detailContent.Children.Add(_buckets);
        _popupPlaylist = new() { Visibility = Visibility.Collapsed, MinHeight = 40, UseSystemFocusVisuals = true };
        _popupPlaylist.Click += LatestPlaylist_Click;
        _detailContent.Children.Add(_popupPlaylist);
        _detailContent.Children.Add(_close);
        _details = new() { Content = _detailContent, Placement = FlyoutPlacementMode.Bottom };
        _details.Closed += (_, _) => _panel = null;
    }

    private void RenderViews()
    {
        var series = Views.Result;
        ViewsChartSkeleton.Visibility = Views.IsLoading && _displayedViewSeries?.Buckets.Length is not > 0
            ? Visibility.Visible : Visibility.Collapsed;
        ViewsStatus.Text = Views.HasFailed ? Text("InsightsUnavailable") : string.Empty;
        PresentViewSeries(series);
        if (PeriodButton(Period) is { } button)
            AutomationProperties.SetItemStatus(button, series is null ? ReadStatus(Views) : Format("InsightViewTotal", series.Total));
        if (_panel == "views") RenderPanel();
    }

    private void RenderComments()
    {
        var result = Comments.Result;
        CommentsSummary.Text = result is null ? ReadStatus(Comments) : Format("InsightCommentTotal", result.Total);
        PresentInsightSummary(CommentsSummary, CommentsSummarySkeleton, CommentsMore, Comments.IsLoading);
        if (_panel == "comments") RenderPanel();
    }

    private void RenderPlaylists()
    {
        var result = Playlists.Result;
        PlaylistSummary.Text = result is null ? ReadStatus(Playlists) : Format("PlaylistInsightCount", result.Total);
        PresentInsightSummary(PlaylistSummary, PlaylistSummarySkeleton, PlaylistMore, Playlists.IsLoading);
        var latest = result?.Latest;
        LatestPlaylistTitle.Text = latest?.Title ?? string.Empty;
        LatestPlaylistButton.Visibility = latest is null ? Visibility.Collapsed : Visibility.Visible;
        if (latest is not null)
        {
            var label = Format("PlaylistInsightLatest", latest.Title);
            AutomationProperties.SetName(LatestPlaylistButton, label);
            ToolTipService.SetToolTip(LatestPlaylistButton, label);
        }
        if (_panel == "playlists") RenderPanel();
    }

    private void RenderPulse()
    {
        var result = Pulse.Result;
        PulseMetric.Text = result?.AverageBpm is { } bpm ? bpm.ToString("0.#", Culture) : "—";
        PulseSummary.Text = result is null ? ReadStatus(Pulse)
            : result.SampleCount == 0 ? Text("InsightsNoHeartRate") : Format("InsightPulseSamples", result.SampleCount);
        PresentInsightSummary(PulseSummary, PulseSummarySkeleton, PulseMore, Pulse.IsLoading);
        PresentInsightSummary(PulseMetric, PulseMetricSkeleton, null, Pulse.IsLoading);
        if (_panel == "pulse") RenderPanel();
    }

    private static void PresentInsightSummary(TextBlock text, FrameworkElement skeleton, Button? details, bool loading)
    {
        text.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        skeleton.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        if (details is not null) AutomationProperties.SetItemStatus(details, text.Text);
    }

    private void RenderPanel()
    {
        if (_panel is not { } panel || _detailContent is null || _popupTitle is null || _popupSummary is null || _buckets is null || _close is null || _popupPlaylist is null)
            return;
        _detailContent.FlowDirection = Localization.FlowDirection;
        _popupTitle.FontFamily = _popupSummary.FontFamily = _close.FontFamily = _buckets.FontFamily = Localization.TextFontFamily;
        _close.Content = Text("Dismiss");
        _popupTitle.Text = Text(panel switch
        {
            "pulse" => "HeartRate", "comments" => "ListenerVoices", "views" => "ViewsTrend", _ => "PlaylistInsightTitle"
        });
        var series = Views.Result;
        _popupSummary.Text = panel switch
        {
            "views" => series is null ? ReadStatus(Views) : Format("InsightViewTotal", series.Total),
            "comments" => Comments.Result is { } comments
                ? $"{Format("InsightCommentTotal", comments.Total)}\n{Format("InsightReplies", comments.Replies)} · {Format("InsightTimedComments", comments.Timed)}"
                : ReadStatus(Comments),
            "playlists" => Playlists.Result is { } playlists
                ? Format("PlaylistInsightCount", playlists.Total)
                : ReadStatus(Playlists),
            _ => Pulse.Result is { } pulse
                ? pulse.AverageBpm is { } bpm ? $"{Format("InsightAverageBpm", bpm)}\n{Format("InsightPulseSamples", pulse.SampleCount)}" : Text("InsightsNoHeartRate")
                : ReadStatus(Pulse)
        };
        var latest = panel == "playlists" ? Playlists.Result?.Latest : null;
        _popupPlaylist.Visibility = latest is null ? Visibility.Collapsed : Visibility.Visible;
        _popupPlaylist.FontFamily = Localization.TextFontFamily;
        _popupPlaylist.Content = latest is null ? null : new TextBlock
        {
            Text = Format("PlaylistInsightLatest", latest.Title),
            TextWrapping = TextWrapping.Wrap
        };
        _buckets.Visibility = panel == "views" && series is not null ? Visibility.Visible : Visibility.Collapsed;
        _buckets.ItemsSource = panel == "views" ? series?.Buckets.Select(bucket =>
            Format("InsightBucket", FormatTime(bucket.StartUtc, series.Period), bucket.Views)).ToArray() : null;
    }

    private CultureInfo Culture => CultureInfo.GetCultureInfo(Localization.LanguageTag);
    private string Format(string key, params object[] arguments) => Localization.Format("MusicDetails/" + key, arguments);
    private string ReadStatus<T>(TrackInsightLoad<T> item) where T : class =>
        Text(item.IsLoading ? "InsightsLoading" : "InsightsUnavailable");

    private string FormatTime(DateTimeOffset start, string period)
    {
        if (period == "daily") return start.ToLocalTime().ToString("g", Culture);
        return start.UtcDateTime.ToString(period == "yearly" ? "Y" : "d", Culture);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(LocalizationService.Revision)) return;
        RenderViews();
        RenderComments();
        RenderPlaylists();
        RenderPulse();
    }
}
