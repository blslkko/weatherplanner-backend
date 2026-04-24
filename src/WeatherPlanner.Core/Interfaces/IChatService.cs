using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IChatService
{
    Task<ChatResponse> ProcessMessageAsync(ChatRequest request);
}

public class ChatResponse
{
    public string? TurnId { get; set; }
    public string Status { get; set; } = "completed";
    public string Message { get; set; } = string.Empty;
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public WeatherPlanner.Core.Models.ExecutionContext? Context { get; set; }
    public WeatherPlanner.Core.Models.CapabilityResponsePayload? Capability { get; set; }
    public WeatherPlanner.Core.Models.RegionalResultPayload? RegionalResult { get; set; }
    public string? SessionId { get; set; }
    public WeatherPlanner.Core.Models.ClarificationRequest? Clarification { get; set; }
    public string? PendingActionRef { get; set; }
    public WeatherPlanner.Core.Models.ScheduledTask? ScheduledTask { get; set; }
    public WeatherPlanner.Core.Models.ScheduledTaskSummary? ScheduledTaskSummary { get; set; }
    public WeatherPlanner.Core.Models.DeliverySummary? Delivery { get; set; }
    public WeatherPlanner.Core.Models.DeliveryDecision? DeliveryDecision { get; set; }
    public WeatherPlanner.Core.Models.ExecutionOutcome? Execution { get; set; }
    public WeatherPlanner.Core.Models.ArtifactBundle? ArtifactBundle { get; set; }
    public List<WeatherPlanner.Core.Models.ChatArtifact> Artifacts { get; set; } = [];
    public List<WeatherPlanner.Core.Models.VisualizationResult> Visualizations { get; set; } = [];
}
