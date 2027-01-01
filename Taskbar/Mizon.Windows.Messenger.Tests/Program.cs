using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.Windows.Features.Messenger.Media;
using Mizon.Windows.Messenger;
using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;

var playlistId = Guid.NewGuid();
var card = new MessengerMediaLink("لیست من", "۳ آهنگ", $"mizon://playlist/{playlistId:D}");
if (MessengerMediaLink.Parse(card.Message) is not { IsTrack: false, Playlist: Guid parsed } || parsed != playlistId ||
    MessengerMediaLink.Parse(card.Message + "?action=play") != null ||
    MessengerMediaLink.Parse("Title\nInfo\nhttps://example.com") != null ||
    MessengerMediaLink.Parse($"Title\nInfo\nmizon://playlist/{Guid.Empty:D}") != null)
    throw new InvalidOperationException("Playlist cards must round-trip without arbitrary activation.");
var loop = new UiLoop();
SynchronizationContext.SetSynchronizationContext(loop);
var test = RunAsync();
while (!test.IsCompleted) loop.Step();
test.GetAwaiter().GetResult();

static async Task RunAsync()
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
    var token = timeout.Token;
    var builder = WebApplication.CreateSlimBuilder();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.ClearProviders();
    builder.Services.AddSignalR();
    await using var server = builder.Build();
    server.MapHub<ChatHub>("/socket");
    await server.StartAsync(token);
    using var http = new HttpClient();
    using var cache = new MemoryCache(new MemoryCacheOptions());
    using var api = new MizonApi(http, cache, ownsHttpClient: false, () => "fa-IR");
    api.SetToken("e30." + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{{\"sub\":\"{ChatHub.Owner}\"}}")).TrimEnd('=') + ".test");
    await using var socket = new MizonSocket(api, server.Urls.Single() + "/socket");
    var dispatcher = new Microsoft.UI.Dispatching.DispatcherQueue(SynchronizationContext.Current!);
    var host = new MessengerHost(dispatcher, api, new MediaDownloader(http, Path.GetTempPath()));
    var events = Channel.CreateUnbounded<ChatState>();
    var peer = ChatHub.Peer;
    using var client = new MessengerClient(dispatcher, ChatHub.Owner, Environment.ProcessId);
    client.Changed += state => events.Writer.TryWrite(state);
    async Task<ChatState> Until(string phase, Func<ChatState, bool> predicate)
    {
        while (true)
        {
            var snapshot = await events.Reader.ReadAsync(token);
            if (!predicate(snapshot)) continue;
            Console.WriteLine("PASS " + phase);
            return snapshot;
        }
    }

    var played = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
    Action<Guid, Guid, ChatTimeline?>? playback = null;
    var seek = new TaskCompletionSource<(Guid, long)>(TaskCreationOptions.RunContinuationsAsynchronously);
    host.SeekTrack = (track, ms) => seek.TrySetResult((track, ms));
    host.WatchPlayback = notify => { playback = notify; return () => playback = null; };
    host.ControlCurrent = (media, pause, _) =>
    {
        if (!pause || !media.IsPlaying(host.State!)) return Task.FromResult(false);
        playback!(Guid.Empty, Guid.Empty, host.State!.Timeline);
        return Task.FromResult(true);
    };
    host.PlayPlaylist = (id, _) => Task.FromResult(played.TrySetResult(id));
    host.Start(socket, ChatHub.Owner, 1);
    client.Start();
    try
    {
        await socket.StartAsync(token);
        await Until("signed-in owner excluded, two distinct pins", s => s.Connected && s.Peers.Length == 2 &&
            s.Peers.All(p => p.Pinned && p.PeerId != s.AccountId) && s.Peers[0].PeerId != s.Peers[1].PeerId);
        var recipients = await host.Session!.RecipientsAsync(0, token);
        if (recipients.Length != 1 || recipients[0].PeerId != peer || recipients[0].LastSeen == null)
            throw new InvalidOperationException("Recipient metadata lost.");
        client.Send(new("open", peer));
        await Until("open via companion and load", s => s.SelectedPeerId == peer && !s.Loading && s.Messages.Length == 1);
        var hub = server.Services.GetRequiredService<IHubContext<ChatHub>>().Clients.All;
        await hub.SendAsync("MessengerTyping", peer, true, token);
        await Until("typing", s => s.Typing);
        await hub.SendAsync("MessengerMessage", new DirectMessage(2, Guid.NewGuid(), peer, ChatHub.Owner, "سلام", DateTimeOffset.UtcNow), token);
        await Until("live incoming and badge", s => !s.Typing && s.Messages.Length == 2 && s.Peers[0].Unread == 1);
        client.Send(new("read", peer, Sequence: 2));
        await Until("read acknowledgement", s => s.Peers[0].ReadThrough == 2 && s.Peers[0].Unread == 0);
        foreach (var video in new[] { false, true })
        {
            client.Send(new(video ? "video" : "audio", peer));
            var rejected = await Until("unreachable invite preserves chat", s => s.Connected && s.Error is null &&
                s.Call is null && s.CallIssue is { State: "unavailable" } issue && issue.Video == video &&
                issue.PeerId == peer && s.Messages.Length == 2 && MessengerCallWindow.Live == 0);
            if (video)
            {
                await hub.SendAsync("MessengerCall", peer, rejected.CallIssue!.CallId, "busy", video, token);
                await Until("late busy notice wins", s => s.CallIssue?.State == "busy" && s.Connected);
            }
        }
        ChatHub.InviteResult = "error";
        client.Send(new("audio", peer));
        await Until("signaling error is not a history error", s => s.Connected && s.Error is null &&
            s.Call is null && s.CallIssue?.State == "failed" && s.Messages.Length == 2);
        ChatHub.InviteResult = "accept";
        foreach (var video in new[] { false, true })
        {
            client.Send(new(video ? "video" : "audio", peer));
            var accepted = await Until("outgoing call after failure", s => s.Connected && s.Error is null &&
                s.CallIssue is null && s.Call is { State: "accepted" } active && active.Video == video &&
                MessengerCallWindow.Live == 1);
            client.Send(new("end", peer, MessageId: accepted.Call!.CallId));
            await Until("hangup keeps chat usable", s => s.Connected && s.Call is null && s.CallIssue is null &&
                s.Messages.Length == 2 && MessengerCallWindow.Live == 0);
        }
        var key = Guid.NewGuid();
        client.Send(new("send", peer, "سلام!", key));
        await Until("echo + invocation result are a single message", s => s.Messages.Length == 3 && s.Messages[2].MessageId == key);
        var call = Guid.NewGuid();
        await hub.SendAsync("MessengerCall", peer, call, "incoming", true, token);
        await Until("incoming invitation", s => s.Call?.State == "incoming");
        client.Send(new("accept", peer, MessageId: Guid.NewGuid()));
        await hub.SendAsync("MessengerTyping", peer, false, token);
        await Until("stale accept ignored", s => s.Call?.State == "incoming" && MessengerCallWindow.Live == 0);
        client.Send(new("accept", peer, MessageId: call));
        await Until("explicit accept opens media", s => s.Call?.State == "accepted" && MessengerCallWindow.Live == 1);
        await hub.SendAsync("MessengerCall", peer, call, "ended", true, token);
        await Until("remote hangup disposes media", s => s.Call == null && MessengerCallWindow.Live == 0);
        var shareId = Guid.NewGuid();
        var shared = new MessengerMediaLink("Playlist", "2 tracks", $"mizon://playlist/{Guid.NewGuid():D}");
        await hub.SendAsync("MessengerMessage", new DirectMessage(4, shareId, peer, ChatHub.Owner, shared.Message, DateTimeOffset.UtcNow), token);
        await Until("playlist card received", s => s.Messages.Any(m => m.MessageId == shareId));
        client.Send(new("playMedia", peer, MessageId: shareId, Sequence: 4));
        if (await played.Task.WaitAsync(token) != shared.Playlist) throw new InvalidOperationException("Wrong shared playlist.");
        var songId = Guid.NewGuid();
        var song = new MessengerMediaLink("Song", "Album", $"mizon://music/{songId:D}");
        var songKey = Guid.NewGuid();
        await hub.SendAsync("MessengerMessage", new DirectMessage(5, songKey, peer, ChatHub.Owner, song.Message, DateTimeOffset.UtcNow), token);
        await Until("track card received", s => s.Messages.Any(m => m.MessageId == songKey));
        var anchor = new ChatTimeline(songId, 1000, 120000, Environment.TickCount64);
        if (anchor.At(anchor.SampleTick + 500, true) != 1500 || anchor.At(anchor.SampleTick + 500, false) != 1000)
            throw new InvalidOperationException("Unexpected playback clock.");
        playback!(songId, shared.Playlist!.Value, anchor);
        await Until("both cards follow playback", s => song.IsPlaying(s) && shared.IsPlaying(s));
        client.Send(new("pauseMedia", peer, MessageId: songKey, Sequence: 5));
        await Until("track pause resets both buttons", s => !song.IsPlaying(s) && !shared.IsPlaying(s));
        client.Send(new("seekMedia", peer, MessageId: shareId, Sequence: 4, PositionMs: 30));
        client.Send(new("seekMedia", peer, MessageId: songKey, Sequence: 5, PositionMs: 120001));
        client.Send(new("seekMedia", peer, MessageId: songKey, Sequence: 5, PositionMs: 42000));
        if (await seek.Task.WaitAsync(token) != (songId, 42000)) throw new InvalidOperationException("Invalid paused seek.");
        playback!(Guid.NewGuid(), shared.Playlist.Value, null);
        await Until("next song keeps playlist active", s => !song.IsPlaying(s) && shared.IsPlaying(s));
        client.Send(new("pauseMedia", peer, MessageId: shareId, Sequence: 4));
        await Until("playlist pause", s => !shared.IsPlaying(s));
        client.Send(new("close", peer));
        await Until("close clears timeline", s => s.SelectedPeerId == Guid.Empty && s.Messages.Length == 0);
        if (playback != null) throw new InvalidOperationException("Playback listener was retained.");
        if (!host.Select(peer, true)) throw new InvalidOperationException("Host select failed.");
        await Until("select via host", s => s.SelectedPeerId == peer);
    }
    finally
    {
        host.Stop();
        client.Dispose();
        await socket.StopAsync(CancellationToken.None);
        await server.StopAsync(CancellationToken.None);
    }
    if (host.State != null || host.Select(peer, true)) throw new InvalidOperationException("Stale session.");
    Console.WriteLine("PASS sign-out");
}

