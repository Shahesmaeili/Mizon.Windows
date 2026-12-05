using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Services;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicDetailsShowcase : UserControl
{
    private Guid _track;
    private Func<Guid, string, CancellationToken, Task<MusicViewTrendResponse?>>? _read;
    private CancellationTokenSource? _request;
    private Flyout? _details;
    private StackPanel? _detailContent;
    private Button? _close;
    private ListView? _buckets;
    private TextBlock? _popupTitle, _popupSummary;
    private string? _panel;
    private bool _failed;

    public MusicDetailsShowcase() => InitializeComponent();

    public LocalizationService Localization => LocalizationService.Current;

    internal void SetFullScreenLayout(bool enabled) => InsightCards.PreferSingleRow = enabled;

    private string Text(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);
    private string Text(string key) => Localization.GetString("MusicDetails/" + key);
    private string MoreLabel(string key, int revision) => Localization.Format("MusicDetails/InsightMore", Text(key, revision));

    internal string? OpenPanel => _panel;
    internal bool IsLoading => _request is not null;
    internal bool HasFailed => _failed;
    internal string Period { get; private set; } = "monthly";
    internal MusicViewTrendResponse? Series { get; private set; }

    internal void Attach(Guid track, Func<Guid, string, CancellationToken, Task<MusicViewTrendResponse?>> read)
    {
        Detach();
        _track = track;
        _read = read;
        Localization.PropertyChanged += LanguageChanged;
        _ = RefreshAsync();
    }

    internal void Detach()
    {
        Localization.PropertyChanged -= LanguageChanged;
        _read = null;
        _track = Guid.Empty;
        var pending = _request;
        _request = null;
        pending?.Cancel();
        Series = null;
        _failed = false;
        _panel = null;
        _details?.Hide();
    }

    internal bool SetPeriod(string period)
    {
        if (_read is null || PeriodButton(period) is not { } button) return false;
        if (Period == period)
        {
            if (_failed) _ = RefreshAsync();
            return true;
        }

        if (PeriodButton(Period) is { } previous) AutomationProperties.SetItemStatus(previous, string.Empty);
        Period = period;
        button.IsChecked = true;
        _ = RefreshAsync();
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

    private async Task RefreshAsync()
    {
        if (_read is not { } read || _track == Guid.Empty) return;
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        Series = null;
        _failed = false;
        var period = Period;
        RenderSeries();
        try
        {
            var result = await read(_track, period, request.Token);
            if (!ReferenceEquals(_request, request) || request.IsCancellationRequested) return;
            if (result?.Period == period && result.Buckets is { Length: > 0 and <= 30 })
                Series = result;
            else _failed = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!ReferenceEquals(_request, request)) return;
            _failed = true;
            AppLog.Error("Track views could not be loaded.", error);
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                _request = null;
                RenderSeries();
            }
        }
    }

    internal bool ShowPanel(string panel)
    {
        if (_read is null || !IsLoaded) return false;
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
        if (_failed && panel != "pulse") _ = RefreshAsync();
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
        _close = new();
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

    private void RenderSeries()
    {
        var trend = Series;
        ViewsProgress.IsActive = IsLoading;
        ViewsProgress.Visibility = IsLoading ? Visibility.Visible : Visibility.Collapsed;
        ViewsStatus.Text = IsLoading ? string.Empty : trend is null ? Text("InsightsUnavailable") : string.Empty;
        if (!ReferenceEquals(ViewsLine.Tag, trend))
        {
            ViewsLine.Data = trend is null ? null : DrawLine(trend.Buckets);
            ViewsLine.Tag = trend;
        }
        if (PeriodButton(Period) is { } button) AutomationProperties.SetItemStatus(button, Status(trend));
        CommentsSummary.Text = trend is not null ? Format("InsightCommentTotal", trend.Comments) : Status(trend);
        ListeningSummary.Text = trend is not null ? Format("InsightPlayTotal", trend.Plays) : Status(trend);
        RenderPanel();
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
        var current = Series;
        _popupSummary.Text = panel == "pulse" ? Text("InsightsNoHeartRate") : current is null ? Status(current) : panel switch
        {
            "comments" => Format("InsightCommentTotal", current.Comments),
            "views" => Format("InsightViewTotal", current.Total),
            _ => $"{Format("InsightPlayTotal", current.Plays)}\n{Format("InsightViewTotal", current.Total)}"
        };
        _buckets.Visibility = panel == "views" && current is not null ? Visibility.Visible : Visibility.Collapsed;
        _buckets.ItemsSource = panel == "views" ? current?.Buckets.Select(bucket =>
            Format("InsightBucket", FormatTime(bucket.StartUtc, current.Period), bucket.Views)).ToArray() : null;
    }

    private string Format(string key, params object[] arguments) => Localization.Format("MusicDetails/" + key, arguments);
    private string Status(MusicViewTrendResponse? trend) => trend is not null
        ? Format("InsightViewTotal", trend.Total) : Text(IsLoading ? "InsightsLoading" : "InsightsUnavailable");

    private string FormatTime(DateTimeOffset start, string period)
    {
        var culture = CultureInfo.GetCultureInfo(Localization.LanguageTag);
        if (period == "daily") return start.ToLocalTime().ToString("g", culture);
        return start.UtcDateTime.ToString(period == "yearly" ? "Y" : "d", culture);
    }

    private static PathGeometry DrawLine(MusicViewBucket[] buckets)
    {
        var max = Math.Max(1, buckets.Max(bucket => bucket.Views));
        var figure = new PathFigure { StartPoint = PointAt(0) };
        for (var index = 1; index < buckets.Length; index++)
            figure.Segments.Add(new LineSegment { Point = PointAt(index) });
        var line = new PathGeometry();
        line.Figures.Add(figure);
        return line;

        Point PointAt(int index) => new(4 + 148d * index / Math.Max(1, buckets.Length - 1),
            44 - 39d * buckets[index].Views / max);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) RenderSeries();
    }
}
