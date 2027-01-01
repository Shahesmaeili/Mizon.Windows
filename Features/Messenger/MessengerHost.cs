using Microsoft.UI.Dispatching;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.Windows.Integrations.Taskbar;

namespace Mizon.Windows.Messenger;

// Created once per app. A shell login owns one session, regardless of which page is visible.
internal sealed class MessengerHost(DispatcherQueue dispatcher, MizonApi api, MediaDownloader downloader, Action<bool>? quickChatOpen = null)
{
    private MessengerSession? _session;
    internal event Action? ContactsChanged;

    internal Action<Guid, long>? SeekTrack { get; set; }
    internal Func<Action<Guid, Guid, ChatTimeline?>, Action>? WatchPlayback { get; set; }
    internal Func<MessengerMediaLink, bool, CancellationToken, Task<bool>>? ControlCurrent { get; set; }
    internal Func<Guid, CancellationToken, Task<bool>>? PlayPlaylist { get; set; }
    internal MessengerSession? Session => _session;
    internal Action<MessengerMediaLink, bool>? OpenMedia { get; set; }
    internal ChatState? State => _session?.CurrentState;
    internal bool Select(Guid peerId, bool open) => _session?.Select(peerId, open) == true;
    internal Task<bool> PinAsync(Guid peerId, bool pin) => _session?.PinAsync(peerId, pin) ?? Task.FromResult(false);

    internal void Start(MizonSocket socket, Guid owner, long session)
    {
        if (owner == Guid.Empty || TaskbarProfileBridge.CurrentSession != session) return;
        if (_session?.Owns(owner, session) == true) return;
        Stop();
        _session = new(dispatcher, api, downloader, socket, owner, session, quickChatOpen);
        _session.ContactsChanged += NotifyContacts;
        _session.OpenMedia = OpenMedia;
        _session.PlayPlaylist = PlayPlaylist;
        _session.WatchPlayback = WatchPlayback;
        _session.SeekTrack = SeekTrack;
        _session.ControlCurrent = ControlCurrent;
        _session.Start();
    }

    private void NotifyContacts() => ContactsChanged?.Invoke();

    internal void Stop()
    {
        var old = _session;
        _session = null;
        if (old is null) return;
        old.ContactsChanged -= NotifyContacts;
        old.Dispose();
        NotifyContacts();
    }
}