sealed class UiLoop : SynchronizationContext
{
    private readonly BlockingCollection<Action> _jobs = new();
    public override void Post(SendOrPostCallback callback, object? state) => _jobs.Add(() => callback(state));
    public void Step() { if (_jobs.TryTake(out var job, 500)) job(); }
}

public sealed class ChatHub : Hub
{
    internal static readonly Guid Owner = Guid.NewGuid(), Peer = Guid.NewGuid(), Second = Guid.NewGuid();
    internal static volatile string InviteResult = "unavailable";
    private static long _read;
    public OnlineClientCount GetOnlineClientCount() => new(2, 1);
    public MessengerPeer[] MessengerShareTargets(int offset) => offset == 0
        ? [new MessengerPeer(Peer, "fixture", null, false, 0, false, 1, 0, 0) { LastSeen = DateTimeOffset.UtcNow }]
        : [];
    public MessengerPeer[] MessengerInbox(bool seed) => new[] { Owner, Peer, Second }
        .Select(id => new MessengerPeer(id, "fixture", null, true, 0, true, Math.Max(1, _read), _read, 0)).ToArray();
    public DirectMessage[] MessengerHistory(Guid peer, long before, int limit) =>
        [new(1, Guid.NewGuid(), Owner, peer, "fixture", DateTimeOffset.UtcNow)];
    public async Task<DirectMessage> MessengerSend(Guid peer, Guid key, string text)
    {
        var row = new DirectMessage(3, key, Owner, peer, text, DateTimeOffset.UtcNow);
        await Clients.Caller.SendAsync("MessengerMessage", row);
        return row;
    }
    public async Task<bool> MessengerRead(Guid peer, long position)
    {
        _read = position;
        await Clients.Caller.SendAsync("MessengerChanged", peer);
        return true;
    }
    public async Task<bool> MessengerCall(Guid peer, Guid id, string action, bool video)
    {
        if (action == "invite")
        {
            if (InviteResult == "error") throw new HubException("synthetic invitation failure");
            if (InviteResult != "accept") return false;
        }
        else if (action != "accept") return action == "end";
        await Clients.Caller.SendAsync("MessengerCall", peer, id, "accepted", video);
        return true;
    }
}
