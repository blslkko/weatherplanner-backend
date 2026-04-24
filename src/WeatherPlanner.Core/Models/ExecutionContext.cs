namespace WeatherPlanner.Core.Models;

public class ExecutionContext
{
    public string ExecutionId { get; set; } = Guid.NewGuid().ToString();
    public List<StepResult> StepResults { get; set; } = new();
    public KernelDataStore Data { get; set; } = new();
    public string? CurrentSkillName { get; set; }

    public string GetLastSummary()
    {
        var lastResult = StepResults.LastOrDefault();
        return lastResult?.Summary?.Content ?? string.Empty;
    }
}

public class StepResult
{
    public string StepId { get; set; } = Guid.NewGuid().ToString();
    public string Description { get; set; } = string.Empty;
    public string? RawDataRef { get; set; }
    public SummaryResult? Summary { get; set; }
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public object? Data { get; set; }
    public List<ChatArtifact> Artifacts { get; set; } = [];
    public List<VisualizationResult> Visualizations { get; set; } = [];
}

public class SummaryResult
{
    public string Content { get; set; } = string.Empty;
    public Dictionary<string, object> Metrics { get; set; } = new();
}

public class KernelDataStore
{
    private readonly Dictionary<string, object> _data = new();

    public void Set(string key, object value) => _data[key] = value;
    public T? Get<T>(string key) => _data.TryGetValue(key, out var v) ? (T)v : default;
    public bool Contains(string key) => _data.ContainsKey(key);
}
