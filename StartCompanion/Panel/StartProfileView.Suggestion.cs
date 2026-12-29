using Mizon.Windows.Features.Music.Suggestions;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Diagnostics;

internal sealed partial class StartProfileView
{
    private readonly Grid cloudSlot = new()
    {
        Width = 116, Height = 116, Margin = new Thickness(0, 10, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        FlowDirection = FlowDirection.LeftToRight
    };
    private readonly DispatcherTimer cloudLease = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private StartCloudFrame frame = new();
    private MusicSuggestionAudio? cloudSound;
    private MusicCloudFrameCadence cadence;
    private readonly Windows.UI.ViewManagement.UISettings cloudSettings = new();
    private static double CloudTime => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private long lastOpen;
    private bool cloudInView;
    private readonly Button cloudOpen = new() { Width = 116, Height = 116, Opacity = 0, UseSystemFocusVisuals = true };
    private readonly Image cloudImage = new() { Width = 116, Height = 116, IsHitTestVisible = false };
    private readonly Border cloudPull = new() { Background = Ink(0, 0, 0, 0), ManipulationMode = ManipulationModes.None };
    private Vector2 cloudTip;
    private readonly StartCloudCursor cloudCursor = new();
    private SuggestionLaunch? pendingSuggestion;
    private readonly DispatcherTimer suggestionDelay = new();
    private static Vector2 LocalPoint(Point p) => new((float)p.X - 58, (float)p.Y - 58);
    private uint? cloudPointer;
    private bool cloudRendering;
    private WriteableBitmap? cloudBitmap;
    private Stream? cloudStream;
    private Popup? cloudOverflow;
    private Image? cloudStretch;

    private void BindCloudSlot(ScrollViewer scroll)
    {
        cloudSlot.Children.Add(cloudImage);
        cloudSlot.Children.Add(cloudOpen);
        cloudSlot.Children.Add(cloudPull);
        suggestionDelay.Tick += (_, _) =>
        {
            suggestionDelay.Stop();
            var request = pendingSuggestion;
            pendingSuggestion = null;
            if (request is { } launch) OpenDesktopSuggestion(launch);
        };
        cloudPull.PointerEntered += (_, e) =>
        {
            UpdateCloudCursor(e);
            if (DispatcherQueue.GetForCurrentThread() is { } queue)
                (cloudSound ??= new(queue)).Prepare();
        };
        cloudPull.PointerExited += (_, e) => UpdateCloudCursor(e);
        cloudPull.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(cloudPull);
            if (cloudPointer != null || pendingSuggestion.HasValue || !point.Properties.IsLeftButtonPressed || !cloudPull.CapturePointer(e.Pointer)) return;
            cloudTip = LocalPoint(point.Position);
            if (!frame.Begin(cloudTip, CloudTime, !cloudSettings.AnimationsEnabled))
            {
                cloudPull.ReleasePointerCapture(e.Pointer);
                return;
            }
            cloudPointer = e.Pointer.PointerId;
            UpdateCloudCursor(e);
            cloudSound?.SetPan(0);
            cloudSound?.Play(MusicSuggestionSoundCue.Grab, .48f);
            cloudOpen.Focus(FocusState.Pointer);
            e.Handled = true;
        };
        cloudPull.PointerMoved += (_, e) =>
        {
            UpdateCloudCursor(e);
            if (cloudPointer != e.Pointer.PointerId) return;
            cloudTip = LocalPoint(e.GetCurrentPoint(cloudPull).Position);
            frame.Move(cloudTip, CloudTime);
            cloudSound?.SetPan(frame.Pan);
            e.Handled = true;
        };
        cloudPull.PointerReleased += (_, e) =>
        {
            if (cloudPointer != e.Pointer.PointerId) return;
            cloudTip = LocalPoint(e.GetCurrentPoint(cloudPull).Position);
            cloudPointer = null;
            cloudPull.ReleasePointerCapture(e.Pointer);
            UpdateCloudCursor(e);
            var now = CloudTime;
            var wasTorn = frame.Torn;
            var opensCard = frame.Release(now);
            if (opensCard)
            {
                if (!wasTorn) cloudSound?.Play(MusicSuggestionSoundCue.Tear, .68f + .32f * frame.Speed);
                var offset = cloudTip == default ? Vector2.UnitY : cloudTip;
                QueueDesktopSuggestion(offset, cloudSettings.AnimationsEnabled ? frame.CardDelay(now) : 0);
            }
            else cloudSound?.Play(MusicSuggestionSoundCue.Release, frame.ReleaseStrength);
            e.Handled = true;
        };
        cloudPull.PointerCanceled += CancelCloud;
        cloudPull.PointerCaptureLost += CancelCloud;
        cloudOpen.PreviewKeyDown += (_, e) =>
        {
            if ((cloudPointer == null && !pendingSuggestion.HasValue) || e.Key is not (VirtualKey.Escape or VirtualKey.GamepadB)) return;
            CancelGesture();
            e.Handled = true;
        };
        cloudSlot.EffectiveViewportChanged += (_, e) =>
        {
            var v = e.EffectiveViewport;
            cloudInView = v.Contains(new(58, 58));
            if (cloudInView) RefreshCloudSlot();
            else StopCloudSlot();
        };
        scroll.ViewChanged += (_, _) => RefreshCloudSlot();
        cloudOpen.Click += (_, _) => QueueDesktopSuggestion(default, 0);
        cloudSlot.Loaded += (_, _) => RefreshCloudSlot();
        cloudOpen.GotFocus += (_, _) => cloudOpen.Opacity =
            cloudOpen.FocusState == FocusState.Keyboard ? 1 : 0;
        cloudOpen.LostFocus += (_, _) => cloudOpen.Opacity = 0;
        cloudSlot.Unloaded += (_, _) => StopCloudSlot();
        cloudLease.Tick += (_, _) => RefreshCloudSlot();
    }

