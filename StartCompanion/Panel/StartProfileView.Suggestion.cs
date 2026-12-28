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

internal sealed partial class StartProfileView
{
    private readonly Grid cloudSlot = new()
    {
        Width = 116, Height = 116, Margin = new Thickness(0, 10, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        FlowDirection = FlowDirection.LeftToRight,
        Visibility = Visibility.Collapsed
    };
    private readonly DispatcherTimer cloudLease = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private StartSuggestionChannel? cloudChannel;
    private ButtonAutomationPeer? cloudPeer;
    private long cloudInvoke;
    private bool cloudInView;
    private readonly Button cloudOpen = new() { Width = 116, Height = 116, Opacity = 0, UseSystemFocusVisuals = true };
    private readonly Image cloudImage = new() { Width = 116, Height = 116, IsHitTestVisible = false };
    private readonly Border cloudPull = new() { Background = Ink(0, 0, 0, 0), ManipulationMode = ManipulationModes.None };
    private Point cloudOrigin, cloudTip;
    private uint? cloudPointer;
    private long cloudGesture, cloudStamp;
    private int cloudPhase;
    private bool cloudRendering;
    private byte[] cloudPixels = [];
    private WriteableBitmap? cloudBitmap;
    private Stream? cloudStream;
    private StartSuggestionAnchor cloudAnchor;
    private Popup? cloudOverflow;
    private Image? cloudStretch;

    private void BindCloudSlot(ScrollViewer scroll)
    {
        cloudSlot.Children.Add(cloudImage);
        cloudSlot.Children.Add(cloudOpen);
        cloudSlot.Children.Add(cloudPull);
        cloudPull.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(cloudPull);
            if (cloudPointer != null || !point.Properties.IsLeftButtonPressed || !cloudPull.CapturePointer(e.Pointer)) return;
            cloudOrigin = cloudTip = point.Position;
            cloudPointer = e.Pointer.PointerId;
            cloudGesture = Environment.TickCount64;
            cloudPhase = e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse ? 1 : 2;
            cloudOpen.Focus(FocusState.Pointer);
            SendCloudGesture();
            e.Handled = true;
        };
        cloudPull.PointerMoved += (_, e) =>
        {
            if (cloudPointer != e.Pointer.PointerId) return;
            cloudTip = e.GetCurrentPoint(cloudPull).Position;
            e.Handled = true;
        };
        cloudPull.PointerReleased += (_, e) =>
        {
            if (cloudPointer != e.Pointer.PointerId) return;
            cloudTip = e.GetCurrentPoint(cloudPull).Position;
            cloudPointer = null;
            cloudPhase = 0;
            cloudPull.ReleasePointerCapture(e.Pointer);
            SendCloudGesture();
            e.Handled = true;
        };
        cloudPull.PointerCanceled += CancelCloud;
        cloudPull.PointerCaptureLost += CancelCloud;
        cloudOpen.PreviewKeyDown += (_, e) =>
        {
            if (cloudPointer == null || e.Key is not (VirtualKey.Escape or VirtualKey.GamepadB)) return;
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
        cloudOpen.Click += (_, _) =>
        {
            cloudInvoke = Environment.TickCount64;
            RefreshCloudSlot();
        };
        cloudSlot.Loaded += (_, _) => RefreshCloudSlot();
        cloudOpen.GotFocus += (_, _) => cloudOpen.Opacity =
            cloudOpen.FocusState == FocusState.Keyboard ? 1 : 0;
        cloudOpen.LostFocus += (_, _) => cloudOpen.Opacity = 0;
        cloudSlot.Unloaded += (_, _) => StopCloudSlot();
        cloudLease.Tick += (_, _) => RefreshCloudSlot();
    }

    private void RefreshCloudSlot()
    {
        if (!cloudSlot.IsLoaded || !cloudInView || cloudSlot.Visibility != Visibility.Visible) return;
        try
        {
            if (!cloudLease.IsEnabled) cloudLease.Start();
            if (cloudSlot.XamlRoot is not { IsHostVisible: true } xamlRoot) { ReleaseCloudChannel(); return; }
            // Ask our own button peer for physical screen pixels, including
            // scroll offsets and the current monitor's origin and scale.
            cloudPeer ??= new ButtonAutomationPeer(cloudOpen);
            var rect = cloudPeer.GetBoundingRectangle();
            if (rect.IsEmpty || cloudPeer.IsOffscreen() ||
                Math.Abs(rect.Width - 116 * xamlRoot.RasterizationScale) > 2 ||
                Math.Abs(rect.Height - rect.Width) > 2) { ReleaseCloudChannel(); return; }
            cloudChannel ??= new(false);
            cloudAnchor = new((int)Math.Round(rect.X), (int)Math.Round(rect.Y),
                (int)Math.Round(rect.Width), Environment.TickCount64, cloudInvoke);
            if (!cloudRendering)
            {
                CompositionTarget.Rendering += RenderCloud;
                cloudRendering = true;
            }
            SendCloudGesture();
        }
        catch (Exception) { ReleaseCloudChannel(); }
    }

    private void CancelCloud(object sender, PointerRoutedEventArgs args)
    {
        if (cloudPointer == args.Pointer.PointerId) CancelGesture();
    }

    private void CancelGesture()
    {
        cloudPointer = null;
        cloudPhase = 3;
        cloudPull.ReleasePointerCaptures();
        SendCloudGesture();
    }

    private void SendCloudGesture()
    {
        try
        {
            cloudChannel?.Publish(cloudAnchor with { Timestamp = Environment.TickCount64, Gesture = cloudGesture,
                Phase = cloudPhase, OriginX = (float)cloudOrigin.X, OriginY = (float)cloudOrigin.Y,
                TipX = (float)cloudTip.X, TipY = (float)cloudTip.Y });
        }
        catch (Exception) { ReleaseCloudChannel(); }
    }

    private void RenderCloud(object? sender, object args)
    {
        try
        {
            if (cloudChannel is not { } channel) return;
            SendCloudGesture();
            if (!channel.ReadFrame(ref cloudPixels, ref cloudStamp, out var side, out var dips, out var opacity)) return;
            if (cloudBitmap?.PixelWidth != side)
            {
                cloudStream?.Dispose();
                cloudBitmap = new(side, side);
                cloudStream = cloudBitmap.PixelBuffer.AsStream();
                cloudImage.Source = cloudBitmap;
            }
            cloudStream!.Position = 0;
            cloudStream.Write(cloudPixels, 0, side * side * 4);
            cloudBitmap.Invalidate();
            if (dips > 116 && cloudSlot.XamlRoot is { IsHostVisible: true } root)
            {
                cloudStretch ??= new Image { IsHitTestVisible = false };
                cloudOverflow ??= new Popup { XamlRoot = root, Child = cloudStretch,
                    IsHitTestVisible = false, IsLightDismissEnabled = false, FlowDirection = FlowDirection.LeftToRight };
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
        catch (Exception) { ReleaseCloudChannel(); }
    }

    private void StopCloudSlot()
    {
        cloudLease.Stop();
        cloudInvoke = 0;
        cloudPeer = null;
        ReleaseCloudChannel();
    }

    private void ReleaseCloudChannel()
    {
        if (!cloudRendering && cloudChannel == null && cloudPointer == null) return;
        if (cloudRendering) CompositionTarget.Rendering -= RenderCloud;
        cloudRendering = false;
        cloudPointer = null;
        cloudPhase = 3;
        cloudPull.ReleasePointerCaptures();
        cloudImage.Source = null;
        if (cloudOverflow != null) cloudOverflow.IsOpen = false;
        cloudOverflow = null;
        cloudStretch = null;
        cloudStream?.Dispose();
        cloudStream = null;
        cloudBitmap = null;
        cloudPixels = [];
        try { cloudChannel?.Publish(default); }
        catch (Exception) { }
        cloudChannel?.Dispose();
        cloudChannel = null;
    }
}
