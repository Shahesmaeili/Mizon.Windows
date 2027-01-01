namespace Mizon.Windows.Mcp.Contracts;

public sealed record McpMessengerRequest(Guid PeerId, bool? Open);

public sealed record McpMessengerPeer(Guid PeerId, bool Pinned, bool Online, int Unread);

public sealed record McpMessengerState(
    bool Connected,
    bool Loading,
    McpMessengerPeer[] Peers,
    Guid? SelectedPeerId,
    bool Typing,
    string? CallStatus,
    Guid? CallPeerId,
    bool? VideoCall,
    string? CallIssue = null,
    long TotalUnread = 0)
{
    public const int MaxPeers = 100;
}
