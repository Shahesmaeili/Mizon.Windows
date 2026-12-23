using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Infrastructure.Localization;
using Windows.UI;

namespace Mizon.Windows.Features.Music.Details;

public sealed class MusicFileStructureItemViewModel
{
    private MusicFileStructureItemViewModel(MusicFileStructureResponse segment, double left, double width, Color color)
    {
        Segment = segment;
        CanvasLeft = left;
        Width = width;
        Brush = new SolidColorBrush(color);
    }

    public MusicFileStructureResponse Segment { get; }
    public double CanvasLeft { get; }
    public double Width { get; }
    public double HitHeight => MusicWaveformTimeline.SeekLaneClearance + MusicWaveformTimeline.CommentLaneClearance;
    public double HitTop => -MusicWaveformTimeline.SeekLaneClearance;
    public SolidColorBrush Brush { get; }
    public Thickness StrokeMargin => new(0, 0, Math.Min(1, Width / 3), 0);
    public LocalizationService Localization => LocalizationService.Current;

    public string PlayHelpText(int revision) => Localization.GetString("MusicDetails/PlayWaveformStructure", revision);

    public string DisplayTitle(int revision) =>
        Localization.IsPersian && !string.IsNullOrWhiteSpace(Segment.PersianTitle)
            ? Segment.PersianTitle
            : Segment.Title;

    public string AccessibleName(int revision)
    {
        var title = DisplayTitle(revision);
        var start = TimeSpan.FromMilliseconds(Segment.StartTimeInMilliseconds);
        var end = TimeSpan.FromMilliseconds(Segment.EndTimeInMilliseconds);
        return $@"{title}, {start:h\:mm\:ss\.ff} – {end:h\:mm\:ss\.ff}";
    }

    internal static MusicFileStructureItemViewModel? Create(MusicFileStructureResponse segment, TimeSpan duration)
    {
        if (MusicWaveformTimeline.GetSegmentSpan(segment.StartTimeInMilliseconds, segment.EndTimeInMilliseconds, duration) is not { } span ||
            segment.AccentColorHex is not { Length: 7 } hex || hex[0] != '#' ||
            !uint.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            return null;

        var color = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return new(segment, span.Left, span.Width, color);
    }
}
