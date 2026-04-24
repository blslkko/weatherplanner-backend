using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class PluginRegistry : IPluginRegistry
{
    private readonly Dictionary<string, IPlugin> _plugins = new();
    private readonly ILogger<PluginRegistry> _logger;

    public PluginRegistry(ILogger<PluginRegistry> logger)
    {
        _logger = logger;
    }

    public IPlugin? GetPlugin(string name)
    {
        return _plugins.TryGetValue(name, out var plugin) ? plugin : null;
    }

    public IEnumerable<IPlugin> GetAllPlugins()
    {
        return _plugins.Values;
    }

    public void RegisterPlugin(IPlugin plugin)
    {
        _plugins[plugin.Name] = plugin;
        _logger.LogInformation("Registered plugin: {PluginName}", plugin.Name);
    }
}
