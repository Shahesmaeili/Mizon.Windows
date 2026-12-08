using Microsoft.UI.Xaml.Media;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Common;

internal static class ProfileImageLoader
{
    internal sealed record Result(string Path, ImageSource Image);

    public static async ValueTask<Result> LoadAsync(MizonApi api, MediaDownloader downloader,
        Guid mediaPublicId, CancellationToken cancellationToken, int decodePixelWidth = 240,
        bool retryTransientMetadata = false)
    {
        var operation = new MediaOperation(new() { MediaPublicId = mediaPublicId });
        var response = await api.SendRequestAsync(operation, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (retryTransientMetadata && IsTransientMetadataError(response.Error?.Code))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            response = await api.SendRequestAsync(operation, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (response.Error is { } error)
            throw new IOException($"Profile media metadata is unavailable. MediaPublicId='{mediaPublicId}'. ApiErrorCode={error.Code}.");
        if (response.Content is not { } media || !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri))
            throw new IOException($"Profile media metadata returned no usable image location. MediaPublicId='{mediaPublicId}'.");

        var path = await downloader.DownloadToCacheAsync(media, uri, cancellationToken: cancellationToken);
        var image = await ImageSourceFactory.LoadFileAsync(path, decodePixelWidth, cancellationToken);
        return new(path, image);
    }

    // MizonApi represents socket, I/O, timeout and HTTP transport failures as
    // response codes. Missing media and expired sessions should fail immediately.
    private static bool IsTransientMetadataError(int? code) => code is 101 or 102 or 104 or 106 or 107;
}
