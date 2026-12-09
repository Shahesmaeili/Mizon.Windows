using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Shared.Accessibility;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Mizon.API.Client.Responses.Musics;
using System.Linq;
using Windows.Foundation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicDetailsShowcase
{
    private readonly UISettings _viewMotionSettings = new();
    private MusicViewHistoryResponse? _displayedViewSeries;
    private Storyboard? _viewTransition;
    private long _viewMaximum;
    private bool _useSecondViewTrace;
    private double? _viewPointerX;
    private int _viewFocusIndex = -1;
    private int _viewReadoutIndex = -1;

    private TrackViewPlot CurrentViewPlot => new(ViewPlotSurface.ActualWidth, ViewPlotSurface.ActualHeight);
    private Canvas ActiveViewTrace => _useSecondViewTrace ? ViewTraceSecond : ViewTraceFirst;
    private Canvas InactiveViewTrace => _useSecondViewTrace ? ViewTraceFirst : ViewTraceSecond;

    private void ViewCard_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 220;
        var fontSize = compact ? 29 : 40;
        if (ViewCardIcon.FontSize == fontSize) return;
        ViewCardIcon.FontSize = fontSize;
        ViewCardIcon.Margin = new(compact ? 6 : 20, 0, 0, 0);
    }

    private void ViewPlot_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var plot = new TrackViewPlot(args.NewSize.Width, args.NewSize.Height);
        ViewPlotBaseline.X1 = ViewPlotMidline.X1 = plot.Left;
        ViewPlotBaseline.X2 = ViewPlotMidline.X2 = plot.Right;
        ViewPlotBaseline.Y1 = ViewPlotBaseline.Y2 = plot.Bottom;
        ViewPlotMidline.Y1 = ViewPlotMidline.Y2 = (plot.Top + plot.Bottom) / 2;
        ViewReadout.MaxWidth = plot.Width;
        FinishViewTransition();
        DrawViewTrace(plot);
        ShowViewBucket(plot, refreshLabel: true);
    }

    private void PresentViewSeries(MusicViewHistoryResponse? series)
    {
        if (series is null && Views.IsLoading)
        {
            ShowViewBucket(CurrentViewPlot, refreshLabel: true);
            return;
        }

        if (!ReferenceEquals(series, _displayedViewSeries))
        {
            FinishViewTransition();
            var hasOutgoingTrace = _displayedViewSeries?.Buckets.Length > 0;
            _displayedViewSeries = series;
            _viewMaximum = series?.Buckets.Select(bucket => bucket.Views).DefaultIfEmpty().Max() ?? 0;
            _viewFocusIndex = (series?.Buckets.Length ?? 0) - 1;
            _viewReadoutIndex = -1;
            _useSecondViewTrace = !_useSecondViewTrace;
            var plot = CurrentViewPlot;
            DrawViewTrace(plot);
            var hasIncomingTrace = series?.Buckets.Length > 0;
            ActiveViewTrace.Opacity = hasIncomingTrace ? 1 : 0;
            InactiveViewTrace.Opacity = 0;
            if (hasIncomingTrace && plot.CanPlot && ViewChart.IsLoaded && _viewMotionSettings.AnimationsEnabled)
                AnimateViewTrace(hasOutgoingTrace);
            else
                ClearInactiveViewTrace();
        }

        ShowViewBucket(CurrentViewPlot, refreshLabel: true);
    }

    private void DrawViewTrace(TrackViewPlot plot)
    {
        var line = _useSecondViewTrace ? ViewLineSecond : ViewLineFirst;
        var area = _useSecondViewTrace ? ViewAreaSecond : ViewAreaFirst;
        if (_displayedViewSeries?.Buckets is not { Length: > 0 } buckets || !plot.CanPlot)
        {
            line.Data = area.Data = null;
            return;
        }

        var start = plot.Position(0, buckets.Length, buckets[0].Views, _viewMaximum);
        if (buckets.Length == 1)
        {
            line.Data = new EllipseGeometry { Center = start, RadiusX = 1, RadiusY = 1 };
            area.Data = null;
            return;
        }

        var trace = new PathFigure { StartPoint = start };
        var fill = new PathFigure { StartPoint = start, IsClosed = true, IsFilled = true };
        var previous = start;
        for (var index = 1; index < buckets.Length; index++)
        {
            var next = plot.Position(index, buckets.Length, buckets[index].Views, _viewMaximum);
            var span = (next.X - previous.X) / 3;
            var control1 = new Point(previous.X + span, previous.Y);
            var control2 = new Point(next.X - span, next.Y);
            trace.Segments.Add(new BezierSegment { Point1 = control1, Point2 = control2, Point3 = next });
            fill.Segments.Add(new BezierSegment { Point1 = control1, Point2 = control2, Point3 = next });
            previous = next;
        }
        fill.Segments.Add(new LineSegment { Point = new(previous.X, plot.Bottom) });
        fill.Segments.Add(new LineSegment { Point = new(start.X, plot.Bottom) });
        line.Data = new PathGeometry { Figures = { trace } };
        area.Data = new PathGeometry { Figures = { fill } };
    }

    private void AnimateViewTrace(bool hasOutgoingTrace)
    {
        var transition = new Storyboard { FillBehavior = FillBehavior.Stop };
        AddFade(ActiveViewTrace, 0, 1);
        if (hasOutgoingTrace) AddFade(InactiveViewTrace, 1, 0);
        _viewTransition = transition;
        transition.Completed += ViewTransition_Completed;
        transition.Begin();

        void AddFade(Canvas trace, double from, double to)
        {
            var fade = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = new(TimeSpan.FromMilliseconds(240)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(fade, trace);
            Storyboard.SetTargetProperty(fade, nameof(Opacity));
            transition.Children.Add(fade);
        }
    }

    private void ViewTransition_Completed(object? sender, object args) => FinishViewTransition();

    private void FinishViewTransition()
    {
        if (_viewTransition is { } transition)
        {
            _viewTransition = null;
            transition.Completed -= ViewTransition_Completed;
            transition.Stop();
        }
        ClearInactiveViewTrace();
    }

    private void ClearInactiveViewTrace()
    {
        if (_useSecondViewTrace)
            ViewLineFirst.Data = ViewAreaFirst.Data = null;
        else
            ViewLineSecond.Data = ViewAreaSecond.Data = null;
    }

    private void ResetViewSeries()
    {
        FinishViewTransition();
        _displayedViewSeries = null;
        _viewPointerX = null;
        _viewFocusIndex = _viewReadoutIndex = -1;
        ViewTraceFirst.Opacity = ViewTraceSecond.Opacity = 0;
        ViewLineFirst.Data = ViewAreaFirst.Data = ViewLineSecond.Data = ViewAreaSecond.Data = null;
        ViewMarker.Visibility = ViewReadout.Visibility = Visibility.Collapsed;
        AutomationProperties.SetItemStatus(ViewChart, string.Empty);
    }

    private void ViewChart_Loaded(object sender, RoutedEventArgs args) => PresentViewSeries(Views.Result);

    private void ViewChart_Unloaded(object sender, RoutedEventArgs args) => ResetViewSeries();

    private void ViewChart_PointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
        InspectViewAt(args.GetCurrentPoint(ViewPlotSurface).Position.X);
    }

    private void ViewChart_Tapped(object sender, TappedRoutedEventArgs args)
    {
        InspectViewAt(args.GetPosition(ViewPlotSurface).X);
        args.Handled = true;
    }

    private void InspectViewAt(double x)
    {
        _viewPointerX = x;
        var plot = CurrentViewPlot;
        if (plot.BucketAt(x, Views.Result?.Buckets.Length ?? 0) != _viewReadoutIndex)
            ShowViewBucket(plot);
    }

    private void ViewChart_PointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
        _viewPointerX = null;
        ShowViewBucket(CurrentViewPlot);
    }

    private void ViewChart_GotFocus(object sender, RoutedEventArgs args)
    {
        _viewPointerX = null;
        ShowViewBucket(CurrentViewPlot, refreshLabel: true);
    }

    private void ViewChart_LostFocus(object sender, RoutedEventArgs args) => ShowViewBucket(CurrentViewPlot);

    private void ViewChart_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var direction = args.OriginalKey switch
        {
            VirtualKey.Left or VirtualKey.GamepadDPadLeft or VirtualKey.GamepadLeftThumbstickLeft => -1,
            VirtualKey.Right or VirtualKey.GamepadDPadRight or VirtualKey.GamepadLeftThumbstickRight => 1,
            _ => 0
        };
        if (direction == 0 || Views.Result is not { } series) return;
        var next = TrackViewPlot.StepBucket(_viewFocusIndex, series.Buckets.Length, direction);
        if (next < 0) return; // Normal directional focus can leave the chart at either end.

        args.Handled = true;
        _viewFocusIndex = next;
        _viewPointerX = null;
        ShowViewBucket(CurrentViewPlot, announce: true);
    }

    private void ShowViewBucket(TrackViewPlot plot, bool refreshLabel = false, bool announce = false)
    {
        var series = Views.Result;
        var focused = ViewChart.FocusState != FocusState.Unfocused;
        var index = series is null || !plot.CanPlot ? -1 : _viewPointerX is { } x
            ? plot.BucketAt(x, series.Buckets.Length) : focused ? _viewFocusIndex : -1;
        if (index < 0 || series is null || index >= series.Buckets.Length)
        {
            _viewReadoutIndex = -1;
            ViewMarker.Visibility = ViewReadout.Visibility = Visibility.Collapsed;
            AutomationProperties.SetItemStatus(ViewChart, series is null ? ReadStatus(Views) : Format("InsightViewTotal", series.Total));
            return;
        }

        var bucket = series.Buckets[index];
        if (index != _viewReadoutIndex || refreshLabel || announce)
        {
            _viewReadoutIndex = index;
            ViewReadoutValue.Text = bucket.Views.ToString("N0", Culture);
            var label = Format("InsightBucket", FormatTime(bucket.StartUtc, series.Period), bucket.Views);
            AutomationProperties.SetItemStatus(ViewChart, label);
            if (announce) AccessibilityAnnouncements.Announce(ViewChart, label, "TrackViewChart");
        }

        var point = plot.Position(index, series.Buckets.Length, bucket.Views, _viewMaximum);
        ViewMarkerGuide.X1 = ViewMarkerGuide.X2 = point.X;
        ViewMarkerGuide.Y1 = plot.Top - 3;
        ViewMarkerGuide.Y2 = plot.Bottom;
        Canvas.SetLeft(ViewMarkerDot, point.X - ViewMarkerDot.Width / 2);
        Canvas.SetTop(ViewMarkerDot, point.Y - ViewMarkerDot.Height / 2);
        ViewMarker.Visibility = ViewReadout.Visibility = Visibility.Visible;
    }
}
