using System;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shared.Mvvm;
using System.Globalization;
using Microsoft.UI.Xaml.Media;

namespace Mizon.Windows.Features.Music.Library;

public sealed partial class MusicLibraryPlaylistItemViewModel : ViewModelBase
{
    public LocalizationService Localization => LocalizationService.Current;
    public Guid PublicId { get; init; }
    public string Title { get; private set; } = string.Empty;
    public int MusicsCount { get; private set; }
    public string MusicsCountText => Localization.Format("MusicWidgets/TracksCount", MusicsCount);
    public string AutomationName => $"{Title}، {MusicsCountText}";
    public DateTimeOffset LastUpdatedAt { get; private set; }
    public string UpdatedText => Localization.Format("MusicWidgets/PlaylistUpdated", LastUpdatedAt.ToLocalTime().ToString("g", CultureInfo.GetCultureInfo(Localization.LanguageTag)));
    public bool CanPlay => MusicsCount > 0;
    public Guid? CoverMediaPublicId { get; private set; }
    public int CoverDecodeWidth { get; init; } = 144;
    public ImageSource? CoverImage { get => field; private set => SetField(ref field, value); }

    internal void Update(string title, int musicsCount, Guid? coverMediaPublicId, DateTimeOffset lastUpdatedAt)
    {
        if (Title != title)
        {
            Title = title;
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(AutomationName));
        }

        if (MusicsCount != musicsCount)
        {
            MusicsCount = musicsCount;
            OnPropertyChanged(nameof(MusicsCountText));
            OnPropertyChanged(nameof(CanPlay));
            OnPropertyChanged(nameof(AutomationName));
        }

        LastUpdatedAt = lastUpdatedAt;
        OnPropertyChanged(nameof(UpdatedText));
        if (CoverMediaPublicId == coverMediaPublicId) return;
        CoverMediaPublicId = coverMediaPublicId;
        CoverImage = null;
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(MusicsCountText));
        OnPropertyChanged(nameof(AutomationName));
        OnPropertyChanged(nameof(UpdatedText));
    }

    internal void SetCover(string path) => CoverImage = ImageSourceFactory.Create(path, CoverDecodeWidth);
}