    private static bool IsMouse(PointerRoutedEventArgs args) =>
        args.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse;

    private void UpdateCloudCursor(PointerRoutedEventArgs args)
    {
        if (!IsMouse(args)) return;
        var grabbing = cloudPointer == args.Pointer.PointerId;
        if (suggestionCard is not null || !cloudInView ||
            cloudPull.XamlRoot is not { IsHostVisible: true } host || !TryGetStartOrigin(out var origin))
        {
            cloudCursor.Hide();
            return;
        }

        // Popup and particle layout can raise pointer exit/enter in place.
        // Keep hover tied to the fixed pull surface in physical screen pixels.
        var position = cloudPull.TransformToVisual(null).TransformPoint(default);
        var scale = host.RasterizationScale;
        var bounds = new Rect(origin.X + position.X * scale, origin.Y + position.Y * scale,
            cloudPull.ActualWidth * scale, cloudPull.ActualHeight * scale);
        if (grabbing || StartCloudCursor.ContainsPointer(bounds))
            cloudCursor.Show(grabbing, scale, bounds);
        else
            cloudCursor.Hide();
    }

    private void RefreshCloudSlot()
    {
        if (!cloudSlot.IsLoaded || !cloudInView || cloudSlot.Visibility != Visibility.Visible) return;
        try
        {
            if (!cloudLease.IsEnabled) cloudLease.Start();
            if (cloudSlot.XamlRoot is not { IsHostVisible: true } xamlRoot) { ReleaseCloudSurface(); return; }
            if (!cloudRendering)
            {
                CompositionTarget.Rendering += RenderCloud;
                cloudRendering = true;
            }
        }
        catch (Exception) { ReleaseCloudSurface(); }
    }

    private void CancelCloud(object sender, PointerRoutedEventArgs args)
    {
        if (cloudPointer == args.Pointer.PointerId) CancelGesture();
    }

    private void CancelGesture()
    {
        cloudCursor.Hide();
        cloudSound?.Cancel();
        suggestionDelay.Stop();
        pendingSuggestion = null;
        cloudPointer = null;
        cloudPull.ReleasePointerCaptures();
        frame = new();
    }

    private void QueueDesktopSuggestion(Vector2 offset, double delay)
    {
        if (pendingSuggestion.HasValue || Environment.TickCount64 - lastOpen < 750) return;
        var rect = new FrameworkElementAutomationPeer(cloudSlot).GetBoundingRectangle();
        if (rect.IsEmpty || rect.Width < 1)
        {
            if (cloudSlot.XamlRoot is not { } xamlRoot || !TryGetStartOrigin(out var start)) return;
            var point = cloudSlot.TransformToVisual(null).TransformPoint(default);
            var scale = xamlRoot.RasterizationScale;
            rect = new Rect(start.X + point.X * scale, start.Y + point.Y * scale, 116 * scale, 116 * scale);
        }
        var launch = new SuggestionLaunch((int)Math.Round(rect.X), (int)Math.Round(rect.Y),
            (int)Math.Clamp(Math.Round(rect.Width), 96, 600),
            (int)Math.Clamp(offset.X, -364, 364), (int)Math.Clamp(offset.Y, -364, 364));
        if (delay <= 0)
        {
            OpenDesktopSuggestion(launch);
            return;
        }
        pendingSuggestion = launch;
        suggestionDelay.Interval = TimeSpan.FromSeconds(delay);
        suggestionDelay.Start();
    }

