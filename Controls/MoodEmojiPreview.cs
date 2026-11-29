using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.API.Client.Operations.Clients;
using Mizon.API.Client.Responses.Clients;
using Mizon.Windows.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Streams;

namespace Mizon.Windows.Controls;

// GridView recycles this small static view; a picker never creates hundreds of Lottie scenes.
public sealed partial class MoodEmojiPreview : Grid
{
    private readonly Image _image = new() { Width = 32, Height = 32, Stretch = Stretch.Uniform };
    private readonly SymbolIcon _fallback = new()
    {
        Symbol = Symbol.Emoji, Opacity = .35, Visibility = Visibility.Collapsed,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private ImageBrush? _atlasBrush;
    private MatrixTransform? _atlasTransform;
    private CancellationTokenSource? _request;
    private ClientMoodItemResponse? _item;
    private HomePageViewModel? _model;
    private MoodEmojiPreviewCache? _cache;
    private Guid? _previewMediaId;
    private int _revision;

    public MoodEmojiPreview()
    {
        Width = Height = 32;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight;
        CornerRadius = new CornerRadius(10);

        Children.Add(_fallback);
        Children.Add(_image);
        Loaded += Preview_Loaded;
        Unloaded += Preview_Unloaded;
    }

    internal void SetItem(ClientMoodItemResponse? item, HomePageViewModel? model, bool selected, MoodEmojiPreviewCache cache)
    {
        var sameItem = item is not null && _item is { } previous && previous.PublicId == item.PublicId && previous.Emoji == item.Emoji &&
            _previewMediaId == item.PreviewMediaPublicId && ReferenceEquals(_model, model) && ReferenceEquals(_cache, cache);
        Opacity = selected ? 1 : .88;
        if (!sameItem)
        {
            CancelRequest();
            _item = item;
            _model = model;
            _cache = item is null ? null : cache;
            _previewMediaId = item?.PreviewMediaPublicId;

            // Set a bundle tile as part of binding, before WinUI can paint a
            // recycled container. Keep the shared source bound on local-to-local swaps.
            if (item is not null && cache.Atlas?.TryGetCell(item.Emoji, out var source, out var transform) == true)
            {
                ShowAtlasCell(source, transform);
                return;
            }

            ClearArtwork();
        }

        if (IsLoaded) _ = LoadAsync();
    }

    private void Preview_Loaded(object sender, RoutedEventArgs args) => _ = LoadAsync();
    private void Preview_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!IsLoaded) CancelRequest();
    }

    private async Task LoadAsync()
    {
        if (!IsLoaded || Background is not null || _request is not null || _image.Source is not null ||
            _item is not { } item || _cache is not { } cache) return;
        if (cache.Atlas?.TryGetCell(item.Emoji, out var source, out var transform) == true)
        {
            ShowAtlasCell(source, transform);
            return;
        }

        if (_previewMediaId is not Guid mediaId || mediaId == Guid.Empty || _model is not { } model)
        {
            _fallback.Visibility = Visibility.Visible;
            return;
        }
        if (cache.TryGet(mediaId, out var cached))
        {
            _image.Source = cached;
            _fallback.Visibility = Visibility.Collapsed;
            return;
        }
        var revision = _revision;
        var request = new CancellationTokenSource();
        _request = request;
        var token = request.Token;
        try
        {
            var image = await cache.GetAsync(mediaId, model, token);
            if (revision != _revision || !IsLoaded || token.IsCancellationRequested) return;
            _image.Source = image;
            _fallback.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (revision == _revision && IsLoaded && !token.IsCancellationRequested)
                _fallback.Visibility = Visibility.Visible;
        }
        finally
        {
            if (ReferenceEquals(_request, request)) _request = null;
            request.Dispose();
        }
    }

    private void ShowAtlasCell(ImageSource source, Matrix transform)
    {
        _atlasTransform ??= new MatrixTransform();
        _atlasBrush ??= new ImageBrush { Stretch = Stretch.Fill, RelativeTransform = _atlasTransform };
        _atlasTransform.Matrix = transform;
        if (!ReferenceEquals(_atlasBrush.ImageSource, source)) _atlasBrush.ImageSource = source;
        if (!ReferenceEquals(Background, _atlasBrush)) Background = _atlasBrush;
        if (_image.Source is not null) _image.Source = null;
        _fallback.Visibility = Visibility.Collapsed;
    }

    private void CancelRequest()
    {
        _revision++;
        _request?.Cancel();
        _request = null; // The operation owns and disposes its CancellationTokenSource.
    }

    private void ClearArtwork()
    {
        _image.Source = null;
        Background = null;
        if (_atlasBrush is not null) _atlasBrush.ImageSource = null;
        _fallback.Visibility = Visibility.Collapsed;
    }
}

// Scoped to one header and its picker. Closing the picker releases realized images;
// at most 64 original 96px previews remain for instant reopen/back-scroll.
internal sealed class MoodEmojiPreviewCache : IDisposable
{
    private const int Capacity = 64;
    private const int RecentBatchCapacity = 4;

    private readonly Dictionary<Guid, ImageSource> _images = [];
    private readonly Queue<Guid> _order = new(Capacity);
    private readonly SemaphoreSlim _decodes = new(2, 2);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<Guid, PreviewBatch> _batches = [];
    private readonly Queue<PreviewBatch> _recentBatches = new(RecentBatchCapacity);
    private IReadOnlyList<ClientMoodItemResponse>? _catalog;
    private Task? _atlasLoad;
    internal MoodEmojiAtlas? Atlas { get; private set; }

