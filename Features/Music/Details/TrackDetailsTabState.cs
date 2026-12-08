namespace Mizon.Windows.Features.Music.Details;

internal enum DetailsSection { None, Album, Artists, Comments }

internal readonly record struct TrackDetailsTabState(DetailsSection Selection, bool AlbumVisible, bool AlbumAvailable)
{
    internal TrackDetailsTabState BeginTrack(bool retainRelatedTab) =>
        retainRelatedTab && Selection is DetailsSection.Album or DetailsSection.Artists
            ? this with { AlbumAvailable = false }
            : default;

    internal TrackDetailsTabState ResolveAlbum(bool available)
    {
        var selection = Selection switch
        {
            DetailsSection.None => available ? DetailsSection.Album : DetailsSection.Artists,
            DetailsSection.Album when !available => DetailsSection.Artists,
            _ => Selection
        };
        return new(selection, available, available);
    }
}
