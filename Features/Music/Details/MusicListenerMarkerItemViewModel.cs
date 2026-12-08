using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Mvvm;
using Microsoft.UI.Xaml.Media;

namespace Mizon.Windows.Features.Music.Details;

public sealed class MusicListenerMarkerItemViewModel : ViewModelBase
{
    public Guid ClientPublicId { get; init; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Username { get; set; }
    public Guid? ProfileMediaPublicId { get; set; }

    public long PositionMilliseconds { get; set; }
    public DateTimeOffset PositionReceivedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastServerUpdateAtUtc { get; set; }

    public bool IsPlaying
    {
        get => field;
        set
        {
            if (SetField(ref field, value))
                BorderBrush = value ? PlayingBorderBrush : PausedBorderBrush;
        }
    }

    public double CanvasLeft
    {
        get => field;
        set => SetField(ref field, value);
    }

    public string ImageSource
    {
        get => field;
        set => SetField(ref field, value);
    } = "/Assets/photo.jpg";

    public SolidColorBrush BorderBrush
    {
        get => field;
        private set => SetField(ref field, value);
    } = PlayingBorderBrush;

    public string DisplayName => string.IsNullOrWhiteSpace(Username)
        ? $"{FirstName} {LastName}".Trim()
        : Username;

    public LocalizationService Localization => LocalizationService.Current;
    public string PlaybackLabel(int revision, bool playing) =>
        Localization.Format(playing ? "MusicDetails/ListeningNow" : "MusicDetails/ListenerPaused", DisplayName);

    private static readonly SolidColorBrush PlayingBorderBrush = new(global::Windows.UI.Color.FromArgb(230, 0, 180, 255));
    private static readonly SolidColorBrush PausedBorderBrush = new(global::Windows.UI.Color.FromArgb(180, 230, 255, 13));
}
