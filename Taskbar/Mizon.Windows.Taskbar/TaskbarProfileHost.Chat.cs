using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Messenger;
using Windows.Foundation;

namespace Mizon.Windows.Taskbar;

internal sealed partial class TaskbarProfileHost
{
    private MessengerClient? _client;
    private QuickChatSession? _session;
    private QuickChatWindow? _chat;
    private TaskbarContact[] _contacts = [];
    private ChatState? _state;
    private IPresenceProcessWatch? _owner;
    private bool _scrollToSelected;
    private Guid _dismissed;
    private bool English => _profile.LanguageTag?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;

    private void ApplyOwner(ProfileSnapshot profile)
    {
        if (!profile.IsAuthenticated || profile.ClientPublicId is not Guid id || id == Guid.Empty ||
            profile.MainProcessId <= 0 || profile.MainProcessStartTimeUtcTicks <= 0)
        {
            ResetSession();
            return;
        }
        if (_client is null || _profile.ClientPublicId != id || _profile.MainProcessId != profile.MainProcessId ||
            _profile.MainProcessStartTimeUtcTicks != profile.MainProcessStartTimeUtcTicks)
        {
            ResetSession();
            _owner = PresenceProcessWatch.TryCreate(profile.MainProcessId, profile.MainProcessStartTimeUtcTicks,
                () => _dispatcher.TryEnqueue(() =>
                {
                    if (_profile.MainProcessId == profile.MainProcessId &&
                        _profile.MainProcessStartTimeUtcTicks == profile.MainProcessStartTimeUtcTicks) ResetSession();
                }));
            if (_owner is null || _owner.HasExited) { ResetSession(); return; }
            _profile = profile;
            _session = new(id);
            _client = new(_dispatcher, id, profile.MainProcessId);
            _client.Changed += StateChanged;
            _client.Start();
            return;
        }
        var relocalize = _profile.LanguageTag != profile.LanguageTag;
        _profile = profile;
        if (relocalize && _state is not null) StateChanged(_state);
    }

    private void ResetSession()
    {
        DestroyIsland();
        _owner?.Dispose();
        _owner = null;
        if (_client is not null)
        {
            _client.Changed -= StateChanged;
            _client.Dispose();
            _client = null;
        }
        foreach (var contact in _contacts) contact.Dispose();
        _contacts = [];
        _profile = new();
        _state = null;
        _session = null;
        _dismissed = Guid.Empty;
    }

    private void StateChanged(ChatState state)
    {
        if (_disposed || _session is null || state.AccountId != _profile.ClientPublicId) return;
        try
        {
            if (_session.Selected != state.SelectedPeerId)
            {
                Dispatch(_session.StopTyping());
                _scrollToSelected = true;
                _dismissed = Guid.Empty;
            }
            _session.Apply(state);
            var peers = QuickChatSession.Contacts(state);
            var changed = !peers.Select(p => p.PeerId).SequenceEqual(_contacts.Select(c => c.Id));
            var menuChanged = _state is null || !_state.Peers.Select(p => (p.PeerId, p.DisplayName))
                .SequenceEqual(state.Peers.Select(p => (p.PeerId, p.DisplayName)));
            _state = state;
            if (changed)
            {
                var previous = _contacts;
                _contacts = peers.Select(p => previous.FirstOrDefault(c => c.Id == p.PeerId) ??
                    new TaskbarContact(p.PeerId, SelectContact, UpdateChatPlacement)).ToArray();
                foreach (var removed in previous.Except(_contacts)) removed.Dispose();
            }
            if (_contacts.Length == 0) { DestroyIsland(); return; }
            foreach (var (index, contact) in _contacts.Index())
            {
                var peer = peers[index];
                contact.Update(peer, English, state.Call is { State: "incoming" } call && call.PeerId == peer.PeerId);
                if (changed || menuChanged) contact.Button.ContextFlyout = MakeContactMenu(state);
            }
            if (changed)
            {
                PopulateStrip();
                EnsureIsland();
            }
            UpdateChatPlacement();
        }
        catch (Exception error)
        {
            _chat?.Hide(immediate: true);
            TaskbarPaths.Log($"Chat presentation unavailable ({error.GetType().Name}).");
        }
    }

