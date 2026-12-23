using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Shell;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private readonly AccessibilitySettings _trackPaletteAccessibility = new();

    private SolidColorBrush PaletteBrush(string key) => (SolidColorBrush)Resources[key];

    private void AttachTrackPalette()
    {
        ActualThemeChanged += TrackPaletteThemeChanged;
        _trackPaletteAccessibility.HighContrastChanged += TrackPaletteContrastChanged;
        TrackTransport.SetNextAccent(PaletteBrush("TrackStrongAccent"));
        RefreshTrackPalette();
    }

    private void DetachTrackPalette()
    {
        ActualThemeChanged -= TrackPaletteThemeChanged;
        _trackPaletteAccessibility.HighContrastChanged -= TrackPaletteContrastChanged;
    }

    private void TrackPaletteThemeChanged(FrameworkElement sender, object args) => RefreshTrackPalette();

    private void TrackPaletteContrastChanged(AccessibilitySettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() => { if (_pageActive) RefreshTrackPalette(); });

    private void RefreshTrackPalette()
    {
        if (!_pageActive) return;
        var accent = IsMusicDetailsActive ? WindowNativeInterop.ParseMediaAccent(ViewModel.PrimaryAccentColor) : null;
        if (accent is null && ViewModel.IsTrackMetadataLoading) return;

        if (_trackPaletteAccessibility.HighContrast)
        {
            var link = PaletteBrush("TrackSystemLink").Color;
            var fill = PaletteBrush("TrackSystemHighlight").Color;
            PaletteBrush("TrackAlbumAccent").Color = PaletteBrush("TrackLabelAccent").Color = link;
            PaletteBrush("TrackDownloadAccent").Color = fill;
            PaletteBrush("TrackStrongAccent").Color = PaletteBrush("TrackFillAccent").Color =
                PaletteBrush("TrackHoverAccent").Color = PaletteBrush("TrackPressedAccent").Color = fill;
            PaletteBrush("TrackDownloadInk").Color = PaletteBrush("TrackSystemHighlightText").Color;
            PaletteBrush("TrackReactionAccent").Color = PaletteBrush("TrackReactionHoverAccent").Color =
                PaletteBrush("TrackReactionPressedAccent").Color = Color.FromArgb(110, fill.R, fill.G, fill.B);
            return;
        }

        var source = accent ?? PaletteBrush("TrackDefaultAccent").Color;
        var dark = ActualTheme != ElementTheme.Light;
        var white = Microsoft.UI.Colors.White;
        var black = Microsoft.UI.Colors.Black;
        var textPole = dark ? white : black;

        var fillColor = BlendAccent(source, dark ? white : black, dark ? .26 : .13);
        var download = BlendAccent(source, dark ? white : black, dark ? .40 : .24);
        var hover = BlendAccent(fillColor, white, .14);
        var pressed = BlendAccent(fillColor, black, .15);
        PaletteBrush("TrackAlbumAccent").Color = BlendAccent(source, textPole, dark ? .49 : .42);
        PaletteBrush("TrackLabelAccent").Color = BlendAccent(source, textPole, dark ? .65 : .55);
        PaletteBrush("TrackStrongAccent").Color = BlendAccent(source, textPole, .32);
        PaletteBrush("TrackFillAccent").Color = fillColor;
        PaletteBrush("TrackDownloadAccent").Color = download;
        PaletteBrush("TrackHoverAccent").Color = hover;
        PaletteBrush("TrackPressedAccent").Color = pressed;
        PaletteBrush("TrackReactionAccent").Color = WithAccentAlpha(fillColor, 100);
        PaletteBrush("TrackReactionHoverAccent").Color = WithAccentAlpha(hover, 125);
        PaletteBrush("TrackReactionPressedAccent").Color = WithAccentAlpha(pressed, 142);
        PaletteBrush("TrackDownloadInk").Color = (Luminance(download) + Luminance(hover) + Luminance(pressed)) / 3 >= .18
            ? black : white;
    }

    private static Color BlendAccent(Color from, Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(255, Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static Color WithAccentAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
}
