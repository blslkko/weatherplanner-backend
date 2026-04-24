using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Plugins;

public abstract class BasePlugin : IPlugin
{
    protected readonly ILogger? Logger;

    protected BasePlugin(ILogger? logger = null)
    {
        Logger = logger;
    }

    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract PluginCapabilityDescriptor Capability { get; }

    public abstract Task<PluginResult> ExecuteAsync(PluginContext context);

    protected PluginResult Success(
        object? data = null,
        string? summary = null,
        List<WeatherPlanner.Core.Models.ChatArtifact>? artifacts = null,
        List<WeatherPlanner.Core.Models.VisualizationResult>? visualizations = null)
    {
        return new PluginResult
        {
            IsSuccess = true,
            Data = data,
            Summary = summary,
            Artifacts = artifacts ?? [],
            Visualizations = visualizations ?? []
        };
    }

    protected PluginResult Failure(string error)
    {
        return new PluginResult
        {
            IsSuccess = false,
            Error = error
        };
    }
}
