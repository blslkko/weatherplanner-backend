namespace WeatherPlanner.Core.Models;

public class PlanningResult
{
    public List<ExecutionStep> Steps { get; set; } = new();
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public string? Reasoning { get; set; }
    public string OriginalQuery { get; set; } = string.Empty;
}

public class ExecutionStep
{
    public int Order { get; set; }
    public string Description { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    public Dictionary<string, object> Parameters { get; set; } = new();
}
