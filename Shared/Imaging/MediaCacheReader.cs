using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Responses.Media;

namespace Mizon.Windows.Shared.Imaging;

internal static class MediaCacheReader
{
    // A hit can run synchronously through directory creation, file locking and
    // length checks. Leave the caller's context before entering the SDK, even
    // when metadata came from memory. The caller still binds on its dispatcher.
    internal static async ValueTask<string> GetPathOffThreadAsync(this MediaDownloader downloader,
        MediaResponse media, Uri uri, CancellationToken cancellationToken,
        IProgress<MediaDownloader.MediaDownloadProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        return await downloader.DownloadToCacheAsync(media, uri, progress: progress,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
