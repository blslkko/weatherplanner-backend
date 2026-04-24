namespace WeatherPlanner.Core.Models;

public class ChatSessionHistorySummary
{
    public string SessionId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime LastAccessedAt { get; set; }
    public int TurnCount { get; set; }
    public string LatestUserMessage { get; set; } = string.Empty;
    public string LatestAssistantMessage { get; set; } = string.Empty;
    public string LatestStatus { get; set; } = "completed";
    public bool HasPendingAction { get; set; }
    public string? LatestBundleName { get; set; }
}

public class ChatSessionHistoryDetail
{
    public string SessionId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime LastAccessedAt { get; set; }
    public SessionMetadata Metadata { get; set; } = new();
    public PendingActionContext? PendingAction { get; set; }
    public List<ChatTurn> Turns { get; set; } = new();
}
