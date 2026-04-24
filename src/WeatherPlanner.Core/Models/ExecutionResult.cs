namespace WeatherPlanner.Core.Models;

public class ExecutionResult
{
    public string ExecutionId { get; set; } = string.Empty;
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
    public List<StepResult> StepResults { get; set; } = new();
}
