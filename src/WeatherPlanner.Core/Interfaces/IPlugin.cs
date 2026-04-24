namespace WeatherPlanner.Core.Interfaces;

public interface IPlugin
{
    string Name { get; }
    string Description { get; }
    WeatherPlanner.Core.Models.PluginCapabilityDescriptor Capability { get; }
    Task<PluginResult> ExecuteAsync(PluginContext context);
}

public class PluginContext
{
    public Dictionary<string, object> Parameters { get; set; } = new();
    public Dictionary<string, object> StandardParameters { get; set; } = new();
    public Dictionary<string, object> Data { get; set; } = new();
    public string? UserQuery { get; set; }
    public WeatherPlanner.Core.Models.WeatherTaskRequest? WeatherTask { get; set; }
    public WeatherPlanner.Core.Models.RegionalWeatherTaskRequest? RegionalWeatherTask { get; set; }
}

public class PluginResult
{
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
    public object? Data { get; set; }
    public string? Summary { get; set; }
    public List<WeatherPlanner.Core.Models.ChatArtifact> Artifacts { get; set; } = [];
    public List<WeatherPlanner.Core.Models.VisualizationResult> Visualizations { get; set; } = [];
}
