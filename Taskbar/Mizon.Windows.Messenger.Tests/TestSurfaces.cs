// Headless surfaces. The IPC, Windows session, client SDK and SignalR transport are production code.
namespace Microsoft.UI.Dispatching
{
    internal sealed class DispatcherQueue(SynchronizationContext context)
    {
        internal bool TryEnqueue(Action action)
        {
            context.Post(_ => action(), null);
            return true;
        }
    }
}

namespace Mizon.Windows.Infrastructure.Diagnostics
{
    internal static class AppLog
    {
        internal static void Information(string message) => Console.WriteLine(message);
    }
}

namespace Mizon.Windows.Integrations.Taskbar
{
    internal static class TaskbarProfileBridge
    {
        internal static long CurrentSession => 1;
        internal static string? CompanionExecutable => Environment.ProcessPath;
    }
}

namespace Mizon.Windows.Features.Messenger.Media
{
    internal sealed class MessengerCallWindow : IAsyncDisposable
    {
        internal static int Live;
        internal MessengerCallWindow(string name, bool video, Func<byte[], CancellationToken, Task> send, Action<bool> endCall) { }
        internal void Start() => Live++;
        internal void Receive(byte[] bytes) { }
        public ValueTask DisposeAsync() { --Live; return default; }
    }
}
