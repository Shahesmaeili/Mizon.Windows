namespace Mizon.Windows.Mcp.Contracts;

// Owned by the UI dispatcher. Only the local microphone button can create a session.
public sealed class MusicRecognitionMcpSession
{
    private static readonly McpMusicRecognitionState Idle = new("idle", false, []);
    private object? _owner;
    private Action? _cancel;
    private McpMusicRecognitionState _state = Idle;

    public static MusicRecognitionMcpSession Current { get; } = new();

    public void Begin(object owner, Action cancel)
    {
        _owner = owner;
        _cancel = cancel;
        _state = Idle;
    }

    public void Update(object owner, string status, bool active, Guid[] musicPublicIds, string mode = "inactive",
        string searchType = "inactive", int[]? matchPositionsMilliseconds = null)
    {
        if (ReferenceEquals(_owner, owner))
            _state = new(status, active, musicPublicIds, mode, searchType, matchPositionsMilliseconds);
    }

    public void End(object owner)
    {
        if (!ReferenceEquals(_owner, owner))
            return;
        _owner = null;
        _cancel = null;
        _state = Idle;
    }

    public McpResponse Execute(string operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (operation == "get_music_recognition")
            return new() { Success = true, Code = "music_recognition", MusicRecognition = _state };
        if (operation != "cancel_music_recognition")
            return new() { Code = "invalid_arguments" };
        if (!_state.IsActive || _cancel is not { } cancel)
            return new() { Code = "not_listening", MusicRecognition = _state };
        cancel();
        return new() { Success = true, Code = "cancelled", MusicRecognition = _state };
    }
}
