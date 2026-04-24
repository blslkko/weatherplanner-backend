using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IPluginRegistry
{
    IPlugin? GetPlugin(string name);
    IEnumerable<IPlugin> GetAllPlugins();
    void RegisterPlugin(IPlugin plugin);
}