    private MenuFlyout MakeContactMenu(ChatState state)
    {
        var menu = new MenuFlyout();
        foreach (var peer in state.Peers.Where(p => p.PeerId != state.AccountId && p.PeerId != Guid.Empty))
        {
            var id = peer.PeerId;
            var item = new MenuFlyoutItem { Text = peer.DisplayName };
            if (peer.Pinned) item.Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Pin };
            item.Click += (_, _) => SelectContact(id);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void PopulateStrip()
    {
        if (_content is null) return;
        _content.Children.Clear();
        foreach (var contact in _contacts) _content.Children.Add(contact.Button);
        _scrollToSelected = true;
    }

    private void SelectContact(Guid id)
    {
        if (!_hostVisible || _state is null || !_state.Peers.Any(p => p.PeerId == id)) return;
        if (_session?.Selected == id && _dismissed != id)
        {
            _session.Interact(id);
            Dispatch(new("close", id));
            return;
        }
        _dismissed = Guid.Empty;
        Dispatch(new("open", id));
    }

    private void Cycle(int direction)
    {
        if (_contacts.Length <= 1 || _session is null) return;
        var index = Array.FindIndex(_contacts, c => c.Id == _session.Selected);
        SelectContact(_contacts[(index + direction + _contacts.Length) % _contacts.Length].Id);
    }

    private void Dispatch(ChatCommand? command)
    {
        if (command is null || _disposed || _client is null) return;
        if (command.Action == "close")
        {
            _dismissed = command.PeerId;
            _chat?.Hide();
            var button = _contacts.FirstOrDefault(c => c.Id == command.PeerId)?.Button;
            if (_hostVisible && button?.IsLoaded == true) button.Focus(FocusState.Keyboard);
        }
        _client.Send(command);
    }

    private void StripScrolled(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (!args.IsIntermediate) UpdateChatPlacement();
    }

    private void UpdateChatPlacement()
    {
        if (_disposed || !_hostVisible || _session is null || _state is null || _scroller is null) return;
        if (_session.Selected == Guid.Empty || _session.Selected == _dismissed)
        {
            _chat?.Hide();
            return;
        }
        var contact = _contacts.FirstOrDefault(c => c.Id == _session.Selected);
        if (contact?.Button.XamlRoot is not { } root || !contact.Button.IsLoaded ||
            !Native.GetWindowRect(_taskbar, out var taskbar) || !Native.TryGetMonitorBounds(_taskbar, out var monitor))
            return;
        try
        {
            if (_scrollToSelected)
            {
                _scrollToSelected = false;
                contact.Button.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            }
            var center = contact.Button.TransformToVisual(null).TransformPoint(
                new Point(contact.Button.ActualWidth / 2, contact.Button.ActualHeight / 2));
            if (center.X < 0 || center.X > root.Size.Width || center.Y < 0 || center.Y > root.Size.Height ||
                !QuickChatPlacement.TryCreate(monitor, taskbar, root.CoordinateConverter.ConvertLocalToScreen(center),
                    root.RasterizationScale, out var placement))
            {
                _chat?.Hide(immediate: true);
                return;
            }
            _chat ??= new(Dispatch, Cycle);
            _chat.Show(placement, _session, _state, contact, English, _contacts.Length > 1);
        }
        catch (Exception error)
        {
            _chat?.Hide(immediate: true);
            TaskbarPaths.Log($"Chat window unavailable ({error.GetType().Name}).");
        }
    }

    private static void SetSlotRegions(nint window, double scale, int count, bool vertical)
    {
        // Retain the gaps for the taskbar and include both stationary badge corners.
        nint region = 0;
        try
        {
            var size = (int)Math.Round(QuickChatPlacement.Slot * scale);
            var corner = (int)Math.Round(14 * scale);
            for (var index = 0; index < count; index++)
            {
                var offset = (int)Math.Round(index * (QuickChatPlacement.Slot + QuickChatPlacement.Spacing) * scale);
                var left = vertical ? 0 : offset;
                var top = vertical ? offset : 0;
                var slot = Native.CreateRoundRectRgn(left, top, left + size + 1, top + size + 1, corner, corner);
                if (slot == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
                if (region == 0) region = slot;
                else
                {
                    try
                    {
                        if (Native.CombineRgn(region, region, slot, 2) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
                    }
                    finally { Native.DeleteObject(slot); }
                }
            }
            if (Native.SetWindowRgn(window, region, true) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            region = 0; // Ownership transferred to Windows.
        }
        finally { if (region != 0) Native.DeleteObject(region); }
    }
}
