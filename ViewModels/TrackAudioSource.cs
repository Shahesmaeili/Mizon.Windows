using System;
using System.IO;

namespace Mizon.Windows.ViewModels;

internal readonly record struct TrackAudioSource(Uri Origin, string CachePath, bool IsCached)
{
    internal string PlaybackPath => IsCached ? CachePath : Origin.IsFile ? Origin.LocalPath : Origin.AbsoluteUri;
    internal bool IsStreaming => !IsCached && (!Origin.IsFile || Origin.IsUnc);

    internal static TrackAudioSource Resolve(string storagePath, string cachePath, long declaredSize)
    {
        var origin = new Uri(storagePath, UriKind.Absolute);
        var cache = new FileInfo(cachePath);
        var cachedSize = cache.Exists ? cache.Length : 0;
        var complete = cachedSize > 0 && (declaredSize <= 0 || declaredSize == cachedSize);
        // Legacy local imports can carry a nominal length. The SDK copies the
        // actual local file, which remains the authoritative length in that case.
        if (!complete && cachedSize > 0 && origin.IsFile && !origin.IsUnc)
        {
            var original = new FileInfo(origin.LocalPath);
            complete = original.Exists && original.Length == cachedSize;
        }

        return new(origin, cachePath, complete);
    }
}