    internal Task PrepareAtlasAsync() => _atlasLoad ??= LoadAtlasAsync();

    private async Task LoadAtlasAsync()
    {
        var atlas = await MoodEmojiAtlas.LoadAsync(_lifetime.Token);
        if (!_disposed) Atlas = atlas;
    }
    private int _active;
    private bool _disposed, _released;

    internal bool TryGet(Guid mediaId, out ImageSource? image)
    {
        image = null;
        return !_disposed && _images.TryGetValue(mediaId, out image);
    }

    internal void SetCatalog(IReadOnlyList<ClientMoodItemResponse> catalog)
    {
        if (ReferenceEquals(_catalog, catalog)) return;
        _catalog = catalog;

        _batches.Clear();
        _recentBatches.Clear();
        var previewIds = catalog.Where(item => Atlas?.Contains(item.Emoji) != true)
            .Select(static item => item.PreviewMediaPublicId)
            .Where(static id => id.HasValue && id.Value != Guid.Empty)
            .Select(static id => id.GetValueOrDefault()).Distinct();
        foreach (var ids in previewIds.Chunk(ClientMoodPreviewsOperation.MaximumImages))
        {
            var batch = new PreviewBatch(ids);

            foreach (var id in ids) _batches.Add(id, batch);
        }
    }

    internal async ValueTask<ImageSource> GetAsync(Guid mediaId, HomePageViewModel model, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (TryGet(mediaId, out var cached)) return cached!;
        _active++;
        var entered = false;
        try
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            var token = request.Token;
            await _decodes.WaitAsync(token);
            entered = true;
            if (TryGet(mediaId, out cached)) return cached!;
            // The header can need one selected preview before the picker has
            // supplied the full catalog.
            if (!_batches.TryGetValue(mediaId, out var batch))
                _batches.Add(mediaId, batch = new PreviewBatch([mediaId]));
            var response = await ReadBatchAsync(batch, model, token);
            token.ThrowIfCancellationRequested();
            if (!response.Images.TryGetValue(mediaId, out var bytes))
                throw new IOException("Mood preview did not arrive.");
            using var stream = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(stream);
            writer.WriteBytes(bytes);
            await writer.StoreAsync().AsTask(token);
            writer.DetachStream();
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelWidth = 64 };
            await image.SetSourceAsync(stream).AsTask(token);
            token.ThrowIfCancellationRequested();
            if (TryGet(mediaId, out cached)) return cached!;
            if (_images.Count == Capacity) _images.Remove(_order.Dequeue());
            _images.Add(mediaId, image);
            _order.Enqueue(mediaId);
            return image;
        }
        finally
        {
            if (entered) _decodes.Release();
            _active--;
            ReleaseWhenIdle();
        }
    }

    private async ValueTask<ClientMoodPreviewsResponse> ReadBatchAsync(
        PreviewBatch batch, HomePageViewModel model, CancellationToken token)
    {
        if (batch.Result is { } cached) return cached;
        if (batch.RetryAfter > Environment.TickCount64)
            throw new IOException("Mood preview batch is temporarily unavailable.");

        var load = batch.Pending ??= new PreviewLoad(model, batch.Ids, _lifetime.Token);
        load.Readers++;
        try
        {
            var response = await load.Response.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (batch.Result is null && _batches.TryGetValue(batch.Ids[0], out var current)
                && ReferenceEquals(current, batch))
            {
                if (_recentBatches.Count == RecentBatchCapacity) _recentBatches.Dequeue().Result = null;
                _recentBatches.Enqueue(batch);
                batch.Result = response;
            }
            return response;
        }
        catch (IOException) when (!token.IsCancellationRequested)
        {
            batch.RetryAfter = Environment.TickCount64 + 5000;
            throw;
        }
        finally
        {
            if (--load.Readers == 0)
            {
                batch.Pending = null;
                _ = load.ReleaseAsync();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _images.Clear();
        _order.Clear();
        _catalog = null;
        Atlas = null;
        _atlasLoad = null;

        _batches.Clear();
        _recentBatches.Clear();
        ReleaseWhenIdle();
    }

    private void ReleaseWhenIdle()
    {
        if (!_disposed || _active != 0 || _released) return;
        _released = true;
        _decodes.Dispose();
        _lifetime.Dispose();
    }

    private sealed class PreviewBatch(Guid[] ids)
    {
        internal Guid[] Ids { get; } = ids;
        internal ClientMoodPreviewsResponse? Result { get; set; }
        internal PreviewLoad? Pending { get; set; }
        internal long RetryAfter { get; set; }
    }

    private sealed class PreviewLoad
    {
        private readonly CancellationTokenSource _request;
        internal Task<ClientMoodPreviewsResponse> Response { get; }
        internal int Readers { get; set; }

        internal PreviewLoad(HomePageViewModel model, Guid[] ids, CancellationToken lifetime)
        {
            _request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            Response = model.GetMoodPreviewsAsync(ids, _request.Token);
        }

        internal async Task ReleaseAsync()
        {
            using (_request)
            {
                if (!Response.IsCompleted) _request.Cancel();
                try { await Response.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (IOException) { }
            }
        }
    }
}
