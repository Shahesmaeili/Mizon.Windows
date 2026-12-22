using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shared.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

// A one-use navigation payload. Never retain the source page in the back stack.
internal sealed class MusicCoverTransition : IDisposable
{
    internal const string ParameterKey = "MusicCoverTransition";
    internal const string ReturnMusicKey = "MusicCoverReturnId";
    internal ConnectedAnimation Animation { get; }
    internal ImageSource? Preview { get; private set; }
    private Task<ImageSource?>? _preparedPreview;
    private readonly string? _previewFilePath;

    private MusicCoverTransition(ConnectedAnimation animation, ImageSource preview, Task<ImageSource?>? preparedPreview,
        string? previewFilePath)
    {
        Animation = animation;
        Preview = preview;
        _preparedPreview = preparedPreview;
        _previewFilePath = previewFilePath;
    }

    internal static MusicCoverTransition? Prepare(Image? source, Task<ImageSource?>? preparedPreview = null,
        string? previewFilePath = null)
    {
        return source is null ? null : Prepare(source, source.Source, preparedPreview, previewFilePath);
    }

    internal static MusicCoverTransition? Prepare(FrameworkElement source, ImageSource? preview,
        Task<ImageSource?>? preparedPreview = null, string? previewFilePath = null)
    {
        if (!source.IsLoaded || preview is null || source.ActualWidth <= 0 || source.ActualHeight <= 0
            || !new UISettings().AnimationsEnabled) return null;
        if (preview is BitmapSource bitmap && bitmap.PixelWidth <= 0) return null;
        try
        {
            var animation = ConnectedAnimationService.GetForCurrentView()
                .PrepareToAnimate($"MusicCover-{Guid.NewGuid():N}", source);
            // Use WinUI's default gravity/duration; Direct forces a short 150 ms trip.
            return new(animation, preview, preparedPreview, previewFilePath);
        }
        catch (Exception error)
        {
            AppLog.Error("Music cover transition could not be prepared.", error);
            return null;
        }
    }

    internal async ValueTask<ImageSource?> TakePreviewAsync(int decodePixelWidth, CancellationToken cancellationToken)
    {
        var preview = Preview;
        Preview = null;
        var prepared = _preparedPreview;
        _preparedPreview = null;
        if (prepared is not null)
        {
            var image = await prepared.WaitAsync(cancellationToken);
            if (image is not null) return image;
        }
        if (!string.IsNullOrEmpty(_previewFilePath) && preview is BitmapSource { } thumbnail)
            return thumbnail.PixelWidth >= decodePixelWidth ? thumbnail
                : await ImageSourceFactory.LoadNavigationCoverAsync(_previewFilePath, decodePixelWidth, cancellationToken);
        if (preview is BitmapImage { UriSource: { IsFile: true } uri })
        {
            // The list bitmap is intentionally a thumbnail. Decode only the selected
            // cached file at the destination's physical size before animating it.
            return await ImageSourceFactory.LoadNavigationCoverAsync(uri.LocalPath, decodePixelWidth, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (preview is BitmapSource bitmap && bitmap.PixelWidth < decodePixelWidth)
            return null;
        return preview;
    }

    public void Dispose()
    {
        Animation.Cancel();
        Preview = null;
        _preparedPreview = null;
    }
}
