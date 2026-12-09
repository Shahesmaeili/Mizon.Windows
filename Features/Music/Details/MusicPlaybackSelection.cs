namespace Mizon.Windows.Features.Music.Details;

internal struct MusicPlaybackSelection
{
    internal TimeSpan? PendingStart { get; private set; }

    internal bool TrySelect(TimeSpan position, TimeSpan duration, bool sourceLoaded)
    {
        if (duration <= TimeSpan.Zero || position < TimeSpan.Zero || position > duration)
            return false;

        PendingStart = sourceLoaded ? null : position;
        return true;
    }

    internal TimeSpan GetStartPosition(TimeSpan? explicitPosition = null) =>
        explicitPosition ?? PendingStart ?? TimeSpan.Zero;

    internal void Clear() => PendingStart = null;
}
