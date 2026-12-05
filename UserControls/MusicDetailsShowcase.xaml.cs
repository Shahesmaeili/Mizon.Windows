using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Common;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicDetailsShowcase : UserControl
{
    private Guid _track;
    private MusicPageViewModel? _viewModel;
    private Flyout? _details;
    private StackPanel? _detailContent;
    private Button? _close;
    private ListView? _buckets;
    private TextBlock? _popupTitle, _popupSummary;
    private string? _panel;

    public MusicDetailsShowcase() => InitializeComponent();

    public LocalizationService Localization => LocalizationService.Current;

    internal void SetFullScreenLayout(bool enabled) => InsightCards.PreferSingleRow = enabled;

    private string Text(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);
    private string Text(string key) => Localization.GetString("MusicDetails/" + key);
    private string MoreLabel(string key, int revision) => Localization.Format("MusicDetails/InsightMore", Text(key, revision));

    internal string? OpenPanel => _panel;
    internal string Period { get; private set; } = "monthly";
    internal TrackInsightLoad<MusicViewHistoryResponse> Views { get; } = new();
    internal TrackInsightLoad<MusicCommentInsightsResponse> Comments { get; } = new();
    internal TrackInsightLoad<MusicListeningInsightsResponse> Listening { get; } = new();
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
        _ = RefreshListeningAsync();
        _ = RefreshPulseAsync();
    }

    internal void Detach()
    {
        Localization.PropertyChanged -= LanguageChanged;
        _viewModel = null;
        _track = Guid.Empty;
        Views.Reset();
        Comments.Reset();
        Listening.Reset();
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

    private Task RefreshViewsAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        var period = Period;
        return Views.ReadAsync(token => model.ReadViewHistoryAsync(track, period, token), RenderViews, WriteError);
    }

    private Task RefreshCommentsAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        return Comments.ReadAsync(token => model.ReadCommentInsightsAsync(track, token), RenderComments, WriteError);
    }

    private Task RefreshListeningAsync()
    {
        if (_viewModel is not { } model) return Task.CompletedTask;
        var track = _track;
        return Listening.ReadAsync(token => model.ReadListeningInsightsAsync(track, token), RenderListening, WriteError);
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
        var anchor = panel switch
        {
            "pulse" => PulseMore, "comments" => CommentsMore, "views" => ViewsMore, "listening" => ListeningMore, _ => null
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
            "listening" when Listening.HasFailed => RefreshListeningAsync(),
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
        _detailContent.Children.Add(_close);
        _details = new() { Content = _detailContent, Placement = FlyoutPlacementMode.Bottom };
        _details.Closed += (_, _) => _panel = null;
    }

    private void RenderViews()
    {
        var series = Views.Result;
        ViewsProgress.IsActive = Views.IsLoading;
        ViewsProgress.Visibility = Views.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        ViewsMetric.Text = series is null ? "—" : Number(series.Total);
        ViewsStatus.Text = Views.HasFailed ? Text("InsightUnavailableShort") : string.Empty;
        if (!ReferenceEquals(ViewsLine.Tag, series))
        {
            var paths = series is null ? default : DrawViews(series.Buckets);
            ViewsLine.Data = paths.Line;
            ViewsFill.Data = paths.Fill;
            ViewsLine.Tag = series;
        }
        if (PeriodButton(Period) is { } button)
            AutomationProperties.SetItemStatus(button, series is null ? ReadStatus(Views) : Format("InsightViewTotal", series.Total));
        if (_panel == "views") RenderPanel();
    }

    private void RenderComments()
    {
        var result = Comments.Result;
        CommentsMetric.Text = result is null ? "—" : Number(result.Total);
        CommentsSummary.Text = result is null ? CompactStatus(Comments) : Format("InsightReplies", result.Replies);
        AutomationProperties.SetItemStatus(CommentsMore, result is null ? ReadStatus(Comments) : Format("InsightCommentTotal", result.Total));
        if (_panel == "comments") RenderPanel();
    }

    private void RenderListening()
    {
        var result = Listening.Result;
        ListeningMetric.Text = result is null ? "—" : Number(result.Plays);
        ListeningSummary.Text = result is null ? CompactStatus(Listening) : Format("InsightListeners", result.Listeners);
        AutomationProperties.SetItemStatus(ListeningMore, result is null ? ReadStatus(Listening) : Format("InsightPlayTotal", result.Plays));
        if (_panel == "listening") RenderPanel();
    }

    private void RenderPulse()
    {
        var result = Pulse.Result;
        PulseMetric.Text = result?.AverageBpm is { } bpm ? bpm.ToString("0.#", Culture) : "—";
        PulseSummary.Text = result is null ? CompactStatus(Pulse)
            : result.SampleCount == 0 ? Text("InsightNoMeasurements") : Format("InsightPulseSamples", result.SampleCount);
        AutomationProperties.SetItemStatus(PulseMore, result is null ? ReadStatus(Pulse) : PulseSummary.Text);
        if (_panel == "pulse") RenderPanel();
    }

    private void RenderPanel()
    {
        if (_panel is not { } panel || _detailContent is null || _popupTitle is null || _popupSummary is null || _buckets is null || _close is null)
            return;
        _detailContent.FlowDirection = Localization.FlowDirection;
        _popupTitle.FontFamily = _popupSummary.FontFamily = _close.FontFamily = _buckets.FontFamily = Localization.TextFontFamily;
        _close.Content = Text("Dismiss");
        _popupTitle.Text = Text(panel switch
        {
            "pulse" => "HeartRate", "comments" => "ListenerVoices", "views" => "ViewsTrend", _ => "ListeningPattern"
        });
        var series = Views.Result;
        _popupSummary.Text = panel switch
        {
            "views" => series is null ? ReadStatus(Views) : Format("InsightViewTotal", series.Total),
            "comments" => Comments.Result is { } comments
                ? $"{Format("InsightCommentTotal", comments.Total)}\n{Format("InsightReplies", comments.Replies)} · {Format("InsightTimedComments", comments.Timed)}"
                : ReadStatus(Comments),
            "listening" => Listening.Result is { } listening
                ? $"{Format("InsightPlayTotal", listening.Plays)}\n{Format("InsightListeners", listening.Listeners)}"
                    + (listening.LatestPlayUtc is { } latest ? $"\n{Format("InsightLatestPlay", latest.ToLocalTime().ToString("g", Culture))}" : string.Empty)
                : ReadStatus(Listening),
            _ => Pulse.Result is { } pulse
                ? pulse.AverageBpm is { } bpm ? $"{Format("InsightAverageBpm", bpm)}\n{Format("InsightPulseSamples", pulse.SampleCount)}" : Text("InsightsNoHeartRate")
                : ReadStatus(Pulse)
        };
        _buckets.Visibility = panel == "views" && series is not null ? Visibility.Visible : Visibility.Collapsed;
        _buckets.ItemsSource = panel == "views" ? series?.Buckets.Select(bucket =>
            Format("InsightBucket", FormatTime(bucket.StartUtc, series.Period), bucket.Views)).ToArray() : null;
    }

    private CultureInfo Culture => CultureInfo.GetCultureInfo(Localization.LanguageTag);
    private string Number(long number) => number.ToString("N0", Culture);
    private string Format(string key, params object[] arguments) => Localization.Format("MusicDetails/" + key, arguments);
    private string ReadStatus<T>(TrackInsightLoad<T> item) where T : class =>
        Text(item.IsLoading ? "InsightsLoading" : "InsightsUnavailable");
    private string CompactStatus<T>(TrackInsightLoad<T> item) where T : class =>
        Text(item.IsLoading ? "InsightLoadingShort" : "InsightUnavailableShort");

    private string FormatTime(DateTimeOffset start, string period)
    {
        if (period == "daily") return start.ToLocalTime().ToString("g", Culture);
        return start.UtcDateTime.ToString(period == "yearly" ? "Y" : "d", Culture);
    }

    private static (PathGeometry? Line, PathGeometry? Fill) DrawViews(MusicViewBucket[] buckets)
    {
        var max = Math.Max(1, buckets.Max(bucket => bucket.Views));
        var trace = new PathFigure { StartPoint = PointAt(0) };
        var fill = new PathFigure { StartPoint = new(4, 45), IsClosed = true };
        fill.Segments.Add(new LineSegment { Point = trace.StartPoint });
        for (var index = 1; index < buckets.Length; index++)
        {
            var point = PointAt(index);
            trace.Segments.Add(new LineSegment { Point = point });
            fill.Segments.Add(new LineSegment { Point = point });
        }
        fill.Segments.Add(new LineSegment { Point = new(PointAt(buckets.Length - 1).X, 45) });
        var lineGeometry = new PathGeometry();
        lineGeometry.Figures.Add(trace);
        var fillGeometry = new PathGeometry();
        fillGeometry.Figures.Add(fill);
        return (lineGeometry, fillGeometry);

        Point PointAt(int index) => new(4 + 148d * index / Math.Max(1, buckets.Length - 1),
            44 - 39d * buckets[index].Views / max);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(LocalizationService.Revision)) return;
        RenderViews();
        RenderComments();
        RenderListening();
        RenderPulse();
    }
}