    private static bool TryGetStartOrigin(out ScreenPoint origin)
    {
        origin = default;
        return Companion.StartWindow != 0 && ClientToScreen(Companion.StartWindow, ref origin);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        internal int X, Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ClientToScreen(nint window, ref ScreenPoint point);

    private void OpenDesktopSuggestion(SuggestionLaunch launch)
    {
        lastOpen = Environment.TickCount64;
        cloudCursor.Hide();
        OpenStartSuggestion(launch);
    }

    private void RenderCloud(object? sender, object args)
    {
        try
        {
            var now = CloudTime;
            if (cloudSlot.XamlRoot is not { IsHostVisible: true } host || !cadence.TrySchedule(now)) return;
            var reduced = !cloudSettings.AnimationsEnabled;
            var dips = !reduced && frame.Expanded(now) ? (frame.Torn ? 832 : 372) : 116;
            var side = Math.Clamp((int)Math.Round(dips * host.RasterizationScale), 1, 1024);
            var wasTorn = frame.Torn;
            var pixels = frame.Draw(now, side, dips, cloudSlot.ActualTheme != ElementTheme.Light, reduced);
            if (!wasTorn && frame.Torn) cloudSound?.Play(MusicSuggestionSoundCue.Tear, .68f + .32f * frame.Speed);
            if (frame.Tracking && !frame.Torn) cloudSound?.SetPull(frame.Strength, frame.Speed, frame.Size);
            var opacity = frame.Opacity;
            if (cloudBitmap?.PixelWidth != side)
            {
                cloudStream?.Dispose();
                cloudBitmap = new(side, side);
                cloudStream = cloudBitmap.PixelBuffer.AsStream();
                cloudImage.Source = cloudBitmap;
            }
            cloudStream!.Position = 0;
            cloudStream.Write(MemoryMarshal.AsBytes(pixels));
            cloudBitmap.Invalidate();
            if (dips > 116 && cloudSlot.XamlRoot is { IsHostVisible: true } root)
            {
                cloudStretch ??= new Image { IsHitTestVisible = false, AllowFocusOnInteraction = false };
                cloudOverflow ??= new Popup { XamlRoot = root, Child = cloudStretch,
                    IsHitTestVisible = false, AllowFocusOnInteraction = false, IsLightDismissEnabled = false, ShouldConstrainToRootBounds = false,
                    FlowDirection = FlowDirection.LeftToRight };
                var center = cloudSlot.TransformToVisual(null).TransformPoint(new(58, 58));
                cloudStretch.Source = cloudBitmap;
                cloudStretch.Width = cloudStretch.Height = dips;
                cloudStretch.Opacity = opacity;
                cloudOverflow.HorizontalOffset = center.X - dips / 2d;
                cloudOverflow.VerticalOffset = center.Y - dips / 2d;
                cloudOverflow.IsOpen = true;
                cloudImage.Opacity = 0;
            }
            else
            {
                cloudImage.Opacity = opacity;
                if (cloudOverflow != null) cloudOverflow.IsOpen = false;
                if (cloudStretch != null) cloudStretch.Source = null;
            }
        }
        catch (Exception) { ReleaseCloudSurface(); }
    }

    private void StopCloudSlot()
    {
        cloudLease.Stop();
        ReleaseCloudSurface();
    }

    private void ReleaseCloudSurface()
    {
        cloudCursor.Dispose();
        if (!cloudRendering && cloudPointer == null) return;
        if (cloudRendering) CompositionTarget.Rendering -= RenderCloud;
        cloudRendering = false;
        cloudSound?.Suspend();
        cloudSound = null;
        cloudPointer = null;
        frame = new();
        cloudPull.ReleasePointerCaptures();
        cloudImage.Source = null;
        if (cloudOverflow != null) cloudOverflow.IsOpen = false;
        cloudOverflow = null;
        cloudStretch = null;
        cloudStream?.Dispose();
        cloudStream = null;
        cloudBitmap = null;
        cadence = default;
    }
}

internal static class StartCloudDiagnostics
{
    internal static void Error(string message, Exception error) => Debug.WriteLine($"{message} {error.HResult:X8}");
}
