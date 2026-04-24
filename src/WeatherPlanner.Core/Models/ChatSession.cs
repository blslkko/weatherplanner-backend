using System.Text.Json.Serialization;

namespace WeatherPlanner.Core.Models;

public class ChatSession
{
    public string SessionId { get; set; } = Guid.NewGuid().ToString();
    public List<ChatMessage> Messages { get; set; } = new();
    public List<ChatTurn> Turns { get; set; } = new();
    [JsonIgnore]
    public ExecutionContext? CurrentContext { get; set; }
    public PendingActionContext? PendingAction { get; set; }
    public SessionWorkMemory WorkMemory { get; set; } = new();
    public SessionMetadata Metadata { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastAccessedAt { get; set; } = DateTime.UtcNow;
}

public class ChatMessage
{
    public string Role { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public class ChatTurn
{
    public string TurnId { get; set; } = Guid.NewGuid().ToString();
    public string UserMessage { get; set; } = string.Empty;
    public string AssistantMessage { get; set; } = string.Empty;
    public string Status { get; set; } = "completed";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public DeliverySummary? Delivery { get; set; }
    public ArtifactBundle? ArtifactBundle { get; set; }
    public List<VisualizationResult> Visualizations { get; set; } = new();
    public ExecutionOutcome? Execution { get; set; }
    public ClarificationRequest? Clarification { get; set; }
    public string? PendingActionRef { get; set; }
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public SessionWorkMemory? WorkMemorySnapshot { get; set; }
    public PendingActionContext? PendingActionSnapshot { get; set; }
}

public class SessionMetadata
{
    public string? UserId { get; set; }
    public int TurnCount { get; set; }
    public int MaxTurnCount { get; set; } = 10;
    public bool IsPlanningMode { get; set; }
}

public class PendingActionContext
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ActionType { get; set; } = string.Empty;
    public string OriginalMessage { get; set; } = string.Empty;
    public string RequestCategory { get; set; } = "general";
    public Dictionary<string, object> ResolvedSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> MissingSlots { get; set; } = [];
    public ClarificationRequest Clarification { get; set; } = new();
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ClarificationRequest
{
    public string QuestionId { get; set; } = Guid.NewGuid().ToString();
    public string Slot { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;
    public List<ClarificationOption> Options { get; set; } = [];
    public string ResumeToken { get; set; } = string.Empty;
}

public class ClarificationOption
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class SessionWorkMemory
{
    public string? LatestWeatherResultRef { get; set; }
    public LatestWeatherContextMemory? LatestWeatherContext { get; set; }
    public string? LatestRegionalWeatherResultRef { get; set; }
    public LatestRegionalWeatherContextMemory? LatestRegionalWeatherContext { get; set; }
    public string? LatestWorkflowResultRef { get; set; }
    public string? LatestExportableDatasetRef { get; set; }
    public string? LatestSchedulableWorkflowQuery { get; set; }
    public string? LatestSchedulableWorkflowName { get; set; }
    public List<string> LatestResultStepIds { get; set; } = [];
    public List<SchedulableWorkflowMemory> RecentSchedulableWorkflows { get; set; } = [];
}

public class LatestWeatherContextMemory
{
    public string? StepId { get; set; }
    public string? RawDataRef { get; set; }
    public string? City { get; set; }
    public string? LocationName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string QueryMode { get; set; } = "realtime";
    public string Granularity { get; set; } = "hourly";
    public int Days { get; set; } = 1;
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public List<string> Elements { get; set; } = [];
    public string? SourceName { get; set; }
    public string EffectiveGranularity { get; set; } = "hourly";
    public List<string> AppliedTransformations { get; set; } = [];
    public WeatherTaskUnitPreferences UnitPreferences { get; set; } = new();
}

public class LatestRegionalWeatherContextMemory
{
    public string? StepId { get; set; }
    public string? RawDataRef { get; set; }
    public RegionSelector Region { get; set; } = new();
    public string QueryMode { get; set; } = "forecast";
    public string Granularity { get; set; } = "hourly";
    public string DeliveryMode { get; set; } = "regional_summary";
    public string ProcessingMode { get; set; } = "regional_summary";
    public int Days { get; set; } = 1;
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public List<string> Elements { get; set; } = [];
    public string? SourceName { get; set; }
    public string EffectiveGranularity { get; set; } = "hourly";
    public List<string> AppliedTransformations { get; set; } = [];
    public bool IncludeSubregions { get; set; }
    public int? RankingTopN { get; set; }
    public string? SnapshotTime { get; set; }
    public string? FocusedMemberName { get; set; }
    public string? FocusedMemberCode { get; set; }
    public WeatherTaskUnitPreferences UnitPreferences { get; set; } = new();
}

public class SchedulableWorkflowMemory
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Query { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ChatArtifact
{
    public string Type { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? SourceStepId { get; set; }
    public string Role { get; set; } = "secondary";
    public string? Description { get; set; }
    public string? MediaType { get; set; }
    public long? SizeBytes { get; set; }
    public DateTime? CreatedAt { get; set; }
    public string? Preview { get; set; }
    public string? PreviewUrl { get; set; }
}
