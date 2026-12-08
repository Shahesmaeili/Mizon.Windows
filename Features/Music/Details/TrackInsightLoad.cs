
using System;
using System.Threading;
using System.Threading.Tasks;
namespace Mizon.Windows.Features.Music.Details;

// Each widget owns its own request and result. Superseding one card never changes its neighbors.
internal sealed class TrackInsightLoad<T> where T : class
{
    private CancellationTokenSource? _pending;

    internal T? Result { get; private set; }
    internal bool IsLoading => _pending is not null;
    internal bool HasFailed { get; private set; }

    internal async Task ReadAsync(Func<CancellationToken, ValueTask<T?>> read, Action changed, Action<Exception> failed,
        CancellationToken cancellationToken = default, Func<CancellationToken, Task<bool>>? beforeRead = null)
    {
        Reset();
        using var request = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : new CancellationTokenSource();
        _pending = request;
        changed();
        try
        {
            if (beforeRead is not null)
            {
                if (!await beforeRead(request.Token)) return;
                request.Token.ThrowIfCancellationRequested();
            }
            var result = await read(request.Token);
            if (!ReferenceEquals(_pending, request) || request.IsCancellationRequested) return;
            Result = result;
            HasFailed = result is null;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!ReferenceEquals(_pending, request)) return;
            HasFailed = true;
            failed(error);
        }
        finally
        {
            if (ReferenceEquals(_pending, request))
            {
                _pending = null;
                changed();
            }
        }
    }

    internal void Reset()
    {
        var old = _pending;
        _pending = null;
        Result = null;
        HasFailed = false;
        old?.Cancel();
    }
}
