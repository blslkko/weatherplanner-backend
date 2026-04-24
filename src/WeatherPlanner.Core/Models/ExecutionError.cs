namespace WeatherPlanner.Core.Models;

public class ExecutionError
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Details { get; set; }
    public bool CanRetry { get; set; }
    public string? SuggestedAction { get; set; }
}