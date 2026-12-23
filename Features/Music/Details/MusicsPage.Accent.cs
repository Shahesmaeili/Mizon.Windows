using System.Globalization;
using Microsoft.UI.Xaml;
using Mizon.Windows.Shell;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private const int DefaultWindowBorderColor = -1;
    private static readonly TimeSpan TrackAccentDuration = TimeSpan.FromMilliseconds(240);
    private Window? _trackAccentWindow;
    private Color? _trackAccent;

    private void RefreshTrackAccent()
    {
        if (!IsMusicDetailsActive || !ReferenceEquals(ViewModel.NavigationService.CurrentInternalPage, this))
            return;

        var hex = ViewModel.PrimaryAccentColor;
        Color? accent = hex is { Length: 7 } && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : null;

        // Keep the previous color while the next track is still loading.
        if (accent is null && ViewModel.IsTrackMetadataLoading) return;
        if (_trackAccent == accent) return;

        _trackAccent = accent;
        if (accent is { } color && App.MainMizonWindow is { } window)
        {
            _trackAccentWindow = window;
            _ = WindowNativeInterop.AnimateWindowBorderColor(window, color, (int)TrackAccentDuration.TotalMilliseconds);
        }
        else RestoreTrackWindowBorder();

        if (_coverShadow is not { } shadow) return;
        var target = accent ?? Microsoft.UI.Colors.Black;
        if (!CanAnimateTrackLoad)
        {
            shadow.StopAnimation(nameof(shadow.Color));
            shadow.Color = target;
            return;
        }

        using var easing = _compositor.CreateCubicBezierEasingFunction(new(.42f, 0), new(.58f, 1));
        using var tint = _compositor.CreateColorKeyFrameAnimation();
        tint.Duration = TrackAccentDuration;
        tint.InsertKeyFrame(1, target, easing);
        shadow.StartAnimation(nameof(shadow.Color), tint);
    }

    private void RestoreTrackWindowBorder()
    {
        if (_trackAccentWindow is not { } window) return;
        _trackAccentWindow = null;
        _ = WindowNativeInterop.AnimateWindowBorderColor(window, DefaultWindowBorderColor, (int)TrackAccentDuration.TotalMilliseconds);
    }
}
