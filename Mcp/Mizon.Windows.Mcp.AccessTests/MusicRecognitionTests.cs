using Mizon.Windows.Mcp.Contracts;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Search;

internal static partial class Program
{
    private static async Task MusicRecognitionConsentAndLifecycle()
    {
        CheckCaptureFeedback();
        await using var host = await Host.StartAsync(Path.Combine(StorageRoot, "recognition", "grants.dat"));
        await using var client = await host.ConnectAsync(Proof());
        var id = client.Hello.Connection!.Id;
        var owner = new object();
        var session = MusicRecognitionMcpSession.Current;
        var found = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var cancellations = 0;
        var read = new McpRequest { Operation = "get_music_recognition" };
        var cancel = new McpRequest { Operation = "cancel_music_recognition" };

        try
        {
            await host.Ui(() =>
            {
                session.Begin(owner, () => { cancellations++; session.Update(owner, "cancelled", false, found); });
                session.Update(owner, "searching", true, found, "hold");
            });
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success && cancellations == 0,
                "Pending MCP client cannot read or stop microphone recognition");
            await host.Approve(id, read: true, control: true, submit: false);
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success,
                "Authentication approval grants no microphone recognition permissions");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            await host.Approve(id, false, false, false, musicRecognition: true);
            var active = await client.Call(read);
            Assert(active.MusicRecognition is { Status: "searching", IsActive: true, Mode: "hold" } state && state.MusicPublicIds.SequenceEqual(found),
                "Separate recognition consent exposes the current ranked public IDs over the app pipe");
            await host.Ui(() => session.Update(owner, "searching", true, found, "locked", "humming", [9200, 33200]));
            Assert((await client.Call(read)).MusicRecognition is { Mode: "locked", IsActive: true, SearchType: "humming", MatchPositionsMilliseconds: [9200, 33200] },
                "The approved read reports locked capture while normal audio upload continues");
            await host.Ui(() => session.Update(owner, "searching", true, found, "finishing"));
            Assert((await client.Call(read)).MusicRecognition is { Mode: "finishing", IsActive: true },
                "Release ends capture before the recognition result closes");
            Assert(!(await client.Call(read with { ExplorerMenuItemKey = "unexpected" })).Success,
                "Unexpected arguments are rejected before reaching the recognition session");
            using var interrupted = new CancellationTokenSource();
            interrupted.Cancel();
            await host.Ui(() =>
            {
                try { session.Execute("cancel_music_recognition", interrupted.Token); }
                catch (OperationCanceledException) { }
            });
            Assert(cancellations == 0, "Cancelled MCP requests cannot stop an active scan");
            Assert((await client.Call(cancel)).MusicRecognition is { Status: "cancelled", IsActive: false } && cancellations == 1,
                "Authorized MCP cancel stops the same local scan and returns current state");
            Assert((await client.Call(cancel)).Code == "not_listening" && cancellations == 1,
                "Repeating cancel cannot create a new microphone session");
            await host.Ui(() => session.End(owner));
            Assert((await client.Call(read)).MusicRecognition is { Status: "idle", MusicPublicIds.Length: 0 },
                "Closing the recognition panel discards the previous scan and matched IDs");
            await host.Ui(() => host.Service.RevokeAsync(host.Item(id)));
            Assert(!(await client.Call(read)).Success && !(await client.Call(cancel)).Success,
                "Revocation blocks further recognition state and actions");
        }
        finally { await host.Ui(() => session.End(owner)); }
    }

    private static void CheckCaptureFeedback()
    {
        var gesture = new RecognitionPointerGesture();
        Assert(gesture.TryBegin(17, 100, 100) && !gesture.TryBegin(18, 100, 100),
            "Recording owns one pointer until release");
        Assert(!gesture.Move(18, 100, 180) && !gesture.Move(17, 180, 160) && !gesture.Move(17, 100, 159),
            "An unrelated pointer and a short or sideways drag cannot lock");
        Assert(gesture.Move(17, 102, 160) && gesture.IsLocked && !gesture.Move(17, 100, 85) && gesture.End(),
            "Dragging down latches exactly once and stays locked on release");
        Assert(gesture.TryBegin(17, 100, 100) && !gesture.End(), "Plain release stops a fresh recording");

        var meter = new RecognitionLevelMeter();
        meter.Start();
        meter.Observe([0, float.NaN, 0]);
        Assert(meter.IsRecording && meter.Level == 0, "Silent and invalid input cannot expand the halo");
        meter.Observe([.032f, -.032f]);
        var quiet = meter.Level;
        meter.Observe([.25f, -.25f]);
        var loud = meter.Level;
        var rise = RecognitionLevelMeter.Smooth(quiet, loud, .0167f);
        var fall = RecognitionLevelMeter.Smooth(rise, quiet, .0167f);
        Assert(loud > rise && rise > fall && fall > quiet, "The envelope moves smoothly at attack and release");
        meter.Stop();
        Assert(!meter.IsRecording && meter.Level == 0, "Stopping clears the local audio-level envelope");

        var topEdge = new FullScreenEdgeGesture();
        topEdge.Press(2, 200, 36);
        Assert(!topEdge.Move(2, 200, 80), "A scroll started below the top edge cannot reveal fullscreen controls");
        topEdge.Press(2, 200, 15);
        Assert(!topEdge.Move(3, 200, 50) && !topEdge.Move(2, 260, 45),
            "An unrelated contact or sideways stroke cannot reveal fullscreen controls");
        Assert(topEdge.Move(2, 203, 47) && !topEdge.Move(2, 203, 80),
            "A downward direct-input swipe reveals the controls once");
        topEdge.Press(2, 200, 15);
        topEdge.End(2);
        Assert(!topEdge.Move(2, 203, 55), "Cancel or release disarms the top-edge gesture");
    }
}
