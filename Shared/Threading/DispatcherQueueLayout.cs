using Microsoft.UI.Dispatching;

namespace Mizon.Windows.Shared.Threading;

internal static class DispatcherQueueLayout
{
    // Let input and layout work already on the dispatcher settle before starting a read.
    // The read never waits for a compositor animation or a fixed interval.
    internal static Task<bool> YieldForLayoutAsync(this DispatcherQueue queue, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Task.FromCanceled<bool>(token);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return queue.TryEnqueue(DispatcherQueuePriority.Low, () => ready.TrySetResult(true))
            ? ready.Task.WaitAsync(token)
            : Task.FromResult(false);
    }
}
