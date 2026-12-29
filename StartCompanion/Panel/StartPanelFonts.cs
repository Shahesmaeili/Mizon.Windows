using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

internal static class StartPanelFonts
{
    internal static FontFamily Persian { get; } = new("IRANSans, Segoe UI");
    private static bool? fontReady;

    private static bool RegisterPrivateFont()
    {
        if (fontReady is { } ready) return ready;
        var path = new StringBuilder(32768);
        var length = GetModuleFileName(Companion.PanelModule, path, path.Capacity);
        if (length <= 0 || length >= path.Capacity || Path.GetDirectoryName(path.ToString()) is not { } directory)
            return (fontReady = false).Value;

        var fontPath = Path.Combine(directory, "Fonts", "IRANSANS.TTF");
        const uint privateToProcess = 0x10;
        return (fontReady = File.Exists(fontPath) && AddFontResourceEx(fontPath, privateToProcess, 0) > 0).Value;
    }

    internal static Grid Render(TextBlock label, bool forcePersian = false)
    {
        var image = new Image { IsHitTestVisible = false, Stretch = Stretch.Fill, FlowDirection = FlowDirection.LeftToRight };
        var layer = new Grid();
        layer.Children.Add(label);
        var overlay = new Canvas { IsHitTestVisible = false };
        overlay.Children.Add(image);
        layer.Children.Add(overlay);
        var queued = false;
        void Queue()
        {
            if (queued || !layer.IsLoaded) return;
            queued = true;
            _ = layer.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                queued = false;
                if (!layer.IsLoaded) return;
                try
                {
                    var position = label.TransformToVisual(overlay).TransformPoint(new Windows.Foundation.Point());
                    Canvas.SetLeft(image, position.X);
                    Canvas.SetTop(image, position.Y);
                    image.Width = label.ActualWidth;
                    image.Height = label.ActualHeight;
                    image.Source = (forcePersian || HasPersian(label.Text)) && RegisterPrivateFont() ? Paint(label, forcePersian) : null;
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or COMException)
                {
                    image.Source = null;
                }
                label.Opacity = image.Source is null ? 1 : 0;
            });
        }
        layer.Loaded += (_, _) => Queue();
        layer.SizeChanged += (_, _) => Queue();
        label.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Queue());
        label.RegisterPropertyChangedCallback(TextBlock.FlowDirectionProperty, (_, _) => Queue());
        label.RegisterPropertyChangedCallback(TextBlock.ForegroundProperty, (_, _) => Queue());
        return layer;
    }

    private static bool HasPersian(string text) => text.Any(character => character is >= '\u0600' and <= '\u08ff' or >= '\ufb50' and <= '\ufeff');

    private static unsafe WriteableBitmap? Paint(TextBlock label, bool useLayoutDirection)
    {
        var scale = Math.Max(1, label.XamlRoot?.RasterizationScale ?? 1);
        var width = (int)Math.Ceiling(label.ActualWidth * scale);
        var height = (int)Math.Ceiling(label.ActualHeight * scale);
        if (width is < 1 or > 2048 || height is < 1 or > 1024) return null;
        var dc = CreateCompatibleDC(0);
        if (dc == 0) return null;
        nint dib = 0, font = 0, oldBitmap = 0, oldFont = 0;
        try
        {
            var info = new BitmapInfo
            {
                Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32,
            };
            dib = CreateDIBSection(dc, in info, 0, out var bits, 0, 0);
            font = CreateFont(-(int)Math.Round(label.FontSize * scale), 0, 0, 0,
                label.FontWeight.Weight, 0, 0, 0, 1, 0, 0, 4, 0, "IRANSans");
            if (dib == 0 || bits == 0 || font == 0) return null;
            oldBitmap = SelectObject(dc, dib);
            oldFont = SelectObject(dc, font);
            if (oldBitmap == 0 || oldFont == 0) return null;
            var selected = new StringBuilder(64);
            if (GetTextFace(dc, selected.Capacity, selected) == 0 ||
                !string.Equals(selected.ToString(), "IRANSans", StringComparison.OrdinalIgnoreCase)) return null;

            var pixels = new Span<byte>((void*)bits, width * height * 4);
            pixels.Clear();
            SetBkMode(dc, 1);
            SetTextColor(dc, 0x00ffffff);

            const uint right = 2, center = 1, wordBreak = 0x10, singleLine = 0x20, vCenter = 4;
            const uint noPrefix = 0x800, rtl = 0x20000, endEllipsis = 0x8000;
            uint alignment = label.TextAlignment switch
            {
                TextAlignment.Center => center,
                TextAlignment.Left when useLayoutDirection => 0,
                _ => !useLayoutDirection || label.FlowDirection == FlowDirection.RightToLeft ? right : 0
            };
            var options = noPrefix | rtl | alignment | endEllipsis |
                (label.TextWrapping == TextWrapping.NoWrap ? singleLine | vCenter : wordBreak);
            var rect = new NativeRect { Right = width, Bottom = height };
            DrawText(dc, label.Text, -1, ref rect, options);
            GdiFlush();

            var color = label.Foreground is SolidColorBrush brush ? brush.Color : Color.FromArgb(255, 255, 255, 255);
            for (var index = 0; index < pixels.Length; index += 4)
            {
                var alpha = pixels[index + 1] * color.A / 255;
                pixels[index] = (byte)(color.B * alpha / 255);
                pixels[index + 1] = (byte)(color.G * alpha / 255);
                pixels[index + 2] = (byte)(color.R * alpha / 255);
                pixels[index + 3] = (byte)alpha;
            }
            var result = new WriteableBitmap(width, height);
            using var buffer = result.PixelBuffer.AsStream();
            buffer.Write(pixels);
            result.Invalidate();
            return result;
        }
        finally
        {
            if (oldFont != 0) SelectObject(dc, oldFont);
            if (oldBitmap != 0) SelectObject(dc, oldBitmap);
            if (font != 0) DeleteObject(font);
            if (dib != 0) DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitCount;
        internal uint Compression, ImageSize;
        internal int XPels, YPels;
        internal uint ColorsUsed, ImportantColors;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileName(nint module, StringBuilder path, int capacity);
    [DllImport("gdi32.dll", EntryPoint = "AddFontResourceExW", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string file, uint flags, nint reserved);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
    private static extern nint CreateFont(int height, int width, int escapement, int orientation, int weight,
        uint italic, uint underline, uint strikeout, uint charset, uint precision, uint clip, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll", EntryPoint = "GetTextFaceW", CharSet = CharSet.Unicode)]
    private static extern int GetTextFace(nint dc, int size, StringBuilder face);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern int DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern int DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern int GdiFlush();
    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)]
    private static extern int DrawText(nint dc, string text, int length, ref NativeRect rect, uint format);
}
