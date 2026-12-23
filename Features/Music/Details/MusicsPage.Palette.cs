using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private static readonly string[] TrackPaletteKeys =
    [
        "TrackAlbumAccent", "TrackLabelAccent", "TrackStrongAccent", "TrackFillAccent",
        "TrackDownloadAccent", "TrackHoverAccent", "TrackPressedAccent", "TrackReactionAccent",
        "TrackReactionHoverAccent", "TrackReactionPressedAccent", "TrackDownloadInk", "TrackLyricWordAccent", "TrackLyricLetterAccent"
    ];

    private const int NextAccentIndex = 2;
    private readonly Color[] _trackPaletteStarts = new Color[TrackPaletteKeys.Length];
    private readonly Color[] _trackPaletteTargets = new Color[TrackPaletteKeys.Length];
    private SolidColorBrush[]? _trackPaletteBrushes;
    private ThemeSettings? _trackPaletteTheme;
    private long _trackPaletteStarted;
    private bool _trackPaletteRendering;
    private bool _trackPaletteInitialized;

    private SolidColorBrush PaletteBrush(string key) => (SolidColorBrush)Resources[key];

    private void AttachTrackPalette()
    {
        _trackPaletteBrushes ??= TrackPaletteKeys.Select(PaletteBrush).ToArray();
        TrackTransport.SetNextAccent(_trackPaletteBrushes[NextAccentIndex]);
        TrackShareActions.SetLoadingAccent(PaletteBrush("TrackStrongAccent"));
        CurrentLyricText.SetPlaybackAccent(PaletteBrush("TrackLyricWordAccent"), PaletteBrush("TrackLyricLetterAccent"));
        ActualThemeChanged += TrackPaletteThemeChanged;
        if (App.MainMizonWindow is { } window)
        {
            try
            {
                _trackPaletteTheme = ThemeSettings.CreateForWindowId(window.AppWindow.Id);
                _trackPaletteTheme.Changed += TrackPaletteContrastChanged;
            }
            catch (Exception error) when (error is COMException or ArgumentException)
            {
                _trackPaletteTheme = null;
                AppLog.Information($"Track palette theme notifications are unavailable ({error.HResult:X8}).");
            }
        }
        RefreshTrackPalette();
    }

    private void DetachTrackPalette()
    {
        StopTrackPaletteRendering();
        _trackPaletteInitialized = false;
        ActualThemeChanged -= TrackPaletteThemeChanged;
        if (_trackPaletteTheme is not { } theme) return;
        _trackPaletteTheme = null;
        try { theme.Changed -= TrackPaletteContrastChanged; }
        catch (COMException error)
        {
            AppLog.Information($"Track palette theme notifications could not be detached ({error.HResult:X8}).");
        }
    }

    private void TrackPaletteThemeChanged(FrameworkElement sender, object args) => RefreshTrackPalette();

    private void TrackPaletteContrastChanged(ThemeSettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _trackPaletteTheme)) RefreshTrackPalette();
        });

    private bool IsTrackPaletteHighContrast()
    {
        try { return _trackPaletteTheme?.HighContrast ?? new AccessibilitySettings().HighContrast; }
        catch (COMException) { return true; }
    }

    private void RefreshTrackPalette()
    {
        if (!_pageActive || _trackPaletteBrushes is null) return;
        var highContrast = IsTrackPaletteHighContrast();
        if (highContrast)
        {
            var link = PaletteBrush("TrackSystemLink").Color;
            var fill = PaletteBrush("TrackSystemHighlight").Color;
            var reaction = WithAccentAlpha(fill, 110);
            SetTrackPalette([link, link, fill, fill, fill, fill, fill, reaction, reaction, reaction,
                PaletteBrush("TrackSystemHighlightText").Color, WithAccentAlpha(fill, 56), WithAccentAlpha(fill, 141)], animate: false);
            return;
        }

        if (!IsMusicDetailsActive) return;
        var accent = WindowNativeInterop.ParseMediaAccent(ViewModel.PrimaryAccentColor);
        if (accent is null && ViewModel.IsTrackMetadataLoading) return;

        var source = accent ?? PaletteBrush("TrackDefaultAccent").Color;
        var dark = ActualTheme != ElementTheme.Light;
        var white = Microsoft.UI.Colors.White;
        var black = Microsoft.UI.Colors.Black;
        var textPole = dark ? white : black;
        var fillColor = BlendAccent(source, textPole, dark ? .26 : .13);
        var download = BlendAccent(source, textPole, dark ? .40 : .24);
        var hover = BlendAccent(fillColor, white, .14);
        var pressed = BlendAccent(fillColor, black, .15);
        var ink = (Luminance(download) + Luminance(hover) + Luminance(pressed)) / 3 >= .18 ? black : white;

        SetTrackPalette(
        [
            BlendAccent(source, textPole, dark ? .49 : .42),
            BlendAccent(source, textPole, dark ? .65 : .55),
            BlendAccent(source, textPole, .32),
            fillColor, download, hover, pressed,
            WithAccentAlpha(fillColor, 100), WithAccentAlpha(hover, 125), WithAccentAlpha(pressed, 142),
            ink, WithAccentAlpha(fillColor, dark ? (byte)64 : (byte)48), WithAccentAlpha(hover, dark ? (byte)166 : (byte)112)
        ], CanAnimateTrackLoad);
    }

    private void SetTrackPalette(ReadOnlySpan<Color> colors, bool animate)
    {
        if (_trackPaletteBrushes is not { } brushes) return;
        if (animate && _trackPaletteInitialized)
        {
            if (colors.SequenceEqual(_trackPaletteTargets)) return;
            for (var index = 0; index < brushes.Length; index++)
                _trackPaletteStarts[index] = brushes[index].Color;
            colors.CopyTo(_trackPaletteTargets);
            _trackPaletteStarted = Stopwatch.GetTimestamp();
            if (!_trackPaletteRendering)
            {
                CompositionTarget.Rendering += RenderTrackPalette;
                _trackPaletteRendering = true;
            }
            return;
        }

        StopTrackPaletteRendering();
        colors.CopyTo(_trackPaletteTargets);
        for (var index = 0; index < brushes.Length; index++)
            brushes[index].Color = _trackPaletteTargets[index];
        _trackPaletteInitialized = true;
    }

    private void RenderTrackPalette(object? sender, object args)
    {
        if (!_pageActive || _trackPaletteBrushes is not { } brushes)
        {
            StopTrackPaletteRendering();
            return;
        }

        var progress = CanAnimateTrackLoad
            ? Math.Clamp(Stopwatch.GetElapsedTime(_trackPaletteStarted).TotalMilliseconds /
                TrackAccentDuration.TotalMilliseconds, 0, 1)
            : 1;
        var eased = progress * progress * (3 - 2 * progress);
        for (var index = 0; index < brushes.Length; index++)
            brushes[index].Color = BlendAccent(_trackPaletteStarts[index], _trackPaletteTargets[index], eased);
        if (progress >= 1) StopTrackPaletteRendering();
    }

    private void StopTrackPaletteRendering()
    {
        if (!_trackPaletteRendering) return;
        CompositionTarget.Rendering -= RenderTrackPalette;
        _trackPaletteRendering = false;
    }

    private static Color BlendAccent(Color from, Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(Channel(from.A, to.A), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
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
