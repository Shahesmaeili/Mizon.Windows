using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Mizon.Windows.Mcp.Tests;

internal static partial class ConnectionLifecycleTests
{
    public static async Task MessengerDispatch()
    {
        await using var app = new SyntheticApp(TimeSpan.Zero);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var client = await CreateFixtureClientAsync(timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        const string select = "mizon_set_messenger_chat";
        const string read = "mizon_get_messenger_state";
        var command = tools.Single(t => t.Name == select).ProtocolTool;
        var input = command.InputSchema.GetProperty("properties");
        var state = command.OutputSchema!.Value.GetProperty("properties").GetProperty("messenger").GetProperty("properties");
        Check.That(command.Annotations is { ReadOnlyHint: false, IdempotentHint: false } &&
            tools.Single(t => t.Name == read).ProtocolTool.Annotations is { ReadOnlyHint: true } &&
            input.GetProperty("peerId").GetProperty("format").GetString() == "uuid" &&
            input.GetProperty("open").GetProperty("type").GetString() == "boolean" &&
            state.GetProperty("peers").GetProperty("maxItems").GetInt32() == 100 &&
            state.GetProperty("callStatus").GetProperty("enum").GetArrayLength() == 4 &&
            state.GetProperty("callIssue").GetProperty("enum").EnumerateArray().Any(v => v.GetString() == "unavailable") &&
            !state.GetRawText().Contains("displayName") && !state.TryGetProperty("messages", out _),
            "Discovery must describe the limited metadata and selection surface.");
        var contact = Guid.NewGuid();
        foreach (var json in new[] { "{}", "{\"peerId\":true}", "{\"open\":true}",
            "{\"peerId\":\"" + contact + "\",\"open\":1}",
            "{\"peerId\":\"" + Guid.Empty + "\",\"open\":false}",
            "{\"peerId\":\"" + contact + "\",\"open\":true,\"text\":\"x\"}" })
        {
            using var doc = JsonDocument.Parse(json);
            var invalid = await client.CallToolAsync(new CallToolRequestParams
            {
                Name = select,
                Arguments = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())
            }, cancellationToken: timeout.Token);
            Check.That(invalid.StructuredContent?.GetProperty("code").GetString() == "invalid_arguments" &&
                app.Connections == 0, "Invalid chat arguments reached the pipe.");
        }

        var snapshot = await client.CallToolAsync(new CallToolRequestParams { Name = read }, cancellationToken: timeout.Token);
        Check.That(snapshot.StructuredContent?.GetProperty("code").GetString() == "approval_required" &&
            app.LastRequest is { Operation: "get_messenger_state", Messenger: null }, "Chat read bypassed consent.");
        foreach (bool open in new[] { true, false })
        {
            using var doc = JsonDocument.Parse("{\"peerId\":\"" + contact + "\",\"open\":" + (open ? "true" : "false") + "}");
            var result = await client.CallToolAsync(new CallToolRequestParams
            {
                Name = select,
                Arguments = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())
            }, cancellationToken: timeout.Token);
            Check.That(result.StructuredContent?.GetProperty("code").GetString() == "approval_required" &&
                app.LastRequest is { Operation: "set_messenger_chat", Messenger: { } typed } &&
                typed.Open == open && typed.PeerId == contact, "Chat selection bypassed consent or changed its target.");
        }
    }
}
